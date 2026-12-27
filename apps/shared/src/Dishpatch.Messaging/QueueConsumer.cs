using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Dishpatch.Shared.Faults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>What a service does with a message. The same message can come more than once, and in any order.</summary>
public interface IMessageHandler
{
    public Task Handle(ReceivedMessage message, CancellationToken cancel);
}

public sealed record ReceivedMessage(string Type, string Body)
{
    internal const string TypeAttribute = "type";
    internal const string TraceAttribute = "traceparent";

    /// <exception cref="JsonException">The body is not such a message: it will end in the dead-letter queue.</exception>
    public T Read<T>() => JsonSerializer.Deserialize<T>(Body, MessageJson.Options) ?? throw new JsonException("The message is null");
}

/// <summary>
/// Takes messages, ten at a time at most. A message is deleted only after it was handled; after a
/// failure it comes back later, and after too many failures SQS moves it to the dead-letter queue.
/// It takes nothing while this copy is not ready (<see cref="ReadinessGate"/>), or while a dependency
/// does not answer (<see cref="DependencyPause"/>).
/// On SIGTERM the running receive is not cut off: SQS could just be giving a message to it, and nobody
/// would see that message for 30 seconds. It ends by itself, and what it brings is handled.
/// </summary>
internal sealed partial class QueueConsumer(
    IAmazonSQS sqs, QueueSettings settings, QueueWatcher watcher, ReadinessGate gate, DependencyPause pause, FaultSwitch faults,
    IServiceScopeFactory scopes, TimeProvider time, ILogger<QueueConsumer> logger)
    : BackgroundService
{
    private const int Receivers = 2;

    /// <summary>How long SQS waits for a message before it answers "none". It is also the longest a stop has to wait.</summary>
    private const int WaitSeconds = 5;

    /// <summary>How long SQS hides a message that is kept for another try, and how often it is told again.</summary>
    private const int HiddenSeconds = 30;
    private static readonly TimeSpan s_hideAgain = TimeSpan.FromSeconds(10);

    private readonly QueueInfo _queue = settings.Consumes;

    /// <summary>Receives of this process that SQS could just now be giving a message to.</summary>
    private int _asking;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Receivers).Select(_ => Run(stoppingToken)));

    private async Task Run(CancellationToken stopping)
    {
        await Task.Yield();
        // Only for an SQS that does not answer at all.
        using var giveUp = new CancellationTokenSource();
        await using var stop = stopping.Register(() => giveUp.CancelAfter(TimeSpan.FromSeconds(WaitSeconds + 3)));
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                if (!await gate.IsOpen())
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stopping);
                    continue;
                }

                var messages = await Receive(stopping, giveUp.Token);
                await Task.WhenAll(messages.Select(message => Process(message, stopping)));
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Whatever it was, the worker must go on.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                NotReceived(logger, exception, _queue.Name);
                await Task.Delay(TimeSpan.FromSeconds(2), stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task<List<Message>> Receive(CancellationToken stopping, CancellationToken giveUp)
    {
        Interlocked.Increment(ref _asking);
        try
        {
            // After the line above, so that no receive can begin once NobodyAsks has seen none.
            stopping.ThrowIfCancellationRequested();
            var response = await sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest(_queue.Url)
                {
                    MaxNumberOfMessages = 10,
                    WaitTimeSeconds = WaitSeconds,
                    MessageAttributeNames = ["All"],
                    MessageSystemAttributeNames = ["ApproximateReceiveCount", "SentTimestamp"],
                },
                giveUp);
            return response.Messages ?? [];
        }
        finally
        {
            Interlocked.Decrement(ref _asking);
        }
    }

    /// <summary>
    /// For a service that stops: waits for its last receives, five seconds at most. A message that is given back while one of them is
    /// open comes straight back to this process, which cannot handle it, and one of its five tries is lost. The message stays hidden meanwhile.
    /// </summary>
    private async Task NobodyAsks()
    {
        while (Volatile.Read(ref _asking) > 0)
        {
            await Task.Delay(50);
        }
    }

    /// <summary>Never throws: one bad message must not disturb the others of the batch.</summary>
    private async Task Process(Message message, CancellationToken stopping)
    {
        var type = Attribute(message, ReceivedMessage.TypeAttribute) ?? "unknown";
        var attempt = int.Parse(message.Attributes["ApproximateReceiveCount"], CultureInfo.InvariantCulture);
        var sent = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(message.Attributes["SentTimestamp"], CultureInfo.InvariantCulture));
        watcher.Received(sent);
        if (attempt == 1)
        {
            // Not for the later attempts: they waited because of us, not because of the queue.
            MessagingTelemetry.Wait.Record(
                Math.Max((time.GetUtcNow() - sent).TotalSeconds, 0), new KeyValuePair<string, object?>("queue", _queue.Name));
        }

        using var span = MessagingTelemetry.Start($"process {type}", ActivityKind.Consumer, Attribute(message, ReceivedMessage.TraceAttribute));
        span.SetTag("messaging.system", "aws_sqs");
        span.SetTag("messaging.destination.name", _queue.Name);
        span.SetTag("messaging.message.id", message.MessageId);
        var problem = await Try(message, type);
        if (problem is not null && IsWorthKeeping(problem))
        {
            problem = await Keep(message, type, problem, stopping);
        }

        if (problem is not null)
        {
            span.SetStatus(ActivityStatusCode.Error);
            NotHandled(logger, problem, message.MessageId, type, _queue.Name, attempt);
            var wait = (int)Math.Min(settings.RetrySeconds * Math.Pow(2, attempt - 1), 600);
            if (stopping.IsCancellationRequested && IsWorthKeeping(problem))
            {
                await NobodyAsks();
                wait = 0; // for another copy, at once
            }

            await HideFor(message, wait);
        }
    }

    private bool IsWorthKeeping(Exception problem) =>
        settings.HoldSeconds > 0 && DependencyPause.IsTransient(problem) && faults.Active(FaultCatalog.ConsumerNoBackoff) is null;

    /// <returns>Null when it worked.</returns>
    private async Task<Exception?> Try(Message message, string type)
    {
        var start = Stopwatch.GetTimestamp();
        Exception? problem = null;
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMessageHandler>()
                    .Handle(new ReceivedMessage(type, message.Body), CancellationToken.None);
            }

            await sqs.DeleteMessageAsync(_queue.Url, message.ReceiptHandle, CancellationToken.None);
        }
#pragma warning disable CA1031 // The caller decides what the failure means.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            problem = exception;
        }

        var result = problem is null ? "ok" : IsWorthKeeping(problem) ? "postponed" : "error";
        MessagingTelemetry.Processed.Add(1, new("queue", _queue.Name), new("type", type), new("result", result));
        MessagingTelemetry.Duration.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, new("queue", _queue.Name), new("result", result));
        return problem;
    }

    /// <summary>
    /// Keeps a message while a dependency is away, and tries it again. Not for ever: after some
    /// minutes SQS gets it back, so that its own protection works and another copy can have it.
    /// </summary>
    /// <returns>Null when it worked in the end.</returns>
    private async Task<Exception?> Keep(Message message, string type, Exception problem, CancellationToken stopping)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        end.CancelAfter(TimeSpan.FromSeconds(settings.HoldSeconds));
        using var done = new CancellationTokenSource();
        pause.Hold();
        var hidden = StayHidden(message, done.Token);
        try
        {
            pause.Failed(problem);
            while (true)
            {
                using var turn = await pause.Turn(end.Token);
                if (await Try(message, type) is not { } next)
                {
                    pause.Worked();
                    return null;
                }

                problem = next;
                if (!IsWorthKeeping(problem))
                {
                    return problem;
                }

                pause.Failed(problem);
            }
        }
        catch (OperationCanceledException)
        {
            return problem;
        }
        finally
        {
            pause.LetGo();
            await done.CancelAsync();
            await hidden; // or it could hide the message again after it was given back
        }
    }

    private async Task StayHidden(Message message, CancellationToken done)
    {
        while (!done.IsCancellationRequested)
        {
            await HideFor(message, HiddenSeconds);
            await Task.Delay(s_hideAgain, done).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>After a failure of the message itself the wait gets longer each time.</summary>
    private async Task HideFor(Message message, int seconds)
    {
        try
        {
            await sqs.ChangeMessageVisibilityAsync(_queue.Url, message.ReceiptHandle, seconds, CancellationToken.None);
        }
        catch (Exception exception) when (exception is AmazonSQSException or HttpRequestException or OperationCanceledException)
        {
            // It comes back anyway, when the queue's visibility timeout is over.
        }
    }

    private static string? Attribute(Message message, string name) =>
        message.MessageAttributes?.GetValueOrDefault(name)?.StringValue;

    [LoggerMessage(Level = LogLevel.Error, Message = "No messages could be taken from the queue {Queue}")]
    private static partial void NotReceived(ILogger logger, Exception exception, string queue);

    [LoggerMessage(Level = LogLevel.Error, Message = "Message {MessageId} ({Type}) from the queue {Queue} failed, attempt {Attempt}")]
    private static partial void NotHandled(ILogger logger, Exception exception, string messageId, string type, string queue, int attempt);
}

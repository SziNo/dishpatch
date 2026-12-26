using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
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
/// It takes nothing while this copy is not ready (<see cref="ReadinessGate"/>).
/// On SIGTERM the running receive is not cut off: SQS could just be giving a message to it, and nobody
/// would see that message for 30 seconds. It ends by itself, and what it brings is handled.
/// </summary>
internal sealed partial class QueueConsumer(
    IAmazonSQS sqs, QueueSettings settings, QueueWatcher watcher, ReadinessGate gate, IServiceScopeFactory scopes, TimeProvider time, ILogger<QueueConsumer> logger)
    : BackgroundService
{
    private const int Receivers = 2;

    /// <summary>How long SQS waits for a message before it answers "none". It is also the longest a stop has to wait.</summary>
    private const int WaitSeconds = 5;

    private readonly QueueInfo _queue = settings.Consumes;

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

                var response = await sqs.ReceiveMessageAsync(
                    new ReceiveMessageRequest(_queue.Url)
                    {
                        MaxNumberOfMessages = 10,
                        WaitTimeSeconds = WaitSeconds,
                        MessageAttributeNames = ["All"],
                        MessageSystemAttributeNames = ["ApproximateReceiveCount", "SentTimestamp"],
                    },
                    giveUp.Token);
                await Task.WhenAll((response.Messages ?? []).Select(Process));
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

    /// <summary>Never throws: one bad message must not disturb the others of the batch.</summary>
    private async Task Process(Message message)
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
        var start = Stopwatch.GetTimestamp();
        var result = "ok";
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMessageHandler>()
                    .Handle(new ReceivedMessage(type, message.Body), CancellationToken.None);
            }

            await sqs.DeleteMessageAsync(_queue.Url, message.ReceiptHandle, CancellationToken.None);
        }
#pragma warning disable CA1031 // Any failure means the same: the message comes again.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            result = "error";
            span.SetStatus(ActivityStatusCode.Error);
            NotHandled(logger, exception, message.MessageId, type, _queue.Name, attempt);
            await Return(message, attempt);
        }

        MessagingTelemetry.Processed.Add(1, new("queue", _queue.Name), new("type", type), new("result", result));
        MessagingTelemetry.Duration.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, new("queue", _queue.Name), new("result", result));
    }

    /// <summary>A longer wait after each failure, so a dependency that is away does not burn all the attempts at once.</summary>
    private async Task Return(Message message, int attempt)
    {
        var seconds = (int)Math.Min(settings.RetrySeconds * Math.Pow(2, attempt - 1), 600);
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

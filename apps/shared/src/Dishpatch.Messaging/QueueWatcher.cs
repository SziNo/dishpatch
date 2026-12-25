using System.Collections.Concurrent;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <param name="DeadLetters">Null when the dead-letter queue is not watched.</param>
public sealed record QueueDepth(string Queue, int Waiting, int InFlight, int? DeadLetters);

/// <summary>The last numbers from SQS, a few seconds old. A queue that does not answer is not in them.</summary>
public interface IQueueDepths
{
    public IReadOnlyList<QueueDepth> Current { get; }
}

/// <summary>Asks SQS every few seconds how full the queues are.</summary>
internal sealed class QueueWatcher(IAmazonSQS sqs, QueueSettings settings, TimeProvider time, ILogger<QueueWatcher> logger)
    : PollingLoop(TimeSpan.FromSeconds(5), logger), IHealthCheck, IQueueDepths
{
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, QueueDepth> _depths = new();
    private long _lastSentMs;

    public IReadOnlyList<QueueDepth> Current =>
        [.. settings.Watches.Select(queue => _depths.GetValueOrDefault(queue.Name)).OfType<QueueDepth>()];

    /// <summary>Called for every message, with the time it was put into the queue.</summary>
    public void Received(DateTimeOffset sent) => Interlocked.Exchange(ref _lastSentMs, sent.ToUnixTimeMilliseconds());

    /// <summary>
    /// Whether SQS answered last time for the queue the service reads. Right after the start it
    /// waits for the first answer, instead of raising an alarm.
    /// </summary>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await _asked.Task.WaitAsync(cancellationToken);
        return _depths.ContainsKey(settings.Consumes.Name) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        try
        {
            await Task.WhenAll(settings.Watches.Select(queue => Ask(queue, stopping)));
        }
        finally
        {
            _asked.TrySetResult();
        }

        return false;
    }

    private async Task Ask(QueueInfo queue, CancellationToken stopping)
    {
        try
        {
            var (waiting, inFlight) = await Depth(queue.Url, stopping);
            int? dead = queue.DeadLetterUrl is null ? null : (await Depth(queue.DeadLetterUrl, stopping)).Waiting;
            _depths[queue.Name] = new QueueDepth(queue.Name, waiting, inFlight, dead);
            MessagingTelemetry.SetDepth(queue.Name, waiting, inFlight, queue == settings.Consumes ? OldestAge(waiting) : null);
            MessagingTelemetry.SetDepth(queue.Name + "-dlq", dead, null, null);
        }
        catch
        {
            _depths.TryRemove(queue.Name, out _);
            MessagingTelemetry.SetDepth(queue.Name, null, null, null);
            MessagingTelemetry.SetDepth(queue.Name + "-dlq", null, null, null);
            throw;
        }
    }

    private double? OldestAge(int waiting)
    {
        // SQS does not tell the age (only CloudWatch does). The queue is roughly in order, so
        // what still waits was sent after the last message we got.
        var last = Interlocked.Read(ref _lastSentMs);
        return waiting == 0 ? 0
            : last == 0 ? null
            : Math.Max((time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(last)).TotalSeconds, 0);
    }

    private async Task<(int Waiting, int InFlight)> Depth(string url, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var attributes = await sqs.GetQueueAttributesAsync(
            new GetQueueAttributesRequest(url, ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"]), timeout.Token);
        return (attributes.ApproximateNumberOfMessages, attributes.ApproximateNumberOfMessagesNotVisible);
    }
}

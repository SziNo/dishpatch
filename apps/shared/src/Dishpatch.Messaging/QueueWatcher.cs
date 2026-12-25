using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>Asks SQS every few seconds how full the service's queue and its dead-letter queue are.</summary>
internal sealed class QueueWatcher(IAmazonSQS sqs, QueueSettings settings, TimeProvider time, ILogger<QueueWatcher> logger)
    : PollingLoop(TimeSpan.FromSeconds(5), logger), IHealthCheck
{
    private readonly QueueInfo _queue = settings.Consumes;
    private long _lastSentMs;
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _reachable;

    /// <summary>Called for every message, with the time it was put into the queue.</summary>
    public void Received(DateTimeOffset sent) => Interlocked.Exchange(ref _lastSentMs, sent.ToUnixTimeMilliseconds());

    /// <summary>The last answer of SQS. Right after the start it waits for the first one, instead of raising an alarm.</summary>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await _asked.Task.WaitAsync(cancellationToken);
        return _reachable ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        try
        {
            var (visible, inFlight) = await Depth(_queue.Url, stopping);
            // SQS does not tell the age (only CloudWatch does). The queue is roughly in order, so
            // what still waits was sent after the last message we got.
            var last = Interlocked.Read(ref _lastSentMs);
            double? age = visible == 0 ? 0
                : last == 0 ? null
                : Math.Max((time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(last)).TotalSeconds, 0);
            MessagingTelemetry.SetDepth(_queue.Name, visible, inFlight, age);
            _reachable = true;
        }
        catch
        {
            _reachable = false;
            MessagingTelemetry.SetDepth(_queue.Name, null, null, null);
            throw;
        }
        finally
        {
            _asked.TrySetResult();
        }

        if (_queue.DeadLetterUrl is not null)
        {
            var (dead, _) = await Depth(_queue.DeadLetterUrl, stopping);
            MessagingTelemetry.SetDepth(_queue.Name + "-dlq", dead, null, null);
        }

        return false;
    }

    private async Task<(int Visible, int InFlight)> Depth(string url, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var attributes = await sqs.GetQueueAttributesAsync(
            new GetQueueAttributesRequest(url, ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"]), timeout.Token);
        return (attributes.ApproximateNumberOfMessages, attributes.ApproximateNumberOfMessagesNotVisible);
    }
}

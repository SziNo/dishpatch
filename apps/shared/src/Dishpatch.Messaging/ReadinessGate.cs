using Dishpatch.Shared.Faults;
using Dishpatch.Shared.Management;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>
/// Closed while this copy is not ready. Kubernetes sends no request to such a pod, but a queue knows
/// nothing about readiness: the pod would take messages, fail, and hide each one from the healthy copies.
/// The answer is the one of /readyz, so there is one meaning of "ready".
/// </summary>
internal sealed partial class ReadinessGate(
    HealthCheckService health, FaultSwitch faults, DependencyPause pause, QueueSettings settings, TimeProvider time, ILogger<ReadinessGate> logger)
{
    /// <summary>How old an answer may be. A busy consumer asks many times in a second.</summary>
    private static readonly TimeSpan s_fresh = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private Task<bool>? _answer;
    private long _asked;
    private bool _open = true;

    /// <summary>Whether a message may be taken now: this copy is ready, and no dependency has just failed.</summary>
    public async Task<bool> IsOpen()
    {
        var ready = await IsReady();
        var paused = pause.Active;
        MessagingTelemetry.SetPaused(settings.Consumes.Name, !ready || paused);
        return ready && !paused;
    }

    private Task<bool> IsReady()
    {
        if (faults.Active(FaultCatalog.ConsumerIgnoresReadiness) is not null)
        {
            Turn(open: true);
            return Task.FromResult(true);
        }

        lock (_lock)
        {
            if (_answer is null || (_answer.IsCompleted && time.GetElapsedTime(_asked) > s_fresh))
            {
                _asked = time.GetTimestamp();
                _answer = Ask();
            }

            return _answer;
        }
    }

    private async Task<bool> Ask()
    {
        // Each check has a timeout of its own, so this ends also when a dependency hangs.
        var report = await health.CheckHealthAsync(check => check.Tags.Contains(ManagementPort.ReadyTag));
        var open = report.Status != HealthStatus.Unhealthy;
        Turn(open);
        return open;
    }

    private void Turn(bool open)
    {
        var queue = settings.Consumes.Name;
        lock (_lock)
        {
            if (open == _open)
            {
                return;
            }

            _open = open;
        }

        if (open)
        {
            Opened(logger, queue);
        }
        else
        {
            Closed(logger, queue);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Not ready: no messages are taken from the queue {Queue}")]
    private static partial void Closed(ILogger logger, string queue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Messages are taken from the queue {Queue} again")]
    private static partial void Opened(ILogger logger, string queue);
}

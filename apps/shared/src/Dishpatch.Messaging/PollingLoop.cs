using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>
/// Work in the database that comes back again and again. Every copy of the service runs it; the rows
/// are shared out with FOR UPDATE SKIP LOCKED. A failure is logged and tried again, with longer waits.
/// </summary>
public abstract partial class PollingLoop(TimeSpan interval, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan s_longestWait = TimeSpan.FromSeconds(10);

    /// <returns>True when there is probably more to do at once.</returns>
    protected abstract Task<bool> RunOnce(CancellationToken stopping);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // the first part of this method would otherwise hold up the start
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = interval;
            try
            {
                if (await RunOnce(stoppingToken))
                {
                    wait = TimeSpan.Zero;
                }

                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Whatever it was, the loop must go on: without it orders stop moving.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                failures = Math.Min(failures + 1, 10);
                wait = TimeSpan.FromMilliseconds(Math.Min(interval.TotalMilliseconds * Math.Pow(2, failures), s_longestWait.TotalMilliseconds));
                Failed(logger, exception, GetType().Name, (long)wait.TotalMilliseconds);
            }

            await Task.Delay(wait, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Loop} failed. It runs again in {WaitMs} ms")]
    private static partial void Failed(ILogger logger, Exception exception, string loop, long waitMs);
}

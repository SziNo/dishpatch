using System.Data.Common;
using System.Net.Sockets;
using Amazon.Runtime;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>
/// The pause after a failure that is not the message's fault: the database is away, or no connection
/// is free. Nothing new is taken then. The messages in hand stay here and are tried again one by one,
/// with longer and longer waits: SQS counts how often a message is given out, so giving it back
/// would use up its five tries, and a good message would become a dead letter.
/// </summary>
internal sealed partial class DependencyPause(QueueSettings settings, TimeProvider time, ILogger<DependencyPause> logger) : IDisposable
{
    private static readonly TimeSpan s_longestWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_shortestWait = TimeSpan.FromMilliseconds(200);

    private readonly Lock _lock = new();

    /// <summary>One try at a time: twenty at once would keep a full connection pool full.</summary>
    private readonly SemaphoreSlim _turn = new(1);

    private int _failures;
    private int _held;
    private DateTimeOffset _until;

    /// <summary>
    /// Whether it still lasts. It also ends when the wait is over and no message is in hand any more:
    /// then only a new one can show whether the dependency is back.
    /// </summary>
    public bool Active
    {
        get
        {
            lock (_lock)
            {
                return _failures > 0 && (_held > 0 || time.GetUtcNow() < _until);
            }
        }
    }

    /// <summary>Whether another message, or the same one later, could do better. Everything else is the message's own fault.</summary>
    public static bool IsTransient(Exception? exception)
    {
        for (var cause = exception; cause is not null; cause = cause.InnerException)
        {
            // A cancelled call is one that ran out of time: a handler is never cancelled.
            // 08: the connection. 28: the password, which can be changed under a running service. 57P: the server stops or starts.
            if (cause is DbException { IsTransient: true } or SocketException or TimeoutException or HttpRequestException or OperationCanceledException
                || (cause is DbException { SqlState: { } state }
                    && (state.StartsWith("08", StringComparison.Ordinal) || state.StartsWith("28", StringComparison.Ordinal)
                        || state.StartsWith("57P", StringComparison.Ordinal)))
                || cause is AmazonServiceException { Retryable: not null } or AmazonServiceException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError })
            {
                return true;
            }
        }

        return false;
    }

    public void Failed(Exception exception)
    {
        TimeSpan wait;
        bool first;
        lock (_lock)
        {
            // Messages of one batch fail together. That is one failure, not ten.
            if (_failures > 0 && time.GetUtcNow() < _until)
            {
                return;
            }

            first = _failures == 0;
            var seconds = settings.RetrySeconds * Math.Pow(2, Math.Min(_failures, 10));
            // Not all the copies at the same moment.
            wait = TimeSpan.FromSeconds(Math.Clamp(seconds, s_shortestWait.TotalSeconds, s_longestWait.TotalSeconds) * (0.8 + (0.4 * Random.Shared.NextDouble())));
            _failures++;
            _until = time.GetUtcNow() + wait;
        }

        // Here and not only in the gate: nobody asks the gate while both receivers keep messages.
        MessagingTelemetry.SetPaused(settings.Consumes.Name, true);

        if (first)
        {
            Paused(logger, exception, settings.Consumes.Name);
        }

        NextTry(logger, settings.Consumes.Name, (long)wait.TotalMilliseconds);
    }

    public void Worked()
    {
        int failures;
        lock (_lock)
        {
            (failures, _failures) = (_failures, 0);
        }

        if (failures > 0)
        {
            MessagingTelemetry.SetPaused(settings.Consumes.Name, false);
            Over(logger, settings.Consumes.Name, failures);
        }
    }

    public void Dispose() => _turn.Dispose();

    public void Hold() => Interlocked.Increment(ref _held);

    public void LetGo() => Interlocked.Decrement(ref _held);

    /// <summary>Waits until this message may be tried again. The result must be disposed after the try.</summary>
    /// <exception cref="OperationCanceledException">The time is up, or the service stops.</exception>
    public async Task<IDisposable?> Turn(CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel);
        try
        {
            while (true)
            {
                TimeSpan wait;
                lock (_lock)
                {
                    wait = _failures == 0 ? TimeSpan.Zero : _until - time.GetUtcNow();
                    if (wait <= TimeSpan.Zero && _failures == 0)
                    {
                        break;
                    }
                }

                if (wait <= TimeSpan.Zero)
                {
                    return new Release(_turn);
                }

                await Task.Delay(wait, cancel);
            }
        }
        catch
        {
            _turn.Release();
            throw;
        }

        _turn.Release(); // the dependency is back: everybody at once again
        return null;
    }

    private sealed class Release(SemaphoreSlim turn) : IDisposable
    {
        public void Dispose() => turn.Release();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A dependency does not answer: no new messages are taken from the queue {Queue}")]
    private static partial void Paused(ILogger logger, Exception exception, string queue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The messages in hand of the queue {Queue} are tried again in {WaitMs} ms")]
    private static partial void NextTry(ILogger logger, string queue, long waitMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The dependency answers again after {Failures} failures: messages are taken from the queue {Queue}")]
    private static partial void Over(ILogger logger, string queue, int failures);
}

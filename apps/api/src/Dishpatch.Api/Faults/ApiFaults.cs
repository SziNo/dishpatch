using System.Collections.Concurrent;
using System.Diagnostics;
using Dishpatch.Api.Live;
using Dishpatch.Data;
using Dishpatch.Shared.Faults;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Dishpatch.Api.Faults;

/// <summary>The failures of the API, on purpose. All of them are off unless the fault file says so.</summary>
internal static class ApiFaults
{
    public static void AddApiFaults(this IServiceCollection services)
    {
        services.AddHostedService<PoolLeak>();
        services.AddSingleton<LiveConnections>();
        services.AddHostedService<LiveDrop>();
    }

    /// <summary>cpu.burn and threadpool.starvation, for every request of the REST API.</summary>
    public static void UseApiFaults(this WebApplication app)
    {
        var faults = app.Services.GetRequiredService<FaultSwitch>();
        if (!faults.Enabled)
        {
            return;
        }

        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(LiveExtensions.Path, StringComparison.Ordinal))
            {
                return next(context);
            }

            if (faults.Hits(FaultCatalog.CpuBurn, out var burn))
            {
                Burn(burn.Delay);
            }

            if (faults.Hits(FaultCatalog.ThreadPoolStarvation, out var block))
            {
                // The mistake itself: the thread waits and does nothing, instead of going back to the pool.
                Task.Delay(block.Delay).Wait();
            }

            return next(context);
        });
    }

    /// <summary>db.slow-query: on the request's own connection, so the connections pile up like with a real slow query.</summary>
    public static async Task SlowDown(this FaultSwitch faults, DishpatchDbContext database, CancellationToken cancel)
    {
        if (faults.Hits(FaultCatalog.SlowQuery, out var fault))
        {
            await database.Database.ExecuteSqlAsync($"SELECT pg_sleep({fault.Delay.TotalSeconds})", cancel);
        }
    }

    private static void Burn(TimeSpan time)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < time)
        {
            Thread.SpinWait(1000);
        }
    }
}

/// <summary>The fault db.pool-leak: takes connections from the pool and never gives them back.</summary>
internal sealed class PoolLeak(FaultSwitch faults, NpgsqlDataSource source) : BackgroundService
{
    private readonly List<NpgsqlConnection> _held = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (faults.Enabled && !stoppingToken.IsCancellationRequested)
        {
            var fault = faults.Active(FaultCatalog.PoolLeak);
            if (fault is null)
            {
                await Return();
            }
            else
            {
                try
                {
                    _held.Add(await source.OpenConnectionAsync(stoppingToken));
                }
                catch (Exception exception) when (exception is NpgsqlException or OperationCanceledException)
                {
                    // The pool is dry: just what the fault is for.
                }
            }

            await Task.Delay(TimeSpan.FromMinutes(1) / (fault?.PerMinute ?? 60), stoppingToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await Return();
    }

    private async Task Return()
    {
        foreach (var connection in _held)
        {
            await connection.DisposeAsync();
        }

        _held.Clear();
    }
}

/// <summary>The live connections of this pod, only for the fault signalr.drop.</summary>
internal sealed class LiveConnections(FaultSwitch faults)
{
    private readonly ConcurrentDictionary<string, HubCallerContext> _open = new();

    public ICollection<HubCallerContext> Open => _open.Values;

    public void Add(HubCallerContext connection)
    {
        if (faults.Enabled)
        {
            _open[connection.ConnectionId] = connection;
            connection.ConnectionAborted.Register(() => _open.TryRemove(connection.ConnectionId, out _));
        }
    }
}

/// <summary>The fault signalr.drop: again and again a share of the live connections is cut.</summary>
internal sealed class LiveDrop(FaultSwitch faults, LiveConnections connections) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (faults.Enabled && !stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(1) / (faults.Active(FaultCatalog.SignalRDrop)?.PerMinute ?? 60), stoppingToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            foreach (var connection in connections.Open)
            {
                if (faults.Hits(FaultCatalog.SignalRDrop, out _))
                {
                    connection.Abort();
                }
            }
        }
    }
}

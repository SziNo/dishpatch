using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Messaging;

/// <summary>
/// Takes the rows whose time has come and moves each one step on. The new step and the messages
/// about it are one transaction.
/// </summary>
public abstract class SimulationLoop<TWork>(IServiceScopeFactory scopes, TimeProvider time, ILogger logger)
    : PollingLoop(TimeSpan.FromMilliseconds(250), logger)
    where TWork : SimulatedWork
{
    private const int BatchSize = 20;

    protected abstract void Advance(DishpatchDbContext database, TWork work, DateTimeOffset now);

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<DishpatchDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(stopping);
        var now = time.GetUtcNow();
        var table = database.Model.FindEntityType(typeof(TWork))!.GetSchemaQualifiedTableName();
        // Rows that another worker is just moving are skipped, not waited for.
#pragma warning disable EF1002 // The table's name comes from the model.
        var rows = await database.Set<TWork>()
            .FromSqlRaw(
                $$"""
                SELECT * FROM {{table}} WHERE next_step_at <= {0}
                ORDER BY next_step_at LIMIT {{BatchSize}} FOR UPDATE SKIP LOCKED
                """,
                now)
            .ToListAsync(stopping);
#pragma warning restore EF1002
        if (rows.Count == 0)
        {
            return false;
        }

        foreach (var row in rows)
        {
            using var span = MessagingTelemetry.Start($"{typeof(TWork).Name} step", ActivityKind.Internal, row.TraceParent);
            Advance(database, row, now);
        }

        await database.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return rows.Count == BatchSize;
    }
}

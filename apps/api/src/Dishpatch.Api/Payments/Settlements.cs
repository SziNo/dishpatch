using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Payments;

/// <summary>
/// Takes the reserved money or gives it back, and tries until the provider says yes. A row is
/// claimed by moving its next try a minute ahead: no lock is held during the call, and if this
/// pod dies, another one tries again. The provider takes the same capture twice as one.
/// </summary>
internal sealed class Settlements(IServiceScopeFactory scopes, TimeProvider time, ILogger<Settlements> logger)
    : PollingLoop(TimeSpan.FromSeconds(1), logger)
{
    private const int BatchSize = 10;
    private static readonly TimeSpan s_claim = TimeSpan.FromMinutes(1);

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<DishpatchDbContext>();
        var payments = scope.ServiceProvider.GetRequiredService<PaymentClient>();
        var now = time.GetUtcNow();
        var due = await database.Settlements
            .FromSql(
                $"""
                UPDATE dishpatch.payment_settlements SET next_try_at = {now + s_claim}, attempts = attempts + 1
                WHERE order_id IN (
                    SELECT order_id FROM dishpatch.payment_settlements WHERE next_try_at <= {now}
                    ORDER BY next_try_at LIMIT {BatchSize} FOR UPDATE SKIP LOCKED)
                RETURNING *
                """)
            .AsNoTracking()
            .ToListAsync(stopping);
        if (due.Count == 0)
        {
            return false;
        }

        var ids = due.ConvertAll(settlement => settlement.OrderId);
        var orders = await database.Orders.AsNoTracking().Where(order => ids.Contains(order.Id)).ToDictionaryAsync(order => order.Id, stopping);
        var results = await Task.WhenAll(due.Select(async settlement => (Settlement: settlement, Done: await Try(settlement))));
        foreach (var (settlement, done) in results)
        {
            var next = done ? (DateTimeOffset?)null : time.GetUtcNow().AddSeconds(Math.Min(5 * Math.Pow(2, settlement.Attempts - 1), 300));
            await database.Settlements.Where(s => s.OrderId == settlement.OrderId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextTryAt, next), CancellationToken.None);
        }

        return due.Count == BatchSize;

        async Task<bool> Try(PaymentSettlement settlement)
        {
            using var span = MessagingTelemetry.Start("settle payment", ActivityKind.Internal, settlement.TraceParent);
            var order = orders[settlement.OrderId];
            var done = await payments.Settle(order.Id, order.PaymentId!, order.TotalCents, settlement.Action, stopping);
            PaymentMetrics.Settled(settlement.Action, done);
            return done;
        }
    }
}

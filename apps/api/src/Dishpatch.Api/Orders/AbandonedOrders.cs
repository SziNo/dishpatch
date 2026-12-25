using Dishpatch.Api.Live;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Orders;

/// <summary>
/// An order whose pod died while it asked the payment provider stays "placed". If its customer does
/// not come back within five minutes (longer than any payment can take), it ends as not paid.
/// </summary>
internal sealed class AbandonedOrders(IServiceScopeFactory scopes, TimeProvider time, ILoggerFactory loggers)
    : PollingLoop(TimeSpan.FromMinutes(1), loggers.CreateLogger("Dishpatch.Orders"))
{
    private static readonly TimeSpan s_patience = TimeSpan.FromMinutes(5);
    private readonly ILogger _logger = loggers.CreateLogger("Dishpatch.Orders");

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<DishpatchDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(stopping);
        var now = time.GetUtcNow();
        var orders = await database.Orders
            .FromSql(
                $"""
                SELECT * FROM dishpatch.orders WHERE status = 'placed' AND created_at < {now - s_patience}
                LIMIT 100 FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(stopping);
        foreach (var order in orders)
        {
            order.Status = OrderStatus.PaymentFailed;
            order.PaymentFailure = PaymentFailure.Timeout;
            order.UpdatedAt = now;
            database.Add(new OrderEvent { OrderId = order.Id, Status = order.Status, OccurredAt = now });
        }

        await database.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        orders.ForEach(order => OrderMetrics.Reached(_logger, order.Id, order.Status));
        var live = scope.ServiceProvider.GetRequiredService<LiveUpdates>();
        foreach (var order in orders)
        {
            await live.Changed(order, order.Status, now);
        }

        return orders.Count == 100;
    }
}

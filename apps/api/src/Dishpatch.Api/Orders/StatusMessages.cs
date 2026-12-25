using System.Diagnostics;
using Dishpatch.Api.Live;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Orders;

/// <summary>
/// The workers' status changes, written into the orders. SQS gives no order and may send a message
/// twice: a step that is there already changes nothing, and a step that comes late joins the
/// timeline but does not take the order back.
/// </summary>
internal sealed class StatusMessages(DishpatchDbContext database, LiveUpdates live, TimeProvider time, ILoggerFactory loggers) : IMessageHandler
{
    private readonly ILogger _logger = loggers.CreateLogger("Dishpatch.Orders");

    public async Task Handle(ReceivedMessage message, CancellationToken cancel)
    {
        if (message.Type != OrderStatusChanged.Type)
        {
            throw new InvalidOperationException("api does not know this type of message");
        }

        var change = message.Read<OrderStatusChanged>();
        if (change.Status <= OrderStatus.Paid)
        {
            throw new InvalidOperationException("Only api itself decides about the payment");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        var order = await database.Orders
            .FromSql($"SELECT * FROM dishpatch.orders WHERE id = {change.OrderId} FOR NO KEY UPDATE")
            .Include(o => o.Events)
            .SingleOrDefaultAsync(cancel)
            ?? throw new InvalidOperationException("There is no such order");
        if (order.Events.Exists(step => step.Status == change.Status))
        {
            // Perhaps the pod that stored it died before it told the browsers.
            await live.Changed(order, change.Status, change.OccurredAt);
            return;
        }

        order.Events.Add(new OrderEvent { OrderId = order.Id, Status = change.Status, OccurredAt = change.OccurredAt });
        if (change.Status > order.Status)
        {
            order.Status = change.Status;
        }

        order.UpdatedAt = time.GetUtcNow();
        var settle = change.Status == OrderStatus.Rejected ? SettlementAction.Refund : SettlementAction.Capture;
        if (!await database.Settlements.AnyAsync(settlement => settlement.OrderId == order.Id, cancel))
        {
            // Whichever step of the workers comes first: they arrive in any order.
            database.Add(new PaymentSettlement
            {
                OrderId = order.Id,
                Action = settle,
                NextTryAt = order.UpdatedAt,
                TraceParent = Activity.Current?.Id,
                CreatedAt = order.UpdatedAt,
            });
        }

        await database.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        OrderMetrics.Reached(_logger, order.Id, change.Status);
        if (order.Events.Find(step => step.Status == OrderStatus.Paid) is { } paid)
        {
            OrderMetrics.Took(change.Status, change.OccurredAt - paid.OccurredAt);
        }

        await live.Changed(order, change.Status, change.OccurredAt);
    }
}

using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.DispatchWorker;

/// <summary>A ready order gets the courier with the least to do.</summary>
internal sealed class DispatchMessages(DishpatchDbContext database, SimulationSpeed speed, TimeProvider time) : IMessageHandler
{
    /// <summary>The courier's way to the restaurant.</summary>
    private const int PickUpSeconds = 8;

    public async Task Handle(ReceivedMessage message, CancellationToken cancel)
    {
        if (message.Type != OrderReady.Type)
        {
            throw new InvalidOperationException("Dispatch does not know this type of message");
        }

        var order = message.Read<OrderReady>();
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        // One assignment at a time. Otherwise ten orders at once would all see the same free courier.
        await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('dispatch.assign'))", cancel);
        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO dispatch.deliveries
                (order_id, courier_id, delivery_seconds, status, next_step_at, trace_parent, created_at, updated_at)
            SELECT {order.OrderId}, c.id, c.delivery_seconds, 'assigned', {now + speed.Around(PickUpSeconds)}, {Activity.Current?.Id}, {now}, {now}
            FROM dispatch.couriers c
            LEFT JOIN dispatch.deliveries d ON d.courier_id = c.id AND d.next_step_at IS NOT NULL
            GROUP BY c.id ORDER BY count(d.order_id), random() LIMIT 1
            ON CONFLICT (order_id) DO NOTHING
            """,
            cancel);
        if (!await database.Deliveries.AnyAsync(delivery => delivery.OrderId == order.OrderId, cancel))
        {
            throw new InvalidOperationException("There is no courier in the database");
        }

        await transaction.CommitAsync(cancel);
    }
}

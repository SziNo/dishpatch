using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.KitchenWorker;

/// <summary>A paid order becomes a ticket. The cooking itself is in <see cref="Kitchen"/>.</summary>
internal sealed class KitchenMessages(DishpatchDbContext database, SimulationSpeed speed, TimeProvider time) : IMessageHandler
{
    /// <summary>Until somebody in the restaurant looks at the order.</summary>
    private const int AcceptSeconds = 3;

    public async Task Handle(ReceivedMessage message, CancellationToken cancel)
    {
        if (message.Type != OrderPaid.Type)
        {
            throw new InvalidOperationException("The kitchen does not know this type of message");
        }

        var order = message.Read<OrderPaid>();
        var now = time.GetUtcNow();
        // A message that comes again finds its ticket and changes nothing.
        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kitchen.tickets
                (order_id, restaurant_id, preparation_seconds, status, next_step_at, trace_parent, created_at, updated_at)
            VALUES ({order.OrderId}, {order.RestaurantId}, {order.PreparationSeconds}, 'waiting',
                {now + speed.Around(AcceptSeconds)}, {Activity.Current?.Id}, {now}, {now})
            ON CONFLICT (order_id) DO NOTHING
            """,
            cancel);
    }
}

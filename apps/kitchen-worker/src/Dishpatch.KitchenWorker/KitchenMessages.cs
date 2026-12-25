using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Dishpatch.Shared.Faults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.KitchenWorker;

/// <summary>Paid orders become tickets, and the staff's decisions change them.</summary>
internal sealed class KitchenMessages(DishpatchDbContext database, Tickets tickets, FaultSwitch faults, TimeProvider time) : IMessageHandler
{
    public async Task Handle(ReceivedMessage message, CancellationToken cancel)
    {
        if (faults.Hits(FaultCatalog.KitchenSlow, out var slow))
        {
            await Task.Delay(slow.Delay, cancel);
        }

        await (message.Type switch
        {
            OrderPaid.Type => Open(message.Read<OrderPaid>(), cancel),
            KitchenCommand.Type => Obey(message.Read<KitchenCommand>(), cancel),
            _ => throw new InvalidOperationException("The kitchen does not know this type of message"),
        });
    }

    private async Task Open(OrderPaid order, CancellationToken cancel)
    {
        if (faults.Active(FaultCatalog.KitchenPoison) is { DishId: { } dish } && order.Lines.Any(line => line.DishId == dish))
        {
            throw new InvalidOperationException($"No recipe for the dish {dish}");
        }

        var now = time.GetUtcNow();
        // A message that comes again finds its ticket and changes nothing.
        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kitchen.tickets
                (order_id, restaurant_id, preparation_seconds, staffed, status, next_step_at, trace_parent, created_at, updated_at)
            VALUES ({order.OrderId}, {order.RestaurantId}, {order.PreparationSeconds}, {order.Staffed}, 'waiting',
                {now + tickets.UntilAccepted(order.Staffed)}, {Activity.Current?.Id}, {now}, {now})
            ON CONFLICT (order_id) DO NOTHING
            """,
            cancel);
    }

    private async Task Obey(KitchenCommand command, CancellationToken cancel)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        // Locked, so that the simulation does not move it at the same moment. The command can be
        // here before its order: then it fails, and comes back in a few seconds.
        var ticket = await database.KitchenTickets
            .FromSql($"SELECT * FROM kitchen.tickets WHERE order_id = {command.OrderId} FOR UPDATE")
            .SingleOrDefaultAsync(cancel)
            ?? throw new InvalidOperationException("There is no ticket for this order yet");
        TicketStatus? next = (command.Action, ticket.Status) switch
        {
            (KitchenAction.Accept, TicketStatus.Waiting) => TicketStatus.Accepted,
            (KitchenAction.Reject, TicketStatus.Waiting) => TicketStatus.Rejected,
            (KitchenAction.Ready, TicketStatus.Preparing) => TicketStatus.Ready,
            _ => null, // too late, or sent twice
        };
        if (next is { } status)
        {
            tickets.Move(database, ticket, time.GetUtcNow(), status);
            await database.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
        }
    }
}

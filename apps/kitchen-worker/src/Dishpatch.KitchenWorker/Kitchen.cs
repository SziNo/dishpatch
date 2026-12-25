using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Dishpatch.Shared.Settings;

namespace Dishpatch.KitchenWorker;

/// <summary>The simulated kitchens: they do what nobody did on the order board.</summary>
internal sealed class Kitchen(IServiceScopeFactory scopes, Tickets tickets, TimeProvider time, ILogger<Kitchen> logger)
    : SimulationLoop<KitchenTicket>(scopes, time, logger)
{
    protected override void Advance(DishpatchDbContext database, KitchenTicket work, DateTimeOffset now) =>
        tickets.Move(database, work, now, work.Status switch
        {
            TicketStatus.Waiting => TicketStatus.Accepted,
            TicketStatus.Accepted => TicketStatus.Preparing,
            _ => TicketStatus.Ready,
        });
}

/// <summary>How much longer the simulation waits when people are at the board. If they forget an order, it still goes on.</summary>
internal sealed record StaffWait(int Seconds)
{
    public static StaffWait Read(SettingsReader reader) =>
        new(reader.WholeNumber("DISHPATCH_STAFF_WAIT_SECONDS", 120, 0, 3600));
}

/// <summary>A ticket's step, whoever made it: the simulation or a member of staff.</summary>
internal sealed partial class Tickets(SimulationSpeed speed, StaffWait staff, ILogger<Tickets> logger)
{
    /// <summary>Until somebody in the restaurant looks at the order.</summary>
    private const int AcceptSeconds = 3;

    /// <summary>Between "accepted" and the first pan on the stove.</summary>
    private const int StartSeconds = 2;

    public TimeSpan UntilAccepted(bool staffed) => speed.Around(AcceptSeconds + (staffed ? staff.Seconds : 0));

    public void Move(DishpatchDbContext database, KitchenTicket ticket, DateTimeOffset now, TicketStatus next)
    {
        ticket.Status = next;
        ticket.UpdatedAt = now;
        (var status, ticket.NextStepAt) = next switch
        {
            TicketStatus.Accepted => (OrderStatus.Accepted, now + speed.Around(StartSeconds)),
            TicketStatus.Preparing => (OrderStatus.Preparing, now + speed.Around(ticket.PreparationSeconds + (ticket.Staffed ? staff.Seconds : 0))),
            TicketStatus.Ready => (OrderStatus.Ready, (DateTimeOffset?)null),
            TicketStatus.Rejected => (OrderStatus.Rejected, null),
            _ => throw new ArgumentOutOfRangeException(nameof(next)),
        };
        database.AddMessage<KitchenOutboxMessage>(OrderStatusChanged.Type, new OrderStatusChanged(ticket.OrderId, status, now), now);
        if (next == TicketStatus.Ready)
        {
            database.AddMessage<KitchenOutboxMessage>(OrderReady.Type, new OrderReady(ticket.OrderId), now);
        }

        Moved(logger, ticket.OrderId, EnumText.Of(next));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The kitchen's ticket for order {OrderId} is {TicketStatus}")]
    private static partial void Moved(ILogger logger, Guid orderId, string ticketStatus);
}

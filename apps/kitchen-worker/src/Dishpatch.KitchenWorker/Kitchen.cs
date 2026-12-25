using System.Diagnostics;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.KitchenWorker;

/// <summary>
/// The simulated kitchens: takes the tickets whose time has come and moves each one step on. The new
/// step and the messages about it are one transaction.
/// </summary>
internal sealed partial class Kitchen(IServiceScopeFactory scopes, SimulationSpeed speed, TimeProvider time, ILogger<Kitchen> logger)
    : PollingLoop(TimeSpan.FromMilliseconds(250), logger)
{
    private const int BatchSize = 20;

    /// <summary>Between "accepted" and the first pan on the stove.</summary>
    private const int StartSeconds = 2;

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<DishpatchDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(stopping);
        var now = time.GetUtcNow();
        // Tickets that another worker is just moving are skipped, not waited for.
        var tickets = await database.KitchenTickets
            .FromSql(
                $"""
                SELECT * FROM kitchen.tickets WHERE next_step_at <= {now}
                ORDER BY next_step_at LIMIT {BatchSize} FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(stopping);
        if (tickets.Count == 0)
        {
            return false;
        }

        foreach (var ticket in tickets)
        {
            using var span = MessagingTelemetry.Start("kitchen step", ActivityKind.Internal, ticket.TraceParent);
            Advance(ticket, database, now);
            span.SetTag("dishpatch.ticket.status", EnumText.Of(ticket.Status));
            Moved(logger, ticket.OrderId, EnumText.Of(ticket.Status));
        }

        await database.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return tickets.Count == BatchSize;
    }

    private void Advance(KitchenTicket ticket, DishpatchDbContext database, DateTimeOffset now)
    {
        (ticket.Status, var status, ticket.NextStepAt) = ticket.Status switch
        {
            TicketStatus.Waiting => (TicketStatus.Accepted, OrderStatus.Accepted, now + speed.Around(StartSeconds)),
            TicketStatus.Accepted => (TicketStatus.Preparing, OrderStatus.Preparing, now + speed.Around(ticket.PreparationSeconds)),
            _ => (TicketStatus.Ready, OrderStatus.Ready, (DateTimeOffset?)null),
        };
        ticket.UpdatedAt = now;
        database.AddMessage<KitchenOutboxMessage>(OrderStatusChanged.Type, new OrderStatusChanged(ticket.OrderId, status, now), now);
        if (ticket.Status == TicketStatus.Ready)
        {
            database.AddMessage<KitchenOutboxMessage>(OrderReady.Type, new OrderReady(ticket.OrderId), now);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The kitchen's ticket for order {OrderId} is {TicketStatus}")]
    private static partial void Moved(ILogger logger, Guid orderId, string ticketStatus);
}

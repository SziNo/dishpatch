namespace Dishpatch.Data.Model;

public enum TicketStatus
{
    Waiting,
    Accepted,
    Preparing,
    Ready,
}

/// <summary>
/// An order as the kitchen sees it. The order's id is the key, so a message that comes twice makes
/// one ticket. The simulation is in the row and not in a process: any worker can go on with it.
/// </summary>
public sealed class KitchenTicket
{
    public Guid OrderId { get; set; }

    public Guid RestaurantId { get; set; }

    public int PreparationSeconds { get; set; }

    public TicketStatus Status { get; set; }

    /// <summary>When the simulation goes on. Null when the kitchen is done.</summary>
    public DateTimeOffset? NextStepAt { get; set; }

    /// <summary>The order's trace, for the steps that come later.</summary>
    public string? TraceParent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

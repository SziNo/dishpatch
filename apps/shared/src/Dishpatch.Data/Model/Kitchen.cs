namespace Dishpatch.Data.Model;

/// <summary>
/// A row that a worker moves on step by step. The simulation is in the row and not in a process: any
/// worker can go on with it.
/// </summary>
public abstract class SimulatedWork
{
    /// <summary>The key: a message that comes twice makes one row.</summary>
    public Guid OrderId { get; set; }

    /// <summary>When the simulation goes on. Null when the work is done.</summary>
    public DateTimeOffset? NextStepAt { get; set; }

    /// <summary>The order's trace, for the steps that come later.</summary>
    public string? TraceParent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public enum TicketStatus
{
    Waiting,
    Rejected,
    Accepted,
    Preparing,
    Ready,
}

/// <summary>An order as the kitchen sees it.</summary>
public sealed class KitchenTicket : SimulatedWork
{
    public Guid RestaurantId { get; set; }

    public int PreparationSeconds { get; set; }

    /// <summary>Somebody watches the order board. The simulation then gives them time to act first.</summary>
    public bool Staffed { get; set; }

    public TicketStatus Status { get; set; }
}

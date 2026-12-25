namespace Dishpatch.Data.Model;

/// <summary>A simulated courier.</summary>
public sealed class Courier
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    /// <summary>How long the simulated ride to the customer takes.</summary>
    public int DeliverySeconds { get; set; }
}

public enum DeliveryStatus
{
    Assigned,
    PickedUp,
    OnTheWay,
    Delivered,
}

/// <summary>An order as the courier sees it.</summary>
public sealed class Delivery : SimulatedWork
{
    public Guid CourierId { get; set; }

    public int DeliverySeconds { get; set; }

    public DeliveryStatus Status { get; set; }
}

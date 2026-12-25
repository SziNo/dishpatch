namespace Dishpatch.Data.Model;

/// <summary>A simulated courier.</summary>
public sealed class Courier
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    /// <summary>How long the simulated ride to the customer takes.</summary>
    public int DeliverySeconds { get; set; }
}

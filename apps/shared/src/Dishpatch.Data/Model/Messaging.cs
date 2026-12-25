namespace Dishpatch.Data.Model;

/// <summary>A message waiting to be published. It is written in the same transaction as the change it tells about.</summary>
public sealed class OutboxMessage
{
    /// <summary>Travels with the message, so a consumer can recognise one it has already handled.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Type { get; set; }

    /// <summary>JSON.</summary>
    public required string Payload { get; set; }

    /// <summary>The W3C traceparent of the request that caused it: the relay publishes later, outside that trace.</summary>
    public string? TraceParent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>A message a worker has handled. Each worker has its own table, in its own schema.</summary>
public abstract class ProcessedMessage
{
    public Guid MessageId { get; set; }

    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class KitchenProcessedMessage : ProcessedMessage;

public sealed class DispatchProcessedMessage : ProcessedMessage;

/// <summary>A simulated courier.</summary>
public sealed class Courier
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    /// <summary>How long the simulated ride to the customer takes.</summary>
    public int DeliverySeconds { get; set; }
}

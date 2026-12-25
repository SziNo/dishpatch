namespace Dishpatch.Data.Model;

/// <summary>
/// A message waiting to be sent. It is written in the same transaction as the change it tells about.
/// Each service has its own table, in its own schema.
/// </summary>
public abstract class OutboxMessage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Type { get; set; } = "";

    /// <summary>JSON.</summary>
    public string Payload { get; set; } = "";

    /// <summary>The W3C traceparent of the work that caused it: the relay sends later, outside that trace.</summary>
    public string? TraceParent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
}

public sealed class ApiOutboxMessage : OutboxMessage;

public sealed class KitchenOutboxMessage : OutboxMessage;

public sealed class DispatchOutboxMessage : OutboxMessage;

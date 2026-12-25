using Dishpatch.Data.Model;

namespace Dishpatch.Messaging.Messages;

/// <summary>A worker to api, which alone writes the orders.</summary>
public sealed record OrderStatusChanged(Guid OrderId, OrderStatus Status, DateTimeOffset OccurredAt)
{
    public const string Type = "order.status";
}

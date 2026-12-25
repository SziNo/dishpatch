namespace Dishpatch.Messaging.Messages;

/// <summary>The kitchen to dispatch: a courier can take it.</summary>
public sealed record OrderReady(Guid OrderId)
{
    public const string Type = "order.ready";
}

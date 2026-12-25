namespace Dishpatch.Messaging.Messages;

public enum KitchenAction
{
    Accept,
    Reject,
    Ready,
}

/// <summary>api to the kitchen: what a member of staff pressed on the order board.</summary>
public sealed record KitchenCommand(Guid OrderId, KitchenAction Action)
{
    public const string Type = "kitchen.command";
}

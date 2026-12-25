namespace Dishpatch.Messaging.Messages;

/// <summary>
/// api to the kitchen: a paid order. The kitchen has its own tables only, so everything it needs is
/// here. No address and no note: nothing a customer typed travels in a message.
/// </summary>
public sealed record OrderPaid(Guid OrderId, Guid RestaurantId, int PreparationSeconds, IReadOnlyList<OrderPaid.Line> Lines)
{
    public const string Type = "order.paid";

    public sealed record Line(Guid DishId, int Quantity);
}

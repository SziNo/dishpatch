namespace Dishpatch.Messaging.Messages;

/// <summary>
/// api to the kitchen: a paid order. The kitchen has its own tables only, so everything it needs is
/// here. No address and no note: nothing a customer typed travels in a message.
/// </summary>
/// <param name="Staffed">Somebody watches the restaurant's order board. Left out by an older api, so it has a default.</param>
public sealed record OrderPaid(Guid OrderId, Guid RestaurantId, int PreparationSeconds, IReadOnlyList<OrderPaid.Line> Lines, bool Staffed = false)
{
    public const string Type = "order.paid";

    public sealed record Line(Guid DishId, int Quantity);
}

using System.ComponentModel.DataAnnotations;
using Dishpatch.Api.Payments;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data.Model;

namespace Dishpatch.Api.Orders;

public sealed record Cart(CartRestaurant? Restaurant, IReadOnlyList<CartLine> Items, int TotalCents);

/// <param name="Open">Takes orders at this moment.</param>
public sealed record CartRestaurant(Guid Id, string Name, bool Open);

public sealed record CartLine(Guid DishId, string Name, int UnitPriceCents, int Quantity, bool Available);

public sealed record QuantityInput([Range(1, 99)] int Quantity);

/// <param name="CheckoutId">
/// A new UUID for every checkout. The same one sent again (a second click, a lost answer) gives the
/// same order, and never a second payment.
/// </param>
/// <param name="ExpectedTotalCents">The total the customer saw. If the prices have changed since, there is no order.</param>
public sealed record CheckoutInput(
    [NotEmptyId] Guid CheckoutId,
    int ExpectedTotalCents,
    [PlainText(200)] string DeliveryAddress,
    [PlainText(500, AllowEmpty = true)] string Note,
    PaymentCard Card);

public sealed record OrderDetails(
    Guid Id,
    RestaurantName Restaurant,
    OrderStatus Status,
    PaymentFailure? PaymentFailure,
    int TotalCents,
    string DeliveryAddress,
    string? Note,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderedDish> Lines,
    IReadOnlyList<TimelineStep> Timeline);

public sealed record OrderedDish(Guid DishId, string Name, int UnitPriceCents, int Quantity);

public sealed record TimelineStep(OrderStatus Status, DateTimeOffset OccurredAt);

public sealed record OrderSummary(Guid Id, string RestaurantName, OrderStatus Status, int TotalCents, DateTimeOffset CreatedAt);

public sealed record OrderPage(IReadOnlyList<OrderSummary> Items, int Page, int PageSize, int Total);

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class NotEmptyIdAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is Guid id && id != Guid.Empty;

    public override string FormatErrorMessage(string name) => $"{name} must be a new UUID.";
}

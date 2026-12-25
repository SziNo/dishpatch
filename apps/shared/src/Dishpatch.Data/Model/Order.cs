namespace Dishpatch.Data.Model;

public enum OrderStatus
{
    Placed,
    PaymentFailed,
    Paid,
    Rejected,
    Accepted,
    Preparing,
    Ready,
    PickedUp,
    OnTheWay,
    Delivered,
}

/// <summary>Why there is no payment. The first two are the bank's answer; the others are a provider that gives none.</summary>
public enum PaymentFailure
{
    Declined,
    InsufficientFunds,
    Timeout,
    Unavailable,
}

public sealed class Order
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Chosen by the client, once per checkout: sending the same checkout again finds the same order.</summary>
    public Guid CheckoutId { get; set; }

    public Guid CustomerId { get; set; }

    public Guid RestaurantId { get; set; }

    public OrderStatus Status { get; set; }

    public int TotalCents { get; set; }

    /// <summary>The provider's id of the authorization, when there is one.</summary>
    public string? PaymentId { get; set; }

    public PaymentFailure? PaymentFailure { get; set; }

    /// <summary>Typed by the customer: never log it.</summary>
    public required string DeliveryAddress { get; set; }

    /// <summary>Typed by the customer: never log it.</summary>
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<OrderLine> Lines { get; } = [];

    public List<OrderEvent> Events { get; } = [];
}

/// <summary>The name and the price are copies: a later change of the menu must not change an old order.</summary>
public sealed class OrderLine
{
    public Guid OrderId { get; set; }

    public Guid DishId { get; set; }

    public required string DishName { get; set; }

    public int UnitPriceCents { get; set; }

    public int Quantity { get; set; }
}

/// <summary>
/// One step of the timeline. An order reaches a status once at most (the primary key), so a status
/// message that arrives twice cannot add a second step.
/// </summary>
public sealed class OrderEvent
{
    public Guid OrderId { get; set; }

    public OrderStatus Status { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>What a customer wants to order. All of it is from one restaurant.</summary>
public sealed class CartItem
{
    public Guid CustomerId { get; set; }

    public Guid DishId { get; set; }

    public int Quantity { get; set; }
}

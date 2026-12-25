namespace Dishpatch.Data.Model;

public sealed class Restaurant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public required string Cuisine { get; set; }

    public required string Description { get; set; }

    /// <summary>False closes the restaurant now, whatever its opening hours say.</summary>
    public bool AcceptingOrders { get; set; } = true;

    /// <summary>What the customer is told, from the order to the door.</summary>
    public int DeliveryMinutes { get; set; }

    /// <summary>How long the simulated kitchen takes for one order.</summary>
    public int PreparationSeconds { get; set; }

    /// <summary>When a member of staff last looked at the order board.</summary>
    public DateTimeOffset? BoardSeenAt { get; set; }

    public List<OpeningHours> OpeningHours { get; } = [];

    public List<MenuCategory> Categories { get; } = [];
}

/// <summary>One day's hours. A closing time that is not after the opening one is on the next day.</summary>
public sealed class OpeningHours
{
    public Guid RestaurantId { get; set; }

    public DayOfWeek Day { get; set; }

    public TimeOnly Opens { get; set; }

    public TimeOnly Closes { get; set; }
}

public sealed class MenuCategory
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RestaurantId { get; set; }

    public required string Name { get; set; }

    public int Position { get; set; }

    public List<Dish> Dishes { get; } = [];
}

public sealed class Dish
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid CategoryId { get; set; }

    public required string Name { get; set; }

    public required string Description { get; set; }

    /// <summary>Whole cents: money is never a floating-point number.</summary>
    public int PriceCents { get; set; }

    public bool Available { get; set; } = true;

    public int Position { get; set; }
}

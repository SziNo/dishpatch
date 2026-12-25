using System.ComponentModel.DataAnnotations;

namespace Dishpatch.Api.Restaurants;

// What the API sends.

/// <summary>One day. A closing time that is not after the opening one is on the next day.</summary>
public sealed record DayHours(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes);

/// <param name="Open">Takes orders at this moment.</param>
public sealed record RestaurantSummary(
    Guid Id,
    string Name,
    string Cuisine,
    string Description,
    int DeliveryMinutes,
    bool Open,
    IReadOnlyList<DayHours> OpeningHours);

/// <summary>Everything an admin can change on a restaurant, in the form in which it is sent back.</summary>
public sealed record RestaurantDetails(
    Guid Id,
    string Name,
    string Cuisine,
    string Description,
    bool AcceptingOrders,
    int DeliveryMinutes,
    int PreparationSeconds,
    IReadOnlyList<DayHours> OpeningHours);

public sealed record Menu(IReadOnlyList<MenuSection> Categories);

public sealed record MenuSection(Guid Id, string Name, int Position, IReadOnlyList<MenuDish> Dishes);

public sealed record MenuDish(Guid Id, string Name, string Description, int PriceCents, bool Available, int Position);

public sealed record RestaurantName(Guid Id, string Name);

public sealed record NewId(Guid Id);

// What an admin sends.

public sealed record RestaurantInput(
    [PlainText(100)] string Name,
    [PlainText(50)] string Cuisine,
    [PlainText(500, AllowEmpty = true)] string Description,
    bool AcceptingOrders,
    [Range(1, 240)] int DeliveryMinutes,
    [Range(1, 3600)] int PreparationSeconds,
    [OneEntryPerDay] IReadOnlyList<DayHours> OpeningHours);

public sealed record CategoryInput([PlainText(100)] string Name, [Range(0, 1000)] int Position);

public sealed record DishInput(
    [PlainText(100)] string Name,
    [PlainText(500, AllowEmpty = true)] string Description,
    [Range(1, 1_000_000)] int PriceCents,
    bool Available,
    [Range(0, 1000)] int Position);

/// <summary>
/// One line of text. Control characters are refused: PostgreSQL cannot store the character 0, and
/// none of them belongs in a name.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class PlainTextAttribute(int maximumLength) : ValidationAttribute
{
    public int MaximumLength => maximumLength;

    public bool AllowEmpty { get; set; }

    public override bool IsValid(object? value) =>
        value is string text
        && text.Length <= maximumLength
        && (AllowEmpty || !string.IsNullOrWhiteSpace(text))
        && !text.Any(char.IsControl);

    public override string FormatErrorMessage(string name) =>
        $"{name} must be one line of {(AllowEmpty ? "at most" : "1 to")} {maximumLength} characters.";
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class OneEntryPerDayAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is IReadOnlyList<DayHours> days
        && days.All(day => day is not null && Enum.IsDefined(day.Day))
        && days.DistinctBy(day => day.Day).Count() == days.Count;

    public override string FormatErrorMessage(string name) => $"{name} must have each day of the week at most once.";
}

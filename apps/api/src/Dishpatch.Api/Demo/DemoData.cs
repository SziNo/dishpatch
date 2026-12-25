using System.Security.Cryptography;
using System.Text;
using Dishpatch.Api.Auth;
using Dishpatch.Data.Model;

namespace Dishpatch.Api.Demo;

/// <summary>
/// The demo city: the same on every machine and in every run. The ids come from names, not from a
/// random generator, so a new dish does not change the ids of the others, and the Keycloak realm
/// and the load generator can use them.
/// </summary>
public sealed class DemoData
{
    private const int Seed = 20261225;

    /// <summary>The users' "created at": a fixed moment, so that two runs write the same rows.</summary>
    private static readonly DateTimeOffset s_created = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private DemoData(IReadOnlyList<Restaurant> restaurants, IReadOnlyList<User> users, IReadOnlyList<Courier> couriers)
    {
        Restaurants = restaurants;
        Users = users;
        Couriers = couriers;
    }

    public IReadOnlyList<Restaurant> Restaurants { get; }

    /// <summary>Five customers, one member of staff for each restaurant, one admin.</summary>
    public IReadOnlyList<User> Users { get; }

    public IReadOnlyList<Courier> Couriers { get; }

    /// <summary>The same people as accounts of the identity provider: the Keycloak realm is made from these.</summary>
    /// <param name="Group">The group that makes the role; a customer needs none.</param>
    public sealed record Account(string UserName, string DisplayName, string? Group, Guid? RestaurantId = null);

    public static IReadOnlyList<Account> Accounts { get; } =
    [
        .. Enumerable.Range(1, 5).Select(number => new Account($"customer-{number}", $"Demo Customer {number}", null)),
        .. DemoMenus.All.Select(plan =>
            new Account($"staff-{plan.Slug}", $"Staff of {plan.Name}", Roles.Staff, RestaurantId(plan.Slug))),
        new Account("admin", "Demo Admin", Roles.Admin),
    ];

    public static DemoData Create()
    {
        // .NET keeps the sequence of a seeded Random the same between versions.
#pragma warning disable CA5394 // Prices, not secrets.
        var random = new Random(Seed);
        var restaurants = DemoMenus.All.Select(plan => CreateRestaurant(plan, random)).ToList();
        var couriers = Enumerable.Range(1, 8)
            .Select(number => new Courier
            {
                Id = IdOf($"courier/{number}"),
                Name = $"Courier {number}",
                DeliverySeconds = random.Next(20, 61),
            })
            .ToList();
#pragma warning restore CA5394

        var users = Accounts.Select(CreateUser).ToList();
        return new DemoData(restaurants, users, couriers);
    }

    /// <summary>The "sub" of a demo user: Keycloak's realm uses the same one.</summary>
    public static string SubjectOf(string userName) => IdOf($"subject/{userName}").ToString("D");

    private static Restaurant CreateRestaurant(DemoMenus.Plan plan, Random random)
    {
        var restaurant = new Restaurant
        {
            Id = RestaurantId(plan.Slug),
            Name = plan.Name,
            Cuisine = plan.Cuisine,
            Description = plan.Description,
            AcceptingOrders = plan.AcceptingOrders,
            DeliveryMinutes = plan.DeliveryMinutes,
            PreparationSeconds = plan.PreparationSeconds,
        };
        restaurant.OpeningHours.AddRange(Enum.GetValues<DayOfWeek>().Except(plan.ClosedOn)
            .Select(day => new OpeningHours { RestaurantId = restaurant.Id, Day = day, Opens = plan.Opens, Closes = plan.Closes }));

        foreach (var (name, minCents, maxCents, dishes) in plan.Menu)
        {
            var category = new MenuCategory
            {
                Id = IdOf($"category/{plan.Slug}/{name}"),
                RestaurantId = restaurant.Id,
                Name = name,
                Position = restaurant.Categories.Count,
            };
            foreach (var dish in dishes)
            {
                category.Dishes.Add(new Dish
                {
                    Id = IdOf($"dish/{plan.Slug}/{dish}"),
                    CategoryId = category.Id,
                    Name = dish,
                    Description = $"{dish}, the way {plan.Name} makes it.",
#pragma warning disable CA5394 // Prices, not secrets.
                    PriceCents = random.Next(minCents / 10, (maxCents / 10) + 1) * 10,
#pragma warning restore CA5394
                    Position = category.Dishes.Count,
                });
            }

            restaurant.Categories.Add(category);
        }

        return restaurant;
    }

    private static User CreateUser(Account account) => new()
    {
        Id = IdOf($"user/{account.UserName}"),
        Subject = SubjectOf(account.UserName),
        DisplayName = account.DisplayName,
        RestaurantId = account.RestaurantId,
        CreatedAt = s_created,
    };

    private static Guid RestaurantId(string slug) => IdOf($"restaurant/{slug}");

    /// <summary>A UUID of version 8 ("made in the application's own way") from a name.</summary>
    private static Guid IdOf(string name)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("dishpatch-demo/" + name))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}

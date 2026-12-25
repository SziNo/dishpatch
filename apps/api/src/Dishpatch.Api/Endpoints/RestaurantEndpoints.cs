using Dishpatch.Api.Caching;
using Dishpatch.Api.Faults;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Shared.Faults;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>What everyone may see, signed in or not: the restaurants and their menus.</summary>
internal static class RestaurantEndpoints
{
    public static void MapRestaurants(this RouteGroupBuilder api)
    {
        var restaurants = api.MapGroup("/restaurants").AllowAnonymous();
        restaurants.MapGet("", GetAll);
        restaurants.MapGet("/{id:guid}", GetOne);
        restaurants.MapGet("/{id:guid}/menu", GetMenu);
    }

    /// <summary>Not in pages: one city has few restaurants, and the frontend searches in the whole list.</summary>
    private static async Task<Ok<List<RestaurantSummary>>> GetAll(
        DishpatchDbContext database, CityClock clock, FaultSwitch faults, CancellationToken cancel)
    {
        await faults.SlowDown(database, cancel);
        var restaurants = await WithHours(database).OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(cancel);
        return TypedResults.Ok(restaurants.ConvertAll(restaurant => Summary(restaurant, clock)));
    }

    private static async Task<Results<Ok<RestaurantSummary>, NotFound>> GetOne(
        Guid id, DishpatchDbContext database, CityClock clock, CancellationToken cancel)
    {
        var restaurant = await WithHours(database).SingleOrDefaultAsync(r => r.Id == id, cancel);
        return restaurant is null ? TypedResults.NotFound() : TypedResults.Ok(Summary(restaurant, clock));
    }

    private static async Task<Results<Ok<Menu>, NotFound>> GetMenu(
        Guid id, DishpatchDbContext database, MenuCache cache, CancellationToken cancel)
    {
        var menu = await cache.GetOrLoad(id, () => ReadMenu(id, database, cancel));
        return menu is null ? TypedResults.NotFound() : TypedResults.Ok(menu);
    }

    private static Task<Menu?> ReadMenu(Guid id, DishpatchDbContext database, CancellationToken cancel) =>
        database.Restaurants
            .Where(restaurant => restaurant.Id == id)
            .Select(restaurant => new Menu(restaurant.Categories
                .OrderBy(category => category.Position).ThenBy(category => category.Name)
                .Select(category => new MenuSection(
                    category.Id,
                    category.Name,
                    category.Position,
                    category.Dishes
                        .OrderBy(dish => dish.Position).ThenBy(dish => dish.Name)
                        .Select(dish => new MenuDish(
                            dish.Id, dish.Name, dish.Description, dish.PriceCents, dish.Available, dish.Position))
                        .ToList()))
                .ToList()))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancel);

    private static IQueryable<Restaurant> WithHours(DishpatchDbContext database) =>
        database.Restaurants.AsNoTracking().Include(restaurant => restaurant.OpeningHours);

    private static RestaurantSummary Summary(Restaurant restaurant, CityClock clock) => new(
        restaurant.Id,
        restaurant.Name,
        restaurant.Cuisine,
        restaurant.Description,
        restaurant.DeliveryMinutes,
        clock.IsOpen(restaurant),
        Hours(restaurant));

    internal static List<DayHours> Hours(Restaurant restaurant) =>
        [.. restaurant.OpeningHours.OrderBy(day => day.Day).Select(day => new DayHours(day.Day, day.Opens, day.Closes))];
}

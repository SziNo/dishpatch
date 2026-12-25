using Dishpatch.Api.Auth;
using Dishpatch.Api.Caching;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Dishpatch.Api.Endpoints;

/// <summary>
/// The admin's side of the restaurants and menus. A PUT replaces the whole thing, and the last one
/// wins. A restaurant cannot be deleted, because orders point at it: it stops taking orders instead.
/// A dish can, because an order keeps its own copy of the name and the price.
/// </summary>
internal static class AdminMenuEndpoints
{
    public static void MapAdminMenus(this RouteGroupBuilder admin)
    {
        admin.MapPost("/restaurants", CreateRestaurant);
        admin.MapGet("/restaurants/{id:guid}", GetRestaurant);
        admin.MapPut("/restaurants/{id:guid}", ChangeRestaurant);
        admin.MapPost("/restaurants/{id:guid}/categories", CreateCategory);
        admin.MapPut("/categories/{id:guid}", ChangeCategory);
        admin.MapDelete("/categories/{id:guid}", DeleteCategory);
        admin.MapPost("/categories/{id:guid}/dishes", CreateDish);
        admin.MapPut("/dishes/{id:guid}", ChangeDish);
        admin.MapDelete("/dishes/{id:guid}", DeleteDish);
    }

    private static async Task<Results<Ok<RestaurantDetails>, NotFound>> GetRestaurant(
        Guid id, DishpatchDbContext database, CancellationToken cancel)
    {
        var restaurant = await database.Restaurants.AsNoTracking()
            .Include(r => r.OpeningHours)
            .SingleOrDefaultAsync(r => r.Id == id, cancel);
        return restaurant is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new RestaurantDetails(
                restaurant.Id,
                restaurant.Name,
                restaurant.Cuisine,
                restaurant.Description,
                restaurant.AcceptingOrders,
                restaurant.DeliveryMinutes,
                restaurant.PreparationSeconds,
                RestaurantEndpoints.Hours(restaurant)));
    }

    private static async Task<Created<NewId>> CreateRestaurant(
        RestaurantInput input, DishpatchDbContext database, AuditLog audit, CancellationToken cancel)
    {
        var restaurant = new Restaurant
        {
            Name = input.Name,
            Cuisine = input.Cuisine,
            Description = input.Description,
            AcceptingOrders = input.AcceptingOrders,
            DeliveryMinutes = input.DeliveryMinutes,
            PreparationSeconds = input.PreparationSeconds,
        };
        restaurant.OpeningHours.AddRange(Hours(restaurant.Id, input));
        database.Restaurants.Add(restaurant);
        await database.SaveChangesAsync(cancel);
        await audit.Write("restaurant.created", restaurant.Id, cancel);
        return TypedResults.Created($"/api/restaurants/{restaurant.Id}", new NewId(restaurant.Id));
    }

    private static async Task<Results<NoContent, NotFound>> ChangeRestaurant(
        Guid id, RestaurantInput input, DishpatchDbContext database, AuditLog audit, CancellationToken cancel)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        // This locks the restaurant's row, so a second change waits here and cannot mix its hours in.
        var changed = await database.Restaurants.Where(r => r.Id == id).ExecuteUpdateAsync(
            restaurant => restaurant
                .SetProperty(r => r.Name, input.Name)
                .SetProperty(r => r.Cuisine, input.Cuisine)
                .SetProperty(r => r.Description, input.Description)
                .SetProperty(r => r.AcceptingOrders, input.AcceptingOrders)
                .SetProperty(r => r.DeliveryMinutes, input.DeliveryMinutes)
                .SetProperty(r => r.PreparationSeconds, input.PreparationSeconds),
            cancel);
        if (changed == 0)
        {
            return TypedResults.NotFound();
        }

        await database.Set<OpeningHours>().Where(day => day.RestaurantId == id).ExecuteDeleteAsync(cancel);
        database.AddRange(Hours(id, input));
        await database.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        await audit.Write("restaurant.changed", id, cancel);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Created<NewId>, NotFound>> CreateCategory(
        Guid id, CategoryInput input, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        var category = new MenuCategory { RestaurantId = id, Name = input.Name, Position = input.Position };
        if (!await Insert(database, category, cancel))
        {
            return TypedResults.NotFound();
        }

        await cache.Remove(id);
        await audit.Write("category.created", category.Id, cancel);
        return TypedResults.Created((string?)null, new NewId(category.Id));
    }

    private static async Task<Results<NoContent, NotFound>> ChangeCategory(
        Guid id, CategoryInput input, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        if (await RestaurantOfCategory(database, id, cancel) is not { } restaurantId)
        {
            return TypedResults.NotFound();
        }

        await database.Set<MenuCategory>().Where(c => c.Id == id).ExecuteUpdateAsync(
            category => category.SetProperty(c => c.Name, input.Name).SetProperty(c => c.Position, input.Position), cancel);
        await cache.Remove(restaurantId);
        await audit.Write("category.changed", id, cancel);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteCategory(
        Guid id, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        if (await RestaurantOfCategory(database, id, cancel) is not { } restaurantId)
        {
            return TypedResults.NotFound();
        }

        var deleted = await database.Set<MenuCategory>()
            .Where(category => category.Id == id && category.Dishes.Count == 0)
            .ExecuteDeleteAsync(cancel);
        if (deleted == 0)
        {
            return TypedResults.Problem(
                title: "The category still has dishes",
                detail: "Delete its dishes first.",
                statusCode: StatusCodes.Status409Conflict);
        }

        await cache.Remove(restaurantId);
        await audit.Write("category.deleted", id, cancel);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Created<NewId>, NotFound>> CreateDish(
        Guid id, DishInput input, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        var dish = new Dish
        {
            CategoryId = id,
            Name = input.Name,
            Description = input.Description,
            PriceCents = input.PriceCents,
            Available = input.Available,
            Position = input.Position,
        };
        if (await RestaurantOfCategory(database, id, cancel) is not { } restaurantId
            || !await Insert(database, dish, cancel))
        {
            return TypedResults.NotFound();
        }

        await cache.Remove(restaurantId);
        await audit.Write("dish.created", dish.Id, cancel);
        return TypedResults.Created((string?)null, new NewId(dish.Id));
    }

    private static async Task<Results<NoContent, NotFound>> ChangeDish(
        Guid id, DishInput input, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        if (await RestaurantOfDish(database, id, cancel) is not { } restaurantId)
        {
            return TypedResults.NotFound();
        }

        await database.Dishes.Where(d => d.Id == id).ExecuteUpdateAsync(
            dish => dish
                .SetProperty(d => d.Name, input.Name)
                .SetProperty(d => d.Description, input.Description)
                .SetProperty(d => d.PriceCents, input.PriceCents)
                .SetProperty(d => d.Available, input.Available)
                .SetProperty(d => d.Position, input.Position),
            cancel);
        await cache.Remove(restaurantId);
        await audit.Write("dish.changed", id, cancel);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> DeleteDish(
        Guid id, DishpatchDbContext database, MenuCache cache, AuditLog audit, CancellationToken cancel)
    {
        if (await RestaurantOfDish(database, id, cancel) is not { } restaurantId)
        {
            return TypedResults.NotFound();
        }

        await database.Dishes.Where(dish => dish.Id == id).ExecuteDeleteAsync(cancel);
        await cache.Remove(restaurantId);
        await audit.Write("dish.deleted", id, cancel);
        return TypedResults.NoContent();
    }

    private static Task<Guid?> RestaurantOfCategory(DishpatchDbContext database, Guid categoryId, CancellationToken cancel) =>
        database.Set<MenuCategory>()
            .Where(category => category.Id == categoryId)
            .Select(category => (Guid?)category.RestaurantId)
            .SingleOrDefaultAsync(cancel);

    private static Task<Guid?> RestaurantOfDish(DishpatchDbContext database, Guid dishId, CancellationToken cancel) =>
        database.Set<MenuCategory>()
            .Where(category => category.Dishes.Any(dish => dish.Id == dishId))
            .Select(category => (Guid?)category.RestaurantId)
            .SingleOrDefaultAsync(cancel);

    /// <summary>False when the row it belongs to does not exist, or has just been deleted.</summary>
    private static async Task<bool> Insert(DishpatchDbContext database, object row, CancellationToken cancel)
    {
        database.Add(row);
        try
        {
            await database.SaveChangesAsync(cancel);
            return true;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return false;
        }
    }

    private static IEnumerable<OpeningHours> Hours(Guid restaurantId, RestaurantInput input) =>
        input.OpeningHours.Select(day => new OpeningHours
        {
            RestaurantId = restaurantId,
            Day = day.Day,
            Opens = day.Opens,
            Closes = day.Closes,
        });
}

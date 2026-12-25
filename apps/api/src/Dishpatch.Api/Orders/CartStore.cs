using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Orders;

/// <summary>The cart, in the database: it is the same on every pod and on the customer's other device.</summary>
internal sealed class CartStore(DishpatchDbContext database, CityClock clock)
{
    /// <summary>With the highest price and quantity, 20 dishes still fit into a whole number of cents.</summary>
    public const int MaximumDishes = 20;

    public enum Change
    {
        Done,
        UnknownDish,
        OtherRestaurant,
        Full,
    }

    /// <summary>A cart line with what the menu says about its dish now.</summary>
    internal sealed record Row(CartItem Item, Dish Dish, Restaurant Restaurant);

    public async Task<Cart> Get(Guid customerId, CancellationToken cancel)
    {
        var rows = await Rows(customerId, cancel);
        var restaurant = rows.Count == 0 ? null : rows[0].Restaurant;
        return new Cart(
            restaurant is null ? null : new CartRestaurant(restaurant.Id, restaurant.Name, clock.IsOpen(restaurant)),
            rows.ConvertAll(row => new CartLine(row.Dish.Id, row.Dish.Name, row.Dish.PriceCents, row.Item.Quantity, row.Dish.Available)),
            Total(rows));
    }

    public static int Total(IEnumerable<Row> rows) => rows.Sum(row => row.Dish.PriceCents * row.Item.Quantity);

    public async Task<List<Row>> Rows(Guid customerId, CancellationToken cancel)
    {
        var rows = await (
            from item in database.CartItems
            join dish in database.Dishes on item.DishId equals dish.Id
            join category in database.Set<MenuCategory>() on dish.CategoryId equals category.Id
            where item.CustomerId == customerId
            orderby category.Position, category.Name, dish.Position, dish.Name
            select new { item, dish, category.RestaurantId }).AsNoTracking().ToListAsync(cancel);
        if (rows.Count == 0)
        {
            return [];
        }

        var restaurant = await database.Restaurants.AsNoTracking().Include(r => r.OpeningHours)
            .SingleAsync(r => r.Id == rows[0].RestaurantId, cancel);
        return rows.ConvertAll(row => new Row(row.item, row.dish, restaurant));
    }

    public async Task<Change> Put(Guid customerId, Guid dishId, int quantity, CancellationToken cancel)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        await Lock(customerId, cancel);
        var restaurantId = await RestaurantOf(dishId, cancel);
        if (restaurantId is null)
        {
            return Change.UnknownDish;
        }

        var others = await database.CartItems
            .Where(item => item.CustomerId == customerId && item.DishId != dishId)
            .Select(item => item.DishId)
            .ToListAsync(cancel);
        if (others.Count >= MaximumDishes)
        {
            return Change.Full;
        }

        if (others.Count > 0 && await RestaurantOf(others[0], cancel) != restaurantId)
        {
            return Change.OtherRestaurant;
        }

        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO dishpatch.cart_items (customer_id, dish_id, quantity) VALUES ({customerId}, {dishId}, {quantity})
            ON CONFLICT (customer_id, dish_id) DO UPDATE SET quantity = excluded.quantity
            """,
            cancel);
        await transaction.CommitAsync(cancel);
        return Change.Done;
    }

    /// <param name="dishId">Null empties the cart.</param>
    public Task Remove(Guid customerId, Guid? dishId, CancellationToken cancel) => database.CartItems
        .Where(item => item.CustomerId == customerId && (dishId == null || item.DishId == dishId))
        .ExecuteDeleteAsync(cancel);

    /// <summary>
    /// One change of a customer at a time, until the transaction ends. Two clicks at once could
    /// otherwise put dishes of two restaurants into one cart, or make two orders of one checkout.
    /// </summary>
    public Task Lock(Guid customerId, CancellationToken cancel) => database.Database.ExecuteSqlAsync(
        $"SELECT 1 FROM dishpatch.users WHERE id = {customerId} FOR NO KEY UPDATE", cancel);

    private Task<Guid?> RestaurantOf(Guid dishId, CancellationToken cancel) => database.Set<MenuCategory>()
        .Where(category => category.Dishes.Any(dish => dish.Id == dishId))
        .Select(category => (Guid?)category.RestaurantId)
        .SingleOrDefaultAsync(cancel);
}

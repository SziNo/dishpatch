using System.ComponentModel.DataAnnotations;
using Dishpatch.Api.Auth;
using Dishpatch.Api.Orders;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>
/// The cart and the orders of the person who asks. An order of somebody else is a 404, like one that
/// does not exist. An error the frontend must tell apart has a "code".
/// </summary>
internal static class OrderEndpoints
{
    public static void MapOrders(this RouteGroupBuilder api)
    {
        var cart = api.MapGroup("/cart");
        cart.MapGet("", GetCart);
        cart.MapDelete("", (CurrentUser current, CartStore carts, CancellationToken cancel) => Remove(null, current, carts, cancel));
        cart.MapPut("/items/{dishId:guid}", PutItem);
        cart.MapDelete("/items/{dishId:guid}", (Guid dishId, CurrentUser current, CartStore carts, CancellationToken cancel) =>
            Remove(dishId, current, carts, cancel));

        var orders = api.MapGroup("/orders");
        orders.MapPost("", Place);
        orders.MapGet("", GetOrders);
        orders.MapGet("/{id:guid}", GetOrder);
    }

    private static async Task<Ok<Cart>> GetCart(CurrentUser current, CartStore carts, CancellationToken cancel) =>
        TypedResults.Ok(await carts.Get((await current.Get(cancel)).Id, cancel));

    private static async Task<Results<Ok<Cart>, NotFound, ProblemHttpResult>> PutItem(
        Guid dishId, QuantityInput input, CurrentUser current, CartStore carts, CancellationToken cancel)
    {
        var customer = await current.Get(cancel);
        return await carts.Put(customer.Id, dishId, input.Quantity, cancel) switch
        {
            CartStore.Change.UnknownDish => TypedResults.NotFound(),
            CartStore.Change.OtherRestaurant => Problem(
                StatusCodes.Status409Conflict, "other_restaurant", "The cart holds dishes of another restaurant"),
            CartStore.Change.Full => Problem(
                StatusCodes.Status409Conflict, "cart_full", $"A cart holds {CartStore.MaximumDishes} different dishes at most"),
            _ => TypedResults.Ok(await carts.Get(customer.Id, cancel)),
        };
    }

    private static async Task<Ok<Cart>> Remove(Guid? dishId, CurrentUser current, CartStore carts, CancellationToken cancel)
    {
        var customer = await current.Get(cancel);
        await carts.Remove(customer.Id, dishId, cancel);
        return TypedResults.Ok(await carts.Get(customer.Id, cancel));
    }

    private static async Task<Results<Created<OrderDetails>, ProblemHttpResult>> Place(
        CheckoutInput input, CurrentUser current, Checkout checkout, DishpatchDbContext database, CancellationToken cancel)
    {
        var customer = await current.Get(cancel);
        var (orderId, refusal) = await checkout.Place(customer.Id, input, cancel);
        if (refusal is { } reason)
        {
            return Problem(StatusCodes.Status409Conflict, EnumText.Of(reason), reason switch
            {
                Checkout.Refusal.CartEmpty => "The cart is empty",
                Checkout.Refusal.RestaurantClosed => "The restaurant is closed",
                Checkout.Refusal.DishUnavailable => "A dish in the cart is not available now",
                _ => "The prices have changed",
            });
        }

        var order = (await Details(orderId, customer.Id, database, cancel))!;
        return order.PaymentFailure switch
        {
            null => TypedResults.Created($"/api/orders/{order.Id}", order),
            PaymentFailure.Declined => PaymentProblem(StatusCodes.Status402PaymentRequired, "The card was declined"),
            PaymentFailure.InsufficientFunds => PaymentProblem(StatusCodes.Status402PaymentRequired, "There is not enough money on the card"),
            PaymentFailure.Timeout => PaymentProblem(StatusCodes.Status504GatewayTimeout, "The payment provider did not answer in time"),
            _ => PaymentProblem(StatusCodes.Status503ServiceUnavailable, "The payment provider is not available"),
        };

        ProblemHttpResult PaymentProblem(int status, string title) =>
            Problem(status, "payment_" + EnumText.Of(order.PaymentFailure!.Value), title, order.Id);
    }

    private static async Task<Ok<OrderPage>> GetOrders(
        CurrentUser current,
        DishpatchDbContext database,
        CancellationToken cancel,
        [Range(1, 100_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var customer = await current.Get(cancel);
        var mine = database.Orders.Where(order => order.CustomerId == customer.Id);
        var total = await mine.CountAsync(cancel);
        var items = await mine
            .OrderByDescending(order => order.CreatedAt).ThenByDescending(order => order.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Join(database.Restaurants, order => order.RestaurantId, restaurant => restaurant.Id, (order, restaurant) =>
                new OrderSummary(order.Id, restaurant.Name, order.Status, order.TotalCents, order.CreatedAt))
            .ToListAsync(cancel);
        return TypedResults.Ok(new OrderPage(items, page, pageSize, total));
    }

    private static async Task<Results<Ok<OrderDetails>, NotFound>> GetOrder(
        Guid id, CurrentUser current, DishpatchDbContext database, CancellationToken cancel) =>
        await Details(id, (await current.Get(cancel)).Id, database, cancel) is { } order
            ? TypedResults.Ok(order)
            : TypedResults.NotFound();

    private static async Task<OrderDetails?> Details(Guid id, Guid customerId, DishpatchDbContext database, CancellationToken cancel)
    {
        var order = await database.Orders.AsNoTracking()
            .Include(o => o.Lines).Include(o => o.Events).AsSplitQuery()
            .SingleOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId, cancel);
        if (order is null)
        {
            return null;
        }

        var restaurant = await database.Restaurants
            .Where(r => r.Id == order.RestaurantId)
            .Select(r => new RestaurantName(r.Id, r.Name))
            .SingleAsync(cancel);
        return new OrderDetails(
            order.Id,
            restaurant,
            order.Status,
            order.PaymentFailure,
            order.TotalCents,
            order.DeliveryAddress,
            order.Note,
            order.CreatedAt,
            [.. order.Lines.OrderBy(line => line.DishName, StringComparer.Ordinal)
                .Select(line => new OrderedDish(line.DishId, line.DishName, line.UnitPriceCents, line.Quantity))],
            // By status, not by time: the times come from the clocks of several machines.
            [.. order.Events.OrderBy(step => step.Status)
                .Select(step => new TimelineStep(step.Status, step.OccurredAt))]);
    }

    private static ProblemHttpResult Problem(int status, string code, string title, Guid? orderId = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        if (orderId is not null)
        {
            extensions["orderId"] = orderId;
        }

        return TypedResults.Problem(statusCode: status, title: title, extensions: extensions);
    }
}

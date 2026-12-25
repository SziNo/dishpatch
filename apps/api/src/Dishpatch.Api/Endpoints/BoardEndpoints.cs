using Dishpatch.Api.Auth;
using Dishpatch.Api.Orders;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging.Messages;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>
/// The restaurant's own area. No route here takes a restaurant's id: it always comes from the
/// user's row, so there is no id that a member of staff could change to see another restaurant.
/// </summary>
internal static class BoardEndpoints
{
    /// <summary>The kitchen's part of an order's life.</summary>
    private static readonly OrderStatus[] s_onBoard = [OrderStatus.Paid, OrderStatus.Accepted, OrderStatus.Preparing, OrderStatus.Ready];

    public sealed record Board(RestaurantName Restaurant, bool AcceptingOrders);

    /// <summary>What the kitchen needs, and no more: no name and no address of the customer.</summary>
    public sealed record BoardOrder(
        Guid Id, OrderStatus Status, DateTimeOffset CreatedAt, string? Note, IReadOnlyList<BoardLine> Lines);

    public sealed record BoardLine(string DishName, int Quantity);

    public static void MapBoard(this RouteGroupBuilder api)
    {
        var board = api.MapGroup("/board").RequireAuthorization(Roles.Staff);
        board.MapGet("", GetBoard);
        board.MapGet("/orders", GetOrders);
        board.MapPost("/orders/{id:guid}/accept", (Guid id, BoardActions actions, CancellationToken cancel) =>
            actions.Send(id, KitchenAction.Accept, cancel));
        board.MapPost("/orders/{id:guid}/reject", (Guid id, BoardActions actions, CancellationToken cancel) =>
            actions.Send(id, KitchenAction.Reject, cancel));
        board.MapPost("/orders/{id:guid}/ready", (Guid id, BoardActions actions, CancellationToken cancel) =>
            actions.Send(id, KitchenAction.Ready, cancel));
    }

    internal static ProblemHttpResult NoRestaurant() => TypedResults.Problem(
        title: "No restaurant",
        detail: "An admin has to assign you to a restaurant first.",
        statusCode: StatusCodes.Status403Forbidden);

    private static async Task<Results<Ok<Board>, ProblemHttpResult>> GetBoard(
        CurrentUser current, DishpatchDbContext database, CancellationToken cancel)
    {
        var user = await current.Get(cancel);
        if (user.RestaurantId is not { } restaurantId)
        {
            return NoRestaurant();
        }

        return TypedResults.Ok(await database.Restaurants
            .Where(restaurant => restaurant.Id == restaurantId)
            .Select(restaurant => new Board(
                new RestaurantName(restaurant.Id, restaurant.Name), restaurant.AcceptingOrders))
            .SingleAsync(cancel));
    }

    /// <summary>The oldest first. Asking for it also tells that somebody watches the board.</summary>
    private static async Task<Results<Ok<IReadOnlyList<BoardOrder>>, ProblemHttpResult>> GetOrders(
        CurrentUser current, DishpatchDbContext database, BoardWatch watch, CancellationToken cancel)
    {
        var user = await current.Get(cancel);
        if (user.RestaurantId is not { } restaurantId)
        {
            return NoRestaurant();
        }

        await watch.Seen(restaurantId, cancel);
        IReadOnlyList<BoardOrder> orders = await database.Orders
            .Where(order => order.RestaurantId == restaurantId && s_onBoard.Contains(order.Status))
            .OrderBy(order => order.CreatedAt).ThenBy(order => order.Id)
            .Take(100)
            .Select(order => new BoardOrder(
                order.Id,
                order.Status,
                order.CreatedAt,
                order.Note,
                order.Lines.OrderBy(line => line.DishName).Select(line => new BoardLine(line.DishName, line.Quantity)).ToList()))
            .ToListAsync(cancel);
        return TypedResults.Ok(orders);
    }
}

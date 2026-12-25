using Dishpatch.Api.Auth;
using Dishpatch.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>
/// The restaurant's own area. No route here takes a restaurant's id: it always comes from the
/// user's row, so there is no id that a member of staff could change to see another restaurant.
/// The orders arrive in A5b.
/// </summary>
internal static class BoardEndpoints
{
    public sealed record Board(AccountEndpoints.RestaurantName Restaurant, bool AcceptingOrders);

    public static void MapBoard(this RouteGroupBuilder api)
    {
        var board = api.MapGroup("/board").RequireAuthorization(Roles.Staff);
        board.MapGet("", GetBoard);
    }

    private static async Task<Results<Ok<Board>, ProblemHttpResult>> GetBoard(
        CurrentUser current, DishpatchDbContext database, CancellationToken cancel)
    {
        var user = await current.Get(cancel);
        if (user.RestaurantId is not { } restaurantId)
        {
            return TypedResults.Problem(
                title: "No restaurant",
                detail: "An admin has to assign you to a restaurant first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return TypedResults.Ok(await database.Restaurants
            .Where(restaurant => restaurant.Id == restaurantId)
            .Select(restaurant => new Board(
                new AccountEndpoints.RestaurantName(restaurant.Id, restaurant.Name), restaurant.AcceptingOrders))
            .SingleAsync(cancel));
    }
}

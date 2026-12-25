using Dishpatch.Api.Auth;
using Dishpatch.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

internal static class AccountEndpoints
{
    public sealed record ClientConfig(OidcConfig Oidc);

    public sealed record OidcConfig(string Issuer, string ClientId, string Scope);

    public sealed record RestaurantName(Guid Id, string Name);

    /// <param name="Restaurant">Where a member of staff works.</param>
    public sealed record Me(Guid Id, string DisplayName, IReadOnlyList<string> Roles, RestaurantName? Restaurant);

    public static void MapAccount(this RouteGroupBuilder api)
    {
        // The frontend is a static build, the same everywhere, so it asks here how to sign in.
        api.MapGet("/config", (AuthSettings auth) => TypedResults.Ok(
                new ClientConfig(new OidcConfig(auth.Issuer.OriginalString, auth.ClientId, auth.Scope))))
            .AllowAnonymous();
        api.MapGet("/me", GetMe);
    }

    private static async Task<Ok<Me>> GetMe(CurrentUser current, DishpatchDbContext database, CancellationToken cancel)
    {
        var user = await current.Get(cancel);
        var restaurant = user.RestaurantId is null
            ? null
            : await database.Restaurants
                .Where(restaurant => restaurant.Id == user.RestaurantId)
                .Select(restaurant => new RestaurantName(restaurant.Id, restaurant.Name))
                .SingleAsync(cancel);
        return TypedResults.Ok(new Me(user.Id, user.DisplayName, current.RoleNames, restaurant));
    }
}

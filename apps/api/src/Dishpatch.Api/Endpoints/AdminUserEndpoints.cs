using System.ComponentModel.DataAnnotations;
using Dishpatch.Api.Auth;
using Dishpatch.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>
/// The people who have signed in, and the restaurant they work for. Who is staff or an admin is
/// decided at the identity provider, not here.
/// </summary>
internal static partial class AdminUserEndpoints
{
    public sealed record UserSummary(Guid Id, string DisplayName, Guid? RestaurantId, DateTimeOffset CreatedAt);

    public sealed record UserPage(IReadOnlyList<UserSummary> Items, int Page, int PageSize, int Total);

    /// <param name="RestaurantId">Null takes the person off the restaurant.</param>
    public sealed record Assignment(Guid? RestaurantId);

    public static void MapAdminUsers(this RouteGroupBuilder admin)
    {
        admin.MapGet("/users", GetUsers);
        admin.MapPut("/users/{id:guid}/restaurant", Assign);
    }

    private static async Task<Ok<UserPage>> GetUsers(
        DishpatchDbContext database,
        CancellationToken cancel,
        [Range(1, 100_000)] int page = 1,
        [Range(1, 100)] int pageSize = 50)
    {
        var total = await database.Users.CountAsync(cancel);
        var items = await database.Users
            .OrderBy(user => user.DisplayName).ThenBy(user => user.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(user => new UserSummary(user.Id, user.DisplayName, user.RestaurantId, user.CreatedAt))
            .ToListAsync(cancel);
        return TypedResults.Ok(new UserPage(items, page, pageSize, total));
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> Assign(
        Guid id,
        Assignment assignment,
        CurrentUser current,
        DishpatchDbContext database,
        ILoggerFactory loggers,
        CancellationToken cancel)
    {
        if (assignment.RestaurantId is { } restaurantId
            && !await database.Restaurants.AnyAsync(restaurant => restaurant.Id == restaurantId, cancel))
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["restaurantId"] = ["There is no such restaurant."] });
        }

        var changed = await database.Users
            .Where(user => user.Id == id)
            .ExecuteUpdateAsync(user => user.SetProperty(u => u.RestaurantId, assignment.RestaurantId), cancel);
        if (changed == 0)
        {
            return TypedResults.NotFound();
        }

        var admin = await current.Get(cancel);
        UserAssigned(loggers.CreateLogger("Dishpatch.Audit"), id, assignment.RestaurantId, admin.Id);
        return TypedResults.NoContent();
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "User {TargetUserId} was assigned to restaurant {RestaurantId} by {AdminUserId}")]
    private static partial void UserAssigned(ILogger logger, Guid targetUserId, Guid? restaurantId, Guid adminUserId);
}

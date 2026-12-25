using Dishpatch.Api.Auth;
using Dishpatch.Api.Endpoints;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Orders;

/// <summary>
/// Whether somebody watches a restaurant's order board. It is in the database, because the staff
/// and the customer can be on different pods.
/// </summary>
internal sealed class BoardWatch(DishpatchDbContext database, TimeProvider time)
{
    private static readonly TimeSpan s_stillThere = TimeSpan.FromMinutes(2);

    /// <summary>Written every half a minute at most, however often the board is read.</summary>
    public Task Seen(Guid restaurantId, CancellationToken cancel)
    {
        var now = time.GetUtcNow();
        var old = now.AddSeconds(-30);
        return database.Restaurants
            .Where(restaurant => restaurant.Id == restaurantId && (restaurant.BoardSeenAt == null || restaurant.BoardSeenAt < old))
            .ExecuteUpdateAsync(restaurant => restaurant.SetProperty(r => r.BoardSeenAt, now), cancel);
    }

    public bool IsWatched(DateTimeOffset? seenAt) => seenAt > time.GetUtcNow() - s_stillThere;
}

/// <summary>
/// The staff's buttons. The kitchen owns the ticket, so a button only sends it a message; the
/// order changes when the kitchen answers, a moment later. That is why the answer is 202.
/// </summary>
internal sealed class BoardActions(DishpatchDbContext database, CurrentUser current, AuditLog audit, TimeProvider time)
{
    public async Task<Results<Accepted, NotFound, ProblemHttpResult>> Send(Guid orderId, KitchenAction action, CancellationToken cancel)
    {
        if ((await current.Get(cancel)).RestaurantId is not { } restaurantId)
        {
            return BoardEndpoints.NoRestaurant();
        }

        var status = await database.Orders
            .Where(order => order.Id == orderId && order.RestaurantId == restaurantId)
            .Select(order => (OrderStatus?)order.Status)
            .SingleOrDefaultAsync(cancel);
        if (status is null)
        {
            return TypedResults.NotFound();
        }

        // The kitchen checks it again: this answer is only for a person with an old board.
        if (status != (action == KitchenAction.Ready ? OrderStatus.Preparing : OrderStatus.Paid))
        {
            return TypedResults.Problem(
                title: "The order is not in the right status for this.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = "wrong_status" });
        }

        database.AddMessage<ApiOutboxMessage>(KitchenCommand.Type, new KitchenCommand(orderId, action), time.GetUtcNow());
        await database.SaveChangesAsync(cancel);
        await audit.Write($"order.{EnumText.Of(action)}", orderId, cancel);
        return TypedResults.Accepted((string?)null);
    }
}

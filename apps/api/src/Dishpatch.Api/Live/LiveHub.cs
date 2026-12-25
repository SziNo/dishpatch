using Dishpatch.Api.Auth;
using Dishpatch.Api.Faults;
using Dishpatch.Data.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Dishpatch.Api.Live;

/// <summary>What a browser hears. A hint to read the order again, not the order itself.</summary>
public sealed record OrderChanged(Guid OrderId, OrderStatus Status);

public interface ILiveClient
{
    /// <summary>
    /// From now on every change is told. The client reads its orders when it hears this, not when
    /// the connection opens: a change between the two would be lost.
    /// </summary>
    public Task Ready();

    public Task OrderChanged(OrderChanged change);
}

/// <summary>
/// The live connection of a signed-in person. A client cannot call anything here and cannot choose
/// what it hears: the server puts it into its own groups. So there is no id to try.
/// </summary>
[Authorize]
internal sealed class LiveHub(CurrentUser current, LiveConnections connections) : Hub<ILiveClient>
{
    public static string Customer(Guid id) => $"customer:{id}";

    public static string Restaurant(Guid id) => $"restaurant:{id}";

    public override async Task OnConnectedAsync()
    {
        var user = await current.Get(Context.User!, Context.ConnectionAborted);
        await Groups.AddToGroupAsync(Context.ConnectionId, Customer(user.Id), Context.ConnectionAborted);
        if (Context.User!.IsInRole(Roles.Staff) && user.RestaurantId is { } restaurantId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, Restaurant(restaurantId), Context.ConnectionAborted);
        }

        connections.Add(Context);
        await Clients.Caller.Ready();
        await base.OnConnectedAsync();
    }
}

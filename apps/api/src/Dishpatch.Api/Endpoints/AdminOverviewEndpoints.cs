using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Endpoints;

/// <summary>What an admin sees at a glance. The dashboards of the platform show the same in detail.</summary>
internal static class AdminOverviewEndpoints
{
    public sealed record StatusCount(OrderStatus Status, int Orders);

    /// <param name="Statuses">The orders of the last 24 hours by their status now; every status is there.</param>
    /// <param name="Queues">A few seconds old. A queue that does not answer is missing.</param>
    public sealed record Overview(IReadOnlyList<StatusCount> Statuses, IReadOnlyList<QueueDepth> Queues);

    public static void MapAdminOverview(this RouteGroupBuilder admin) => admin.MapGet("/overview", GetOverview);

    private static async Task<Ok<Overview>> GetOverview(
        DishpatchDbContext database, IQueueDepths queues, TimeProvider time, CancellationToken cancel)
    {
        var since = time.GetUtcNow().AddDays(-1);
        var counts = await database.Orders
            .Where(order => order.CreatedAt >= since)
            .GroupBy(order => order.Status)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, cancel);
        return TypedResults.Ok(new Overview(
            [.. Enum.GetValues<OrderStatus>().Select(status => new StatusCount(status, counts.GetValueOrDefault(status)))],
            queues.Current));
    }
}

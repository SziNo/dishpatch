using System.Diagnostics.Metrics;
using Dishpatch.Data.Model;
using Microsoft.AspNetCore.SignalR;

namespace Dishpatch.Api.Live;

/// <summary>
/// Tells the browsers, on whichever pod they are, that an order changed. Call it after the commit.
/// It never fails: the order is right in the database, and a client also reads it again by itself.
/// </summary>
internal sealed partial class LiveUpdates(IHubContext<LiveHub, ILiveClient> hub, TimeProvider time, ILogger<LiveUpdates> logger)
{
    private static readonly Meter s_meter = new("Dishpatch.Live");

    private static readonly Counter<long> s_updates = s_meter.CreateCounter<long>(
        "dishpatch.live.updates", description: "Order changes given to the backplane, by result (ok, error)");

    private static readonly Histogram<double> s_delay = s_meter.CreateHistogram(
        "dishpatch.live.delay",
        unit: "s",
        description: "From the change of an order to the moment the browsers are told",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 300] });

    public async Task Changed(Order order, OrderStatus status, DateTimeOffset occurredAt)
    {
        var result = "ok";
        try
        {
            await hub.Clients
                .Groups(LiveHub.Customer(order.CustomerId), LiveHub.Restaurant(order.RestaurantId))
                .OrderChanged(new OrderChanged(order.Id, status));
            s_delay.Record(Math.Max((time.GetUtcNow() - occurredAt).TotalSeconds, 0));
        }
#pragma warning disable CA1031 // Whatever it was, the order itself is stored.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            result = "error";
            NotSent(logger, order.Id, exception.GetType().Name);
        }

        s_updates.Add(1, new KeyValuePair<string, object?>("result", result));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No live update for order {OrderId}: {Reason}")]
    private static partial void NotSent(ILogger logger, Guid orderId, string reason);
}

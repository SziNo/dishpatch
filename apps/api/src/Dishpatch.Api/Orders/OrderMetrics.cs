using System.Diagnostics.Metrics;
using Dishpatch.Data;
using Dishpatch.Data.Model;

namespace Dishpatch.Api.Orders;

internal static partial class OrderMetrics
{
    private static readonly Meter s_meter = new("Dishpatch.Orders");

    private static readonly Counter<long> s_changes = s_meter.CreateCounter<long>(
        "dishpatch.order.status.changes", description: "Orders that reached a status, by status");

    private static readonly Histogram<double> s_time = s_meter.CreateHistogram(
        "dishpatch.order.time.to.status",
        unit: "s",
        description: "From paid to another status, by status",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.5, 1, 2.5, 5, 10, 20, 30, 45, 60, 90, 120, 180, 300, 600, 1800] });

    public static void Took(OrderStatus status, TimeSpan sincePaid) =>
        s_time.Record(Math.Max(sincePaid.TotalSeconds, 0), new KeyValuePair<string, object?>("status", EnumText.Of(status)));

    /// <summary>Call it after the commit: one count and one log line for each step of an order.</summary>
    public static void Reached(ILogger logger, Guid orderId, OrderStatus status)
    {
        var text = EnumText.Of(status);
        s_changes.Add(1, new KeyValuePair<string, object?>("status", text));
        Changed(logger, orderId, text);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} is {OrderStatus}")]
    private static partial void Changed(ILogger logger, Guid orderId, string orderStatus);
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dishpatch.Messaging;

/// <summary>The spans and the metrics of the messages. The names are a contract.</summary>
public static class MessagingTelemetry
{
    private static readonly ActivitySource s_traces = new("Dishpatch.Messaging");
    private static readonly Meter s_meter = new("Dishpatch.Messaging");

    private static readonly InstrumentAdvice<double> s_waiting = new()
    {
        HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300, 600, 1800],
    };

    internal static readonly Counter<long> Published = s_meter.CreateCounter<long>(
        "dishpatch.messages.published", description: "Messages sent to a queue, by queue and type");

    internal static readonly Counter<long> Processed = s_meter.CreateCounter<long>(
        "dishpatch.messages.processed", description: "Messages taken from a queue, by queue, type and result (ok, postponed, error)");

    internal static readonly Histogram<double> Duration = s_meter.CreateHistogram<double>(
        "dishpatch.message.duration",
        unit: "s",
        description: "How long the handling of one message took",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30] });

    internal static readonly Histogram<double> Wait = s_meter.CreateHistogram(
        "dishpatch.message.wait", unit: "s", description: "How long a message was in the queue before a worker got it", advice: s_waiting);

    private static readonly ConcurrentDictionary<(string Queue, string State), long> s_depth = new();
    private static readonly ConcurrentDictionary<string, double> s_age = new();
    private static readonly ConcurrentDictionary<string, int> s_paused = new();
    private static (long Count, double AgeSeconds)? s_outbox;

    static MessagingTelemetry()
    {
        s_meter.CreateObservableGauge(
            "dishpatch.queue.messages",
            () => s_depth.Select(pair => new Measurement<long>(pair.Value, new("queue", pair.Key.Queue), new("state", pair.Key.State))),
            description: "Messages in a queue, by state (visible, in_flight). A dead-letter queue has the name <queue>-dlq");
        s_meter.CreateObservableGauge(
            "dishpatch.queue.oldest.age",
            () => s_age.Select(pair => new Measurement<double>(pair.Value, new KeyValuePair<string, object?>("queue", pair.Key))),
            unit: "s",
            description: "The age of the oldest waiting message at most, estimated from the last one received; 0 for an empty queue");
        s_meter.CreateObservableGauge(
            "dishpatch.queue.paused",
            () => s_paused.Select(pair => new Measurement<int>(pair.Value, new KeyValuePair<string, object?>("queue", pair.Key))),
            description: "1 while this copy takes no messages, because it is not ready or a dependency does not answer");
        s_meter.CreateObservableGauge(
            "dishpatch.outbox.messages",
            () => s_outbox is { } outbox ? [new Measurement<long>(outbox.Count)] : Array.Empty<Measurement<long>>(),
            description: "Messages in this service's outbox that are not sent yet; every copy reports the same");
        s_meter.CreateObservableGauge(
            "dishpatch.outbox.oldest.age",
            () => s_outbox is { } outbox ? [new Measurement<double>(outbox.AgeSeconds)] : Array.Empty<Measurement<double>>(),
            unit: "s",
            description: "The age of the oldest message in the outbox that is not sent yet");
    }

    /// <summary>
    /// A span that goes on with the trace of a message or of a row. Without an exporter nobody
    /// listens to the source; then a plain activity still carries the trace id into the logs and
    /// into the next message.
    /// </summary>
    public static Activity Start(string name, ActivityKind kind, string? traceParent)
    {
        ActivityContext.TryParse(traceParent, null, isRemote: true, out var parent);
        // Out of whatever runs now: the parent is the message's, or there is none.
        Activity.Current = null;
        if (s_traces.StartActivity(name, kind, parent) is { } span)
        {
            return span;
        }

        var activity = new Activity(name).SetIdFormat(ActivityIdFormat.W3C);
        if (parent != default)
        {
            activity.SetParentId(parent.TraceId, parent.SpanId, parent.TraceFlags);
        }

        return activity.Start();
    }

    internal static void SetPaused(string queue, bool paused) => s_paused[queue] = paused ? 1 : 0;

    /// <summary>Null values take the queue out of the metrics: an old number would look like a fact.</summary>
    internal static void SetDepth(string queue, long? visible, long? inFlight, double? oldestAgeSeconds)
    {
        Set(s_depth, (queue, "visible"), visible);
        Set(s_depth, (queue, "in_flight"), inFlight);
        Set(s_age, queue, oldestAgeSeconds);
    }

    internal static void SetOutbox(long count, double ageSeconds) => s_outbox = (count, ageSeconds);

    private static void Set<TKey, TValue>(ConcurrentDictionary<TKey, TValue> values, TKey key, TValue? value)
        where TKey : notnull
        where TValue : struct
    {
        if (value is { } number)
        {
            values[key] = number;
        }
        else
        {
            values.TryRemove(key, out _);
        }
    }
}

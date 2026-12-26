namespace Dishpatch.Shared.Faults;

/// <summary>The faults of all the services. One file can hold them for all, so each service knows every name.</summary>
public static class FaultCatalog
{
    public const string PaymentLatency = "payment.latency";
    public const string PaymentErrors = "payment.errors";
    public const string PaymentDown = "payment.down";
    public const string PaymentInjection = "payment.injection";
    public const string SlowQuery = "db.slow-query";
    public const string PoolLeak = "db.pool-leak";
    public const string CacheDisabled = "cache.disabled";
    public const string MemoryLeak = "memory.leak";
    public const string CpuBurn = "cpu.burn";
    public const string ThreadPoolStarvation = "threadpool.starvation";
    public const string ConsumerIgnoresReadiness = "consumer.ignores-readiness";
    public const string ConsumerNoBackoff = "consumer.no-backoff";
    public const string KitchenPoison = "kitchen.poison";
    public const string KitchenSlow = "kitchen.slow";
    public const string DispatchStuck = "dispatch.stuck";
    public const string SignalRDrop = "signalr.drop";

    private const string Api = "dishpatch-api";
    private const string Payment = "dishpatch-payment-provider";
    private const string Kitchen = "dishpatch-kitchen-worker";
    private const string Dispatch = "dishpatch-dispatch-worker";

    /// <summary>
    /// Where each one lives, and its settings with their defaults: these are also the only settings it takes.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Entry> All = new Dictionary<string, Entry>
    {
        [PaymentLatency] = new(Payment, new() { Share = 1, DelayMs = 8000 }),
        [PaymentErrors] = new(Payment, new() { Share = 1 }),
        [PaymentDown] = new(Payment, new()),
        [PaymentInjection] = new(Payment, new() { Share = 1, Variant = 1 }),
        [SlowQuery] = new(Api, new() { Share = 1, DelayMs = 5000 }),
        [PoolLeak] = new(Api, new() { PerMinute = 30 }),
        [CacheDisabled] = new(Api, new()),
        [MemoryLeak] = new(Api, new() { PerMinute = 60, Service = Api }, [Api, Payment, Kitchen, Dispatch]),
        [CpuBurn] = new(Api, new() { Share = 1, DelayMs = 200 }),
        [ThreadPoolStarvation] = new(Api, new() { Share = 1, DelayMs = 2000 }),
        [ConsumerIgnoresReadiness] = new(Api, new() { Service = Api }, [Api, Kitchen, Dispatch]),
        [ConsumerNoBackoff] = new(Api, new() { Service = Api }, [Api, Kitchen, Dispatch]),
        [KitchenPoison] = new(Kitchen, new() { DishId = Guid.Empty }),
        [KitchenSlow] = new(Kitchen, new() { Share = 1, DelayMs = 20_000 }),
        [DispatchStuck] = new(Dispatch, new()),
        [SignalRDrop] = new(Api, new() { Share = 0.5, PerMinute = 6 }),
    };

    /// <param name="Services">For a fault that can be in more than one service: where its setting "service" can put it.</param>
    internal sealed record Entry(string Service, Fault Defaults, string[]? Services = null);
}

/// <summary>One fault that is switched on. A setting that the fault does not have is null.</summary>
public sealed record Fault
{
    /// <summary>From 0 to 1: which part of the calls (or connections) it hits.</summary>
    public double? Share { get; init; }

    public int? DelayMs { get; init; }

    /// <summary>How fast it grows, or how often it comes: connections, megabytes or rounds in a minute.</summary>
    public int? PerMinute { get; init; }

    /// <summary>The dish that a kitchen cannot cook.</summary>
    public Guid? DishId { get; init; }

    /// <summary>Which of the texts in the provider's code, from 1.</summary>
    public int? Variant { get; init; }

    /// <summary>For a fault that more than one service can have.</summary>
    public string? Service { get; init; }

    /// <summary>The delay grows from nothing to its whole length in this time.</summary>
    public int? RampSeconds { get; init; }

    /// <summary>It comes and goes: on for the first half of each period, off for the second.</summary>
    public int? PeriodSeconds { get; init; }

    /// <returns>What it is after this time; null in the quiet half of a period.</returns>
    internal Fault? After(TimeSpan time)
    {
        if (PeriodSeconds is { } period && time.TotalSeconds % period >= period / 2.0)
        {
            return null;
        }

        return RampSeconds is { } ramp && time.TotalSeconds < ramp
            ? this with { DelayMs = (int)(DelayMs!.Value * time.TotalSeconds / ramp) }
            : this;
    }

    public TimeSpan Delay => TimeSpan.FromMilliseconds(DelayMs ?? 0);

    /// <summary>For the log. Numbers and ids from the configuration, nothing a user typed.</summary>
    public override string ToString() => string.Join(", ", new (string Name, object? Value)[]
    {
        ("share", Share), ("delayMs", DelayMs), ("perMinute", PerMinute), ("dishId", DishId), ("variant", Variant), ("service", Service),
        ("rampSeconds", RampSeconds), ("periodSeconds", PeriodSeconds),
    }.Where(setting => setting.Value is not null).Select(setting => FormattableString.Invariant($"{setting.Name} {setting.Value}")));
}

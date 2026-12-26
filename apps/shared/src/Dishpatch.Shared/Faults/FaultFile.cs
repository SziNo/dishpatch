using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dishpatch.Shared.Faults;

/// <summary>
/// The file: <c>{ "payment.latency": { "enabled": true, "share": 0.5 } }</c>. It is read strictly: a
/// typing error must not look like "the fault is on, and nothing happens".
/// </summary>
internal static class FaultFile
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <returns>The faults that are on in this service.</returns>
    /// <exception cref="FormatException">The file is wrong. The message says where.</exception>
    public static IReadOnlyDictionary<string, Fault> Parse(string text, string service)
    {
        Dictionary<string, Line?>? lines;
        try
        {
            lines = JsonSerializer.Deserialize<Dictionary<string, Line?>>(text, s_json);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"not the expected JSON at {exception.Path ?? "$"}, line {exception.LineNumber + 1}", exception);
        }

        var active = new Dictionary<string, Fault>();
        foreach (var (name, line) in lines ?? [])
        {
            if (!FaultCatalog.All.TryGetValue(name, out var entry))
            {
                throw new FormatException($"there is no fault \"{name}\"");
            }

            // Checked also while it is off, so the later commit that switches it on is only one word.
            var fault = Check(name, line ?? new Line(), entry);
            if (line?.Enabled == true && (fault.Service ?? entry.Service) == service)
            {
                active[name] = fault;
            }
        }

        return active;
    }

    private static Fault Check(string name, Line line, FaultCatalog.Entry entry)
    {
        var defaults = entry.Defaults;
        Takes("share", line.Share is null || defaults.Share is not null);
        Takes("delayMs", line.DelayMs is null || defaults.DelayMs is not null);
        Takes("perMinute", line.PerMinute is null || defaults.PerMinute is not null);
        Takes("dishId", line.DishId is null || defaults.DishId is not null);
        Takes("variant", line.Variant is null || defaults.Variant is not null);
        Takes("service", line.Service is null || defaults.Service is not null);
        Takes("rampSeconds", line.RampSeconds is null || defaults.DelayMs is not null);
        Require(line.Share is null or (> 0 and <= 1), "share must be more than 0 and at most 1");
        // A message is hidden for 30 seconds: a longer wait would be another failure than the one asked for.
        Require(line.DelayMs is null or (>= 1 and <= 25_000), "delayMs must be from 1 to 25000");
        Require(line.PerMinute is null or (>= 1 and <= 6000), "perMinute must be from 1 to 6000");
        Require(line.Variant is null or (>= 1 and <= 4), "variant must be from 1 to 4");
        Require(line.RampSeconds is null or (>= 1 and <= 86_400), "rampSeconds must be from 1 to 86400");
        Require(line.PeriodSeconds is null or (>= 2 and <= 86_400), "periodSeconds must be from 2 to 86400");
        Require(line.Service is null || entry.Services!.Contains(line.Service), "that service cannot have it");
        Require(!line.Enabled || defaults.DishId is null || line.DishId is not null, "dishId is missing");
        return new Fault
        {
            Share = line.Share ?? defaults.Share,
            DelayMs = line.DelayMs ?? defaults.DelayMs,
            PerMinute = line.PerMinute ?? defaults.PerMinute,
            DishId = line.DishId ?? defaults.DishId,
            Variant = line.Variant ?? defaults.Variant,
            Service = line.Service ?? defaults.Service,
            RampSeconds = line.RampSeconds,
            PeriodSeconds = line.PeriodSeconds,
        };

        void Takes(string setting, bool allowed) => Require(allowed, $"it has no setting {setting}");
        void Require(bool condition, string problem)
        {
            if (!condition)
            {
                throw new FormatException($"{name}: {problem}");
            }
        }
    }

    private sealed record Line(
        bool Enabled = false, double? Share = null, int? DelayMs = null, int? PerMinute = null, Guid? DishId = null, string? Service = null,
        int? RampSeconds = null, int? PeriodSeconds = null, int? Variant = null);
}

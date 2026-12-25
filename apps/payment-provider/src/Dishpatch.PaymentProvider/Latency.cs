using Dishpatch.Shared.Settings;

namespace Dishpatch.PaymentProvider;

/// <summary>
/// How long an answer takes. Real services are mostly quick and sometimes slow, so the times follow
/// a log-normal distribution around the median: about one call in a hundred takes 2.5 times as long.
/// </summary>
internal sealed class Latency(int medianMs)
{
    private const double Spread = 0.4;
    private const double LongestFactor = 5;

    public static Latency Read(SettingsReader reader) =>
        new(reader.WholeNumber("DISHPATCH_PAYMENT_LATENCY_MS", 120, 0, 60_000));

    public Task Wait(CancellationToken cancel) => Task.Delay(Next(), cancel);

    internal TimeSpan Next()
    {
#pragma warning disable CA5394 // A simulation, not a secret.
        // Box-Muller: two uniform numbers make one from the normal distribution.
        var normal = Math.Sqrt(-2 * Math.Log(1 - Random.Shared.NextDouble()))
            * Math.Cos(2 * Math.PI * Random.Shared.NextDouble());
#pragma warning restore CA5394
        return TimeSpan.FromMilliseconds(medianMs * Math.Min(Math.Exp(Spread * normal), LongestFactor));
    }
}

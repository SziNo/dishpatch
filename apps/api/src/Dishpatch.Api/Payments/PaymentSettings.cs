using Dishpatch.Shared.Settings;

namespace Dishpatch.Api.Payments;

/// <param name="AttemptTimeout">For one try.</param>
/// <param name="TotalTimeout">For all of them, with the waits between: the customer is waiting too.</param>
/// <param name="BreakTime">How long the open circuit breaker lets no call through.</param>
internal sealed record PaymentSettings(Uri Url, TimeSpan AttemptTimeout, TimeSpan TotalTimeout, int Retries, TimeSpan BreakTime)
{
    public static PaymentSettings Read(SettingsReader reader)
    {
        var url = reader.OptionalHttpUrl("DISHPATCH_PAYMENT_URL");
        reader.Require(url is not null, "DISHPATCH_PAYMENT_URL must be set");
        var attempt = reader.WholeNumber("DISHPATCH_PAYMENT_TIMEOUT_MS", 2000, 50, 30_000);
        var total = reader.WholeNumber("DISHPATCH_PAYMENT_TOTAL_TIMEOUT_MS", 7000, 50, 60_000);
        reader.Require(total >= attempt, "DISHPATCH_PAYMENT_TOTAL_TIMEOUT_MS must not be less than DISHPATCH_PAYMENT_TIMEOUT_MS");
        return new PaymentSettings(
            url ?? new Uri("http://not-set.example.com"),
            TimeSpan.FromMilliseconds(attempt),
            TimeSpan.FromMilliseconds(total),
            reader.WholeNumber("DISHPATCH_PAYMENT_RETRIES", 2, 0, 5),
            TimeSpan.FromSeconds(reader.WholeNumber("DISHPATCH_PAYMENT_BREAK_SECONDS", 15, 1, 300)));
    }
}

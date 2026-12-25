using Dishpatch.Shared.Faults;

namespace Dishpatch.PaymentProvider;

/// <summary>The failures of the provider, on purpose. All of them are off unless the fault file says so.</summary>
internal static class PaymentFaults
{
    public static void UsePaymentFaults(this WebApplication app)
    {
        var faults = app.Services.GetRequiredService<FaultSwitch>();
        if (!faults.Enabled)
        {
            return;
        }

        app.Use(async (context, next) =>
        {
            if (faults.Active(FaultCatalog.PaymentDown) is not null)
            {
                // The connection breaks without an answer. The status is only for our own request log.
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Abort();
                return;
            }

            if (faults.Hits(FaultCatalog.PaymentLatency, out var latency))
            {
                await Task.Delay(latency.Delay, context.RequestAborted).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            if (faults.Hits(FaultCatalog.PaymentErrors, out _))
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return;
            }

            await next(context);
        });
    }
}

using System.Diagnostics.Metrics;
using System.Net;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Polly.CircuitBreaker;

namespace Dishpatch.Api.Payments;

/// <summary>What the dashboards and the alerts see of the payments. The names are a contract.</summary>
internal static class PaymentMetrics
{
    private static readonly Meter s_meter = new("Dishpatch.Payments");

    private static readonly Counter<long> s_attempts = s_meter.CreateCounter<long>(
        "dishpatch.payment.attempts", description: "Single calls to the provider, the retries too, by operation and result");

    private static readonly Counter<long> s_settlements = s_meter.CreateCounter<long>(
        "dishpatch.payment.settlements", description: "Reserved money taken or given back, by action (capture, refund) and result (ok, error)");

    private static readonly Histogram<double> s_duration = s_meter.CreateHistogram(
        "dishpatch.payment.duration",
        unit: "s",
        description: "One payment as the customer waits for it, with its retries, by result",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.2, 0.3, 0.5, 0.75, 1, 2, 3, 5, 7.5, 10] });

    /// <summary>The whole answer to the order: "approved", or the failure's name.</summary>
    public static void Finished(PaymentFailure? failure, TimeSpan duration) =>
        s_duration.Record(duration.TotalSeconds, new KeyValuePair<string, object?>("result", failure is { } reason ? EnumText.Of(reason) : "approved"));

    public static void Settled(SettlementAction action, bool done) =>
        s_settlements.Add(1, new("action", EnumText.Of(action)), new("result", done ? "ok" : "error"));

    /// <summary>0 closed (calls go through), 1 half open (one call tries), 2 open (no call goes out).</summary>
    public static void Watch(CircuitBreakerStateProvider circuit) => s_meter.CreateObservableGauge(
        "dishpatch.payment.circuit",
        () => circuit.CircuitState switch
        {
            CircuitState.Closed => 0,
            CircuitState.HalfOpen => 1,
            _ => 2,
        },
        description: "The circuit breaker of this pod: 0 closed, 1 half open, 2 open");

    /// <summary>The innermost handler: it sees every single call that goes out.</summary>
    internal sealed class AttemptCounter : DelegatingHandler
    {
        private static string Operation(HttpRequestMessage request) => request.RequestUri?.Segments[^1] switch
        {
            "capture" => "capture",
            "refund" => "refund",
            _ => "authorize",
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var result = "error";
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                result = response.StatusCode switch
                {
                    HttpStatusCode.PaymentRequired => "declined",
                    _ => response.IsSuccessStatusCode ? "approved" : "error",
                };
                return response;
            }
            catch (OperationCanceledException)
            {
                result = "timeout";
                throw;
            }
            finally
            {
                s_attempts.Add(1, new("operation", Operation(request)), new("result", result));
            }
        }
    }
}

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Shared.Logging;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Dishpatch.Api.Payments;

/// <summary>The provider's test cards. The app never handles a card number.</summary>
public enum PaymentCard
{
    Valid,
    Declined,
    InsufficientFunds,
}

/// <summary>Either an id or a failure.</summary>
internal sealed record PaymentResult(string? PaymentId, PaymentFailure? Failure);

/// <summary>
/// The call to the payment provider. It always ends with a result within the total timeout: from
/// the outside in, the total timeout, the retries, the circuit breaker, the timeout of one try.
/// </summary>
internal sealed partial class PaymentClient(HttpClient http, ILogger<PaymentClient> logger)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    /// <summary>
    /// A retry is safe because of the idempotency key: the provider takes the same key as the same
    /// payment. After a timeout nobody knows whether the provider said yes; but an authorization only
    /// reserves the money, and one that is never captured expires.
    /// </summary>
    public async Task<PaymentResult> Authorize(Guid orderId, int amountCents, PaymentCard card, CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        var result = await Send(orderId, amountCents, card, cancel);
        PaymentMetrics.Finished(result.Failure, Stopwatch.GetElapsedTime(start));
        return result;
    }

    /// <returns>False when the provider did not say yes; the caller tries again later.</returns>
    public async Task<bool> Settle(Guid orderId, string paymentId, int amountCents, SettlementAction action, CancellationToken cancel)
    {
        var path = $"v1/authorizations/{Uri.EscapeDataString(paymentId)}/{EnumText.Of(action)}";
        try
        {
            using var response = await http.PostAsJsonAsync(path, new { amountCents }, s_json, cancel);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            Refused(logger, orderId, response.StatusCode, await MessageOf(response, cancel));
        }
        catch (Exception exception) when (exception is TimeoutRejectedException or HttpRequestException or BrokenCircuitException)
        {
            Unavailable(logger, orderId, exception.GetType().Name);
        }

        return false;
    }

    private async Task<PaymentResult> Send(Guid orderId, int amountCents, PaymentCard card, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/authorizations")
        {
            Content = JsonContent.Create(new { amountCents, card }, options: s_json),
        };
        request.Headers.Add("Idempotency-Key", orderId.ToString());
        try
        {
            using var response = await http.SendAsync(request, cancel);
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.PaymentRequired)
            {
                var answer = await response.Content.ReadFromJsonAsync<Answer>(s_json, cancel);
                return response.StatusCode == HttpStatusCode.Created
                    ? new PaymentResult(answer?.Id ?? throw new JsonException("The authorization has no id"), null)
                    : new PaymentResult(null, answer?.Code == "insufficient_funds" ? PaymentFailure.InsufficientFunds : PaymentFailure.Declined);
            }

            Refused(logger, orderId, response.StatusCode, await MessageOf(response, cancel));
        }
        catch (TimeoutRejectedException)
        {
            Unavailable(logger, orderId, "timeout");
            return new PaymentResult(null, PaymentFailure.Timeout);
        }
        catch (Exception exception) when (exception is HttpRequestException or BrokenCircuitException or JsonException)
        {
            Unavailable(logger, orderId, exception is BrokenCircuitException ? "the circuit is open" : exception.GetType().Name);
        }

        return new PaymentResult(null, PaymentFailure.Unavailable);
    }

    /// <summary>The provider's own words about its error. For the log only: no customer sees them, and nothing is decided with them.</summary>
    private static async Task<string?> MessageOf(HttpResponseMessage response, CancellationToken cancel)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
            return body.RootElement.ValueKind == JsonValueKind.Object
                && body.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                    ? ExternalText.Clean(message.GetString())
                    : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null; // Empty, a page of a proxy, or a text with broken characters: the status has to be enough.
        }
    }

    private static void Refused(ILogger logger, Guid orderId, HttpStatusCode status, string? externalMessage)
    {
        if (externalMessage is null)
        {
            Unavailable(logger, orderId, $"status {(int)status}");
        }
        else
        {
            Refused(logger, orderId, $"status {(int)status}", externalMessage);
        }
    }

    // externalMessage is a field of its own on purpose, and not a part of the message: its name says that nobody can trust it.
    [LoggerMessage(Level = LogLevel.Warning, Message = "No answer from the payment provider for order {OrderId}: {Reason}")]
    private static partial void Refused(ILogger logger, Guid orderId, string reason, string externalMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No answer from the payment provider for order {OrderId}: {Reason}")]
    private static partial void Unavailable(ILogger logger, Guid orderId, string reason);

    private sealed record Answer(string? Id, string? Code);
}

internal static class PaymentExtensions
{
    public static void AddPayments(this IServiceCollection services, PaymentSettings settings)
    {
        var circuit = new CircuitBreakerStateProvider();
        PaymentMetrics.Watch(circuit);
        services.AddTransient<PaymentMetrics.AttemptCounter>();
        services.AddHttpClient<PaymentClient>(client =>
            {
                client.BaseAddress = new Uri(settings.Url.OriginalString.TrimEnd('/') + "/");
                client.MaxResponseContentBufferSize = 64 * 1024; // its answers are small, and it must not fill our memory
            })
            .AddResilienceHandler("payment", pipeline =>
            {
                // The "Http..." options matter: Polly's general ones do not see a 5xx as a failure.
                pipeline.AddTimeout(settings.TotalTimeout);
                if (settings.Retries > 0)
                {
                    // After a 5xx, a 408, a 429, a timeout or no connection; never after "declined".
                    pipeline.AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = settings.Retries,
                        BackoffType = DelayBackoffType.Exponential,
                        Delay = TimeSpan.FromMilliseconds(200),
                        UseJitter = true,
                    });
                }

                // Opens when half of the calls of the last 20 seconds failed, from 10 calls on.
                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 10,
                    SamplingDuration = TimeSpan.FromSeconds(20),
                    BreakDuration = settings.BreakTime,
                    StateProvider = circuit,
                });
                pipeline.AddTimeout(settings.AttemptTimeout);
            })
            .Services.AddHttpClient<PaymentClient>().AddHttpMessageHandler<PaymentMetrics.AttemptCounter>();
    }
}

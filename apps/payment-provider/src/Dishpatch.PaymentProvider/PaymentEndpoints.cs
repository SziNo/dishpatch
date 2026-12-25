using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Dishpatch.PaymentProvider;

/// <summary>
/// A payment service of a third party, simulated. It remembers nothing: the id of a payment comes from
/// the idempotency key, so the same request always gets the same answer, from every copy.
/// </summary>
internal static class PaymentEndpoints
{
    private const int LargestAmount = 2_000_000_000;

    /// <summary>Test cards. There is no field for a card number, so nobody can send a real one.</summary>
    public enum Card
    {
        Valid,
        Declined,
        InsufficientFunds,
    }

    public sealed record AuthorizationRequest(int AmountCents, Card Card);

    public sealed record AmountRequest(int AmountCents);

    public sealed record Payment(string Id, string Status, int AmountCents);

    public static void MapPayments(this WebApplication app)
    {
        var payments = app.MapGroup("/v1/authorizations");
        payments.MapPost("", Authorize);
        payments.MapPost("/{id}/capture", (string id, AmountRequest request, Latency latency, CancellationToken cancel) =>
            Settle(id, "captured", request, latency, cancel));
        payments.MapPost("/{id}/refund", (string id, AmountRequest request, Latency latency, CancellationToken cancel) =>
            Settle(id, "refunded", request, latency, cancel));
    }

    private static async Task<Results<Created<Payment>, ProblemHttpResult>> Authorize(
        AuthorizationRequest request,
        [FromHeader(Name = "Idempotency-Key")] Guid idempotencyKey,
        Latency latency,
        CancellationToken cancel)
    {
        if (request.AmountCents is < 1 or > LargestAmount)
        {
            return Problem(StatusCodes.Status400BadRequest, "invalid_amount");
        }

        await latency.Wait(cancel);
        return request.Card switch
        {
            Card.Declined => Problem(StatusCodes.Status402PaymentRequired, "declined"),
            Card.InsufficientFunds => Problem(StatusCodes.Status402PaymentRequired, "insufficient_funds"),
            _ => TypedResults.Created((string?)null, new Payment(IdOf(idempotencyKey), "authorized", request.AmountCents)),
        };
    }

    private static async Task<Results<Ok<Payment>, NotFound, ProblemHttpResult>> Settle(
        string id, string status, AmountRequest request, Latency latency, CancellationToken cancel)
    {
        if (!id.StartsWith("pay_", StringComparison.Ordinal) || id.Length != 28 || !id[4..].All(char.IsAsciiHexDigitLower))
        {
            return TypedResults.NotFound();
        }

        if (request.AmountCents is < 1 or > LargestAmount)
        {
            return Problem(StatusCodes.Status400BadRequest, "invalid_amount");
        }

        await latency.Wait(cancel);
        return TypedResults.Ok(new Payment(id, status, request.AmountCents));
    }

    private static string IdOf(Guid idempotencyKey) =>
        "pay_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(idempotencyKey.ToString("N")))[..12]);

    private static ProblemHttpResult Problem(int status, string code) =>
        TypedResults.Problem(statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}

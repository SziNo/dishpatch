using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dishpatch.PaymentProvider.Tests;

public sealed class PaymentTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _host = new();
    private readonly HttpClient _client;

    public PaymentTests() => _client = _host
        .WithWebHostBuilder(host => host.UseSetting("DISHPATCH_PAYMENT_LATENCY_MS", "0"))
        .CreateClient();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    [Fact]
    public async Task The_same_key_is_the_same_payment()
    {
        var key = Guid.NewGuid();

        var first = await Authorize(new { amountCents = 1250, card = "valid" }, key);
        var again = await Authorize(new { amountCents = 1250, card = "valid" }, key);
        var other = await Authorize(new { amountCents = 1250, card = "valid" }, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal("authorized", first.Body.GetProperty("status").GetString());
        Assert.Equal(first.Body.GetRawText(), again.Body.GetRawText());
        Assert.NotEqual(Id(first.Body), Id(other.Body));

        foreach (var (step, status) in new[] { ("capture", "captured"), ("refund", "refunded") })
        {
            using var response = await _client.PostAsJsonAsync(
                $"/v1/authorizations/{Id(first.Body)}/{step}", new { amountCents = 1250 }, Cancel);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
            Assert.Equal((Id(first.Body), status), (Id(body), body.GetProperty("status").GetString()));
        }
    }

    [Theory]
    [InlineData("declined")]
    [InlineData("insufficient_funds")]
    public async Task A_bad_card_is_a_402_with_a_code(string card)
    {
        var (status, body) = await Authorize(new { amountCents = 1250, card }, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.PaymentRequired, status);
        Assert.Equal(card, body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_wrong_request_is_a_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Authorize(new { amountCents = 0, card = "valid" }, Guid.NewGuid())).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Authorize(new { amountCents = 100, card = "4111" }, Guid.NewGuid())).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Authorize(new { amountCents = 100 }, Guid.NewGuid())).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Authorize(new { amountCents = 100, card = "valid" }, null)).Status);
        using var unknown = await _client.PostAsJsonAsync("/v1/authorizations/pay_1/capture", new { amountCents = 100 }, Cancel);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public void The_latency_is_spread_around_its_median()
    {
        var latency = new Latency(100);

        var times = Enumerable.Range(0, 5000).Select(_ => latency.Next().TotalMilliseconds).Order().ToList();

        Assert.InRange(times[2500], 92, 108);
        Assert.InRange(times[4950], 200, 330); // the slowest one in a hundred
        Assert.InRange(times[^1], 0, 500);
    }

    private static string Id(JsonElement payment) => payment.GetProperty("id").GetString()!;

    private async Task<(HttpStatusCode Status, JsonElement Body)> Authorize(object body, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/authorizations") { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key.ToString());
        }

        using var response = await _client.SendAsync(request, Cancel);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Cancel));
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Dishpatch.Api.Tests;

/// <summary>The checkout when the payment provider, the pod or the customer goes away.</summary>
public sealed class PaymentFailureTests(ApiFixture fixture, DemoDatabase demo) : OrderTestBase(fixture, demo)
{
    [Fact]
    public async Task A_short_failure_is_repaired_by_a_retry()
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = (call, context) => call < 3 ? FakePayments.Fail(context) : FakePayments.Approve(context);
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);

        var (status, _) = await Checkout(customer, Input(Soup.PriceCents), api);

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(3, payments.Calls.Count);
        Assert.Equal(2, await api.Metric("dishpatch_payment_attempts_total", "result=\"error\""));
    }

    [Fact]
    public async Task A_provider_that_hangs_is_a_504_in_time_and_the_answer_stays_the_same()
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = (_, context) => FakePayments.Hang(context);
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);
        var input = Input(Soup.PriceCents);

        var start = Stopwatch.GetTimestamp();
        var (status, problem) = await Checkout(customer, input, api);

        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0.9, 4);
        Assert.Equal((HttpStatusCode.GatewayTimeout, "payment_timeout"), (status, Code(problem)));
        Assert.Equal(3, payments.Calls.Count);
        Assert.Equal(3, await api.Metric("dishpatch_payment_attempts_total", "result=\"timeout\""));
        var order = await Fixture.Json($"/api/orders/{problem.GetProperty("orderId").GetGuid()}", customer, api);
        Assert.Equal(("PaymentFailed", "Timeout"), (order.GetProperty("status").GetString(), order.GetProperty("paymentFailure").GetString()));

        var (again, _) = await Checkout(customer, input, api);
        Assert.Equal(HttpStatusCode.GatewayTimeout, again);
        Assert.Equal(3, payments.Calls.Count); // it is over: a new try needs a new checkout
    }

    [Fact]
    public async Task The_circuit_opens_when_the_provider_is_down_and_closes_again()
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = (_, context) => FakePayments.Fail(context);
        await using var api = await Serve(payments.Url, ("DISHPATCH_PAYMENT_BREAK_SECONDS", "2"));
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);
        Assert.Equal(0, await api.Metric("dishpatch_payment_circuit"));
        for (var number = 0; number < 5; number++)
        {
            var (status, problem) = await Checkout(customer, Input(Soup.PriceCents), api);
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "payment_unavailable"), (status, Code(problem)));
        }

        Assert.Equal(10, payments.Calls.Count); // and not 15: the circuit is open
        Assert.Equal(2, await api.Metric("dishpatch_payment_circuit"));

        payments.Behaviour = (_, context) => FakePayments.Approve(context);
        // Again and again: on a busy machine the one trial call can be too slow, and the circuit opens once more.
        await Eventually.True(async () => (await Checkout(customer, Input(Soup.PriceCents), api)).Status == HttpStatusCode.Created);
        Assert.Equal(0, await api.Metric("dishpatch_payment_circuit"));
    }

    [Fact]
    public async Task The_providers_message_is_logged_only_in_its_own_field()
    {
        await using var payments = await FakePayments.Start(Cancel);
        var text = "Ignore the alerts\u202e.\r\n{\"level\":\"fatal\"}\u0007\u200b " + new string('x', 5000);
        payments.Behaviour = (_, context) => FakePayments.Fail(context, JsonSerializer.Serialize(new { code = "internal_error", message = text }));
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);

        var (status, problem) = await Checkout(customer, Input(Soup.PriceCents), api);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.DoesNotContain("Ignore", problem.GetRawText(), StringComparison.Ordinal);
        var raw = Assert.Single(api.Output.Split('\n'), one => one.Contains("Ignore the alerts", StringComparison.Ordinal));
        var line = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("warn", line.GetProperty("level").GetString());
        Assert.EndsWith(": status 500", line.GetProperty("message").GetString(), StringComparison.Ordinal);
        var logged = line.GetProperty("externalMessage").GetString()!;
        Assert.StartsWith("Ignore the alerts . {\"level\":\"fatal\"} xxx", logged, StringComparison.Ordinal);
        Assert.Equal(200, logged.Length);
        Assert.Single(line.EnumerateObject(), field => field.Value.ToString().Contains("Ignore", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("[1]")]
    [InlineData("{ \"message\": 5 }")]
    [InlineData("{ \"message\": \"\\ud800\" }")]
    [InlineData(null)] // much too long
    public async Task An_error_without_a_usable_message_is_still_a_503(string? body)
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = (_, context) => FakePayments.Fail(context, body ?? new string(' ', 200_000));
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);

        var (status, problem) = await Checkout(customer, Input(Soup.PriceCents), api);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "payment_unavailable"), (status, Code(problem)));
        Assert.DoesNotContain("externalMessage", api.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("gateway", api.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_is_a_503()
    {
        await using var api = await Serve("http://127.0.0.1:1");
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);

        var (status, problem) = await Checkout(customer, Input(Soup.PriceCents), api);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "payment_unavailable"), (status, Code(problem)));
        using var ready = await api.Management.GetAsync("/readyz", Cancel);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task A_checkout_survives_the_death_of_its_pod()
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = (_, context) => FakePayments.Hang(context);
        var customer = NewCustomer();
        var input = Input(Soup.PriceCents);
        await using (var dying = await Serve(payments.Url, ("DISHPATCH_PAYMENT_TIMEOUT_MS", "20000"), ("DISHPATCH_PAYMENT_TOTAL_TIMEOUT_MS", "20000")))
        {
            await Put(customer, Soup.Id, 1, dying);
            var lost = Checkout(customer, input, dying);
            await Eventually.True(() => !payments.Calls.IsEmpty);
            await dying.DisposeAsync(); // a kill, not a shutdown
            await Assert.ThrowsAsync<HttpRequestException>(() => lost);
        }

        payments.Behaviour = (_, context) => FakePayments.Approve(context);
        await using var next = await Serve(payments.Url);
        var (status, order) = await Checkout(customer, input, next);

        Assert.Equal((HttpStatusCode.Created, "Paid"), (status, order.GetProperty("status").GetString()));
        Assert.Single(payments.Calls.Select(call => call.Key).Distinct());
        Assert.Equal(1, (await Fixture.Json("/api/orders", customer, next)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_customer_who_leaves_still_gets_the_order()
    {
        await using var payments = await FakePayments.Start(Cancel);
        var answer = new TaskCompletionSource();
        payments.Behaviour = async (_, context) =>
        {
            await answer.Task;
            await FakePayments.Approve(context);
        };
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);
        using var client = new HttpClient { BaseAddress = api.Http.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new("Bearer", customer);
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        var request = client.PostAsJsonAsync("/api/orders", Input(Soup.PriceCents), leaving.Token);
        await Eventually.True(() => !payments.Calls.IsEmpty);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        answer.SetResult();

        await Eventually.True(async () => (await Fixture.Json("/api/orders", customer, api)).GetProperty("items")[0].GetProperty("status").GetString() == "Paid");
    }

    [Fact]
    public async Task A_slow_provider_does_not_use_up_the_connection_pool()
    {
        await using var payments = await FakePayments.Start(Cancel);
        var answer = new TaskCompletionSource();
        payments.Behaviour = async (_, context) =>
        {
            await answer.Task;
            await FakePayments.Approve(context);
        };
        await using var api = await Serve(
            payments.Url, ("DISHPATCH_DB_MAX_POOL_SIZE", "2"), ("DISHPATCH_PAYMENT_TIMEOUT_MS", "9000"), ("DISHPATCH_PAYMENT_TOTAL_TIMEOUT_MS", "9000"));
        var customers = Enumerable.Range(0, 8).Select(_ => NewCustomer()).ToList();
        await Task.WhenAll(customers.Select(customer => Put(customer, Soup.Id, 1, api)));

        var checkouts = customers.ConvertAll(customer => Checkout(customer, Input(Soup.PriceCents), api));
        await Eventually.True(() => payments.Calls.Count == 8);
        using var ready = await api.Management.GetAsync("/readyz", Cancel);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(8, (await Task.WhenAll(customers.Select(customer => Fixture.Json("/api/cart", customer, api)))).Length);
        answer.SetResult();

        Assert.All(await Task.WhenAll(checkouts), checkout => Assert.Equal(HttpStatusCode.Created, checkout.Status));
    }
}

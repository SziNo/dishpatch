using System.Net;
using Dishpatch.Api.Demo;
using Microsoft.AspNetCore.Http.Connections;

namespace Dishpatch.Api.Tests;

/// <summary>The live connection, with two copies of the API and one Valkey.</summary>
public sealed class LiveTests(ApiFixture fixture, DemoDatabase demo) : OrderTestBase(fixture, demo)
{
    [Fact]
    public async Task A_change_on_one_pod_reaches_the_right_people_on_another()
    {
        await using var payments = await FakePayments.Start(Cancel);
        await using var other = await Serve(payments.Url);
        var (customer, stranger) = (NewCustomer(), NewCustomer());
        await using var mine = await Listen(customer);
        await using var theirs = await Listen(stranger);
        await using var staff = await Listen(StaffOf(0));
        await using var otherStaff = await Listen(StaffOf(1));

        var order = await Order(customer, other);

        await Eventually.True(() => mine.Heard(order, "Paid") && staff.Heard(order, "Paid"));
        await Task.Delay(300, Cancel);
        Assert.Empty(theirs.Changes);
        Assert.Empty(otherStaff.Changes);
        Assert.Equal(["orderId", "status"], mine.Changes.First().EnumerateObject().Select(field => field.Name));
        Assert.Equal(1, await other.Metric("dishpatch_live_updates_total", "result=\"ok\""));
        Assert.Equal(1, await other.Metric("dishpatch_live_delay_seconds_count"));
    }

    [Fact]
    public async Task A_pod_that_goes_away_hands_its_clients_over()
    {
        await using var payments = await FakePayments.Start(Cancel);
        await using var first = await Serve(payments.Url);
        await using var second = await Serve(payments.Url);
        await using var proxy = new TestProxy(first, second);
        var customer = NewCustomer();
        await using var one = new LiveClient(proxy.Url, () => customer);
        await using var two = new LiveClient(proxy.Url, () => customer);
        await Task.WhenAll(one.Start(), two.Start());
        await Eventually.True(async () => await Connections(first) == 1 && await Connections(second) == 1);

        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        Assert.Equal(0, await first.Terminate());

        Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 12);
        await Eventually.True(() => one.Ready + two.Ready == 3);
        await Eventually.True(async () => await Connections(second) == 2);
        var order = await Order(customer, second);
        await Eventually.True(() => one.Heard(order, "Paid") && two.Heard(order, "Paid"));
        Assert.DoesNotContain("\"level\":\"error\"", string.Join('\n', first.Output.Split('\n')
            .Where(line => !line.Contains("Dishpatch.Messaging", StringComparison.Ordinal))), StringComparison.Ordinal); // no SQS here
        // An hour of a live connection is not a slow request.
        Assert.Equal(0, await second.Metric("http_server_request_duration_seconds_count", "http_route=\"/api/hubs/live\""));
    }

    [Fact]
    public async Task A_connection_ends_with_its_token_and_comes_back_with_a_new_one()
    {
        var subject = Guid.NewGuid().ToString();
        var asked = 0;
        await using var client = new LiveClient(Fixture.Api.Http.BaseAddress!.ToString(), () =>
            Fixture.Issuer.Token(subject, change: ++asked == 1 ? token => token.Expires = DateTime.UtcNow.AddSeconds(3) : null));
        await client.Start();

        await Eventually.True(() => client.Ready == 2);

        Assert.Equal(2, asked);
        Assert.DoesNotContain("access_token", Fixture.Api.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", Fixture.Api.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_good_token_and_only_websockets()
    {
        var url = Fixture.Api.Http.BaseAddress!.ToString();
        await using var nobody = new LiveClient(url, () => null);
        await using var forged = new LiveClient(url, () => "eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4In0.");
        await using var polling = new LiveClient(url, NewCustomer, HttpTransportType.LongPolling);

        await Assert.ThrowsAnyAsync<Exception>(nobody.Start);
        await Assert.ThrowsAnyAsync<Exception>(forged.Start);
        await Assert.ThrowsAnyAsync<Exception>(polling.Start);

        // A URL ends up in logs and in the browser's history. So the token may be in it only here,
        // where a browser has no other way.
        using var elsewhere = await Fixture.Send("GET", $"/api/me?access_token={NewCustomer()}", token: null);
        Assert.Equal(HttpStatusCode.Unauthorized, elsewhere.StatusCode);
    }

    [Fact]
    public async Task Without_valkey_orders_go_on_and_the_updates_come_back()
    {
        await using var valkey = ApiFixture.CreateValkey();
        await valkey.StartAsync(Cancel);
        await using var payments = await FakePayments.Start(Cancel);
        await using var api = await Serve(payments.Url, ("DISHPATCH_CACHE_PORT", $"{valkey.GetMappedPublicPort(6379)}"));
        var customer = NewCustomer();
        await using var client = new LiveClient(api.Http.BaseAddress!.ToString(), () => customer);
        await client.Start();

        await valkey.PauseAsync(Cancel);
        var silent = await Order(customer, api);
        Assert.Equal(1, await api.Metric("dishpatch_live_updates_total", "result=\"error\""));
        await valkey.UnpauseAsync(Cancel);

        await Eventually.True(
            async () =>
            {
                var order = await Order(customer, api);
                await Task.Delay(300, Cancel);
                return client.Heard(order, "Paid");
            },
            seconds: 30,
            () => api.Output);
        Assert.Contains($"No live update for order {silent}", api.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pod_that_started_before_valkey_gets_its_updates_later()
    {
        await using var valkey = ApiFixture.CreateValkey();
        await valkey.StartAsync(Cancel);
        await valkey.PauseAsync(Cancel);
        await using var payments = await FakePayments.Start(Cancel);
        await using var api = await Serve(payments.Url, ("DISHPATCH_CACHE_PORT", $"{valkey.GetMappedPublicPort(6379)}"));
        var customer = NewCustomer();
        await Order(customer, api);
        await valkey.UnpauseAsync(Cancel);

        await using var client = new LiveClient(api.Http.BaseAddress!.ToString(), () => customer);
        await client.Start();
        await Eventually.True(
            async () =>
            {
                var order = await Order(customer, api);
                await Task.Delay(300, Cancel);
                return client.Heard(order, "Paid");
            },
            seconds: 30,
            () => api.Output);
    }

    private static Task<double> Connections(ServiceProcess api) => api.Metric("signalr_server_active_connections");

    private string StaffOf(int restaurant) =>
        Fixture.Issuer.Token(DemoData.Create().Users.First(user => user.RestaurantId == Open[restaurant].Id).Subject, ["staff"]);

    private async Task<LiveClient> Listen(string token)
    {
        var client = new LiveClient(Fixture.Api.Http.BaseAddress!.ToString(), () => token);
        await client.Start();
        return client;
    }

    private async Task<Guid> Order(string customer, ServiceProcess api)
    {
        await Put(customer, Soup.Id, 1, api);
        var (status, body) = await Checkout(customer, Input(Soup.PriceCents), api);
        Assert.Equal(HttpStatusCode.Created, status);
        return body.GetProperty("id").GetGuid();
    }
}

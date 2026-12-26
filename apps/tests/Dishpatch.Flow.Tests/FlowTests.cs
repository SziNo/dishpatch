using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Http;

namespace Dishpatch.Flow.Tests;

/// <summary>All the services together, as programs of their own.</summary>
public sealed class FlowTests(DemoDatabase demo) : IAsyncLifetime
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";

    private readonly TestQueues _queues = new();
    private readonly IContainer _valkey = new ContainerBuilder(Repository.Image("valkey"))
        .WithPortBinding(6379, assignRandomHostPort: true)
        // Not its log line: Testcontainers misses it now and then, and would wait for it for ever.
        .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(6379, wait => wait.WithTimeout(TimeSpan.FromMinutes(1))))
        .Build();

    private readonly List<IAsyncDisposable> _running = [];
    private TestIssuer _issuer = null!;
    private FakePayments _payments = null!;
    private ServiceProcess _api = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_queues.InitializeAsync().AsTask(), _valkey.StartAsync(Cancel));
        _issuer = await TestIssuer.Start(Cancel);
        _payments = await FakePayments.Start(Cancel);
        // The tests share the database. A payment that the last test left open would be settled by this test's API.
        await demo.Database.Query("dishpatch_api", "UPDATE dishpatch.payment_settlements SET next_try_at = NULL", Cancel);
        _api = await Api();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _running)
        {
            await service.DisposeAsync();
        }

        await _payments.DisposeAsync();
        await _issuer.DisposeAsync();
        await _queues.DisposeAsync();
        await _valkey.DisposeAsync();
    }

    [Fact]
    public async Task An_order_goes_to_the_door_in_one_trace()
    {
        var (kitchen, dispatch) = (await Kitchen(), await Dispatch());
        _payments.SettlementStatus = call => call <= 3 ? Results.StatusCode(500) : Results.Ok();
        var customer = _issuer.Token(Guid.NewGuid().ToString());
        await using var live = new LiveClient(_api.Http.BaseAddress!.ToString(), () => customer);
        await live.Start();
        var (_, order) = await Order(customer: customer);

        await Reaches(customer, order, "Delivered");
        await Eventually.True(() => live.Changes.Count >= 7);
        Assert.Equal(
            ["Accepted", "Delivered", "OnTheWay", "Paid", "PickedUp", "Preparing", "Ready"],
            live.Changes.Select(change => change.GetProperty("status").GetString()).Distinct().Order(StringComparer.Ordinal));

        Assert.Equal(
            ["Placed", "Paid", "Accepted", "Preparing", "Ready", "PickedUp", "OnTheWay", "Delivered"], await Timeline(customer, order));
        await Eventually.True(async () => await _api.Metric("dishpatch_payment_settlements_total", "action=\"capture\",result=\"ok\"") == 1);
        // The first try and its two quick retries failed; the next try came 5 seconds later.
        Assert.Equal(Enumerable.Repeat("capture", 4), _payments.Settlements.Select(call => call.Action));
        Assert.All(_payments.Settlements, call => Assert.StartsWith($"00-{TraceId}-", call.TraceParent, StringComparison.Ordinal));
        Assert.Equal(1, await _api.Metric("dishpatch_order_time_to_status_seconds_count", "status=\"accepted\""));
        // The SLO "messages-fresh" of each consumer stands on this metric.
        foreach (var (service, queue) in new[] { (_api, "queue=\"status\""), (kitchen, "queue=\"kitchen\""), (dispatch, "queue=\"dispatch\"") })
        {
            Assert.InRange(await service.Metric("dishpatch_message_wait_seconds_count", queue), 1, double.MaxValue);
        }

        foreach (var service in new[] { _api, kitchen, dispatch })
        {
            var lines = service.Output.Split('\n').Where(line => line.Contains($"{order}", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(lines);
            Assert.All(lines, line => Assert.Contains($"\"trace_id\":\"{TraceId}\"", line, StringComparison.Ordinal));
        }

        Assert.DoesNotContain("Typed", _api.Output + kitchen.Output + dispatch.Output, StringComparison.Ordinal);
    }

    /// <summary>The other names in alerts/rules.yaml have their value checked in the tests of their service.</summary>
    [Fact]
    public async Task The_alert_rules_find_the_metrics_of_the_queues_the_pool_and_the_connections()
    {
        await using (var live = new LiveClient(_api.Http.BaseAddress!.ToString(), () => _issuer.Token(Guid.NewGuid().ToString())))
        {
            await live.Start();
        }

        await Eventually.True(async () =>
        {
            var metrics = await _api.Management.GetStringAsync("/metrics", Cancel);
            return new[]
            {
                """^db_client_connection_max\{.*db_client_connection_pool_name="dishpatch-api".*\} [1-9]""",
                """^dishpatch_outbox_oldest_age_seconds\{""",
                """^dishpatch_queue_oldest_age_seconds\{.*queue="status".*\} """,
                """^signalr_server_connection_duration_seconds_count\{.*\} 1""",
            }.All(name => Regex.IsMatch(metrics, name, RegexOptions.Multiline));
        });
    }

    [Fact]
    public async Task Staff_say_no_and_the_money_goes_back()
    {
        await Kitchen(speed: 2); // the simulation would wait a minute for the staff
        var row = (await demo.Database.Query(
            "dishpatch_api",
            """
            SELECT u.subject || ' ' || r.id FROM dishpatch.users u JOIN dishpatch.restaurants r ON r.id = u.restaurant_id
            WHERE r.accepting_orders AND 7 = (SELECT count(*) FROM dishpatch.opening_hours h WHERE h.restaurant_id = r.id AND h.opens = h.closes)
            LIMIT 1
            """,
            Cancel))[0].Split(' ');
        var staff = _issuer.Token(row[0], ["staff"]);
        await Get(staff, "/api/board/orders"); // from now on somebody watches the board

        var (customer, order) = await Order(Guid.Parse(row[1]));
        var seen = Assert.Single((await Get(staff, "/api/board/orders")).EnumerateArray().ToList(), o => o.GetProperty("id").GetGuid() == order);
        Assert.Equal("Typed note", seen.GetProperty("note").GetString());
        Assert.DoesNotContain("Typed Street", seen.GetRawText(), StringComparison.Ordinal);
        await Send(staff, HttpMethod.Post, $"/api/board/orders/{order}/reject", null);

        await Reaches(customer, order, "Rejected");
        await Eventually.True(() => _payments.Settlements.Count == 1);
        Assert.Equal("refund", _payments.Settlements.Single().Action);
        Assert.DoesNotContain((await Get(staff, "/api/board/orders")).EnumerateArray(), o => o.GetProperty("id").GetGuid() == order);
    }

    [Fact]
    public async Task A_bad_version_next_to_the_good_one_takes_no_status_messages()
    {
        await Task.WhenAll(Kitchen(), Dispatch());
        var bad = await Api(databaseHost: "no-such-host.invalid");
        await Eventually.True(async () => await bad.Metric("dishpatch_queue_paused", "queue=\"status\"") == 1);

        var orders = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Order()));

        await Task.WhenAll(orders.Select(order => Reaches(order.Customer, order.Order, "Delivered")));
        Assert.DoesNotContain("attempt 1", bad.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_admin_sees_the_orders_and_the_queues_of_workers_that_are_down()
    {
        await Order(); // no kitchen is running
        var admin = _issuer.Token(Guid.NewGuid().ToString(), ["admin"]);
        JsonElement overview = default;

        await Eventually.True(async () =>
        {
            overview = await Get(admin, "/api/admin/overview");
            return overview.GetProperty("queues").EnumerateArray().Any(queue =>
                queue.GetProperty("queue").GetString() == "kitchen" && queue.GetProperty("waiting").GetInt32() == 1);
        });

        Assert.Equal(3, overview.GetProperty("queues").GetArrayLength());
        Assert.All(overview.GetProperty("queues").EnumerateArray(), queue => Assert.Equal(0, queue.GetProperty("deadLetters").GetInt32()));
        var paid = overview.GetProperty("statuses").EnumerateArray().Single(s => s.GetProperty("status").GetString() == "Paid");
        Assert.InRange(paid.GetProperty("orders").GetInt32(), 1, int.MaxValue);
        Assert.Equal(1, await _api.Metric("dishpatch_queue_messages", "queue=\"kitchen\",state=\"visible\""));
    }

    [Fact]
    public async Task Orders_go_on_when_sqs_was_away()
    {
        await Kitchen();
        await _queues.Pause();
        var (customer, order) = await Order();
        Assert.Equal(["Placed", "Paid"], await Timeline(customer, order));
        await Eventually.True(async () => await _api.Metric("dishpatch_outbox_messages") >= 1, seconds: 30);
        using (var ready = await _api.Management.GetAsync("/readyz", Cancel))
        {
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }

        await _queues.Unpause();

        await Reaches(customer, order, "Ready", seconds: 45);
        await Eventually.True(async () => await _api.Metric("dishpatch_outbox_messages") == 0);
    }

    [Fact]
    public async Task Steps_that_come_twice_or_in_the_wrong_order_do_no_harm()
    {
        var (customer, order) = await Order();
        var paid = DateTimeOffset.UtcNow;
        // The clock of the worker that says "preparing" is an hour behind.
        foreach (var (status, second) in new[] { ("ready", 3), ("accepted", 1), ("ready", 3), ("preparing", -3600), ("accepted", 1) })
        {
            await _queues.Send("status", "order.status", new { orderId = order, status, occurredAt = paid.AddSeconds(second) });
        }

        await Eventually.True(async () => (await Timeline(customer, order)).Count == 5);
        await Eventually.True(async () => await _queues.Depth("status") == 0);

        Assert.Equal(["Placed", "Paid", "Accepted", "Preparing", "Ready"], await Timeline(customer, order));
        Assert.Equal("Ready", (await Get(customer, $"/api/orders/{order}")).GetProperty("status").GetString());
        Assert.Equal(1, await _api.Metric("dishpatch_order_status_changes_total", "status=\"ready\""));
    }

    [Fact]
    public async Task A_worker_cannot_say_that_an_order_is_paid()
    {
        var before = await _queues.Depth("status-dlq");
        await _queues.Send("status", "order.status", new { orderId = Guid.NewGuid(), status = "paid", occurredAt = DateTimeOffset.UtcNow });
        await _queues.Send("status", "order.status", new { orderId = Guid.NewGuid(), status = "ready", occurredAt = DateTimeOffset.UtcNow });

        await Eventually.True(async () => await _queues.Depth("status-dlq") == before + 2, seconds: 30);
    }

    [Fact]
    public async Task An_abandoned_order_ends_as_not_paid()
    {
        var customer = _issuer.Token(Guid.NewGuid().ToString());
        var user = (await Get(customer, "/api/me")).GetProperty("id").GetGuid();
        var (old, young) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var (id, minutes) in new[] { (old, 6), (young, 4) })
        {
            await demo.Database.Query(
                "dishpatch_api",
                $"""
                INSERT INTO dishpatch.orders (id, checkout_id, customer_id, restaurant_id, status, total_cents, delivery_address, created_at, updated_at)
                SELECT '{id}', '{id}', '{user}', (SELECT id FROM dishpatch.restaurants LIMIT 1), 'placed', 100, 'x',
                    now() - interval '{minutes} minutes', now() - interval '{minutes} minutes'
                RETURNING id
                """,
                Cancel);
        }

        await Api(); // the clean-up runs at the start, and then every minute

        await Eventually.True(async () => (await Get(customer, $"/api/orders/{old}")).GetProperty("status").GetString() == "PaymentFailed");
        Assert.Equal("Placed", (await Get(customer, $"/api/orders/{young}")).GetProperty("status").GetString());
    }

    private async Task<(string Customer, Guid Order)> Order(Guid? where = null, string? customer = null)
    {
        customer ??= _issuer.Token(Guid.NewGuid().ToString());
        var restaurant = where ?? (await Get(null, "/api/restaurants")).EnumerateArray().First(r => r.GetProperty("open").GetBoolean()).GetProperty("id").GetGuid();
        var dish = (await Get(null, $"/api/restaurants/{restaurant}/menu")).GetProperty("categories")[0].GetProperty("dishes")[0].GetProperty("id").GetGuid();
        var cart = await Send(customer, HttpMethod.Put, $"/api/cart/items/{dish}", new { quantity = 1 });
        var order = await Send(customer, HttpMethod.Post, "/api/orders", new
        {
            checkoutId = Guid.NewGuid(),
            expectedTotalCents = cart.GetProperty("totalCents").GetInt32(),
            deliveryAddress = "Typed Street 1",
            note = "Typed note",
            card = "Valid",
        });
        return (customer, order.GetProperty("id").GetGuid());
    }

    private Task Reaches(string customer, Guid order, string status, int seconds = 20) => Eventually.True(
        async () => (await Get(customer, $"/api/orders/{order}")).GetProperty("status").GetString() == status, seconds, () => _api.Output);

    private async Task<List<string?>> Timeline(string customer, Guid order) =>
        [.. (await Get(customer, $"/api/orders/{order}")).GetProperty("timeline").EnumerateArray().Select(step => step.GetProperty("status").GetString())];

    private Task<JsonElement> Get(string? token, string path) => Send(token, HttpMethod.Get, path, null);

    private async Task<JsonElement> Send(string? token, HttpMethod method, string path, object? body)
    {
        using var client = new HttpClient(new SocketsHttpHandler { ActivityHeadersPropagator = null }) { BaseAddress = _api.Http.BaseAddress };
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, Cancel);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}\n{_api.Output}");
        return response.StatusCode == HttpStatusCode.Accepted ? default : await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    private Task<ServiceProcess> Api(string? databaseHost = null)
    {
        var settings = TestIssuer.Settings(_issuer.Url, demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_api"));
        settings["DISHPATCH_DB_HOST"] = databaseHost ?? settings["DISHPATCH_DB_HOST"];
        settings["DISHPATCH_PAYMENT_URL"] = _payments.Url;
        settings["DISHPATCH_CACHE_PORT"] = $"{_valkey.GetMappedPublicPort(6379)}";
        return Start(Repository.Api, settings, "kitchen", "dispatch", "status");
    }

    private Task<ServiceProcess> Kitchen(int speed = 100)
    {
        var settings = demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_kitchen");
        settings["DISHPATCH_SIMULATION_SPEED"] = $"{speed}";
        return Start(Repository.KitchenWorker, settings, "kitchen", "dispatch", "status");
    }

    private Task<ServiceProcess> Dispatch()
    {
        var settings = demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_dispatch");
        settings["DISHPATCH_SIMULATION_SPEED"] = "100";
        return Start(Repository.DispatchWorker, settings, "dispatch", "status");
    }

    private async Task<ServiceProcess> Start(string program, Dictionary<string, string> settings, params string[] queueNames)
    {
        foreach (var (name, value) in _queues.Settings(queueNames))
        {
            settings[name] = value;
        }

        var service = await ServiceProcess.Serve(program, settings, Cancel);
        _running.Add(service);
        return service;
    }
}

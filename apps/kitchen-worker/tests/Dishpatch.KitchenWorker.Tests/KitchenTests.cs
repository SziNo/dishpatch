using System.Collections.Concurrent;
using System.Net;

namespace Dishpatch.KitchenWorker.Tests;

/// <summary>The real program, with PostgreSQL and the SQS emulator. The simulation runs 100 times faster.</summary>
public sealed class KitchenTests(DemoDatabase demo) : IAsyncLifetime
{
    private readonly TestQueues _queues = new();
    private readonly ConcurrentBag<ServiceProcess> _workers = [];
    private const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => _queues.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.DisposeAsync();
        }

        await _queues.DisposeAsync();
    }

    [Fact]
    public async Task A_paid_order_is_cooked_once_and_stays_in_its_trace()
    {
        var worker = await Serve();
        var order = Guid.NewGuid();

        for (var copy = 0; copy < 3; copy++)
        {
            await _queues.Send("kitchen", "order.paid", Paid(order), $"00-{TraceId}-00f067aa0ba902b7-01");
        }

        var steps = await _queues.Receive("status", Of(order), 3);
        var ready = Assert.Single(await _queues.Receive("dispatch", Of(order), 1));
        Assert.Equal(
            ["accepted", "preparing", "ready"],
            steps.Select(step => step.Body.GetProperty("status").GetString()).Order());
        Assert.All(steps.Append(ready), message => Assert.StartsWith($"00-{TraceId}-", message.TraceParent, StringComparison.Ordinal));
        Assert.Equal("order.ready", ready.Type);
        await Eventually.True(async () => await worker.Metric("dishpatch_messages_processed_total", "result=\"ok\"") == 3);
        Assert.Equal(["ready", "4"], [
            .. await Sql($"SELECT status FROM kitchen.tickets WHERE order_id = '{order}'"),
            .. await Sql($"SELECT count(*) FROM kitchen.outbox_messages WHERE payload->>'orderId' = '{order}'")]);
        Assert.Contains($"\"trace_id\":\"{TraceId}\"", worker.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Staff_decide_about_an_order_and_a_late_decision_changes_nothing()
    {
        await Serve(speed: 2, retrySeconds: 1); // the simulation would wait a minute for the staff
        var (cooked, refused) = (Guid.NewGuid(), Guid.NewGuid());

        // The commands are there before the orders: they fail first, and come back. Without a wait between the tries
        // all five could be over before the order is there.
        await Command(cooked, "accept");
        await Command(refused, "reject");
        await Task.Delay(1500, Cancel);
        await _queues.Send("kitchen", "order.paid", Paid(cooked, staffed: true));
        await _queues.Send("kitchen", "order.paid", Paid(refused, staffed: true));

        await Is(cooked, "preparing");
        await Is(refused, "rejected");
        await Command(refused, "accept");
        await Command(cooked, "reject");
        await Command(cooked, "ready");
        await Command(cooked, "ready");
        await Is(cooked, "ready");
        await Eventually.True(async () => await _queues.Depth("kitchen") == 0);
        await Is(refused, "rejected");
        Assert.Equal(["4", "1"], [
            .. await Sql($"SELECT count(*) FROM kitchen.outbox_messages WHERE payload->>'orderId' = '{cooked}'"),
            .. await Sql($"SELECT count(*) FROM kitchen.outbox_messages WHERE payload->>'orderId' = '{refused}'")]);

        Task Command(Guid order, string action) => _queues.Send("kitchen", "kitchen.command", new { orderId = order, action });
        Task Is(Guid order, string status) => Eventually.True(async () =>
            (await Sql($"SELECT status FROM kitchen.tickets WHERE order_id = '{order}'")).SequenceEqual([status]));
    }

    [Fact]
    public async Task Orders_go_on_when_the_staff_forget_them()
    {
        await Serve(speed: 100);
        var order = Guid.NewGuid();
        await _queues.Send("kitchen", "order.paid", Paid(order, staffed: true));

        await _queues.Receive("dispatch", Of(order), 1);
    }

    [Fact]
    public async Task The_wait_for_the_staff_is_a_setting()
    {
        await Serve(speed: 2, staffWait: 0); // with the default it would be a minute for each step
        var order = Guid.NewGuid();
        await _queues.Send("kitchen", "order.paid", Paid(order, staffed: true));

        await _queues.Receive("dispatch", Of(order), 1, seconds: 40);
    }

    [Fact]
    public async Task A_poisoned_dish_ends_in_the_dead_letters_and_a_slow_kitchen_only_waits()
    {
        using var faults = new FaultFolder();
        var worker = await Serve(faults: faults);
        var (poison, bad, good, late) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await faults.Switch(worker, "kitchen.poison", $", \"dishId\": \"{poison}\"");
        await _queues.Send("kitchen", "order.paid", Paid(bad, dish: poison));
        await _queues.Send("kitchen", "order.paid", Paid(good));

        await _queues.Receive("dispatch", Of(good), 1);
        await Eventually.True(async () => await _queues.Depth("kitchen-dlq") == 1);
        Assert.Empty(await Sql($"SELECT status FROM kitchen.tickets WHERE order_id = '{bad}'"));

        await faults.Switch(worker, "kitchen.slow", ", \"delayMs\": 3000");
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        await _queues.Send("kitchen", "order.paid", Paid(late));
        await _queues.Receive("dispatch", Of(late), 1);
        Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds, 2.9, 25);
    }

    /// <summary>
    /// A lock on the table: the worker is ready, because the database answers, but no message can be
    /// handled. PostgreSQL ends each try after a second.
    /// </summary>
    [Fact]
    public async Task A_message_waits_for_a_dependency_without_using_up_its_tries()
    {
        using var faults = new FaultFolder();
        var worker = await Serve(faults: faults, lockTimeout: true);
        var (patient, given) = (Guid.NewGuid(), Guid.NewGuid());
        await Eventually.True(async () => (await worker.Management.GetAsync("/readyz", Cancel)).IsSuccessStatusCode);
        await using (await demo.Database.Lock("kitchen.tickets", Cancel))
        {
            await _queues.Send("kitchen", "order.paid", Paid(patient));
            await Eventually.True(async () => await worker.Metric("dishpatch_messages_processed_total", "result=\"postponed\"") >= 7);
            Assert.Equal(1, await worker.Metric("dishpatch_queue_paused", "queue=\"kitchen\""));
            Assert.Equal(0, await _queues.Depth("kitchen-dlq"));

            // It takes nothing new meanwhile.
            await _queues.Send("kitchen", "order.paid", Paid(given));
            await Task.Delay(TimeSpan.FromSeconds(7), Cancel); // a receive that was already running ends
            await _queues.Send("kitchen", "order.paid", Paid(Guid.NewGuid()));
            await Task.Delay(TimeSpan.FromSeconds(2), Cancel);
            Assert.InRange(await _queues.Depth("kitchen"), 1, 2);
        }

        await _queues.Receive("dispatch", Of(patient), 1);
        await Eventually.True(async () => await worker.Metric("dishpatch_queue_paused", "queue=\"kitchen\"") == 0);
        Assert.Equal(0, await _queues.Depth("kitchen-dlq"));
        Assert.DoesNotContain("\"attempt\":1", worker.Output, StringComparison.Ordinal);

        // The fault brings the old mistake back: five quick tries, and a good message is a dead letter.
        await faults.Switch(worker, "consumer.no-backoff", """, "service": "dishpatch-kitchen-worker" """);
        await using (await demo.Database.Lock("kitchen.tickets", Cancel))
        {
            await _queues.Send("kitchen", "order.paid", Paid(Guid.NewGuid()));
            await Eventually.True(async () => await _queues.Depth("kitchen-dlq") == 1);
        }
    }

    [Fact]
    public async Task A_message_is_not_kept_for_ever_and_a_stop_gives_it_back()
    {
        await _queues.HideFor("kitchen", 120);
        var first = await Serve(lockTimeout: true, holdSeconds: 3);
        var order = Guid.NewGuid();
        ServiceProcess second;
        await using (await demo.Database.Lock("kitchen.tickets", Cancel))
        {
            await _queues.Send("kitchen", "order.paid", Paid(order));
            await Eventually.True(() => first.Output.Contains("\"attempt\":1", StringComparison.Ordinal));
            await first.Terminate();

            second = await Serve(lockTimeout: true);
            await Eventually.True(async () => await second.Metric("dishpatch_messages_processed_total", "result=\"postponed\"") >= 1);
            Assert.Equal(0, await second.Terminate());
        }

        await Serve(); // the message would be hidden for 120 seconds if the last one had not given it back
        await _queues.Receive("dispatch", Of(order), 1, seconds: 30);
    }

    [Fact]
    public async Task A_stopping_worker_does_not_take_back_what_it_gives_back()
    {
        var order = Guid.NewGuid();
        var tries = new List<int>();
        await using (await demo.Database.Lock("kitchen.tickets", Cancel))
        {
            await _queues.Send("kitchen", "order.paid", Paid(order));
            for (var stop = 1; stop <= 3; stop++)
            {
                await using var queue = await OpenReceives.Start(_queues.Url("kitchen"), Cancel);
                var worker = await Serve(lockTimeout: true, kitchenUrl: queue.Url);
                await Eventually.True(async () => await worker.Metric("dishpatch_messages_processed_total", "result=\"postponed\"") >= 1);
                Assert.Equal(1, queue.Open); // the other receiver is asking

                queue.Stopping();
                Assert.Equal(0, await worker.Terminate());
                tries.Add(queue.HandedOut);
            }
        }

        // Each stop costs one of the five tries, not two: a good order survives three of them.
        await Serve();
        await Eventually.True(async () => await _queues.Depth("kitchen-dlq") + (await Sql($"SELECT order_id::text FROM kitchen.tickets WHERE order_id = '{order}'")).Count == 1);
        Assert.Equal("tries 1, 1, 1; dead letters 0", $"tries {string.Join(", ", tries)}; dead letters {await _queues.Depth("kitchen-dlq")}");
        await _queues.Receive("dispatch", Of(order), 1);
    }

    [Fact]
    public async Task Three_workers_never_do_a_step_twice()
    {
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Serve(speed: 1000)));
        var orders = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToHashSet();
        await Task.WhenAll(orders.Select(order => _queues.Send("kitchen", "order.paid", Paid(order))));

        var list = string.Join(',', orders.Select(order => $"'{order}'"));
        await Eventually.True(async () => (await Sql($"SELECT count(*) FROM kitchen.tickets WHERE status = 'ready' AND order_id IN ({list})"))[0] == "60");
        Assert.Equal(["240"], await Sql($"SELECT count(*) FROM kitchen.outbox_messages WHERE payload->>'orderId' IN ({list})"));
    }

    [Fact]
    public async Task Two_workers_share_the_work_and_one_may_die()
    {
        await _queues.HideFor("kitchen", 3);
        var first = await Serve(speed: 20);
        var second = await Serve(speed: 20);
        var orders = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToHashSet();
        await Task.WhenAll(orders.Select(order => _queues.Send("kitchen", "order.paid", Paid(order))));
        await Eventually.True(async () => await Count("status = 'preparing'") > 0);

        await first.DisposeAsync(); // a kill, not a shutdown

        // A message in the hand of the dead worker comes back after 3 seconds.
        await Eventually.True(async () => await Count("status = 'ready'") == orders.Count, seconds: 30, () => second.Output);
        Assert.Equal([$"{orders.Count * 4}"], await Sql(
            $"SELECT count(*) FROM kitchen.outbox_messages WHERE payload->>'orderId' IN ({List()})"));

        string List() => string.Join(',', orders.Select(order => $"'{order}'"));
        async Task<int> Count(string condition) =>
            int.Parse(Assert.Single(await Sql($"SELECT count(*) FROM kitchen.tickets WHERE {condition} AND order_id IN ({List()})")), null);
    }

    [Fact]
    public async Task A_worker_that_stops_takes_no_message_with_it()
    {
        await _queues.HideFor("kitchen", 120);
        var old = await Serve();
        await Eventually.True(async () => (await old.Management.GetAsync("/readyz", Cancel)).IsSuccessStatusCode);
        var stopped = old.Terminate();
        await Task.Delay(500, Cancel); // SIGTERM has arrived, and the last receive still waits for a message
        var order = Guid.NewGuid();
        await _queues.Send("kitchen", "order.paid", Paid(order));
        Assert.Equal(0, await stopped);

        var next = await Serve();

        // A lost message would come back only after 120 seconds.
        await _queues.Receive("status", Of(order), 3, seconds: 60);
    }

    [Fact]
    public async Task A_bad_message_ends_in_the_dead_letter_queue_and_the_others_go_on()
    {
        var worker = await Serve();
        var before = await _queues.Depth("kitchen-dlq");
        await _queues.Send("kitchen", "order.paid", "{\"orderId\":\"not an id\"}");
        await _queues.Send("kitchen", "typed.by.nobody", "{}");
        var order = Guid.NewGuid();
        await _queues.Send("kitchen", "order.paid", Paid(order));

        await _queues.Receive("status", Of(order), 3);
        await Eventually.True(async () => await _queues.Depth("kitchen-dlq") == before + 2, seconds: 30);
        await Eventually.True(async () => await worker.Metric("dishpatch_queue_messages", "queue=\"kitchen-dlq\"") >= 2);
        Assert.Equal(5, await worker.Metric("dishpatch_messages_processed_total", "result=\"error\",type=\"order.paid\""));
        Assert.Contains("\"attempt\":5", worker.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_worker_without_its_queue_is_alive_but_not_ready()
    {
        var worker = await Serve(kitchenUrl: _queues.Url("no-such-queue"));

        using var alive = await worker.Management.GetAsync("/healthz", Cancel);
        using var ready = await worker.Management.GetAsync("/readyz", Cancel);

        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Contains("\"database\":\"Healthy\"", await ready.Content.ReadAsStringAsync(Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_is_ready_has_no_public_port_and_stops_cleanly()
    {
        var worker = await Serve();
        await Eventually.True(async () =>
        {
            using var ready = await worker.Management.GetAsync("/readyz", Cancel);
            return ready.StatusCode == HttpStatusCode.OK;
        });
        await Assert.ThrowsAsync<HttpRequestException>(() => worker.Http.GetAsync("/", Cancel));

        // Only from here on: on a busy machine the first look at the database may take too long, and it is right to say so.
        var start = worker.Output.Length;
        Assert.Equal(0, await worker.Terminate());
        Assert.True(!worker.Output[start..].Contains("\"level\":\"error\"", StringComparison.Ordinal), worker.Output);
    }

    private static object Paid(Guid order, bool staffed = false, Guid? dish = null) => new
    {
        orderId = order,
        restaurantId = Guid.NewGuid(),
        preparationSeconds = 30,
        staffed,
        lines = new[] { new { dishId = dish ?? Guid.NewGuid(), quantity = 1 } },
    };

    private static Func<System.Text.Json.JsonElement, bool> Of(Guid order) => body => body.GetProperty("orderId").GetGuid() == order;

    private Task<List<string>> Sql(string sql) => demo.Database.Query("dishpatch_kitchen", sql, Cancel);

    private async Task<ServiceProcess> Serve(int speed = 100, string? kitchenUrl = null, int? staffWait = null, FaultFolder? faults = null, int retrySeconds = 0, bool lockTimeout = false, int? holdSeconds = null)
    {
        var settings = demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_kitchen");
        foreach (var (name, value) in _queues.Settings("kitchen", "dispatch", "status"))
        {
            settings[name] = value;
        }

        settings["DISHPATCH_QUEUE_RETRY_SECONDS"] = $"{retrySeconds}";
        settings["DISHPATCH_QUEUE_HOLD_SECONDS"] = $"{holdSeconds}";
        if (lockTimeout)
        {
            settings["PGOPTIONS"] = "-c lock_timeout=1000"; // read by Npgsql itself
        }

        settings["DISHPATCH_SIMULATION_SPEED"] = $"{speed}";
        foreach (var (name, value) in faults?.Settings ?? [])
        {
            settings[name] = value;
        }

        settings["DISHPATCH_STAFF_WAIT_SECONDS"] = $"{staffWait}";
        settings["DISHPATCH_QUEUE_KITCHEN_URL"] = kitchenUrl ?? _queues.Url("kitchen");
        var worker = await ServiceProcess.Serve(Repository.KitchenWorker, settings, Cancel);
        _workers.Add(worker);
        return worker;
    }
}

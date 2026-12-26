namespace Dishpatch.DispatchWorker.Tests;

/// <summary>The real program. What it shares with the kitchen (retries, dead letters, the stop) is tested there.</summary>
public sealed class DispatchTests(DemoDatabase demo) : IAsyncLifetime
{
    private readonly TestQueues _queues = new();
    private readonly List<ServiceProcess> _workers = [];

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
    public async Task A_ready_order_is_delivered_once()
    {
        await Serve(speed: 100);
        var order = Guid.NewGuid();

        await _queues.Send("dispatch", "order.ready", new { orderId = order });
        await _queues.Send("dispatch", "order.ready", new { orderId = order });

        var steps = await _queues.Receive("status", body => body.GetProperty("orderId").GetGuid() == order, 3);
        Assert.Equal(["delivered", "on_the_way", "picked_up"], steps.Select(step => step.Body.GetProperty("status").GetString()).Order());
        Assert.Equal(["delivered"], await Sql($"SELECT status FROM dispatch.deliveries WHERE order_id = '{order}'"));
        await Eventually.True(async () => await _queues.Depth("dispatch") == 0);
        Assert.Equal(["3"], await Sql($"SELECT count(*) FROM dispatch.outbox_messages WHERE payload->>'orderId' = '{order}'"));
    }

    [Fact]
    public async Task Stuck_couriers_never_arrive_until_the_fault_is_over()
    {
        using var faults = new FaultFolder();
        var worker = await Serve(speed: 100, faults);
        await faults.Switch(worker, "dispatch.stuck");
        var order = Guid.NewGuid();
        await _queues.Send("dispatch", "order.ready", new { orderId = order });

        await Eventually.True(async () => await Status() == "on_the_way");
        await Task.Delay(6000, TestContext.Current.CancellationToken);
        Assert.Equal("on_the_way", await Status());

        await faults.Off(worker, "dispatch.stuck");
        await Eventually.True(async () => await Status() == "delivered");

        async Task<string?> Status() => (await Sql($"SELECT status FROM dispatch.deliveries WHERE order_id = '{order}'")).SingleOrDefault();
    }

    [Fact]
    public async Task A_worker_that_is_not_ready_leaves_the_messages_to_others()
    {
        using var faults = new FaultFolder();
        await using var database = new TestProxy(new Uri($"http://{demo.Database.Host}:{demo.Database.Port}"));
        var worker = await Serve(speed: 100, faults, database.Port);
        await Eventually.True(async () => await Ready(worker));

        await database.Cut();
        await Eventually.True(() => worker.Output.Contains("no messages are taken", StringComparison.Ordinal));
        await Task.Delay(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken); // a receive that was already running ends
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await _queues.Send("dispatch", "order.ready", new { orderId = first });
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Equal(1, await _queues.Depth("dispatch"));
        Assert.Equal(1, await worker.Metric("dishpatch_queue_paused", "queue=\"dispatch\""));
        Assert.DoesNotContain("attempt 1", worker.Output, StringComparison.Ordinal);

        database.Mend();
        await _queues.Receive("status", body => body.GetProperty("orderId").GetGuid() == first, 3);
        Assert.Equal(0, await worker.Metric("dishpatch_queue_paused", "queue=\"dispatch\""));

        // The fault brings the old mistake back: the message is taken, and lost for a time.
        await faults.Switch(worker, "consumer.ignores-readiness", """, "service": "dishpatch-dispatch-worker" """);
        await database.Cut();
        await _queues.Send("dispatch", "order.ready", new { orderId = second });
        await Eventually.True(() => worker.Output.Contains("attempt 1", StringComparison.Ordinal));
        Assert.False(await Ready(worker));

        static async Task<bool> Ready(ServiceProcess worker)
        {
            using var answer = await worker.Management.GetAsync("/readyz", TestContext.Current.CancellationToken);
            return answer.IsSuccessStatusCode;
        }
    }

    [Fact]
    public async Task Every_courier_gets_an_order_before_one_gets_two()
    {
        await Serve(speed: 1);
        await Serve(speed: 1);
        var orders = Enumerable.Range(0, 16).Select(_ => Guid.NewGuid()).ToList(); // the demo data has 8 couriers
        var list = string.Join(',', orders.Select(order => $"'{order}'"));

        await Task.WhenAll(orders.Select(order => _queues.Send("dispatch", "order.ready", new { orderId = order })));

        await Eventually.True(async () => (await Sql($"SELECT count(*) FROM dispatch.deliveries WHERE order_id IN ({list})"))[0] == "16");
        Assert.Equal(
            Enumerable.Repeat("2", 8), await Sql($"SELECT count(*) FROM dispatch.deliveries WHERE order_id IN ({list}) GROUP BY courier_id"));
    }

    private Task<List<string>> Sql(string sql) => demo.Database.Query("dishpatch_dispatch", sql, TestContext.Current.CancellationToken);

    private async Task<ServiceProcess> Serve(int speed, FaultFolder? faults = null, int? databasePort = null)
    {
        var settings = demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_dispatch");
        foreach (var (name, value) in _queues.Settings("dispatch", "status"))
        {
            settings[name] = value;
        }

        foreach (var (name, value) in faults?.Settings ?? [])
        {
            settings[name] = value;
        }

        if (databasePort is not null)
        {
            settings["DISHPATCH_DB_HOST"] = "127.0.0.1";
            settings["DISHPATCH_DB_PORT"] = $"{databasePort}";
        }

        settings["DISHPATCH_SIMULATION_SPEED"] = $"{speed}";
        var worker = await ServiceProcess.Serve(Repository.DispatchWorker, settings, TestContext.Current.CancellationToken);
        _workers.Add(worker);
        return worker;
    }
}

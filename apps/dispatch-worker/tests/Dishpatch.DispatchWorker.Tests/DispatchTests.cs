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

    private async Task Serve(int speed)
    {
        var settings = demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_dispatch");
        foreach (var (name, value) in _queues.Settings("dispatch", "status"))
        {
            settings[name] = value;
        }

        settings["DISHPATCH_SIMULATION_SPEED"] = $"{speed}";
        _workers.Add(await ServiceProcess.Serve(Repository.DispatchWorker, settings, TestContext.Current.CancellationToken));
    }
}

using System.Diagnostics;
using System.Net;
using System.Text;

namespace Dishpatch.Api.Tests;

/// <summary>Each fault of the API: it does what its name says, and it goes away again.</summary>
public sealed class FaultTests(ApiFixture fixture, DemoDatabase demo) : OrderTestBase(fixture, demo), IDisposable
{
    private readonly FaultFolder _faults = new();

    public void Dispose() => _faults.Dispose();

    [Fact]
    public async Task Slow_queries_a_bypassed_cache_and_busy_threads()
    {
        await using var api = await Serve();
        var menu = $"/api/restaurants/{Open[0].Id}/menu";
        await Fixture.Json(menu, api: api);
        await Fixture.Json(menu, api: api);
        var (hits, misses) = (await Hits(), await Misses());
        Assert.NotEqual(0, hits);

        await _faults.Switch(api, "cache.disabled");
        await Fixture.Json(menu, api: api);
        // /metrics may repeat its last answer for a short time, so the first look can be too early.
        await Eventually.True(async () => await Misses() == misses + 1);
        Assert.Equal(hits, await Hits());

        await _faults.Switch(api, "db.slow-query", """, "delayMs": 900""");
        Assert.InRange(await Seconds(api, "/api/restaurants"), 0.85, 10);
        Assert.InRange(await Seconds(api, "/api/version"), 0, 0.8);

        await _faults.Switch(api, "cpu.burn", """, "delayMs": 3000""");
        var used = await Cpu();
        Assert.InRange(await Seconds(api, "/api/version"), 2.9, 20);
        Assert.InRange(await Cpu() - used, 1, 20); // less than 3: a busy machine shares its processors

        // Each request keeps a thread. Measured with 2, 4 and 16 processors: 43 to 64 threads, and 7 to 15 if they only waited.
        await _faults.Switch(api, "threadpool.starvation", """, "delayMs": 3000""");
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => Seconds(api, "/api/version"))), took => Assert.InRange(took, 2.9, 60));
        Assert.InRange(await api.Metric("dotnet_thread_pool_thread_count"), 25, 200);

        await _faults.Off(api, "threadpool.starvation");
        Assert.InRange(await Seconds(api, "/api/version"), 0, 0.8);

        Task<double> Hits() => api.Metric("dishpatch_cache_operations_total", "result=\"hit\"");
        Task<double> Misses() => api.Metric("dishpatch_cache_operations_total", "result=\"miss\"");
        async Task<double> Cpu() => await api.Metric("dotnet_process_cpu_time_seconds_total", "cpu_mode=\"user\"");
    }

    /// <summary>What an AI reads must not say that the slowness is made: neither the traces nor the logs of a failed try.</summary>
    [Fact]
    public async Task A_slow_query_does_not_say_that_it_sleeps()
    {
        using var collector = new HttpListener();
        var url = $"http://127.0.0.1:{ServiceProcess.FreePort()}/";
        collector.Prefixes.Add(url);
        collector.Start();
        var received = new StringBuilder();
        var receiving = Receive();

        await using (var api = await Serve(("OTEL_EXPORTER_OTLP_ENDPOINT", url), ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"), ("DISHPATCH_DB_MAX_POOL_SIZE", "1")))
        {
            await _faults.Switch(api, "db.slow-query", """, "delayMs": 8000""");
            var answers = await Task.WhenAll(Status(api.Http, "/api/restaurants"), Status(api.Http, "/api/restaurants"));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.InternalServerError], answers.Order()); // one connection for two
            Assert.Equal(0, await api.Terminate()); // sends the last spans
            Assert.Contains("NpgsqlException", api.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("pg_sleep", api.Output, StringComparison.Ordinal);
            Assert.DoesNotContain(api.Output.Split('\n'), line =>
                line.Contains("Fault", StringComparison.Ordinal) && !line.Contains("\"logger\":\"Dishpatch.Shared.Faults.FaultSwitch\"", StringComparison.Ordinal));
        }

        collector.Stop();
        await receiving;
        Assert.Contains("ORDER BY r.name, r.id, h.id", received.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("pg_sleep", received.ToString(), StringComparison.Ordinal);

        async Task Receive()
        {
            try
            {
                while (true)
                {
                    var call = await collector.GetContextAsync();
                    using var body = new StreamReader(call.Request.InputStream, Encoding.Latin1);
                    received.Append(await body.ReadToEndAsync(Cancel));
                    call.Response.Close();
                }
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
            {
                // Stopped.
            }
        }
    }

    [Fact]
    public async Task A_leaking_pool_runs_dry_and_comes_back()
    {
        await using var api = await Serve(("DISHPATCH_DB_MAX_POOL_SIZE", "5"));

        await _faults.Switch(api, "db.pool-leak", """, "perMinute": 600""");
        await Eventually.True(async () => await Status(api.Management, "/readyz") == HttpStatusCode.ServiceUnavailable);
        Assert.Equal(HttpStatusCode.InternalServerError, await Status(api.Http, "/api/restaurants"));
        Assert.Equal(HttpStatusCode.OK, await Status(api.Management, "/healthz"));

        await _faults.Off(api, "db.pool-leak");
        await Eventually.True(async () => await Status(api.Management, "/readyz") == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, await Status(api.Http, "/api/restaurants"));
    }

    [Fact]
    public async Task Memory_grows_and_live_connections_are_cut()
    {
        await using var api = await Serve();
        await using var client = new LiveClient(api.Http.BaseAddress!.ToString(), NewCustomer);
        await client.Start();
        await Eventually.True(() => client.Ready == 1);
        var before = await Memory();

        await _faults.Switch(api, "memory.leak", """, "perMinute": 6000""");
        await Eventually.True(async () => await Memory() > before + 100_000_000);

        await _faults.Switch(api, "signalr.drop", """, "share": 1, "perMinute": 120""");
        await Eventually.True(() => client.Ready >= 3);

        Task<double> Memory() => api.Metric("dotnet_process_memory_working_set_bytes");
    }

    private Task<ServiceProcess> Serve(params (string Name, string Value)[] changes) =>
        Serve("http://127.0.0.1:1", [.. _faults.Settings.Select(setting => (setting.Key, setting.Value)), .. changes]);

    private static async Task<HttpStatusCode> Status(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Cancel);
        return response.StatusCode;
    }

    private static async Task<double> Seconds(ServiceProcess api, string path)
    {
        var start = Stopwatch.GetTimestamp();
        Assert.Equal(HttpStatusCode.OK, await Status(api.Http, path));
        return Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
}

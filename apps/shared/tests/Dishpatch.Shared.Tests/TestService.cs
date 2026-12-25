using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using static Dishpatch.Shared.Management.ManagementPort;

namespace Dishpatch.Shared.Tests;

/// <summary>
/// A small service with the real defaults, on real Kestrel ports. It has the routes a real service
/// must not have: one that throws, one that is slow.
/// </summary>
internal sealed class TestService : IAsyncDisposable
{
    private readonly WebApplication _app;

    private TestService(WebApplication app, int httpPort, int managementPort)
    {
        _app = app;
        HttpPort = httpPort;
        ManagementPort = managementPort;
        Http = Client(httpPort);
        Management = Client(managementPort);
    }

    public int HttpPort { get; }

    public int ManagementPort { get; }

    public HttpClient Http { get; }

    public HttpClient Management { get; }

    /// <summary>Set when a request has reached /api/slow.</summary>
    public TaskCompletionSource SlowStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What the "dependency" health check answers.</summary>
    public HealthStatus Dependency { get; set; } = HealthStatus.Healthy;

    public static async Task<TestService> Start(params string[] settings)
    {
        var ports = FreePort.Take(2);
        var builder = WebApplication.CreateSlimBuilder(
        [
            $"--DISHPATCH_HTTP_PORT={ports[0]}",
            $"--DISHPATCH_MANAGEMENT_PORT={ports[1]}",
            .. settings.Select(setting => "--" + setting),
        ]);
        builder.AddDishpatchDefaults("test-service");

        TestService? service = null;
        builder.Services.AddHealthChecks().AddCheck(
            "dependency",
            () => new HealthCheckResult(service!.Dependency, "a secret detail"),
            [ReadyTag]);

        var app = builder.Build();
        app.UseDishpatchDefaults();
        app.MapGet("/api/things/{id:int}", (int id) => TypedResults.Ok(new { id }));
        app.MapGet("/api/boom", IResult () => throw new InvalidOperationException("a secret detail"));
        app.MapGet("/api/slow", async (HttpContext context) =>
        {
            service!.SlowStarted.SetResult();
            await Task.Delay(1000, context.RequestAborted);
            return TypedResults.Ok("finished");
        });

        service = new TestService(app, ports[0], ports[1]);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return service;
    }

    public Task Stop() => _app.StopAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        Management.Dispose();
        await _app.DisposeAsync();
    }

    /// <summary>
    /// The service's instrumentation listens to the whole process, so it would trace this client
    /// too and replace the traceparent header a test sends. Without a propagator the client is outside.
    /// </summary>
    private static HttpClient Client(int port) =>
        new(new SocketsHttpHandler { ActivityHeadersPropagator = null })
        {
            BaseAddress = new Uri($"http://{IPAddress.Loopback}:{port}"),
        };
}

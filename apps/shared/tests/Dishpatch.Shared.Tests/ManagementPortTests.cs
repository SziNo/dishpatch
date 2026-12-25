using System.Net;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Dishpatch.Shared.Tests;

public class ManagementPortTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Readiness_follows_the_dependency_and_liveness_does_not()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();
        Assert.Equal(HttpStatusCode.OK, (await service.Management.GetAsync("/readyz", Cancel)).StatusCode);

        service.Dependency = HealthStatus.Unhealthy;

        using var ready = await service.Management.GetAsync("/readyz", Cancel);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(
            """{"status":"Unhealthy","checks":{"dependency":"Unhealthy"}}""",
            await ready.Content.ReadAsStringAsync(Cancel));
        Assert.Equal(HttpStatusCode.OK, (await service.Management.GetAsync("/healthz", Cancel)).StatusCode);
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/readyz")]
    [InlineData("/metrics")]
    public async Task The_public_port_has_no_management_paths_whatever_the_host_header_says(string path)
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = $"localhost:{service.ManagementPort}";
        using var response = await service.Http.SendAsync(request, Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_management_port_does_not_serve_the_api()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var response = await service.Management.GetAsync("/api/things/1", Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task On_shutdown_a_running_request_is_finished()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        var slow = service.Http.GetAsync("/api/slow", Cancel);
        await service.SlowStarted.Task.WaitAsync(Cancel);
        await service.Stop();

        using var response = await slow;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"finished\"", await response.Content.ReadAsStringAsync(Cancel));
    }
}

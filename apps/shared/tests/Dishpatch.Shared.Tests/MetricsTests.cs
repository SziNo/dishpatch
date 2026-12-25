using System.Text.RegularExpressions;

namespace Dishpatch.Shared.Tests;

/// <summary>The names here are a contract with the dashboards: a change must fail.</summary>
public partial class MetricsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Requests_are_a_histogram_labelled_with_the_route_template()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();
        await service.Http.GetAsync("/api/things/1", Cancel);
        await service.Http.GetAsync("/api/things/2", Cancel);
        await service.Http.GetAsync("/api/boom", Cancel);
        await service.Http.GetAsync("/typed-by-a-client", Cancel);
        await service.Management.GetAsync("/healthz", Cancel);
        await logs.WaitFor(line => line.TryGetProperty("path", out var path) && path.GetString() == "(unmatched)");

        var metrics = await service.Management.GetStringAsync("/metrics", Cancel);

        var counts = metrics.Split('\n')
            .Where(line => line.StartsWith("http_server_request_duration_seconds_count{", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(3, counts.Length); // no line for /healthz
        Assert.Contains(counts, line => Has(line, "/api/things/{id:int}", 200) && line.Contains("} 2", StringComparison.Ordinal));
        Assert.Contains(counts, line => Has(line, "/api/boom", 500));
        Assert.Contains("# TYPE http_server_request_duration_seconds histogram", metrics, StringComparison.Ordinal);
        Assert.Contains("http_server_request_duration_seconds_bucket{", metrics, StringComparison.Ordinal);
        Assert.DoesNotContain("typed-by-a-client", metrics, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http_server_active_requests")]
    [InlineData("kestrel_active_connections")]
    [InlineData("dotnet_gc_collections_total")]
    [InlineData("dotnet_process_memory_working_set_bytes")]
    [InlineData("dotnet_thread_pool_queue_length")]
    public async Task The_runtime_metrics_have_these_names(string name)
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();
        await service.Http.GetAsync("/api/things/1", Cancel);

        var metrics = await service.Management.GetStringAsync("/metrics", Cancel);

        var names = TypeLine().Matches(metrics).Select(match => match.Groups[1].Value).ToArray();
        Assert.True(names.Contains(name), $"{name} is not in: {string.Join(' ', names)}");
    }

    private static bool Has(string line, string route, int status) =>
        line.Contains($"http_route=\"{route}\"", StringComparison.Ordinal)
        && line.Contains($"http_response_status_code=\"{status}\"", StringComparison.Ordinal);

    [GeneratedRegex("^# TYPE (\\S+) ", RegexOptions.Multiline)]
    private static partial Regex TypeLine();
}

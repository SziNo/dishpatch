using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Tests;

/// <summary>The spans, as a real collector would receive them over OTLP.</summary>
public class TracingTests
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_span_joins_the_callers_trace_and_holds_nothing_a_client_typed()
    {
        using var logs = new LogCapture();
        await using var collector = await Collector.Start();
        await using (var service = await TestService.Start(
            $"OTEL_EXPORTER_OTLP_ENDPOINT={collector.Url}", "OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf"))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/things/42?typed=query");
            request.Headers.Add("traceparent", $"00-{TraceId}-b7ad6b7169203331-01");
            request.Headers.Add("User-Agent", "typed-agent");
            request.Headers.Host = "typed.example.com";
            await service.Http.SendAsync(request, Cancel);

            using var unmatched = new HttpRequestMessage(new HttpMethod("TYPED"), "/typed/path");
            await service.Http.SendAsync(unmatched, Cancel);
            await service.Management.GetAsync("/readyz", Cancel);
            await logs.WaitFor(line => line.TryGetProperty("path", out var path) && path.GetString() == "(unmatched)");
        } // stopping the service sends the last spans

        var spans = collector.Received;
        Assert.True(spans.AsSpan().IndexOf(Convert.FromHexString(TraceId)) >= 0, "the caller's trace id is missing");
        var text = Encoding.UTF8.GetString(spans);
        Assert.Contains("test-service", text, StringComparison.Ordinal);
        Assert.Contains("/api/things/{id:int}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("typed", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/readyz", text, StringComparison.Ordinal);
    }

    /// <summary>Accepts OTLP over HTTP and keeps the bytes.</summary>
    private sealed class Collector : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ConcurrentQueue<byte[]> _bodies = new();

        private Collector(WebApplication app, string url)
        {
            _app = app;
            Url = url;
            app.MapPost("/v1/traces", async (HttpRequest request) =>
            {
                using var body = new MemoryStream();
                await request.Body.CopyToAsync(body);
                _bodies.Enqueue(body.ToArray());
            });
        }

        public string Url { get; }

        public byte[] Received => [.. _bodies.SelectMany(body => body)];

        public static async Task<Collector> Start()
        {
            var url = $"http://127.0.0.1:{FreePort.Take(1)[0]}";
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls(url);
            var collector = new Collector(builder.Build(), url);
            await collector._app.StartAsync(Cancel);
            return collector;
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }
}

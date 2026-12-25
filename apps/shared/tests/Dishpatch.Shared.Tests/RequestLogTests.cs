using System.Net;
using System.Text.Json;

namespace Dishpatch.Shared.Tests;

public class RequestLogTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_is_one_json_line_with_the_documented_fields()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();
        var requestId = Guid.NewGuid().ToString("D");
        const string TraceId = "0af7651916cd43dd8448eb211c80319c";

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/things/42?note=typed-by-a-client");
        request.Headers.Add("X-Request-Id", requestId);
        request.Headers.Add("traceparent", $"00-{TraceId}-b7ad6b7169203331-01");
        using var response = await service.Http.SendAsync(request, Cancel);

        var line = await logs.WaitForRequest();
        Assert.Equal("info", line.GetProperty("level").GetString());
        Assert.Equal("test-service", line.GetProperty("service").GetString());
        Assert.Equal("GET", line.GetProperty("method").GetString());
        Assert.Equal("/api/things/{id:int}", line.GetProperty("path").GetString());
        Assert.Equal(200, line.GetProperty("status").GetInt32());
        Assert.True(line.GetProperty("durationMs").GetDouble() >= 0);
        Assert.Equal("127.0.0.1", line.GetProperty("ip").GetString());
        Assert.Equal(requestId, line.GetProperty("requestId").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("userId").ValueKind);
        Assert.Equal(TraceId, line.GetProperty("trace_id").GetString());
        Assert.Equal(16, line.GetProperty("span_id").GetString()!.Length);
        Assert.Equal(requestId, response.Headers.GetValues("X-Request-Id").Single());
    }

    [Fact]
    public async Task Nothing_a_client_typed_reaches_the_log()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var request = new HttpRequestMessage(new HttpMethod("TYPED"), "/typed/path?typed=query");
        request.Headers.Add("X-Request-Id", "typed-id");
        request.Headers.Add("User-Agent", "typed-agent");
        request.Headers.Host = "typed.example.com";
        using var response = await service.Http.SendAsync(request, Cancel);

        var line = await logs.WaitForRequest();
        Assert.Equal("_OTHER", line.GetProperty("method").GetString());
        Assert.Equal("(unmatched)", line.GetProperty("path").GetString());
        Assert.True(Guid.TryParse(line.GetProperty("requestId").GetString(), out _));
        Assert.DoesNotContain(logs.Lines, text => text.Contains("typed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_failed_request_keeps_its_route_and_the_error_has_the_same_trace()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var response = await service.Http.GetAsync("/api/boom", Cancel);

        var line = await logs.WaitForRequest();
        Assert.Equal("error", line.GetProperty("level").GetString());
        Assert.Equal("/api/boom", line.GetProperty("path").GetString());
        Assert.Equal(500, line.GetProperty("status").GetInt32());
        var error = await logs.WaitFor(entry => entry.TryGetProperty("exception", out _));
        Assert.Contains("InvalidOperationException", error.GetProperty("exception").GetString(), StringComparison.Ordinal);
        Assert.Equal(line.GetProperty("trace_id").GetString(), error.GetProperty("trace_id").GetString());
    }

    // The client's own entry is on the left; each proxy adds the address it saw on the right.
    [Theory]
    [InlineData("203.0.113.10", "203.0.113.10")]
    [InlineData("203.0.113.10, 10.0.0.5", "203.0.113.10")]
    [InlineData("198.51.100.7, 203.0.113.10, 10.0.0.5", "203.0.113.10")]
    public async Task The_ip_is_the_last_address_that_is_not_a_trusted_proxy(string forwardedFor, string expected)
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/things/1");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        using var response = await service.Http.SendAsync(request, Cancel);

        Assert.Equal(expected, (await logs.WaitForRequest()).GetProperty("ip").GetString());
    }

    [Fact]
    public async Task Forwarded_for_from_an_untrusted_sender_is_ignored()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start("DISHPATCH_TRUSTED_PROXIES=10.0.0.0/8");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/things/1");
        request.Headers.Add("X-Forwarded-For", "203.0.113.10");
        using var response = await service.Http.SendAsync(request, Cancel);

        Assert.Equal("127.0.0.1", (await logs.WaitForRequest()).GetProperty("ip").GetString());
    }

    [Fact]
    public async Task Probes_and_scrapes_are_not_logged()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        Assert.Equal(HttpStatusCode.OK, (await service.Management.GetAsync("/healthz", Cancel)).StatusCode);
        await service.Http.GetAsync("/api/things/1", Cancel);

        await logs.WaitForRequest();
        Assert.Single(logs.Lines, line => line.Contains("Dishpatch.RequestLog", StringComparison.Ordinal));
    }
}

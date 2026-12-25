using System.Net;
using System.Text.Json;

namespace Dishpatch.Shared.Tests;

public class ErrorTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Development would normally show the developer page with the stack trace.
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task An_exception_becomes_a_problem_without_details(string environment)
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start($"environment={environment}");

        using var response = await service.Http.GetAsync("/api/boom", Cancel);

        var body = await AssertProblem(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain("secret", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "/nothing-here", HttpStatusCode.NotFound)]
    [InlineData("POST", "/api/things/1", HttpStatusCode.MethodNotAllowed)]
    public async Task A_status_without_a_body_becomes_a_problem(string method, string path, HttpStatusCode expected)
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await service.Http.SendAsync(request, Cancel);

        await AssertProblem(response, expected);
    }

    [Fact]
    public async Task Head_answers_like_get_without_a_body_and_is_logged_as_head()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        using var request = new HttpRequestMessage(HttpMethod.Head, "/api/things/1");
        using var response = await service.Http.SendAsync(request, Cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancel));
        Assert.Equal("HEAD", (await logs.WaitForRequest()).GetProperty("method").GetString());
    }

    private static async Task<string> AssertProblem(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Cancel);
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal((int)expected, problem.GetProperty("status").GetInt32());
        Assert.Equal(response.Headers.GetValues("X-Request-Id").Single(), problem.GetProperty("requestId").GetString());
        Assert.Equal(32, problem.GetProperty("traceId").GetString()!.Length);
        return body;
    }
}

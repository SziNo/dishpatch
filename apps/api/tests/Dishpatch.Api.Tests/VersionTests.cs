using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dishpatch.Api.Tests;

/// <summary>The real Program.cs, in the test server.</summary>
public sealed class VersionTests : IDisposable
{
    // These endpoints need no database, and nothing connects to it at the start.
    private readonly WebApplicationFactory<Program> _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
        .UseSetting("DISHPATCH_DB_HOST", "db.example.com")
        .UseSetting("DISHPATCH_DB_NAME", "dishpatch")
        .UseSetting("DISHPATCH_DB_PASSWORD", "unused")
        .UseSetting("DISHPATCH_AUTH_ISSUER", "https://idp.example.com")
        .UseSetting("DISHPATCH_AUTH_AUDIENCE", "dishpatch-api")
        .UseSetting("DISHPATCH_AUTH_CLIENT_ID", "dishpatch-web")
        .UseSetting("DISHPATCH_CACHE_HOST", "127.0.0.1")
        .UseSetting("DISHPATCH_CACHE_PORT", "1")
        .UseSetting("DISHPATCH_PAYMENT_URL", "http://127.0.0.1:1")
        .UseSetting("DISHPATCH_QUEUE_KITCHEN_URL", "http://127.0.0.1:1/000000000000/dishpatch-kitchen")
        .UseSetting("DISHPATCH_QUEUE_DISPATCH_URL", "http://127.0.0.1:1/000000000000/dishpatch-dispatch")
        .UseSetting("DISHPATCH_QUEUE_STATUS_URL", "http://127.0.0.1:1/000000000000/dishpatch-status"));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_endpoint_names_the_version_and_the_commit()
    {
        using var client = _factory.CreateClient();

        var version = await client.GetFromJsonAsync<JsonElement>("/api/version", Cancel);

        Assert.Equal(["version", "commit"], version.EnumerateObject().Select(property => property.Name));
        Assert.NotEmpty(version.GetProperty("version").GetString()!);
    }

    [Fact]
    public async Task An_unknown_path_is_a_problem()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/nothing-here", Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>
    /// The frontend's types are made from this file. After a change of the API:
    /// DISHPATCH_UPDATE_FILES=1 dotnet test --project api/tests/Dishpatch.Api.Tests --filter-method '*openapi_file*'
    /// </summary>
    [Fact]
    public async Task The_openapi_file_describes_this_api()
    {
        await using var development = _factory.WithWebHostBuilder(host => host.UseSetting("environment", "Development"));
        using var client = development.CreateClient();
        var expected = (await client.GetStringAsync("/openapi/v1.json", Cancel)).ReplaceLineEndings("\n") + "\n";
        var file = Path.Combine(Repository.Apps, "api/openapi.json");
        if (Environment.GetEnvironmentVariable("DISHPATCH_UPDATE_FILES") == "1")
        {
            await File.WriteAllTextAsync(file, expected, Cancel);
        }

        Assert.Equal(expected, await File.ReadAllTextAsync(file, Cancel));

        await using var production = _factory.WithWebHostBuilder(host => host.UseSetting("environment", "Production"));
        using var outside = production.CreateClient();
        using var hidden = await outside.GetAsync("/openapi/v1.json", Cancel);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    public void Dispose() => _factory.Dispose();
}

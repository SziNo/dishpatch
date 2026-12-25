using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dishpatch.Api.Tests;

/// <summary>The real Program.cs, in the test server.</summary>
public sealed class VersionTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_endpoint_names_the_version_and_the_commit()
    {
        using var client = factory.CreateClient();

        var version = await client.GetFromJsonAsync<JsonElement>("/api/version", Cancel);

        Assert.Equal(["version", "commit"], version.EnumerateObject().Select(property => property.Name));
        Assert.NotEmpty(version.GetProperty("version").GetString()!);
    }

    [Fact]
    public async Task An_unknown_path_is_a_problem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/nothing-here", Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}

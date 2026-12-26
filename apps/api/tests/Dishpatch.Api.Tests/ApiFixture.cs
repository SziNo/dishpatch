using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dishpatch.Api.Demo;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Dishpatch.Api.Tests;

/// <summary>For the tests of one class: the API in its own process, an issuer and a Valkey.</summary>
public sealed class ApiFixture(DemoDatabase demo) : IAsyncLifetime
{
    private const string ValkeyPassword = "valkey-test";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    internal TestIssuer Issuer { get; private set; } = null!;

    internal ServiceProcess Api { get; private set; } = null!;

    internal IContainer Valkey { get; } = CreateValkey();

    /// <summary>A new copy each time, for a test that starts its own API with a change.</summary>
    internal Dictionary<string, string> Settings =>
        new(TestIssuer.Settings(Issuer.Url, demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_api")))
        {
            ["DISHPATCH_CACHE_HOST"] = Valkey.Hostname,
            ["DISHPATCH_CACHE_PORT"] = $"{Valkey.GetMappedPublicPort(6379)}",
            ["DISHPATCH_CACHE_PASSWORD"] = ValkeyPassword,
        };

    public async ValueTask InitializeAsync()
    {
        await Valkey.StartAsync(Cancel);
        Issuer = await TestIssuer.Start(Cancel);
        Api = await ServiceProcess.Serve(Repository.Api, Settings, Cancel);
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
        await Issuer.DisposeAsync();
        await Valkey.DisposeAsync();
    }

    /// <summary>A Valkey that is not started yet. A test that stops it needs its own.</summary>
    internal static IContainer CreateValkey() => new ContainerBuilder(Repository.Image("valkey"))
        .WithCommand("valkey-server", "--requirepass", ValkeyPassword, "--save", "")
        .WithPortBinding(6379, assignRandomHostPort: true)
        // Not its log line: Testcontainers misses it now and then, and would wait for it for ever.
        .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(6379, wait => wait.WithTimeout(TimeSpan.FromMinutes(1))))
        .Build();

    internal string DemoToken(string userName, params string[] groups) => Issuer.Token(DemoData.SubjectOf(userName), groups);

    internal async Task<HttpResponseMessage> Send(
        string method, string path, string? token, object? body = null, ServiceProcess? api = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        return await (api ?? Api).Http.SendAsync(request, Cancel);
    }

    internal async Task<JsonElement> Json(string path, string? token = null, ServiceProcess? api = null)
    {
        using var response = await Send("GET", path, token, api: api);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    /// <summary>A command inside Valkey, as its own client.</summary>
    internal async Task<string> InValkey(params string[] command)
    {
        var result = await Valkey.ExecAsync(["valkey-cli", "--no-auth-warning", "-a", ValkeyPassword, .. command], Cancel);
        Assert.Equal(0, result.ExitCode);
        return result.Stdout.Trim();
    }
}

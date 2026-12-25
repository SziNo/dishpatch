using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Dishpatch.Testing;

/// <summary>
/// A small OpenID Connect provider that signs any token a test asks for: the wrong ones above all,
/// which a real provider never gives out. The API reads its keys over HTTP, like from a real one.
/// </summary>
public sealed class TestIssuer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RSA _rsa = RSA.Create(2048);

    private TestIssuer(WebApplication app)
    {
        _app = app;
        Key = new RsaSecurityKey(_rsa) { KeyId = "test-key" };
    }

    public RsaSecurityKey Key { get; }

    public string Url { get; private set; } = "";

    public static async Task<TestIssuer> Start(CancellationToken cancel)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var issuer = new TestIssuer(app);
        app.MapGet("/.well-known/openid-configuration", () => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = issuer.Url,
            ["jwks_uri"] = issuer.Url + "/keys",
        }));
        var key = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(issuer._rsa.ExportParameters(false)) { KeyId = "test-key" });
        app.MapGet("/keys", () => Results.Json(new
        {
            keys = new[] { new { kty = key.Kty, use = "sig", alg = "RS256", kid = key.Kid, n = key.N, e = key.E } },
        }));
        await app.StartAsync(cancel);
        issuer.Url = app.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer)) is Microsoft.AspNetCore.Hosting.Server.IServer server
            ? server.Features.Get<IServerAddressesFeature>()!.Addresses.Single()
            : throw new InvalidOperationException("No server");
        return issuer;
    }

    /// <summary>The API's other settings, added to its database settings. Nothing listens there: it starts without.</summary>
    public static Dictionary<string, string> Settings(string issuer, IReadOnlyDictionary<string, string> database) => new(database)
    {
        ["DISHPATCH_AUTH_ISSUER"] = issuer,
        ["DISHPATCH_AUTH_AUDIENCE"] = "dishpatch-api",
        ["DISHPATCH_AUTH_CLIENT_ID"] = "dishpatch-web",
        ["DISHPATCH_CACHE_HOST"] = "127.0.0.1",
        ["DISHPATCH_CACHE_PORT"] = "1",
        ["DISHPATCH_CACHE_TLS"] = "Disable",
        ["DISHPATCH_PAYMENT_URL"] = "http://127.0.0.1:1",
        ["DISHPATCH_QUEUE_KITCHEN_URL"] = "http://127.0.0.1:1/000000000000/dishpatch-kitchen",
        ["DISHPATCH_QUEUE_DISPATCH_URL"] = "http://127.0.0.1:1/000000000000/dishpatch-dispatch",
        ["DISHPATCH_QUEUE_STATUS_URL"] = "http://127.0.0.1:1/000000000000/dishpatch-status",
    };

    /// <summary>A good token, unless the test changes something.</summary>
    public string Token(string subject, string[]? groups = null, Action<SecurityTokenDescriptor>? change = null)
    {
        var now = DateTime.UtcNow;
        var token = new SecurityTokenDescriptor
        {
            Issuer = Url,
            IssuedAt = now.AddMinutes(-10),
            NotBefore = now.AddMinutes(-10),
            Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object> { ["sub"] = subject, ["aud"] = "dishpatch-api", ["name"] = "Test Person" },
        };
        if (groups is not null)
        {
            token.Claims["groups"] = groups;
        }

        change?.Invoke(token);
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(token);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _rsa.Dispose();
    }
}

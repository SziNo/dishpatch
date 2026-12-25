using System.Text.Encodings.Web;
using System.Text.Json;
using Dishpatch.Api.Demo;

namespace Dishpatch.Api.Tests;

/// <summary>
/// Makes apps/keycloak/dishpatch-realm.json from the demo data, so the two cannot drift apart.
/// After a change: DISHPATCH_UPDATE_FILES=1 dotnet test --project api/tests/Dishpatch.Api.Tests
/// </summary>
internal static class RealmFile
{
    /// <summary>Every demo user's password. Local only.</summary>
    public const string Password = "dishpatch";

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Create() => JsonSerializer.Serialize(
        new
        {
            realm = "dishpatch",
            enabled = true,
            sslRequired = "external",
            registrationAllowed = false,
            groups = new[] { new { name = "staff" }, new { name = "admin" } },
            clients = new[]
            {
                new
                {
                    clientId = "dishpatch-web",
                    name = "Dishpatch frontend",
                    publicClient = true,
                    standardFlowEnabled = true,
                    implicitFlowEnabled = false,
                    directAccessGrantsEnabled = false,
                    redirectUris = new[] { "http://localhost:5173/*" },
                    webOrigins = new[] { "http://localhost:5173" },
                    attributes = new Dictionary<string, string>
                    {
                        ["pkce.code.challenge.method"] = "S256",
                        ["post.logout.redirect.uris"] = "http://localhost:5173/*",
                    },
                    protocolMappers = new[]
                    {
                        Mapper("api-audience", "oidc-audience-mapper", new()
                        {
                            ["included.custom.audience"] = "dishpatch-api",
                            ["access.token.claim"] = "true",
                            ["id.token.claim"] = "false",
                        }),
                        Mapper("groups", "oidc-group-membership-mapper", new()
                        {
                            ["claim.name"] = "groups",
                            ["full.path"] = "false",
                            ["access.token.claim"] = "true",
                            ["id.token.claim"] = "false",
                            ["userinfo.token.claim"] = "false",
                        }),
                    },
                },
            },
            users = DemoData.Accounts.Select(account => new
            {
                id = DemoData.SubjectOf(account.UserName),
                username = account.UserName,
                enabled = true,
                emailVerified = true,
                email = $"{account.UserName}@example.com",
                firstName = account.DisplayName[..account.DisplayName.LastIndexOf(' ')],
                lastName = account.DisplayName[(account.DisplayName.LastIndexOf(' ') + 1)..],
                groups = account.Group is null ? [] : new[] { "/" + account.Group },
                credentials = new[] { new { type = "password", value = Password, temporary = false } },
            }),
        },
        s_json) + "\n";

    private static object Mapper(string name, string type, Dictionary<string, string> config) =>
        new { name, protocol = "openid-connect", protocolMapper = type, config };
}

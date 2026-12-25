using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Dishpatch.Api.Demo;
using DotNet.Testcontainers.Builders;

namespace Dishpatch.Api.Tests;

/// <summary>A real sign-in: Keycloak with the committed realm, the code flow with PKCE, the real API.</summary>
public sealed partial class KeycloakTests(DemoDatabase demo)
{
    private const string Redirect = "http://localhost:5173/callback";

    private static readonly string s_realmFile = Path.Combine(Repository.Apps, "keycloak/dishpatch-realm.json");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_realm_file_holds_the_demo_users()
    {
        var expected = RealmFile.Create();
        if (Environment.GetEnvironmentVariable("DISHPATCH_UPDATE_FILES") == "1")
        {
            await File.WriteAllTextAsync(s_realmFile, expected, Cancel);
        }

        Assert.Equal(expected, await File.ReadAllTextAsync(s_realmFile, Cancel));
    }

    [Fact]
    public async Task The_demo_users_sign_in_and_get_their_roles()
    {
        await using var keycloak = new ContainerBuilder(Repository.Image("keycloak"))
            .WithCommand("start-dev", "--import-realm")
            .WithResourceMapping(FilePath.Of(s_realmFile), DirectoryPath.Of("/opt/keycloak/data/import/"))
            .WithPortBinding(8080, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
                request.ForPort(8080).ForPath("/realms/dishpatch/.well-known/openid-configuration")))
            .Build();
        await keycloak.StartAsync(Cancel);
        var issuer = $"http://{keycloak.Hostname}:{keycloak.GetMappedPublicPort(8080)}/realms/dishpatch";
        await using var api = await ServiceProcess.Serve(
            Repository.Api,
            TestIssuer.Settings(issuer, demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_api")), Cancel);

        // The rows of seed-demo, not new ones: the realm's user ids are the subjects.
        var customer = await Me("customer-1");
        Assert.Equal("Demo Customer 1", customer.GetProperty("displayName").GetString());
        Assert.Equal(["customer"], RolesOf(customer));
        var staff = await Me("staff-bistro");
        Assert.Equal(["customer", "staff"], RolesOf(staff));
        Assert.Equal("Example Bistro", staff.GetProperty("restaurant").GetProperty("name").GetString());
        Assert.Equal(["customer", "admin"], RolesOf(await Me("admin")));

        // The id token is for the frontend, so the API refuses it.
        var tokens = await SignIn(issuer, "customer-1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(tokens.GetProperty("id_token").GetString()!)).StatusCode);

        // PKCE is required, and there is no shortcut with a password.
        Assert.Contains("error=invalid_request", await AuthorizeWithoutPkce(issuer), StringComparison.Ordinal);
        using var client = new HttpClient();
        using var direct = await client.PostAsync($"{issuer}/protocol/openid-connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "dishpatch-web",
            ["username"] = "customer-1",
            ["password"] = RealmFile.Password,
        }), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);

        async Task<JsonElement> Me(string userName)
        {
            var token = (await SignIn(issuer, userName)).GetProperty("access_token").GetString()!;
            using var response = await Get(token);
            Assert.True(response.IsSuccessStatusCode, api.Output);
            var me = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
            Assert.Equal(
                DemoData.Create().Users.Single(user => user.Subject == DemoData.SubjectOf(userName)).Id,
                me.GetProperty("id").GetGuid());
            return me;
        }

        async Task<HttpResponseMessage> Get(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await api.Http.SendAsync(request, Cancel);
        }
    }

    private static IEnumerable<string?> RolesOf(JsonElement me) =>
        me.GetProperty("roles").EnumerateArray().Select(role => role.GetString());

    /// <summary>What the browser and oidc-client-ts do: the login form, the code, the token.</summary>
    private static async Task<JsonElement> SignIn(string issuer, string userName)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        using var browser = new HttpClient(handler);
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        using var login = await browser.GetAsync(AuthorizeUrl(issuer, verifier), Cancel);
        // Keycloak's cookies are "Secure". A browser sends them to http://localhost too; .NET's cookie
        // container does not, so they are carried over by hand.
        browser.DefaultRequestHeaders.Add(
            "Cookie", string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0])));
        var page = await login.Content.ReadAsStringAsync(Cancel);
        var form = HttpUtility.HtmlDecode(LoginForm().Match(page).Groups[1].Value);
        using var signedIn = await browser.PostAsync(form, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = userName,
            ["password"] = RealmFile.Password,
        }), Cancel);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        var code = HttpUtility.ParseQueryString(signedIn.Headers.Location!.Query)["code"]!;
        using var token = await browser.PostAsync($"{issuer}/protocol/openid-connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = "dishpatch-web",
            ["code"] = code,
            ["redirect_uri"] = Redirect,
            ["code_verifier"] = verifier,
        }), Cancel);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        return await token.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    /// <summary>The query of the address Keycloak redirects to.</summary>
    private static async Task<string> AuthorizeWithoutPkce(string issuer)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var browser = new HttpClient(handler);
        using var response = await browser.GetAsync(AuthorizeUrl(issuer, null), Cancel);
        return response.Headers.Location?.Query ?? "";
    }

    private static string AuthorizeUrl(string issuer, string? verifier)
    {
        var url = $"{issuer}/protocol/openid-connect/auth?response_type=code&client_id=dishpatch-web"
            + $"&scope={Uri.EscapeDataString("openid profile")}&redirect_uri={Uri.EscapeDataString(Redirect)}";
        return verifier is null
            ? url
            : $"{url}&code_challenge_method=S256&code_challenge={Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}";
    }

    [GeneratedRegex("<form[^>]*action=\"([^\"]+)\"")]
    private static partial Regex LoginForm();
}

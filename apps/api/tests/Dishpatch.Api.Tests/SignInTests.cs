using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dishpatch.Api.Demo;
using Microsoft.IdentityModel.Tokens;

namespace Dishpatch.Api.Tests;

/// <summary>One API and one issuer for all the tests of the class.</summary>
public sealed class SignInApi(DemoDatabase demo) : IAsyncLifetime
{
    internal TestIssuer Issuer { get; private set; } = null!;

    internal ApiProcess Api { get; private set; } = null!;

    /// <summary>A new copy each time, for a test that starts its own API with a change.</summary>
    internal Dictionary<string, string> Settings =>
        TestIssuer.Settings(Issuer.Url, demo.Database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_api"));

    public async ValueTask InitializeAsync()
    {
        Issuer = await TestIssuer.Start(TestContext.Current.CancellationToken);
        Api = await ApiProcess.Serve(Settings, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
        await Issuer.DisposeAsync();
    }
}

/// <summary>Who may do what, with the real program and tokens of every kind.</summary>
public sealed class SignInTests(SignInApi fixture) : IClassFixture<SignInApi>
{
    private readonly TestIssuer _issuer = fixture.Issuer;
    private readonly ApiProcess _api = fixture.Api;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Everyone -> 401 without a token; then a customer, a member of staff and an admin.
    [Theory]
    [InlineData("GET", "/api/version", 200, 200, 200, 200)]
    [InlineData("GET", "/api/config", 200, 200, 200, 200)]
    [InlineData("GET", "/api/me", 401, 200, 200, 200)]
    [InlineData("GET", "/api/board", 401, 403, 200, 403)]
    [InlineData("GET", "/api/admin/users", 401, 403, 403, 200)]
    [InlineData("PUT", "/api/admin/users/00000000-0000-0000-0000-000000000000/restaurant", 401, 403, 403, 404)]
    public async Task Each_role_gets_only_its_own_endpoints(
        string method, string path, int nobody, int customer, int staff, int admin)
    {
        await Expect(null, nobody);
        await Expect(DemoToken("customer-1"), customer);
        await Expect(DemoToken("staff-bistro", "staff"), staff);
        await Expect(DemoToken("admin", "admin"), admin);

        async Task Expect(string? token, int status)
        {
            using var response = await Send(method, path, token, method == "PUT" ? new { restaurantId = (Guid?)null } : null);
            Assert.Equal(status, (int)response.StatusCode);
            if (status >= 400)
            {
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            }
        }
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("not yet valid")]
    [InlineData("no expiry")]
    [InlineData("other issuer")]
    [InlineData("other audience")]
    [InlineData("no audience")]
    [InlineData("other key")]
    [InlineData("other algorithm")]
    [InlineData("public key as an HMAC secret")]
    [InlineData("no signature")]
    [InlineData("changed after signing")]
    [InlineData("not a token")]
    public async Task A_bad_token_is_refused_without_a_reason(string flaw)
    {
        using var otherKey = System.Security.Cryptography.RSA.Create(2048);
        var good = _issuer.Token("someone");
        var token = flaw switch
        {
            "expired" => _issuer.Token("someone", change: t => t.Expires = DateTime.UtcNow.AddMinutes(-1)),
            "not yet valid" => _issuer.Token("someone", change: t => t.NotBefore = DateTime.UtcNow.AddMinutes(2)),
            "no expiry" => _issuer.Token("someone", change: t => t.Expires = null),
            "other issuer" => _issuer.Token("someone", change: t => t.Issuer = "https://idp.example.com"),
            "other audience" => _issuer.Token("someone", change: t => t.Claims["aud"] = "dishpatch-web"),
            "no audience" => _issuer.Token("someone", change: t => t.Claims.Remove("aud")),
            "other key" => _issuer.Token("someone", change: t => t.SigningCredentials =
                new SigningCredentials(new RsaSecurityKey(otherKey) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256)),
            "other algorithm" => _issuer.Token("someone", change: t => t.SigningCredentials =
                new SigningCredentials(_issuer.Key, SecurityAlgorithms.RsaSha512)),
            "public key as an HMAC secret" => _issuer.Token("someone", change: t => t.SigningCredentials =
                new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_issuer.Key.Rsa.ExportSubjectPublicKeyInfoPem())) { KeyId = "test-key" },
                    SecurityAlgorithms.HmacSha256)),
            "no signature" => _issuer.Token("someone", change: t => t.SigningCredentials = null),
            "changed after signing" => Tampered(good),
            _ => "not-a-token",
        };
        using (var control = await Send("GET", "/api/me", good))
        {
            Assert.Equal(HttpStatusCode.OK, control.StatusCode);
        }

        using var response = await Send("GET", "/api/me", token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        Assert.Equal(["type", "title", "status", "traceId", "requestId"], body.EnumerateObject().Select(p => p.Name));

        static string Tampered(string token)
        {
            var parts = token.Split('.');
            var payload = Base64UrlEncoder.Decode(parts[1]).Replace("someone", "another", StringComparison.Ordinal);
            return $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";
        }
    }

    [Fact]
    public async Task Tokens_like_cognitos_work_with_other_settings()
    {
        var settings = fixture.Settings;
        settings["DISHPATCH_AUTH_AUDIENCE"] = "example-client-id";
        settings["DISHPATCH_AUTH_AUDIENCE_CLAIM"] = "client_id";
        settings["DISHPATCH_AUTH_GROUPS_CLAIM"] = "cognito:groups";
        await using var api = await ApiProcess.Serve(settings, Cancel);
        var access = _issuer.Token("cognito-user", change: t =>
        {
            t.Claims.Clear();
            t.Claims["sub"] = "cognito-user";
            t.Claims["client_id"] = "example-client-id";
            t.Claims["token_use"] = "access";
            t.Claims["cognito:groups"] = new[] { "admin" };
        });
        // Cognito's id token names the client in "aud". It is for the frontend, not for the API.
        var id = _issuer.Token("cognito-user", change: t => t.Claims["aud"] = "example-client-id");

        using var withAccess = await Send("GET", "/api/me", access, api: api);
        using var withId = await Send("GET", "/api/me", id, api: api);

        var me = await withAccess.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        Assert.Equal(["customer", "admin"], me.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        Assert.Equal("Customer", me.GetProperty("displayName").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, withId.StatusCode);
    }

    [Fact]
    public async Task A_new_person_gets_one_row_even_with_many_first_requests()
    {
        // Several rounds: in one round the requests may happen to come one after the other.
        for (var round = 0; round < 10; round++)
        {
            var subject = Guid.NewGuid().ToString();
            var token = _issuer.Token(subject, ["a-group-of-another-app"]);

            var answers = await Task.WhenAll(Enumerable.Range(0, 16).Select(async _ =>
            {
                using var response = await Send("GET", "/api/me", token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var me = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
                Assert.Equal("Test Person", me.GetProperty("displayName").GetString());
                Assert.Equal(["customer"], me.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
                return me.GetProperty("id").GetGuid();
            }));

            Assert.Single(answers.Distinct());
        }
    }

    [Fact]
    public async Task Staff_see_the_restaurant_an_admin_gives_them_and_no_other()
    {
        var admin = DemoToken("admin", "admin");
        var staff = _issuer.Token(Guid.NewGuid().ToString(), ["staff"]);
        var id = (await Json("/api/me", staff)).GetProperty("id").GetString();
        var restaurants = DemoData.Create().Restaurants;

        using (var before = await Send("GET", "/api/board", staff))
        {
            Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        }

        foreach (var restaurant in restaurants.Take(2))
        {
            using var assigned = await Send("PUT", $"/api/admin/users/{id}/restaurant", admin, new { restaurantId = restaurant.Id });
            Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
            var board = await Json("/api/board", staff);
            Assert.Equal(restaurant.Name, board.GetProperty("restaurant").GetProperty("name").GetString());
        }

        using (var unknown = await Send("PUT", $"/api/admin/users/{id}/restaurant", admin, new { restaurantId = Guid.NewGuid() }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        }

        using var removed = await Send("PUT", $"/api/admin/users/{id}/restaurant", admin, new { restaurantId = (Guid?)null });
        using var after = await Send("GET", "/api/board", staff);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
    }

    // A user's restaurant alone gives nothing: the group must be in the token too.
    [Fact]
    public async Task A_restaurant_without_the_staff_group_is_not_enough()
    {
        using var response = await Send("GET", "/api/board", DemoToken("staff-bistro"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task The_user_list_comes_in_pages_and_checks_its_parameters()
    {
        var admin = DemoToken("admin", "admin");

        var first = await Json("/api/admin/users?page=1&pageSize=2", admin);
        var second = await Json("/api/admin/users?page=2&pageSize=2", admin);

        Assert.True(first.GetProperty("total").GetInt32() >= 18);
        var ids = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray())
            .Select(user => user.GetProperty("id").GetString()).ToList();
        Assert.Equal(4, ids.Distinct().Count());
        foreach (var query in new[] { "page=0", "pageSize=101", "page=x" })
        {
            using var response = await Send("GET", "/api/admin/users?" + query, admin);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task The_request_log_has_the_subject_and_never_the_name()
    {
        var subject = Guid.NewGuid().ToString();
        using var response = await Send("GET", "/api/me", _issuer.Token(subject));

        var start = Stopwatch.GetTimestamp();
        while (!_api.Output.Contains($"\"userId\":\"{subject}\"", StringComparison.Ordinal))
        {
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 5);
            await Task.Delay(20, Cancel);
        }

        Assert.DoesNotContain("Test Person", _api.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_provider_signed_in_requests_get_503_and_the_rest_works()
    {
        var settings = fixture.Settings;
        settings["DISHPATCH_AUTH_METADATA_URL"] = "http://127.0.0.1:1/nothing-listens-here";
        await using var api = await ApiProcess.Serve(settings, Cancel);

        using var signedIn = await Send("GET", "/api/me", _issuer.Token("someone"), api: api);
        using var open = await Send("GET", "/api/version", null, api: api);
        using var ready = await api.Management.GetAsync("/readyz", Cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, signedIn.StatusCode);
        Assert.Equal("application/problem+json", signedIn.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    private string DemoToken(string userName, params string[] groups) => _issuer.Token(DemoData.SubjectOf(userName), groups);

    private async Task<HttpResponseMessage> Send(
        string method, string path, string? token, object? body = null, ApiProcess? api = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await (api ?? _api).Http.SendAsync(request, Cancel);
    }

    private async Task<JsonElement> Json(string path, string token)
    {
        using var response = await Send("GET", path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }
}

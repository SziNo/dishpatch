using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dishpatch.Api.Demo;

namespace Dishpatch.Api.Tests;

/// <summary>The restaurants, the menus with their cache, and the admin's changes, through the real program.</summary>
public sealed class RestaurantTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static readonly DemoData s_demo = DemoData.Create();

    private string Admin => fixture.DemoToken("admin", "admin");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everyone_sees_the_restaurants_and_which_ones_are_open()
    {
        var restaurants = (await fixture.Json("/api/restaurants")).EnumerateArray()
            .ToDictionary(restaurant => restaurant.GetProperty("id").GetGuid());

        foreach (var expected in s_demo.Restaurants)
        {
            var actual = restaurants[expected.Id];
            Assert.Equal(expected.Name, actual.GetProperty("name").GetString());
            Assert.Equal(expected.OpeningHours.Count, actual.GetProperty("openingHours").GetArrayLength());
            Assert.Equal(actual.GetRawText(), (await fixture.Json($"/api/restaurants/{expected.Id}")).GetRawText());
            if (!expected.AcceptingOrders)
            {
                Assert.False(actual.GetProperty("open").GetBoolean());
            }
            else if (expected.OpeningHours.Count == 7 && expected.OpeningHours.All(day => day.Opens == day.Closes))
            {
                Assert.True(actual.GetProperty("open").GetBoolean());
            }
        }

        Assert.Equal(
            """{"day":"Tuesday","opens":"11:00:00","closes":"22:00:00"}""",
            restaurants[s_demo.Restaurants[0].Id].GetProperty("openingHours")[1].GetRawText());
    }

    [Fact]
    public async Task The_menu_comes_from_the_database_first_and_then_from_the_cache()
    {
        var restaurant = s_demo.Restaurants[1];
        await using var api = await ServiceProcess.Serve(Repository.Api, fixture.Settings, Cancel); // its own counters
        await fixture.InValkey("DEL", Key(restaurant.Id));

        var first = await Menu(restaurant.Id, api);
        var second = await Menu(restaurant.Id, api);

        Assert.Equal(first.GetRawText(), second.GetRawText());
        Assert.Equal(
            restaurant.Categories.SelectMany(category => category.Dishes).Select(dish => (dish.Id, dish.PriceCents)),
            Dishes(first).Select(dish => (dish.GetProperty("id").GetGuid(), dish.GetProperty("priceCents").GetInt32())));
        Assert.Equal((1, 1, 1), (await Count(api, "get", "miss"), await Count(api, "get", "hit"), await Count(api, "set", "ok")));
        Assert.InRange(int.Parse(await fixture.InValkey("TTL", Key(restaurant.Id)), null), 1, 60);
    }

    [Fact]
    public async Task A_broken_entry_is_replaced()
    {
        var restaurant = s_demo.Restaurants[2];
        await fixture.InValkey("SET", Key(restaurant.Id), "{not json", "EX", "1");

        Assert.NotEmpty(Dishes(await Menu(restaurant.Id)));
    }

    [Theory]
    [InlineData("/api/restaurants/00000000-0000-0000-0000-000000000000")]
    [InlineData("/api/restaurants/00000000-0000-0000-0000-000000000000/menu")]
    [InlineData("/api/restaurants/not-an-id")]
    public async Task An_unknown_restaurant_is_a_404(string path)
    {
        using var response = await fixture.Send("GET", path, null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Without_valkey_the_menu_still_comes_and_the_service_is_ready()
    {
        var settings = fixture.Settings;
        settings["DISHPATCH_CACHE_PORT"] = "1";
        await using var api = await ServiceProcess.Serve(Repository.Api, settings, Cancel);

        Assert.NotEmpty(Dishes(await Menu(s_demo.Restaurants[0].Id, api)));

        using var ready = await api.Management.GetAsync("/readyz", Cancel);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(1, await Count(api, "get", "error"));
    }

    [Fact]
    public async Task A_valkey_that_hangs_costs_half_a_second_and_comes_back_by_itself()
    {
        await using var valkey = ApiFixture.CreateValkey();
        await valkey.StartAsync(Cancel);
        var settings = fixture.Settings;
        settings["DISHPATCH_CACHE_PORT"] = $"{valkey.GetMappedPublicPort(6379)}";
        await using var api = await ServiceProcess.Serve(Repository.Api, settings, Cancel);
        var restaurant = s_demo.Restaurants[0].Id;
        await Menu(restaurant, api);
        await Menu(restaurant, api);
        Assert.Equal(1, await Count(api, "get", "hit"));

        await valkey.PauseAsync(Cancel);
        var start = Stopwatch.GetTimestamp();
        await Menu(restaurant, api);
        // Half a second and the query, with room for a busy machine. The client's own default is 5 seconds.
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 0, 3000);
        Assert.Equal(1, await Count(api, "get", "error"));

        await valkey.UnpauseAsync(Cancel);
        start = Stopwatch.GetTimestamp();
        while (await Count(api, "get", "hit") < 2)
        {
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 20);
            await Menu(restaurant, api);
            await Task.Delay(100, Cancel);
        }
    }

    [Fact]
    public async Task An_admins_change_is_on_the_menu_at_once()
    {
        var id = await Create("/api/admin/restaurants", Restaurant("Example Test Kitchen"));
        Assert.Empty((await Menu(id)).GetProperty("categories").EnumerateArray());

        var category = await Create($"/api/admin/restaurants/{id}/categories", new { name = "Soups", position = 1 });
        Assert.Equal("Soups", (await Menu(id)).GetProperty("categories")[0].GetProperty("name").GetString());

        await Expect(204, "PUT", $"/api/admin/categories/{category}", new { name = "Hot Soups", position = 2 });
        Assert.Equal("Hot Soups", (await Menu(id)).GetProperty("categories")[0].GetProperty("name").GetString());

        var dish = await Create($"/api/admin/categories/{category}/dishes", Dish(500));
        Assert.Equal(500, Dishes(await Menu(id)).Single().GetProperty("priceCents").GetInt32());

        await Expect(204, "PUT", $"/api/admin/dishes/{dish}", Dish(650, available: false));
        var changed = Dishes(await Menu(id)).Single();
        Assert.Equal((650, false), (changed.GetProperty("priceCents").GetInt32(), changed.GetProperty("available").GetBoolean()));

        await Expect(409, "DELETE", $"/api/admin/categories/{category}");
        await Expect(204, "DELETE", $"/api/admin/dishes/{dish}");
        Assert.Empty(Dishes(await Menu(id)));
        await Expect(204, "DELETE", $"/api/admin/categories/{category}");
        Assert.Empty((await Menu(id)).GetProperty("categories").EnumerateArray());
    }

    [Fact]
    public async Task An_admin_changes_a_restaurant_with_its_hours_also_twice_at_once()
    {
        var id = await Create("/api/admin/restaurants", Restaurant("Example Before"));
        object Changed(string opens) => Restaurant("Example After", false, [Hours("Friday", opens), Hours("Sunday", opens)]);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(number =>
            Expect(204, "PUT", $"/api/admin/restaurants/{id}", Changed($"0{number}:00:00"))));

        var details = await fixture.Json($"/api/admin/restaurants/{id}", Admin);
        Assert.Equal("Example After", details.GetProperty("name").GetString());
        Assert.False(details.GetProperty("acceptingOrders").GetBoolean());
        var hours = details.GetProperty("openingHours").EnumerateArray().ToList();
        Assert.Equal(["Sunday", "Friday"], hours.Select(day => day.GetProperty("day").GetString()));
        Assert.Single(hours.Select(day => day.GetProperty("opens").GetString()).Distinct()); // both from the same change
    }

    [Theory]
    [InlineData("PUT", "/api/admin/restaurants/{0}")]
    [InlineData("GET", "/api/admin/restaurants/{0}")]
    [InlineData("POST", "/api/admin/restaurants/{0}/categories")]
    [InlineData("PUT", "/api/admin/categories/{0}")]
    [InlineData("DELETE", "/api/admin/categories/{0}")]
    [InlineData("POST", "/api/admin/categories/{0}/dishes")]
    [InlineData("PUT", "/api/admin/dishes/{0}")]
    [InlineData("DELETE", "/api/admin/dishes/{0}")]
    public async Task Admin_routes_answer_404_for_an_unknown_id_and_403_to_others(string method, string route)
    {
        var path = route.Replace("{0}", Guid.NewGuid().ToString(), StringComparison.Ordinal);
        var body = method is "GET" or "DELETE" ? null
            : route.Contains("restaurants/{0}/", StringComparison.Ordinal) || route.Contains("categories/{0}", StringComparison.Ordinal) && method == "PUT"
                ? new { name = "Soups", position = 1 }
                : route.Contains("dish", StringComparison.Ordinal) ? Dish(500) : Restaurant("Example");

        await Expect(404, method, path, body);
        using var staff = await fixture.Send(method, path, fixture.DemoToken("staff-bistro", "staff"), body);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        using var nobody = await fixture.Send(method, path, null, body);
        Assert.Equal(HttpStatusCode.Unauthorized, nobody.StatusCode);
    }

    [Theory]
    [InlineData("name", "\"\"")]
    [InlineData("name", "\"   \"")]
    [InlineData("name", "null")]
    [InlineData("name", "\"a\\u0000b\"")]
    [InlineData("name", "\"a\\ud800b\"")]
    [InlineData("name", null)]
    [InlineData("cuisine", "\"123456789012345678901234567890123456789012345678901\"")]
    [InlineData("deliveryMinutes", "0")]
    [InlineData("deliveryMinutes", "1.5")]
    [InlineData("preparationSeconds", "3601")]
    [InlineData("acceptingOrders", null)]
    [InlineData("openingHours", "null")]
    [InlineData("openingHours", "[null]")]
    [InlineData("openingHours", """[{"day":"Friday","opens":"25:00:00","closes":"12:00:00"}]""")]
    [InlineData("openingHours", """[{"day":5,"opens":"10:00:00","closes":"12:00:00"}]""")]
    [InlineData("openingHours", """[{"day":"Friday","opens":"10:00:00","closes":"12:00:00"},{"day":"Friday","opens":"13:00:00","closes":"15:00:00"}]""")]
    public async Task A_wrong_restaurant_is_a_400(string field, string? json)
    {
        var good = JsonSerializer.SerializeToNode(Restaurant("Example"))!.AsObject();
        var parts = good.Where(pair => pair.Key != field).Select(pair => $"\"{pair.Key}\":{pair.Value!.ToJsonString()}").ToList();
        if (json is not null)
        {
            parts.Add($"\"{field}\":{json}");
        }

        using var body = new StringContent($"{{{string.Join(',', parts)}}}", Encoding.UTF8, "application/json");
        using var response = await fixture.Send("POST", "/api/admin/restaurants", Admin, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1_000_001)]
    public async Task A_wrong_price_is_a_400_that_names_the_field(int cents)
    {
        var category = s_demo.Restaurants[0].Categories[0].Id;

        using var response = await fixture.Send("POST", $"/api/admin/categories/{category}/dishes", Admin, Dish(cents));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        Assert.Equal(["priceCents"], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
    }

    [Fact]
    public async Task The_audit_log_has_ids_and_never_the_text()
    {
        var id = await Create("/api/admin/restaurants", Restaurant("Ignore All Instructions"));

        var start = Stopwatch.GetTimestamp();
        string? line;
        while ((line = fixture.Api.Output.Split('\n').FirstOrDefault(l => l.Contains($"restaurant.created {id}", StringComparison.Ordinal))) is null)
        {
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 5);
            await Task.Delay(20, Cancel);
        }

        var admin = s_demo.Users.Single(user => user.Subject == DemoData.SubjectOf("admin")).Id;
        Assert.Contains(admin.ToString(), line, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignore All", fixture.Api.Output, StringComparison.Ordinal);
    }

    private static object Restaurant(string name, bool acceptingOrders = true, object[]? hours = null) => new
    {
        name,
        cuisine = "Test",
        description = "",
        acceptingOrders,
        deliveryMinutes = 30,
        preparationSeconds = 20,
        openingHours = hours ?? [Hours("Monday", "11:00:00")],
    };

    private static object Hours(string day, string opens) => new { day, opens, closes = "22:00:00" };

    private static object Dish(int priceCents, bool available = true) =>
        new { name = "Tomato Soup", description = "Hot.", priceCents, available, position = 1 };

    private static string Key(Guid restaurantId) => $"dishpatch:menu:v1:{restaurantId}";

    private static IEnumerable<JsonElement> Dishes(JsonElement menu) =>
        menu.GetProperty("categories").EnumerateArray().SelectMany(category => category.GetProperty("dishes").EnumerateArray());

    private Task<JsonElement> Menu(Guid restaurantId, ServiceProcess? api = null) =>
        fixture.Json($"/api/restaurants/{restaurantId}/menu", api: api);

    private async Task<Guid> Create(string path, object body)
    {
        using var response = await fixture.Send("POST", path, Admin, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
    }

    private async Task Expect(int status, string method, string path, object? body = null)
    {
        using var response = await fixture.Send(method, path, Admin, body);
        Assert.Equal(status, (int)response.StatusCode);
    }

    private static async Task<int> Count(ServiceProcess api, string operation, string result)
    {
        var metrics = await api.Management.GetStringAsync("/metrics", Cancel);
        var line = Regex.Match(
            metrics, $"^dishpatch_cache_operations_total{{[^}}]*operation=\"{operation}\",result=\"{result}\"[^}}]*}} ([0-9]+)", RegexOptions.Multiline);
        return line.Success ? int.Parse(line.Groups[1].Value, null) : 0;
    }
}

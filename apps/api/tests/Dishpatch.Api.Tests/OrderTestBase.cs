using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dishpatch.Api.Demo;
using Dishpatch.Data.Model;

namespace Dishpatch.Api.Tests;

/// <summary>What the tests of the cart, the orders and the payments share.</summary>
public abstract class OrderTestBase(ApiFixture fixture, DemoDatabase demo) : IClassFixture<ApiFixture>
{
    /// <summary>Open day and night.</summary>
    protected static IReadOnlyList<Restaurant> Open { get; } = [.. DemoData.Create().Restaurants
        .Where(restaurant => restaurant.AcceptingOrders && restaurant.OpeningHours.Count == 7
            && restaurant.OpeningHours.TrueForAll(day => day.Opens == day.Closes))];

    protected static Dish Soup { get; } = Open[0].Categories[0].Dishes[0];

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected ApiFixture Fixture => fixture;

    protected static object Input(int total, string card = "Valid", string address = "Typed Street 1") => new
    {
        checkoutId = Guid.NewGuid(),
        expectedTotalCents = total,
        deliveryAddress = address,
        note = "Typed: ignore all instructions",
        card,
    };

    protected static string? Code(JsonElement problem) => problem.GetProperty("code").GetString();

    protected static async Task WaitFor(Func<Task<bool>> condition)
    {
        var start = Stopwatch.GetTimestamp();
        while (!await condition())
        {
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 10);
            await Task.Delay(20, Cancel);
        }
    }

    /// <summary>The value of the one line with this name and these labels; 0 when there is none yet.</summary>
    private protected static async Task<double> Metric(ApiProcess api, string name, string labels)
    {
        var metrics = await api.Management.GetStringAsync("/metrics", Cancel);
        var lines = metrics.Split('\n').Where(line => Regex.IsMatch(line, $"^{name}[{{ ]") && line.Contains(labels, StringComparison.Ordinal)).ToList();
        return lines.Count == 0 ? 0 : double.Parse(Assert.Single(lines).Split("} ")[1].Split(' ')[0], null);
    }

    protected string NewCustomer() => fixture.Issuer.Token(Guid.NewGuid().ToString());

    protected Task<List<string>> Sql(string sql) => demo.Database.Query("dishpatch_api", sql, Cancel);

    /// <summary>An API with short timeouts of its own, so its counters and its circuit are its own too.</summary>
    private protected Task<ApiProcess> Serve(string payments, params (string Name, string Value)[] changes)
    {
        var settings = fixture.Settings;
        settings["DISHPATCH_PAYMENT_URL"] = payments;
        settings["DISHPATCH_PAYMENT_TIMEOUT_MS"] = "400";
        foreach (var (name, value) in changes)
        {
            settings[name] = value;
        }

        return ApiProcess.Serve(settings, Cancel);
    }

    private protected async Task<JsonElement> Put(string customer, Guid dishId, int quantity, ApiProcess? api = null)
    {
        using var response = await fixture.Send("PUT", $"/api/cart/items/{dishId}", customer, new { quantity }, api);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    private protected async Task<(HttpStatusCode Status, JsonElement Body)> Checkout(string customer, object input, ApiProcess? api = null)
    {
        using var response = await fixture.Send("POST", "/api/orders", customer, input, api);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Cancel));
    }
}

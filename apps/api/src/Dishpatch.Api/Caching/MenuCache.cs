using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Dishpatch.Api.Restaurants;
using Dishpatch.Shared.Faults;
using StackExchange.Redis;

namespace Dishpatch.Api.Caching;

/// <summary>
/// The menus in Valkey. The cache may fail at any moment and the menu still comes, from the
/// database: slower, and the metrics show it.
/// </summary>
internal sealed class MenuCache(Valkey valkey, CacheSettings settings, FaultSwitch faults)
{
    private static readonly ActivitySource s_traces = new("Dishpatch.Cache");
    private static readonly Meter s_meter = new("Dishpatch.Cache");
    private static readonly Counter<long> s_operations = s_meter.CreateCounter<long>(
        "dishpatch.cache.operations", description: "Calls to the cache, by operation (get, set, remove) and result");

    /// <param name="load">Reads the menu from the database; null when there is no such restaurant.</param>
    public async Task<Menu?> GetOrLoad(Guid restaurantId, Func<Task<Menu?>> load)
    {
        if (faults.Active(FaultCatalog.CacheDisabled) is not null)
        {
            // A value of its own would tell everybody who looks at the metric what was switched on.
            s_operations.Add(1, new("operation", "get"), new("result", "miss"));
            return await load();
        }

        Menu? menu = null;
        var result = await Call("get", async cache =>
        {
            var json = await cache.StringGetAsync(Key(restaurantId));
            menu = json.IsNull ? null : JsonSerializer.Deserialize<Menu>((byte[])json!, JsonSerializerOptions.Web);
            return menu is null ? "miss" : "hit";
        });
        if (menu is not null)
        {
            return menu;
        }

        menu = await load();
        // After an error there is no second try: with a cache that hangs, it would double the wait.
        if (menu is not null && result == "miss")
        {
            await Call("set", async cache =>
            {
                await cache.StringSetAsync(
                    Key(restaurantId), JsonSerializer.SerializeToUtf8Bytes(menu, JsonSerializerOptions.Web), settings.MenuLifetime);
                return "ok";
            });
        }

        return menu;
    }

    /// <summary>
    /// After a change in the database. If this fails, or if a request that has just read the old menu
    /// stores it a moment later, the old menu lives until its time is up. That is why the lifetime is
    /// short, and why the checkout reads the prices from the database.
    /// </summary>
    public Task Remove(Guid restaurantId) => Call("remove", async cache =>
    {
        await cache.KeyDeleteAsync(Key(restaurantId));
        return "ok";
    });

    // "v1": a new shape of the menu gets a new number, so two versions of the app can run side by side.
    private static RedisKey Key(Guid restaurantId) => $"dishpatch:menu:v1:{restaurantId}";

    private async Task<string> Call(string operation, Func<IDatabase, Task<string>> action)
    {
        using var span = s_traces.StartActivity($"menu cache {operation}", ActivityKind.Client);
        string result;
        try
        {
            result = await action(await valkey.Database());
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or JsonException)
        {
            result = "error";
            span?.SetStatus(ActivityStatusCode.Error);
            span?.SetTag("error.type", exception.GetType().Name);
        }

        span?.SetTag("db.system.name", "redis"); // the name OpenTelemetry has for this protocol
        span?.SetTag("dishpatch.cache.result", result);
        s_operations.Add(1, new("operation", operation), new("result", result));
        return result;
    }
}

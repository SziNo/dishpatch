using System.Diagnostics;
using System.Net;
using Dishpatch.Api.Demo;

namespace Dishpatch.Api.Tests;

public sealed class CommandTests(DemoDatabase demo)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_and_seed_have_nothing_to_do_the_second_time()
    {
        var migrate = await ServiceProcess.Run(Repository.Api, "migrate", demo.OwnerSettings, Cancel);
        var seed = await ServiceProcess.Run(Repository.Api, "seed-demo", demo.OwnerSettings, Cancel);

        Assert.Equal(0, migrate.ExitCode);
        Assert.Contains("\"applied\":0", migrate.Output, StringComparison.Ordinal);
        Assert.Equal(0, seed.ExitCode);
        Assert.Contains("already there", seed.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_command_is_refused()
    {
        var result = await ServiceProcess.Run(Repository.Api, "migrat", demo.OwnerSettings, Cancel);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("No such command", result.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate", "DISHPATCH_DB_OWNER_PASSWORD is not set")]
    [InlineData("--", "DISHPATCH_DB_PASSWORD is not set")]
    [InlineData("--", "DISHPATCH_AUTH_ISSUER must be set")]
    [InlineData("--", "DISHPATCH_AUTH_AUDIENCE is not set")]
    [InlineData("--", "DISHPATCH_CACHE_HOST is not set")]
    [InlineData("--", "DISHPATCH_PAYMENT_URL must be set")]
    [InlineData("--", "DISHPATCH_QUEUE_KITCHEN_URL must be set")]
    public async Task A_missing_setting_is_named(string command, string message)
    {
        var settings = demo.Database.Settings("UNUSED", "dishpatch_api");

        var result = await ServiceProcess.Run(Repository.Api, command, settings, Cancel);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(message, result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_command_ends_with_1_and_does_not_print_the_password()
    {
        var settings = demo.OwnerSettings;
        settings["DISHPATCH_DB_OWNER_PASSWORD"] = "a-wrong-password";

        var result = await ServiceProcess.Run(Repository.Api, "migrate", settings, Cancel);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("28P01", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("a-wrong-password", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_seeded_rows_are_the_generated_ones()
    {
        var data = DemoData.Create();
        var again = DemoData.Create();

        Assert.Equal(12, data.Restaurants.Count);
        Assert.Equal(
            data.Restaurants.SelectMany(Prices),
            again.Restaurants.SelectMany(Prices));
        Assert.Equal(
            data.Restaurants.SelectMany(Prices).Order(StringComparer.Ordinal),
            (await demo.Database.Query("dishpatch_api", "SELECT id || ' ' || price_cents FROM dishpatch.dishes", Cancel))
                .Order(StringComparer.Ordinal));
        // Other tests add people of their own; the demo users share one moment.
        Assert.Equal(["18"], await demo.Database.Query(
            "dishpatch_api", "SELECT count(*) FROM dishpatch.users WHERE created_at = '2026-12-01T08:00:00Z'", Cancel));
        Assert.Equal(["8"], await demo.Database.Query("dishpatch_dispatch", "SELECT count(*) FROM dispatch.couriers", Cancel));

        // A change here breaks the realm, the load generator and every replayed incident.
        Assert.Equal("a2e4cc9a-a001-851a-8d9a-a69d6cfaf9f0", DemoData.SubjectOf("customer-1"));

        static IEnumerable<string> Prices(Dishpatch.Data.Model.Restaurant restaurant) =>
            restaurant.Categories.SelectMany(category => category.Dishes).Select(dish => $"{dish.Id} {dish.PriceCents}");
    }

    [Fact]
    public async Task Readiness_follows_the_database_and_comes_back()
    {
        await using var database = await TestDatabase.Start(Cancel);
        Assert.Equal(0, (await database.RunSetup(Cancel)).ExitCode);
        await using var api = await ServiceProcess.Serve(
            Repository.Api,
            TestIssuer.Settings("http://localhost:1", database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_api")), Cancel);
        Assert.Equal(HttpStatusCode.OK, await Status("/readyz"));

        // Paused, not stopped: connections hang instead of being refused, the harder case.
        await database.Pause(Cancel);
        for (var probe = 0; probe < 3; probe++)
        {
            var start = Stopwatch.GetTimestamp();
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await Status("/readyz"));
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 4); // the limit is 2
        }

        Assert.Equal(HttpStatusCode.OK, await Status("/healthz"));

        await database.Unpause(Cancel);
        var back = Stopwatch.GetTimestamp();
        while (await Status("/readyz") != HttpStatusCode.OK)
        {
            Assert.InRange(Stopwatch.GetElapsedTime(back).TotalSeconds, 0, 20);
        }

        var metrics = await api.Management.GetStringAsync("/metrics", Cancel);
        Assert.Contains("db_client_connection_pool_name=\"dishpatch-api\"", metrics, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", metrics, StringComparison.Ordinal);

        async Task<HttpStatusCode> Status(string path)
        {
            using var response = await api.Management.GetAsync(path, Cancel);
            return response.StatusCode;
        }
    }
}

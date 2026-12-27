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
    [InlineData("sales-report", "DISHPATCH_DB_PASSWORD is not set")]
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
    public async Task The_sales_report_counts_what_was_delivered()
    {
        await using var database = await TestDatabase.Start(Cancel);
        Assert.Equal(0, (await database.RunSetup(Cancel)).ExitCode);
        var owner = database.Settings("DISHPATCH_DB_OWNER_PASSWORD", "dishpatch_owner");
        Assert.Equal(0, (await ServiceProcess.Run(Repository.Api, "migrate", owner, Cancel)).ExitCode);
        Assert.Equal(0, (await ServiceProcess.Run(Repository.Api, "seed-demo", owner, Cancel)).ExitCode);
        // Two dishes of one restaurant, bought together yesterday: 3 of the first for 10.00 each, 1 of the second.
        var dishes = await database.Query("dishpatch_api", """
            SELECT id::text FROM dishpatch.dishes
            WHERE category_id = (SELECT category_id FROM dishpatch.dishes GROUP BY category_id HAVING count(*) > 1 ORDER BY category_id LIMIT 1)
            ORDER BY id LIMIT 2
            """, Cancel);
        await database.Query("dishpatch_api", $"""
            WITH placed AS (
              INSERT INTO dishpatch.orders (id, customer_id, restaurant_id, status, total_cents, delivery_address, created_at, updated_at, checkout_id)
              SELECT gen_random_uuid(), (SELECT id FROM dishpatch.users ORDER BY id LIMIT 1), category.restaurant_id, status, 3500, 'Example Street 1',
                     now() - interval '1 day', now(), gen_random_uuid()
              FROM (VALUES ('delivered'), ('rejected')) AS each (status)
              CROSS JOIN (SELECT restaurant_id FROM dishpatch.menu_categories c JOIN dishpatch.dishes d ON d.category_id = c.id WHERE d.id = '{dishes[0]}') category
              RETURNING id)
            INSERT INTO dishpatch.order_lines (order_id, dish_id, dish_name, unit_price_cents, quantity)
            SELECT placed.id, line.dish_id::uuid, 'Example', line.cents, line.quantity
            FROM placed CROSS JOIN (VALUES ('{dishes[0]}', 1000, 3), ('{dishes[1]}', 500, 1)) AS line (dish_id, cents, quantity)
            RETURNING order_id::text
            """, Cancel);
        var settings = database.Settings("DISHPATCH_DB_PASSWORD", "dishpatch_report");
        settings["DISHPATCH_REPORT_DAYS"] = "2";

        var (exitCode, output) = await ServiceProcess.Run(Repository.Api, "sales-report", settings, Cancel);

        Assert.True(exitCode == 0, output);
        var first = Assert.Single(output.Split('\n'), line => line.Contains($"\"dishId\":\"{dishes[0]}\"", StringComparison.Ordinal));
        Assert.Contains("\"cents\":3000,\"sold\":3", first, StringComparison.Ordinal); // not the rejected one
        Assert.Contains($"\"togetherWith\":\"{dishes[1]}\"", first, StringComparison.Ordinal);
        Assert.Contains("\"service\":\"dishpatch-sales-report\"", first, StringComparison.Ordinal);
        Assert.Contains("Sales report finished", output, StringComparison.Ordinal);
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

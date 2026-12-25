using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Dishpatch.Api.Tests;

public sealed class MigrationTests(DemoDatabase demo)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migrations_build_exactly_the_model()
    {
        await using var context = Context("dishpatch_owner");

        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(Cancel));
    }

    [Fact]
    public async Task Two_migrates_at_once_on_an_empty_database_both_succeed()
    {
        await using var database = await TestDatabase.Start(Cancel);
        Assert.Equal(0, (await database.RunSetup(Cancel)).ExitCode);
        var settings = database.Settings("DISHPATCH_DB_OWNER_PASSWORD", "dishpatch_owner");

        var results = await Task.WhenAll(
            ServiceProcess.Run(Repository.Api, "migrate", settings, Cancel), ServiceProcess.Run(Repository.Api, "migrate", settings, Cancel));

        Assert.All(results, result => Assert.True(result.ExitCode == 0, result.Output));
    }

    [Fact]
    public async Task An_order_is_stored_with_a_readable_status_and_each_step_only_once()
    {
        await using var context = Context();
        var customer = await context.Users.FirstAsync(Cancel);
        var dish = await context.Dishes.FirstAsync(Cancel);
        var restaurant = await context.Restaurants.FirstAsync(Cancel);
        var order = new Order
        {
            CustomerId = customer.Id,
            RestaurantId = restaurant.Id,
            Status = OrderStatus.OnTheWay,
            TotalCents = dish.PriceCents,
            DeliveryAddress = "1 Example Street",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        order.Lines.Add(new OrderLine { DishId = dish.Id, DishName = dish.Name, UnitPriceCents = dish.PriceCents, Quantity = 1 });
        order.Events.Add(new OrderEvent { Status = OrderStatus.Paid, OccurredAt = DateTimeOffset.UtcNow });
        context.Add(order);
        await context.SaveChangesAsync(Cancel);

        Assert.Equal(["on_the_way"], await demo.Database.Query(
            "dishpatch_api", $"SELECT status FROM dishpatch.orders WHERE id = '{order.Id}'", Cancel));
        await using var fresh = Context();
        Assert.Equal(OrderStatus.OnTheWay, (await fresh.Orders.SingleAsync(o => o.Id == order.Id, Cancel)).Status);

        var again = await Assert.ThrowsAsync<PostgresException>(() => demo.Database.Query(
            "dishpatch_api", $"INSERT INTO dishpatch.order_events VALUES ('{order.Id}', 'paid', now())", Cancel));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, again.SqlState);
        var unknown = await Assert.ThrowsAsync<PostgresException>(() => demo.Database.Query(
            "dishpatch_api", $"UPDATE dishpatch.orders SET status = 'lost' WHERE id = '{order.Id}'", Cancel));
        Assert.Equal(PostgresErrorCodes.CheckViolation, unknown.SqlState);
    }

    /// <summary>Normally as the api's own role, so a missing grant shows here too.</summary>
    private DishpatchDbContext Context(string role = "dishpatch_api")
    {
        var options = new DbContextOptionsBuilder<DishpatchDbContext>();
        options.UseDishpatchNpgsql(new NpgsqlConnectionStringBuilder
        {
            Host = demo.Database.Host,
            Port = demo.Database.Port,
            Database = "dishpatch",
            Username = role,
            Password = TestDatabase.Password(role),
        }.ConnectionString);
        return new DishpatchDbContext(options.Options);
    }
}

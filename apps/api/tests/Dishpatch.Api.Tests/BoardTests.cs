using System.Net;
using System.Text.Json;
using Dishpatch.Api.Demo;

namespace Dishpatch.Api.Tests;

/// <summary>The order board without the kitchen: who may press what. The whole way is in the flow tests.</summary>
public sealed class BoardTests(ApiFixture fixture, DemoDatabase demo) : OrderTestBase(fixture, demo)
{
    [Fact]
    public async Task A_button_sends_one_message_to_the_kitchen_and_changes_nothing_itself()
    {
        var (order, staff, _) = await OrderAndStaff();

        Assert.Equal(HttpStatusCode.Accepted, await Press(staff, order, "accept"));

        Assert.Equal([$"{{\"action\": \"accept\", \"orderId\": \"{order}\"}}"], await Commands(order));
        Assert.Equal(["paid"], await Sql($"SELECT status FROM dishpatch.orders WHERE id = '{order}'"));
    }

    [Fact]
    public async Task Only_the_restaurants_own_staff_can_press()
    {
        var (order, staff, other) = await OrderAndStaff();

        Assert.Equal(HttpStatusCode.NotFound, await Press(other, order, "reject"));
        Assert.Equal(HttpStatusCode.Forbidden, await Press(Fixture.DemoToken("admin", "admin"), order, "reject"));
        Assert.Equal(HttpStatusCode.Forbidden, await Press(NewCustomer(), order, "reject"));
        Assert.Equal(HttpStatusCode.Forbidden, await Press(Fixture.Issuer.Token(Guid.NewGuid().ToString(), ["staff"]), order, "reject"));
        Assert.Equal(HttpStatusCode.NotFound, await Press(staff, Guid.NewGuid(), "reject"));
        Assert.Empty(await Commands(order));
        Assert.DoesNotContain($"{order}", (await Fixture.Json("/api/board/orders", other)).GetRawText(), StringComparison.Ordinal);
        Assert.Contains($"{order}", (await Fixture.Json("/api/board/orders", staff)).GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("paid", "ready")]
    [InlineData("accepted", "accept")]
    [InlineData("preparing", "reject")]
    [InlineData("ready", "ready")]
    public async Task A_button_that_does_not_fit_the_status_is_a_conflict(string status, string button)
    {
        var (order, staff, _) = await OrderAndStaff();
        await Sql($"UPDATE dishpatch.orders SET status = '{status}' WHERE id = '{order}' RETURNING id");

        using var response = await Fixture.Send("POST", $"/api/board/orders/{order}/{button}", staff);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("wrong_status", Code(problem.RootElement));
        Assert.Empty(await Commands(order));
    }

    [Fact]
    public async Task The_kitchen_hears_whether_somebody_watches_the_board()
    {
        await using var payments = await FakePayments.Start(Cancel);
        await using var api = await Serve(payments.Url);
        var restaurant = Open[1];
        await Sql($"UPDATE dishpatch.restaurants SET board_seen_at = now() - interval '3 minutes' WHERE id = '{restaurant.Id}' RETURNING id");
        Assert.Equal("false", await StaffedOf(await OrderAt()));

        await Fixture.Json("/api/board/orders", StaffOf(restaurant.Id), api);
        Assert.Equal("true", await StaffedOf(await OrderAt()));

        async Task<Guid> OrderAt()
        {
            var customer = NewCustomer();
            var cart = await Put(customer, restaurant.Categories[0].Dishes[0].Id, 1, api);
            var (status, body) = await Checkout(customer, Input(cart.GetProperty("totalCents").GetInt32()), api);
            Assert.Equal(HttpStatusCode.Created, status);
            return body.GetProperty("id").GetGuid();
        }

        async Task<string> StaffedOf(Guid order) => Assert.Single(await Sql(
            $"SELECT payload->>'staffed' FROM dishpatch.outbox_messages WHERE type = 'order.paid' AND payload->>'orderId' = '{order}'"));
    }

    private string StaffOf(Guid restaurant) =>
        Fixture.Issuer.Token(DemoData.Create().Users.First(user => user.RestaurantId == restaurant).Subject, ["staff"]);

    /// <summary>A paid order at Open[0], a member of its staff, and one of another restaurant.</summary>
    private async Task<(Guid Order, string Staff, string Other)> OrderAndStaff()
    {
        await using var payments = await FakePayments.Start(Cancel);
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);
        var (status, body) = await Checkout(customer, Input(Soup.PriceCents), api);
        Assert.Equal(HttpStatusCode.Created, status);
        return (body.GetProperty("id").GetGuid(), StaffOf(Open[0].Id), StaffOf(Open[1].Id));
    }

    private async Task<HttpStatusCode> Press(string token, Guid order, string button)
    {
        using var response = await Fixture.Send("POST", $"/api/board/orders/{order}/{button}", token);
        return response.StatusCode;
    }

    private Task<List<string>> Commands(Guid order) =>
        Sql($"SELECT payload::text FROM dishpatch.outbox_messages WHERE type = 'kitchen.command' AND payload->>'orderId' = '{order}'");
}

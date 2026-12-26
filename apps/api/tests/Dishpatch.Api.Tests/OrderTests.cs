using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dishpatch.Api.Demo;

namespace Dishpatch.Api.Tests;

/// <summary>From the cart to a paid order.</summary>
public sealed class OrderTests(ApiFixture fixture, DemoDatabase demo) : OrderTestBase(fixture, demo)
{
    [Fact]
    public async Task An_order_goes_from_the_cart_to_paid_with_the_real_provider()
    {
        await using var provider = await ServiceProcess.Serve(
            Repository.PaymentProvider, new Dictionary<string, string> { ["DISHPATCH_PAYMENT_LATENCY_MS"] = "20" }, Cancel);
        await using var api = await Serve(provider.Http.BaseAddress!.ToString());
        var customer = NewCustomer();
        var second = Open[0].Categories[1].Dishes[0];
        await Put(customer, Soup.Id, 2, api);
        var cart = await Put(customer, second.Id, 1, api);
        var total = (2 * Soup.PriceCents) + second.PriceCents;
        Assert.Equal(total, cart.GetProperty("totalCents").GetInt32());
        Assert.Equal(Open[0].Name, cart.GetProperty("restaurant").GetProperty("name").GetString());

        var (status, order) = await Checkout(customer, Input(total), api);

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("Paid", order.GetProperty("status").GetString());
        Assert.Equal(["Placed", "Paid"], order.GetProperty("timeline").EnumerateArray().Select(step => step.GetProperty("status").GetString()));
        Assert.Equal(2, order.GetProperty("lines").GetArrayLength());
        Assert.Empty((await Fixture.Json("/api/cart", customer, api)).GetProperty("items").EnumerateArray());

        var id = order.GetProperty("id").GetGuid();
        Assert.Equal(order.GetRawText(), (await Fixture.Json($"/api/orders/{id}", customer, api)).GetRawText());
        Assert.Equal(id, (await Fixture.Json("/api/orders", customer, api)).GetProperty("items")[0].GetProperty("id").GetGuid());
        using var stranger = await Fixture.Send("GET", $"/api/orders/{id}", NewCustomer(), api: api);
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);

        foreach (var (card, code) in new[] { ("Declined", "payment_declined"), ("InsufficientFunds", "payment_insufficient_funds") })
        {
            await Put(customer, Soup.Id, 1, api);
            var (refused, problem) = await Checkout(customer, Input(Soup.PriceCents, card), api);
            Assert.Equal((HttpStatusCode.PaymentRequired, code), (refused, Code(problem)));
        }

        Assert.Single((await Fixture.Json("/api/cart", customer, api)).GetProperty("items").EnumerateArray()); // kept for another try
        Assert.Equal(1, await api.Metric("dishpatch_payment_duration_seconds_count", "result=\"approved\""));
        Assert.Equal(1, await api.Metric("dishpatch_order_status_changes_total", "status=\"paid\""));
        Assert.Equal(2, await api.Metric("dishpatch_payment_attempts_total", "result=\"declined\""));
        Assert.Equal(2, await api.Metric("dishpatch_order_status_changes_total", "status=\"payment_failed\""));
    }

    [Fact]
    public async Task A_paid_order_leaves_a_message_in_the_same_trace_and_no_typed_text_anywhere()
    {
        const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        await using var payments = await FakePayments.Start(Cancel);
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 3, api);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders")
        {
            Content = JsonContent.Create(Input(3 * Soup.PriceCents)),
        };
        request.Headers.Authorization = new("Bearer", customer);
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");
        using var client = new HttpClient(new SocketsHttpHandler { ActivityHeadersPropagator = null }) { BaseAddress = api.Http.BaseAddress };
        using var response = await client.SendAsync(request, Cancel);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
        var call = Assert.Single(payments.Calls);
        Assert.Equal(id.ToString(), call.Key);
        Assert.StartsWith($"00-{TraceId}-", call.TraceParent, StringComparison.Ordinal);
        var message = Assert.Single(await Sql($"SELECT type || ' ' || trace_parent || ' ' || payload FROM dishpatch.outbox_messages WHERE payload->>'orderId' = '{id}'"));
        Assert.StartsWith($"order.paid 00-{TraceId}-", message, StringComparison.Ordinal);
        Assert.Contains($"\"quantity\": 3", message, StringComparison.Ordinal);
        await Eventually.True(() => api.Output.Contains($"Order {id} is paid", StringComparison.Ordinal));
        Assert.DoesNotContain("Typed", api.Output + message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_same_checkout_many_times_is_one_order_and_one_message()
    {
        await using var payments = await FakePayments.Start(Cancel);
        payments.Behaviour = async (_, context) =>
        {
            await Task.Delay(200, Cancel);
            await FakePayments.Approve(context);
        };
        await using var api = await Serve(payments.Url);
        var customer = NewCustomer();
        await Put(customer, Soup.Id, 1, api);
        var input = Input(Soup.PriceCents);

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Checkout(customer, input, api)));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Created, answer.Status));
        var id = Assert.Single(answers.Select(answer => answer.Body.GetProperty("id").GetGuid()).Distinct());
        Assert.All(answers, answer => Assert.Equal("Paid", answer.Body.GetProperty("status").GetString()));
        Assert.Single(payments.Calls.Select(call => call.Key).Distinct());
        Assert.Equal(["1"], await Sql($"SELECT count(*) FROM dishpatch.outbox_messages WHERE payload->>'orderId' = '{id}'"));
        Assert.Equal(1, (await Fixture.Json("/api/orders", customer, api)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task There_is_no_order_when_something_has_changed()
    {
        var customer = NewCustomer();
        Assert.Equal((HttpStatusCode.Conflict, "cart_empty"), await Refused(1));

        await Put(customer, Soup.Id, 1);
        Assert.Equal((HttpStatusCode.Conflict, "total_changed"), await Refused(Soup.PriceCents - 1));

        var closed = DemoData.Create().Restaurants.Single(restaurant => !restaurant.AcceptingOrders).Categories[0].Dishes[0];
        using (var mixed = await Fixture.Send("PUT", $"/api/cart/items/{closed.Id}", customer, new { quantity = 1 }))
        {
            Assert.Equal((HttpStatusCode.Conflict, "other_restaurant"), (mixed.StatusCode, Code(await mixed.Content.ReadFromJsonAsync<JsonElement>(Cancel))));
        }

        using (await Fixture.Send("DELETE", "/api/cart", customer))
        {
            await Put(customer, closed.Id, 1);
        }

        Assert.Equal((HttpStatusCode.Conflict, "restaurant_closed"), await Refused(closed.PriceCents));

        // A dish that an admin takes off the menu for today: one nobody else uses in the tests.
        using (await Fixture.Send("DELETE", "/api/cart", customer))
        {
            var dish = Open[^1].Categories[^1].Dishes[^1]; // it stays switched off, so no other test may order it
            await Put(customer, dish.Id, 1);
            using var off = await Fixture.Send("PUT", $"/api/admin/dishes/{dish.Id}", Fixture.DemoToken("admin", "admin"), new
            {
                name = dish.Name,
                description = dish.Description,
                priceCents = dish.PriceCents,
                available = false,
                position = dish.Position,
            });
            Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
            Assert.Equal((HttpStatusCode.Conflict, "dish_unavailable"), await Refused(dish.PriceCents));
        }

        Assert.Equal(0, (await Fixture.Json("/api/orders", customer)).GetProperty("total").GetInt32());

        async Task<(HttpStatusCode, string?)> Refused(int total)
        {
            var (status, problem) = await Checkout(customer, Input(total));
            return (status, Code(problem));
        }
    }

    [Fact]
    public async Task Clicks_at_once_cannot_mix_two_restaurants()
    {
        for (var round = 0; round < 10; round++)
        {
            var customer = NewCustomer();
            var dishes = Open.Take(2).SelectMany(restaurant => restaurant.Categories[0].Dishes.Take(2)).ToList();

            var statuses = await Task.WhenAll(dishes.Select(async dish =>
            {
                using var response = await Fixture.Send("PUT", $"/api/cart/items/{dish.Id}", customer, new { quantity = 1 });
                return response.StatusCode;
            }));

            Assert.Equal(2, statuses.Count(status => status == HttpStatusCode.OK));
            Assert.Equal(2, statuses.Count(status => status == HttpStatusCode.Conflict));
            Assert.Equal(2, (await Fixture.Json("/api/cart", customer)).GetProperty("items").GetArrayLength());
        }
    }

    [Fact]
    public async Task Wrong_input_is_refused()
    {
        var customer = NewCustomer();
        foreach (var quantity in new[] { 0, -1, 100 })
        {
            using var response = await Fixture.Send("PUT", $"/api/cart/items/{Soup.Id}", customer, new { quantity });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var unknown = await Fixture.Send("PUT", $"/api/cart/items/{Guid.NewGuid()}", customer, new { quantity = 1 });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        foreach (var body in new object[]
        {
            Input(1, address: ""), Input(1, address: new string('a', 201)), Input(1, card: "4111111111111111"),
            new { checkoutId = Guid.Empty, expectedTotalCents = 1, deliveryAddress = "a", note = "", card = "Valid" },
            new { expectedTotalCents = 1, deliveryAddress = "a", note = "", card = "Valid" },
        })
        {
            using var response = await Fixture.Send("POST", "/api/orders", customer, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        foreach (var (method, path) in new[] { ("GET", "/api/cart"), ("POST", "/api/orders"), ("GET", "/api/orders") })
        {
            using var response = await Fixture.Send(method, path, null);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}

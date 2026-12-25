using System.Diagnostics;
using System.Text.Json;
using Dishpatch.Api.Payments;
using Dishpatch.Api.Restaurants;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Shared.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Orders;

/// <summary>
/// From the cart to a paid order, in three steps: the order is stored as "placed", the provider is
/// asked, the answer is stored. No transaction and no database connection is held while the
/// provider thinks, so a slow provider cannot use up the pool.
/// </summary>
internal sealed class Checkout(
    DishpatchDbContext database, CartStore carts, PaymentClient payments, CityClock clock, TimeProvider time, ILoggerFactory loggers)
{
    private readonly ILogger _logger = loggers.CreateLogger("Dishpatch.Orders");

    public enum Refusal
    {
        CartEmpty,
        RestaurantClosed,
        DishUnavailable,
        TotalChanged,
    }

    /// <summary>Either an order (paid or not) or the reason why there is none.</summary>
    public async Task<(Guid OrderId, Refusal? Refusal)> Place(Guid customerId, CheckoutInput input, CancellationToken cancel)
    {
        var (order, refusal) = await Create(customerId, input, cancel);
        if (order is null)
        {
            return (default, refusal);
        }

        // "Placed" is a new order, or one whose first request died before it stored the answer. In
        // both cases ask the provider; with the same key it is the same payment.
        if (order.Status == OrderStatus.Placed)
        {
            // From here on a customer who closes the page changes nothing: the payment is on its way.
            var payment = await payments.Authorize(order.Id, order.TotalCents, input.Card, CancellationToken.None);
            await Finish(order, payment);
        }

        return (order.Id, null);
    }

    private async Task<(Order? Order, Refusal? Refusal)> Create(Guid customerId, CheckoutInput input, CancellationToken cancel)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        await carts.Lock(customerId, cancel);
        var existing = await database.Orders.AsNoTracking()
            .SingleOrDefaultAsync(o => o.CustomerId == customerId && o.CheckoutId == input.CheckoutId, cancel);
        if (existing is not null)
        {
            return (existing, null);
        }

        // The prices of this moment, from the database: the menu cache may be a minute old.
        var rows = await carts.Rows(customerId, cancel);
        if (rows.Count == 0)
        {
            return (null, Refusal.CartEmpty);
        }

        if (!clock.IsOpen(rows[0].Restaurant))
        {
            return (null, Refusal.RestaurantClosed);
        }

        if (rows.Exists(row => !row.Dish.Available))
        {
            return (null, Refusal.DishUnavailable);
        }

        var total = CartStore.Total(rows);
        if (total != input.ExpectedTotalCents)
        {
            return (null, Refusal.TotalChanged);
        }

        var now = time.GetUtcNow();
        var order = new Order
        {
            CheckoutId = input.CheckoutId,
            CustomerId = customerId,
            RestaurantId = rows[0].Restaurant.Id,
            Status = OrderStatus.Placed,
            TotalCents = total,
            DeliveryAddress = input.DeliveryAddress,
            Note = input.Note.Length == 0 ? null : input.Note,
            CreatedAt = now,
            UpdatedAt = now,
        };
        order.Lines.AddRange(rows.Select(row => new OrderLine
        {
            OrderId = order.Id,
            DishId = row.Dish.Id,
            DishName = row.Dish.Name,
            UnitPriceCents = row.Dish.PriceCents,
            Quantity = row.Item.Quantity,
        }));
        order.Events.Add(new OrderEvent { OrderId = order.Id, Status = OrderStatus.Placed, OccurredAt = now });
        database.Orders.Add(order);
        await database.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        OrderMetrics.Reached(_logger, order.Id, OrderStatus.Placed);
        return (order, null);
    }

    /// <summary>The answer, the message for the kitchen and the empty cart: all of it or none of it.</summary>
    private async Task Finish(Order order, PaymentResult payment)
    {
        var status = payment.Failure is null ? OrderStatus.Paid : OrderStatus.PaymentFailed;
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync();
        // Only from "placed": when the same checkout runs twice at once, one of them writes.
        var changed = await database.Orders.Where(o => o.Id == order.Id && o.Status == OrderStatus.Placed).ExecuteUpdateAsync(
            o => o
                .SetProperty(x => x.Status, status)
                .SetProperty(x => x.PaymentId, payment.PaymentId)
                .SetProperty(x => x.PaymentFailure, payment.Failure)
                .SetProperty(x => x.UpdatedAt, now));
        if (changed == 0)
        {
            return;
        }

        database.Add(new OrderEvent { OrderId = order.Id, Status = status, OccurredAt = now });
        if (status == OrderStatus.Paid)
        {
            var lines = await database.Set<OrderLine>().AsNoTracking().Where(line => line.OrderId == order.Id).ToListAsync();
            var preparationSeconds = await database.Restaurants
                .Where(restaurant => restaurant.Id == order.RestaurantId)
                .Select(restaurant => restaurant.PreparationSeconds)
                .SingleAsync();
            var message = new OrderPaid(
                order.Id, order.RestaurantId, preparationSeconds, lines.ConvertAll(line => new OrderPaid.Line(line.DishId, line.Quantity)));
            database.OutboxMessages.Add(new OutboxMessage
            {
                Type = OrderPaid.Type,
                Payload = JsonSerializer.Serialize(message, JsonSerializerOptions.Web),
                TraceParent = Activity.Current?.Id,
                CreatedAt = now,
            });
            await carts.Remove(order.CustomerId, null, CancellationToken.None);
        }

        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        OrderMetrics.Reached(_logger, order.Id, status);
    }
}

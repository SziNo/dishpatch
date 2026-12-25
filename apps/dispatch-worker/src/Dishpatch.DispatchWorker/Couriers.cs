using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Messaging;
using Dishpatch.Messaging.Messages;
using Dishpatch.Shared.Faults;

namespace Dishpatch.DispatchWorker;

/// <summary>The simulated couriers on their way.</summary>
internal sealed partial class Couriers(
    IServiceScopeFactory scopes, SimulationSpeed speed, FaultSwitch faults, TimeProvider time, ILogger<Couriers> logger)
    : SimulationLoop<Delivery>(scopes, time, logger)
{
    /// <summary>Between the restaurant's counter and the road.</summary>
    private const int LeaveSeconds = 2;

    protected override void Advance(DishpatchDbContext database, Delivery work, DateTimeOffset now)
    {
        if (work.Status == DeliveryStatus.OnTheWay && faults.Active(FaultCatalog.DispatchStuck) is not null)
        {
            work.NextStepAt = now + TimeSpan.FromSeconds(5); // when the fault is over, the courier arrives
            return;
        }

        (work.Status, var status, work.NextStepAt) = work.Status switch
        {
            DeliveryStatus.Assigned => (DeliveryStatus.PickedUp, OrderStatus.PickedUp, now + speed.Around(LeaveSeconds)),
            DeliveryStatus.PickedUp => (DeliveryStatus.OnTheWay, OrderStatus.OnTheWay, now + speed.Around(work.DeliverySeconds)),
            _ => (DeliveryStatus.Delivered, OrderStatus.Delivered, (DateTimeOffset?)null),
        };
        work.UpdatedAt = now;
        database.AddMessage<DispatchOutboxMessage>(OrderStatusChanged.Type, new OrderStatusChanged(work.OrderId, status, now), now);
        Moved(logger, work.OrderId, work.CourierId, EnumText.Of(work.Status));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The delivery of order {OrderId} by courier {CourierId} is {DeliveryStatus}")]
    private static partial void Moved(ILogger logger, Guid orderId, Guid courierId, string deliveryStatus);
}

using Dishpatch.Data;
using Dishpatch.Shared.Faults;

namespace Dishpatch.Api.Restaurants;

/// <summary>
/// The fault db.slow-query. The endpoint does not take the FaultSwitch itself: the types of a method's
/// parameters are in every stack trace, and an AI that reads the logs must not find the answer there.
/// </summary>
internal sealed class RestaurantList(FaultSwitch faults)
{
    public Task Prepare(DishpatchDbContext database, CancellationToken cancel) =>
        faults.Hits(FaultCatalog.SlowQuery, out var slow) ? RestaurantQuery.Prepare(database, slow.Delay, cancel) : Task.CompletedTask;
}

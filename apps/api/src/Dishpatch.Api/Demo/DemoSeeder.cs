using Dishpatch.Data;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Demo;

internal static class DemoSeeder
{
    /// <summary>Writes the demo data once, all or nothing. It never changes data that is there.</summary>
    /// <returns>False when the demo data was already there.</returns>
    public static async Task<bool> Seed(DishpatchDbContext context, DemoData data, CancellationToken cancel)
    {
        var first = data.Restaurants[0].Id;
        if (await context.Restaurants.AnyAsync(restaurant => restaurant.Id == first, cancel))
        {
            return false;
        }

        context.AddRange(data.Restaurants);
        context.AddRange(data.Users);
        context.AddRange(data.Couriers);
        await context.SaveChangesAsync(cancel); // one transaction
        return true;
    }
}

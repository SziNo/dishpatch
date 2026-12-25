using Dishpatch.Data.Model;

namespace Dishpatch.Api.Restaurants;

/// <summary>Opening hours are in the city's own time; everything else in the system is in UTC.</summary>
internal sealed class CityClock(TimeProvider time, TimeZoneInfo zone)
{
    public bool IsOpen(Restaurant restaurant) =>
        restaurant.AcceptingOrders
        && IsWithin(restaurant.OpeningHours, TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);

    internal static bool IsWithin(IReadOnlyCollection<OpeningHours> week, DateTime local)
    {
        var now = TimeOnly.FromDateTime(local);
        var yesterday = local.AddDays(-1).DayOfWeek;
        return week.Any(day =>
        {
            var overMidnight = day.Closes <= day.Opens;
            return (day.Day == local.DayOfWeek && now >= day.Opens && (overMidnight || now < day.Closes))
                || (day.Day == yesterday && overMidnight && now < day.Closes);
        });
    }
}

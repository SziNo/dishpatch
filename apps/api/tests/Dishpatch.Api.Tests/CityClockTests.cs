using Dishpatch.Api.Restaurants;
using Dishpatch.Data.Model;

namespace Dishpatch.Api.Tests;

public sealed class CityClockTests
{
    // 2026-12-04 is a Friday.
    [Theory]
    [InlineData("11:00", "22:00", "2026-12-04T10:59", false)]
    [InlineData("11:00", "22:00", "2026-12-04T11:00", true)]
    [InlineData("11:00", "22:00", "2026-12-04T21:59", true)]
    [InlineData("11:00", "22:00", "2026-12-04T22:00", false)]
    [InlineData("11:00", "22:00", "2026-12-05T12:00", false)]
    [InlineData("18:00", "02:00", "2026-12-04T01:00", false)] // the night before Friday
    [InlineData("18:00", "02:00", "2026-12-04T23:59", true)]
    [InlineData("18:00", "02:00", "2026-12-05T01:59", true)]
    [InlineData("18:00", "02:00", "2026-12-05T02:00", false)]
    [InlineData("00:00", "00:00", "2026-12-04T00:00", true)]
    [InlineData("00:00", "00:00", "2026-12-04T23:59", true)]
    [InlineData("00:00", "00:00", "2026-12-05T00:00", false)]
    public void Open_on_fridays(string opens, string closes, string local, bool open)
    {
        OpeningHours[] week = [Friday(opens, closes)];

        Assert.Equal(open, CityClock.IsWithin(week, DateTime.Parse(local, null)));
    }

    // 10:30 UTC is 11:30 in Budapest in winter and 12:30 in summer.
    [Theory]
    [InlineData("2026-12-04T10:30:00Z", true, false)]
    [InlineData("2026-07-03T10:30:00Z", true, true)]
    [InlineData("2026-07-03T10:30:00Z", false, false)]
    public void The_hours_are_the_citys_and_a_closed_switch_wins(string utc, bool acceptingOrders, bool open)
    {
        var restaurant = new Restaurant { Name = "", Cuisine = "", Description = "", AcceptingOrders = acceptingOrders };
        restaurant.OpeningHours.Add(Friday("12:00", "13:00"));
        var clock = new CityClock(new FixedTime(DateTimeOffset.Parse(utc, null)), TimeZoneInfo.FindSystemTimeZoneById("Europe/Budapest"));

        Assert.Equal(open, clock.IsOpen(restaurant));
    }

    private static OpeningHours Friday(string opens, string closes) =>
        new() { Day = DayOfWeek.Friday, Opens = TimeOnly.Parse(opens, null), Closes = TimeOnly.Parse(closes, null) };

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

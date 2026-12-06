using Microsoft.Extensions.Configuration;
using PharmacyAPI.Services;

namespace PharmacyAPI.Tests.Unit;

public class BusinessClockTests
{
    private static readonly BusinessClock Clock = new(
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Orders:TimeZone"] = "Africa/Cairo" })
            .Build());

    [Fact]
    public void Month_range_is_cairo_midnight_in_utc()
    {
        // Egypt is UTC+2 in winter.
        var (start, end) = Clock.MonthRange(2026, 12);

        Assert.Equal(new DateTime(2026, 11, 30, 22, 0, 0), start);
        Assert.Equal(new DateTime(2026, 12, 31, 22, 0, 0), end);
    }

    [Fact]
    public void Month_range_handles_summer_time()
    {
        // Egypt is UTC+3 in summer.
        var (start, _) = Clock.MonthRange(2027, 7);

        Assert.Equal(new DateTime(2027, 6, 30, 21, 0, 0), start);
    }

    [Fact]
    public void Local_date_in_the_summer_time_gap_does_not_throw()
    {
        // Midnight on the last Friday of April 2027 doesn't exist in Cairo.
        var utc = Clock.ToUtc(new DateTime(2027, 4, 30));

        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(new DateTime(2027, 4, 29, 22, 0, 0), utc);
    }

    [Fact]
    public void Utc_dates_are_kept_and_unspecified_dates_are_local()
    {
        var utc = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(utc, Clock.ToUtc(utc));

        Assert.Equal(
            new DateTime(2026, 12, 5, 8, 0, 0),
            Clock.ToUtc(new DateTime(2026, 12, 5, 10, 0, 0)));
    }

    [Fact]
    public void Relative_month_crosses_year_boundaries()
    {
        var (y, m) = Clock.RelativeMonth(0);
        var (py, pm) = Clock.RelativeMonth(-1);

        var expected = new DateTime(y, m, 1).AddMonths(-1);
        Assert.Equal((expected.Year, expected.Month), (py, pm));

        var (ly, lm) = Clock.RelativeMonth(-12);
        Assert.Equal((y - 1, m), (ly, lm));
    }
}

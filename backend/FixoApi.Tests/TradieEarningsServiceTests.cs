using FixoApi.Data;
using FixoApi.Services.Payout;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FixoApi.Tests;

/// <summary>The earnings week is sent as Pacific/Auckland calendar dates, both ends inclusive.</summary>
public class TradieEarningsServiceTests
{
    [Theory]
    // Monday evening NZ.
    [InlineData("2026-12-28T08:00:00Z", "2026-12-28", "2027-01-03")]
    // Sunday 23:30 and Monday 00:30 NZ: both are still Sunday in UTC.
    [InlineData("2026-12-27T10:30:00Z", "2026-12-21", "2026-12-27")]
    [InlineData("2026-12-27T11:30:00Z", "2026-12-28", "2027-01-03")]
    // Weeks in which daylight saving ends and starts.
    [InlineData("2027-04-01T00:00:00Z", "2027-03-29", "2027-04-04")]
    [InlineData("2027-09-22T00:00:00Z", "2027-09-20", "2027-09-26")]
    public async Task Week_dates_are_NZ_calendar_days(string nowUtc, string first, string last)
    {
        using var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTimeOffset.Parse(nowUtc, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime;

        var result = await new TradieEarningsService(db).GetAsync("tradie", now);

        Assert.Equal(first, result.PeriodStartDate);
        Assert.Equal(last, result.PeriodEndDate);
    }
}

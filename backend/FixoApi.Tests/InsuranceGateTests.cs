using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using FixoApi.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using Xunit;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>13b A10 — a service marked "requires insurance" only goes to tradies with a current certificate.</summary>
public class InsuranceGateTests
{
    private static Point Akl(double lat = 0) => new(174.7633, -36.8485 + lat) { SRID = 4326 };

    private static async Task<(MatchingService Sut, FixoDbContext Db, Job Job)> SetUpAsync(
        bool requiresInsurance, bool tradieInsured)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        db.Services.Add(new Service
        {
            Id = 1, Name = "Roofing", Category = TradeCategory.Plumber, RequiresInsurance = requiresInsurance,
        });
        db.Users.AddRange(
            new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" },
            new ApplicationUser { Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R" });
        db.TradieProfiles.Add(new TradieProfile
        {
            Id = 1, UserId = "tr", TradeType = "Plumber", IsVerified = true, IsAvailable = true,
            Location = Akl(0.01), HasInsurance = tradieInsured,
        });
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 1, HourlyRate = 90m });
        var job = new Job
        {
            Id = 1, HomeownerId = "ho", Title = "Roof", Category = TradeCategory.Plumber, ServiceId = 1,
            Status = JobStatus.Requested, Location = Akl(),
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var sut = new MatchingService(db, null!, null!, null!, null!,
            new ConfigurationBuilder().Build(), NullLogger<MatchingService>.Instance);
        return (sut, db, job);
    }

    private static async Task<int[]> CountsAsync(MatchingService sut, Job job) =>
    [
        (await sut.FindMatchesAsync(job)).Count,
        (await sut.FindTradiesForServiceAsync(-36.8485, 174.7633, 1)).Count,
        (await sut.GetTradieListForJobAsync(job, new TradieListQuery())).Count,
        (await sut.RankTradiesAsync(job)).Count,
    ];

    [Fact]
    public async Task An_uninsured_tradie_is_not_offered_an_insurance_service_on_any_path()
    {
        var (sut, db, job) = await SetUpAsync(requiresInsurance: true, tradieInsured: false);
        using var _ = db;
        Assert.Equal(new[] { 0, 0, 0, 0 }, await CountsAsync(sut, job));
        Assert.Equal(IneligibilityReason.NoInsurance,
            await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, null, 25));
        Assert.Equal(IneligibilityReason.NoInsurance,
            await TradieEligibility.CheckBookingAsync(db, "tr", "ho", 1));
    }

    [Fact]
    public async Task An_insured_tradie_is_offered_it()
    {
        var (sut, db, job) = await SetUpAsync(requiresInsurance: true, tradieInsured: true);
        using var _ = db;
        Assert.Equal(new[] { 1, 1, 1, 1 }, await CountsAsync(sut, job));
        Assert.Null(await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, null, 25));
    }

    [Fact]
    public async Task A_service_that_does_not_require_insurance_ignores_it()
    {
        var (sut, db, job) = await SetUpAsync(requiresInsurance: false, tradieInsured: false);
        using var _ = db;
        Assert.Equal(new[] { 1, 1, 1, 1 }, await CountsAsync(sut, job));
    }

    [Fact]
    public async Task Switching_the_requirement_on_and_off_takes_effect_straight_away()
    {
        var (sut, db, job) = await SetUpAsync(requiresInsurance: false, tradieInsured: false);
        using var _ = db;
        var service = await db.Services.SingleAsync();
        service.RequiresInsurance = true;
        await db.SaveChangesAsync();
        Assert.Equal(new[] { 0, 0, 0, 0 }, await CountsAsync(sut, job));
        service.RequiresInsurance = false;
        await db.SaveChangesAsync();
        Assert.Equal(new[] { 1, 1, 1, 1 }, await CountsAsync(sut, job));
    }

    [Fact]
    public void The_admin_card_reports_the_insurance_reason_per_service()
    {
        var rates = new[]
        {
            new RateFact(1, "Roofing", false, null, RequiresInsurance: true),
            new RateFact(2, "Painting", false, null),
        };
        var reasons = EligibilityReasons.ForProfile(true, true, true, true, true, rates, [], hasInsurance: false);
        var r = Assert.Single(reasons);
        Assert.Equal(EligibilityReasons.NoInsurance, r.Code);
        Assert.Equal("Roofing", r.ServiceName);
        Assert.Empty(EligibilityReasons.ForProfile(true, true, true, true, true, rates, [], hasInsurance: true));
    }
}

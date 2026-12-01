using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using Xunit;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>13b A2 — a licence only opens a service when its board matches and it has not expired.</summary>
public class LicenceBoardTests
{
    private static Point Akl(double lat = 0) => new(174.7633, -36.8485 + lat) { SRID = 4326 };

    private static TradieCredential Licence(string? board, DateTime? expires = null,
        CredentialStatus status = CredentialStatus.Approved) => new()
    {
        TradieProfileId = 1, Type = CredentialType.License, Status = status,
        FileKey = "k", OriginalFileName = "l.pdf", LicenceBoard = board, LicenceExpiresUtc = expires,
    };

    // ── The rule itself ──────────────────────────────────────────────────────

    [Fact]
    public void Matching_board_and_unexpired_is_accepted()
    {
        var c = Licence("PGDB", DateTime.UtcNow.AddDays(10));
        Assert.True(LicenceRules.Satisfies(c, "PGDB", DateTime.UtcNow));
    }

    [Fact]
    public void Wrong_board_is_refused()
    {
        var c = Licence("EWRB", DateTime.UtcNow.AddDays(10));
        Assert.False(LicenceRules.Satisfies(c, "PGDB", DateTime.UtcNow));
    }

    [Fact]
    public void Expired_licence_is_refused()
    {
        var c = Licence("PGDB", DateTime.UtcNow.AddMinutes(-1));
        Assert.False(LicenceRules.Satisfies(c, "PGDB", DateTime.UtcNow));
    }

    [Fact]
    public void Service_with_no_board_accepts_any_board()
    {
        var c = Licence("EWRB", DateTime.UtcNow.AddDays(10));
        Assert.True(LicenceRules.Satisfies(c, null, DateTime.UtcNow));
    }

    [Fact]
    public void Pending_or_non_licence_documents_never_count()
    {
        Assert.False(LicenceRules.Satisfies(
            Licence("PGDB", status: CredentialStatus.Pending), "PGDB", DateTime.UtcNow));
        var insurance = Licence("PGDB");
        insurance.Type = CredentialType.Insurance;
        Assert.False(LicenceRules.Satisfies(insurance, "PGDB", DateTime.UtcNow));
    }

    [Fact]
    public void Board_names_are_normalised_to_upper_case()
    {
        Assert.Equal("PGDB", LicenceRules.NormaliseBoard("  pgdb "));
        Assert.Null(LicenceRules.NormaliseBoard("  "));
    }

    [Fact]
    public void A_licence_runs_through_its_expiry_day()
    {
        var expiry = LicenceRules.ExpiryInstant(new DateTime(2027, 3, 10));
        Assert.Equal(new DateTime(2027, 3, 11, 0, 0, 0, DateTimeKind.Utc), expiry);
    }

    // ── Through the matching queries and the eligibility rule ────────────────

    private static async Task<(MatchingService Sut, FixoDbContext Db, Job Job)> SetUpAsync(
        TradieCredential? licence)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        db.Services.Add(new Service
        {
            Id = 1, Name = "Plumbing", Category = TradeCategory.Plumber,
            RequiresLicence = true, LicenceBoard = "PGDB",
        });
        db.Users.AddRange(
            new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" },
            new ApplicationUser { Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R" });
        db.TradieProfiles.Add(new TradieProfile
        {
            Id = 1, UserId = "tr", TradeType = "Plumber", IsVerified = true, IsAvailable = true, Location = Akl(0.01),
        });
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 1, HourlyRate = 90m });
        if (licence != null) db.TradieCredentials.Add(licence);
        var job = new Job
        {
            Id = 1, HomeownerId = "ho", Title = "Tap", Category = TradeCategory.Plumber, ServiceId = 1,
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
    public async Task Right_board_is_suggested_on_every_path()
    {
        var (sut, db, job) = await SetUpAsync(Licence("PGDB", DateTime.UtcNow.AddDays(30)));
        using var _ = db;
        Assert.Equal(new[] { 1, 1, 1, 1 }, await CountsAsync(sut, job));
        Assert.Null(await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, null, 25));
    }

    [Fact]
    public async Task Electrical_board_cannot_open_plumbing_on_any_path()
    {
        var (sut, db, job) = await SetUpAsync(Licence("EWRB", DateTime.UtcNow.AddDays(30)));
        using var _ = db;
        Assert.Equal(new[] { 0, 0, 0, 0 }, await CountsAsync(sut, job));
        Assert.Equal(IneligibilityReason.NotLicensed,
            await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, null, 25));
    }

    [Fact]
    public async Task Expired_licence_stops_matching_on_every_path()
    {
        var (sut, db, job) = await SetUpAsync(Licence("PGDB", DateTime.UtcNow.AddHours(-1)));
        using var _ = db;
        Assert.Equal(new[] { 0, 0, 0, 0 }, await CountsAsync(sut, job));
        Assert.Equal(IneligibilityReason.NotLicensed,
            await TradieEligibility.CheckBookingAsync(db, "tr", "ho", 1));
    }

    [Fact]
    public async Task Switching_the_requirement_off_lets_an_unlicensed_tradie_through()
    {
        var (sut, db, job) = await SetUpAsync(null);
        using var _ = db;
        Assert.Equal(new[] { 0, 0, 0, 0 }, await CountsAsync(sut, job));

        var service = await db.Services.SingleAsync();
        service.RequiresLicence = false;
        await db.SaveChangesAsync();

        Assert.Equal(new[] { 1, 1, 1, 1 }, await CountsAsync(sut, job));
    }
}

/// <summary>13b D3 — an Identity document is part of the credentials step.</summary>
public class ReadinessIdentityTests
{
    private static ReadinessFacts Facts(bool identity, bool verified = false) => new(
        HasLocation: true, ScheduleDays: 5, HasTrade: true, RateCount: 2,
        PendingCredentials: 1, RejectedCredentials: 0, ApprovedCredentials: 0,
        HasPayoutDetails: true, HasBusinessProfile: true,
        IsVerified: verified, IsActive: true, IdentitySubmitted: identity);

    [Fact]
    public void A_licence_alone_leaves_the_credentials_step_open()
    {
        var r = TradieReadiness.Evaluate(Facts(identity: false));
        Assert.Equal(TradieReadinessStates.Incomplete, r.State);
        Assert.Contains("credentials", r.Missing);
        Assert.Equal("identity_missing", r.Items.Single(i => i.Code == "credentials").Detail);
    }

    [Fact]
    public void An_identity_document_in_review_moves_to_waiting()
    {
        Assert.Equal(TradieReadinessStates.WaitingForReview,
            TradieReadiness.Evaluate(Facts(identity: true)).State);
    }
}

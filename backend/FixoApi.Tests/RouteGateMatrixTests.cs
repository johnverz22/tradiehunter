using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using Xunit;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>
/// 13b G2 — one table of tradie situations against every route that offers work, so a gate
/// cannot be applied on one path and forgotten on another. Each row says whether the tradie may
/// receive the job on: quick match, find-a-tradie search, the tradie list, ranked offers, the
/// board notification, and the eligibility rule itself.
/// </summary>
public class RouteGateMatrixTests
{
    public enum Situation
    {
        Ready, NoLicence, WrongBoard, ExpiredLicence, NoInsurance, Blocked, OutOfArea, Unavailable, Unverified,
    }

    private static Point Akl(double lat = 0) => new(174.7633, -36.8485 + lat) { SRID = 4326 };

    private sealed class Notes : INotificationService
    {
        public List<string> Notified { get; } = [];
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null, bool c = false,
            string? s = null, string? e = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d,
            CriticalNoticeModel n, bool c = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SendPushToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null,
            CancellationToken ct = default) => Task.FromResult(false);
        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default)
        { Notified.Add(userId); return Task.CompletedTask; }
        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static async Task<(FixoDbContext Db, MatchingService Sut, Job Job)> SetUpAsync(Situation s)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        // A plumbing service that needs a PGDB licence and insurance.
        db.Services.Add(new Service
        {
            Id = 1, Name = "Plumbing", Category = TradeCategory.Plumber,
            RequiresLicence = true, LicenceBoard = "PGDB", RequiresInsurance = true,
        });
        db.Users.AddRange(
            new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" },
            new ApplicationUser { Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R" });
        db.TradieProfiles.Add(new TradieProfile
        {
            Id = 1, UserId = "tr", TradeType = "Plumber",
            IsVerified = s != Situation.Unverified,
            IsAvailable = s != Situation.Unavailable,
            HasInsurance = s != Situation.NoInsurance,
            Location = s == Situation.OutOfArea ? Akl(1.0) : Akl(0.01),
        });
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 1, HourlyRate = 90m });

        var board = s == Situation.WrongBoard ? "EWRB" : "PGDB";
        var expires = s == Situation.ExpiredLicence ? DateTime.UtcNow.AddDays(-1) : DateTime.UtcNow.AddDays(90);
        if (s != Situation.NoLicence)
            db.TradieCredentials.Add(new TradieCredential
            {
                TradieProfileId = 1, Type = CredentialType.License, Status = CredentialStatus.Approved,
                FileKey = "k", OriginalFileName = "l.pdf", LicenceBoard = board, LicenceExpiresUtc = expires,
            });
        if (s == Situation.Blocked)
            db.UserBlocks.Add(new UserBlock { BlockerId = "ho", BlockedId = "tr" });

        var job = new Job
        {
            Id = 1, HomeownerId = "ho", Title = "Tap", Category = TradeCategory.Plumber, ServiceId = 1,
            Status = JobStatus.Requested, Location = Akl(), OpenToBoard = true,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var sut = new MatchingService(db, null!, null!, null!, null!,
            new ConfigurationBuilder().Build(), NullLogger<MatchingService>.Instance);
        return (db, sut, job);
    }

    /// <summary>Whether the tradie should be offered the job. The service search has no homeowner, so a block only applies once the request is made.</summary>
    private static bool Expected(Situation s) => s == Situation.Ready;

    [Theory]
    [InlineData(Situation.Ready)]
    [InlineData(Situation.NoLicence)]
    [InlineData(Situation.WrongBoard)]
    [InlineData(Situation.ExpiredLicence)]
    [InlineData(Situation.NoInsurance)]
    [InlineData(Situation.Blocked)]
    [InlineData(Situation.OutOfArea)]
    [InlineData(Situation.Unavailable)]
    [InlineData(Situation.Unverified)]
    public async Task Every_route_agrees_on_who_may_be_offered_the_job(Situation s)
    {
        var (db, sut, job) = await SetUpAsync(s);
        using var _ = db;
        var expected = Expected(s);

        Assert.Equal(expected, (await sut.FindMatchesAsync(job)).Count == 1);
        Assert.Equal(expected, (await sut.GetTradieListForJobAsync(job, new TradieListQuery())).Count == 1);
        Assert.Equal(expected, (await sut.RankTradiesAsync(job)).Count == 1);
        Assert.Equal(expected, await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, job.Location, 25) == null);

        // The service search has no signed-in homeowner: a block is enforced at request time.
        var searchExpected = expected || s == Situation.Blocked;
        Assert.Equal(searchExpected, (await sut.FindTradiesForServiceAsync(-36.8485, 174.7633, 1)).Count == 1);

        var notes = new Notes();
        var board = new BoardJobNotifyJob(db, notes, new ConfigurationBuilder().Build(),
            Microsoft.Extensions.Options.Options.Create(new BrandOptions()), NullLogger<BoardJobNotifyJob>.Instance);
        await board.ExecuteAsync(job.Id);
        Assert.Equal(expected, notes.Notified.Contains("tr"));
    }

    [Theory]
    [InlineData(Situation.Ready, null)]
    [InlineData(Situation.NoLicence, IneligibilityReason.NotLicensed)]
    [InlineData(Situation.WrongBoard, IneligibilityReason.NotLicensed)]
    [InlineData(Situation.ExpiredLicence, IneligibilityReason.NotLicensed)]
    [InlineData(Situation.NoInsurance, IneligibilityReason.NoInsurance)]
    [InlineData(Situation.Blocked, IneligibilityReason.Blocked)]
    [InlineData(Situation.OutOfArea, IneligibilityReason.OutOfArea)]
    [InlineData(Situation.Unavailable, IneligibilityReason.Unavailable)]
    [InlineData(Situation.Unverified, IneligibilityReason.AccountNotActive)]
    public async Task The_rule_names_the_reason(Situation s, IneligibilityReason? reason)
    {
        var (db, _, job) = await SetUpAsync(s);
        using var _ = db;
        Assert.Equal(reason, await TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, job.Location, 25));
    }

    // ---- 13b G3: who can take a job comes from priced services, not the headline trade.

    [Fact]
    public async Task A_tradie_with_a_different_headline_trade_is_matched_by_the_services_they_priced()
    {
        var (db, sut, job) = await SetUpAsync(Situation.Ready);
        using var _ = db;
        (await db.TradieProfiles.SingleAsync()).TradeType = "Electrician";
        await db.SaveChangesAsync();

        Assert.Single(await sut.FindMatchesAsync(job));
        Assert.Single(await sut.GetTradieListForJobAsync(job, new TradieListQuery()));
        Assert.Single(await sut.RankTradiesAsync(job));
    }

    [Fact]
    public async Task A_matching_headline_trade_is_not_enough_without_a_priced_service()
    {
        var (db, sut, job) = await SetUpAsync(Situation.Ready);
        using var _ = db;
        db.TradieRates.RemoveRange(db.TradieRates);
        await db.SaveChangesAsync();

        Assert.Empty(await sut.FindMatchesAsync(job));
        Assert.Empty(await sut.GetTradieListForJobAsync(job, new TradieListQuery()));
        Assert.Empty(await sut.RankTradiesAsync(job));
    }
}

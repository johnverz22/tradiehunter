using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>13b A6 — licence expiry reminders and the expired notice.</summary>
public class LicenceExpiryTests
{
    [Theory]
    [InlineData(60, 0)]
    [InlineData(30, 1)]
    [InlineData(10, 1)]
    [InlineData(7, 2)]
    [InlineData(1, 2)]
    [InlineData(-1, 3)]
    public void Stage_follows_days_left(int days, int expected)
    {
        var now = DateTime.UtcNow;
        Assert.Equal(expected, LicenceExpiry.StageFor(now.AddDays(days).AddHours(-1), now));
    }

    [Fact]
    public void Last_valid_day_is_the_day_before_the_stored_instant()
    {
        var instant = LicenceRules.ExpiryInstant(new DateTime(2027, 3, 10));
        Assert.Equal(new DateTime(2027, 3, 10), LicenceExpiry.LastValidDay(instant));
    }

    private sealed class Notes : INotificationService
    {
        public List<(string Event, string Body)> Sent { get; } = [];
        public List<StaffAlert> Staff { get; } = [];
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null, bool c = false,
            string? s = null, string? e = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d,
            CriticalNoticeModel n, bool c = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SendPushToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null,
            CancellationToken ct = default) => Task.FromResult(false);
        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default)
        { Sent.Add((eventKey, body)); return Task.CompletedTask; }
        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default)
        { Staff.Add(alert); return Task.CompletedTask; }
    }

    private static async Task<(LicenceExpiryJob Job, FixoDbContext Db, Notes Notes, TradieCredential Cred)> Seed(
        double daysLeft, bool otherValidLicence = false)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new ApplicationUser
        {
            Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "Tess", LastName = "Tradie",
            Role = UserRole.Tradie, IsActive = true,
        });
        db.TradieProfiles.Add(new TradieProfile { Id = 1, UserId = "tr", TradeType = "Plumber", IsVerified = true });
        db.Services.Add(new Service { Id = 2, Name = "Plumbing", Category = TradeCategory.Plumber, RequiresLicence = true, LicenceBoard = "PGDB" });
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 2, HourlyRate = 90m });
        var cred = new TradieCredential
        {
            TradieProfileId = 1, Type = CredentialType.License, Status = CredentialStatus.Approved,
            FileKey = "k", OriginalFileName = "l.pdf", LicenceBoard = "PGDB", LicenceNumber = "P1",
            LicenceExpiresUtc = DateTime.UtcNow.AddDays(daysLeft),
        };
        db.TradieCredentials.Add(cred);
        if (otherValidLicence)
            db.TradieCredentials.Add(new TradieCredential
            {
                TradieProfileId = 1, Type = CredentialType.License, Status = CredentialStatus.Approved,
                FileKey = "k2", OriginalFileName = "l2.pdf", LicenceBoard = "PGDB",
                LicenceExpiresUtc = DateTime.UtcNow.AddYears(1),
            });
        await db.SaveChangesAsync();
        var notes = new Notes();
        return (new LicenceExpiryJob(db, notes, NullLogger<LicenceExpiryJob>.Instance), db, notes, cred);
    }

    [Fact]
    public async Task Thirty_day_reminder_is_sent_once()
    {
        var (job, _, notes, cred) = await Seed(20);

        await job.ExecuteAsync();
        await job.ExecuteAsync();

        Assert.Equal(NotificationEvents.LicenceExpiring, Assert.Single(notes.Sent).Event);
        Assert.Equal(LicenceExpiry.StageThirtyDay, cred.ExpiryReminderStage);
    }

    [Fact]
    public async Task Seven_day_reminder_follows_the_thirty_day_one()
    {
        var (job, _, notes, cred) = await Seed(20);
        await job.ExecuteAsync();
        cred.LicenceExpiresUtc = DateTime.UtcNow.AddDays(5);

        await job.ExecuteAsync();

        Assert.Equal(2, notes.Sent.Count);
        Assert.Equal(LicenceExpiry.StageSevenDay, cred.ExpiryReminderStage);
    }

    [Fact]
    public async Task Nothing_is_sent_for_a_licence_with_plenty_of_time()
    {
        var (job, _, notes, _) = await Seed(120);
        await job.ExecuteAsync();
        Assert.Empty(notes.Sent);
    }

    [Fact]
    public async Task Expiry_tells_the_tradie_which_services_pause_and_alerts_staff()
    {
        var (job, _, notes, cred) = await Seed(-1);

        await job.ExecuteAsync();
        await job.ExecuteAsync();

        var sent = Assert.Single(notes.Sent);
        Assert.Equal(NotificationEvents.LicenceExpired, sent.Event);
        Assert.Contains("Plumbing", sent.Body);
        Assert.Single(notes.Staff);
        Assert.Equal(NotificationEvents.LicenceExpiredStaffAlert, notes.Staff[0].EventKey);
        Assert.NotNull(cred.ExpiredNoticeSentUtc);
    }

    [Fact]
    public async Task Services_covered_by_another_valid_licence_are_not_listed_as_paused()
    {
        var (job, _, notes, _) = await Seed(-1, otherValidLicence: true);
        await job.ExecuteAsync();
        Assert.Contains("No services were affected", Assert.Single(notes.Sent).Body);
    }

    [Fact]
    public async Task A_licence_that_lapsed_long_ago_is_not_announced()
    {
        var (job, _, notes, _) = await Seed(-60);
        await job.ExecuteAsync();
        Assert.Empty(notes.Sent);
        Assert.Empty(notes.Staff);
    }

    // ---- 13b A9: insurance certificates share the expiry job and drop the badge on expiry.

    private static async Task<(LicenceExpiryJob Job, FixoDbContext Db, Notes Notes, TradieCredential Cred)> SeedInsurance(
        double daysLeft, bool otherCurrentCertificate = false)
    {
        var (job, db, notes, cred) = await Seed(daysLeft);
        cred.Type = CredentialType.Insurance;
        cred.LicenceBoard = null;
        cred.LicenceNumber = null;
        (await db.TradieProfiles.FindAsync(1))!.HasInsurance = true;
        if (otherCurrentCertificate)
            db.TradieCredentials.Add(new TradieCredential
            {
                TradieProfileId = 1, Type = CredentialType.Insurance, Status = CredentialStatus.Approved,
                FileKey = "i2", OriginalFileName = "i2.pdf", LicenceExpiresUtc = DateTime.UtcNow.AddYears(1),
            });
        await db.SaveChangesAsync();
        return (job, db, notes, cred);
    }

    [Fact]
    public async Task Insurance_gets_the_same_reminders()
    {
        var (job, _, notes, _) = await SeedInsurance(20);
        await job.ExecuteAsync();
        var sent = Assert.Single(notes.Sent);
        Assert.Equal(NotificationEvents.LicenceExpiring, sent.Event);
        Assert.Contains("insurance", sent.Body);
    }

    [Fact]
    public async Task Expired_insurance_drops_the_badge_and_alerts_staff()
    {
        var (job, db, notes, _) = await SeedInsurance(-1);

        await job.ExecuteAsync();

        Assert.False((await db.TradieProfiles.FindAsync(1))!.HasInsurance);
        Assert.Contains("badge has been removed", Assert.Single(notes.Sent).Body);
        Assert.Single(notes.Staff);
    }

    [Fact]
    public async Task Another_current_certificate_keeps_the_badge()
    {
        var (job, db, _, _) = await SeedInsurance(-1, otherCurrentCertificate: true);
        await job.ExecuteAsync();
        Assert.True((await db.TradieProfiles.FindAsync(1))!.HasInsurance);
    }

    [Fact]
    public void Current_insurance_needs_approval_and_an_unexpired_date()
    {
        var now = DateTime.UtcNow;
        TradieCredential Make(CredentialStatus st, DateTime? exp, CredentialType t = CredentialType.Insurance) =>
            new() { Type = t, Status = st, LicenceExpiresUtc = exp };

        Assert.True(LicenceRules.IsCurrentInsurance(Make(CredentialStatus.Approved, now.AddDays(1)), now));
        Assert.True(LicenceRules.IsCurrentInsurance(Make(CredentialStatus.Approved, null), now));
        Assert.False(LicenceRules.IsCurrentInsurance(Make(CredentialStatus.Approved, now.AddSeconds(-1)), now));
        Assert.False(LicenceRules.IsCurrentInsurance(Make(CredentialStatus.Pending, now.AddDays(1)), now));
        Assert.False(LicenceRules.IsCurrentInsurance(Make(CredentialStatus.Approved, now.AddDays(1), CredentialType.License), now));
    }
}

using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P14 Phase 2 (E2.1-E2.7): declared credentials, automatic approval and the staff switch.</summary>
public class DeclaredVerificationTests
{
    private sealed class Audit : IAuditLogService
    {
        public Task LogAsync(string? userId, string action, string? entityType = null,
            string? entityId = null, object? oldValues = null, object? newValues = null,
            string? ipAddress = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? f, DateTime? t, string? a,
            string? u, int p, int s, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Notes : INotificationService
    {
        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data = null,
            bool critical = false, string? emailSubject = null, string? emailBody = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data,
            CriticalNoticeModel emailNotice, bool critical = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SendPushToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Blob : IBlobStorageService
    {
        public Task<string> UploadAsync(Stream c, string k, string t, string? container = null) => Task.FromResult(k);
        public Task DeleteAsync(string k, string? container = null) => Task.CompletedTask;
        public Task<Uri> GetReadSasUriAsync(string k, string? c, TimeSpan v) => Task.FromResult(new Uri($"https://example.test/{k}"));
        public Task<Uri> GenerateSignedUrl(string k, TimeSpan v, string? c = null) => Task.FromResult(new Uri($"https://example.test/{k}"));
    }

    private static readonly DateTime NextYear = DateTime.UtcNow.Date.AddYears(1);

    private static async Task<FixoDbContext> SeedAsync(bool verified = true)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new ApplicationUser
        {
            Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R",
            Role = UserRole.Tradie, IsActive = true, EmailVerified = true,
        });
        db.TradieProfiles.Add(new TradieProfile { Id = 1, UserId = "tr", TradeType = "Plumber", IsVerified = verified, IsAvailable = true });
        db.Services.Add(new Service
        {
            Id = 1, Name = "Plumbing", CategoryId = 1, RequiresLicence = true, LicenceBoard = "PGDB",
        });
        db.TradieRates.Add(new TradieRate { TradieProfileId = 1, ServiceId = 1, HourlyRate = 90m });
        await db.SaveChangesAsync();
        return db;
    }

    private static Task SetAdminAsync(FixoDbContext db, bool on) =>
        new VerificationSettings(db, new Audit()).SetAsync(new VerificationSettingsSnapshot { AdminEnabled = on }, "staff");

    private static ProfileService Profiles(FixoDbContext db) =>
        new(db, new Blob(), new ConfigurationBuilder().Build(), null!);

    private static TradieCredential Cred(CredentialType type, CredentialStatus status, string? fileKey = "k") => new()
    {
        TradieProfileId = 1, Type = type, Status = status, FileKey = fileKey, OriginalFileName = "f.pdf",
    };

    private static Task<IneligibilityReason?> CheckAsync(FixoDbContext db) =>
        TradieEligibility.CheckNewWorkAsync(db, "tr", "ho", 1, null, 25);

    private static Task<CredentialUploadResult> DeclareLicenceAsync(FixoDbContext db, string number = "P123") =>
        Profiles(db).UploadCredentialAsync("tr", null, null, null, "License", 1,
            new CredentialDeclaration("pgdb", null, number, NextYear));

    [Fact]
    public async Task Declared_licence_without_a_file_makes_the_tradie_eligible_both_ways()
    {
        var db = await SeedAsync();
        Assert.Equal(IneligibilityReason.NotLicensed, await CheckAsync(db));

        var result = await DeclareLicenceAsync(db);

        Assert.Equal("Declared", result.Credential!.Status);
        Assert.Null(result.Credential.DownloadUrl);
        Assert.Null(await CheckAsync(db));
        await SetAdminAsync(db, true);
        Assert.Null(await CheckAsync(db));
    }

    [Fact]
    public async Task With_staff_checks_on_a_file_is_required_and_waits()
    {
        var db = await SeedAsync();
        await SetAdminAsync(db, true);

        Assert.Equal("FileRequired", (await DeclareLicenceAsync(db)).Error);
        var upload = await Profiles(db).UploadCredentialAsync("tr", Stream.Null, "l.pdf", "application/pdf", "License", 1);

        Assert.Equal("Pending", upload.Credential!.Status);
        Assert.Equal(IneligibilityReason.NotLicensed, await CheckAsync(db));
    }

    [Theory]
    [InlineData(null, "P1", true)]
    [InlineData("PGDB", null, true)]
    [InlineData("PGDB", "P1", false)]
    public async Task A_licence_needs_board_number_and_expiry(string? board, string? number, bool withExpiry)
    {
        var db = await SeedAsync();
        var result = await Profiles(db).UploadCredentialAsync("tr", null, null, null, "License", 1,
            new CredentialDeclaration(board, null, number, withExpiry ? NextYear : null));
        Assert.Equal("InvalidDeclaration", result.Error);
    }

    [Fact]
    public async Task Declaring_completes_an_earlier_upload()
    {
        var db = await SeedAsync();
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = 1, Type = CredentialType.License, Status = CredentialStatus.Pending,
            ServiceId = 1, FileKey = "old", OriginalFileName = "old.pdf",
        });
        await db.SaveChangesAsync();

        await DeclareLicenceAsync(db);

        var cred = Assert.Single(await db.TradieCredentials.ToListAsync());
        Assert.Equal(CredentialStatus.Declared, cred.Status);
        Assert.Equal("old", cred.FileKey);
        Assert.Equal("PGDB", cred.LicenceBoard);
    }

    [Fact]
    public async Task Declared_insurance_sets_the_flag()
    {
        var db = await SeedAsync();
        await Profiles(db).UploadCredentialAsync("tr", null, null, null, "Insurance",
            declaration: new CredentialDeclaration(ExpiresOn: NextYear));
        Assert.True((await db.TradieProfiles.SingleAsync()).HasInsurance);
    }

    [Fact]
    public async Task Backfill_approves_and_declares_once()
    {
        var db = await SeedAsync(verified: false);
        db.TradieCredentials.AddRange(
            Cred(CredentialType.Certification, CredentialStatus.Pending),
            Cred(CredentialType.License, CredentialStatus.Pending));
        await db.SaveChangesAsync();

        Assert.Equal((1, 1), await DeclaredVerification.BackfillAsync(db));
        Assert.Equal((0, 0), await DeclaredVerification.BackfillAsync(db));

        var profile = await db.TradieProfiles.SingleAsync();
        Assert.True(profile.IsVerified);
        Assert.Equal(VerificationSource.Auto, profile.VerificationSource);
        // The licence has no details yet, so it still waits.
        Assert.Equal(CredentialStatus.Pending,
            (await db.TradieCredentials.SingleAsync(c => c.Type == CredentialType.License)).Status);
    }

    [Fact]
    public async Task Rejected_identity_stays_rejected()
    {
        var db = await SeedAsync(verified: false);
        db.TradieCredentials.Add(Cred(CredentialType.Identity, CredentialStatus.Rejected));
        await db.SaveChangesAsync();

        var again = await Profiles(db).UploadCredentialAsync("tr", Stream.Null, "id.jpg", "image/jpeg", "Identity");
        await DeclaredVerification.BackfillAsync(db);

        Assert.Equal("Pending", again.Credential!.Status);
        Assert.False((await db.TradieProfiles.SingleAsync()).IsVerified);
    }

    [Fact]
    public async Task A_rejected_licence_number_cannot_be_declared_again()
    {
        var db = await SeedAsync();
        var rejected = Cred(CredentialType.License, CredentialStatus.Rejected);
        rejected.LicenceNumber = "P123";
        db.TradieCredentials.Add(rejected);
        await db.SaveChangesAsync();

        var result = await DeclareLicenceAsync(db, "p123");
        await DeclaredVerification.BackfillAsync(db);

        Assert.Equal("Pending", result.Credential!.Status);
        Assert.Equal(IneligibilityReason.NotLicensed, await CheckAsync(db));
    }

    /// <summary>A second tradie (profile 2) holding one licence.</summary>
    private static async Task AddOtherLicenceAsync(
        FixoDbContext db, CredentialStatus status, string number = "P123", string? board = "PGDB",
        bool active = true)
    {
        db.Users.Add(new ApplicationUser
        {
            Id = "other", UserName = "other", Email = "other@test.nz", FirstName = "O", LastName = "T",
            Role = UserRole.Tradie, IsActive = active, EmailVerified = true,
        });
        db.TradieProfiles.Add(new TradieProfile { Id = 2, UserId = "other", TradeType = "Plumber", IsVerified = true });
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = 2, Type = CredentialType.License, Status = status, OriginalFileName = "",
            LicenceBoard = board, LicenceNumber = number, LicenceExpiresUtc = NextYear,
        });
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(CredentialStatus.Rejected, "PGDB")]
    [InlineData(CredentialStatus.Rejected, null)]
    [InlineData(CredentialStatus.Declared, "PGDB")]
    [InlineData(CredentialStatus.Approved, "PGDB")]
    public async Task A_number_on_another_account_waits_for_staff(CredentialStatus status, string? board)
    {
        var db = await SeedAsync();
        await AddOtherLicenceAsync(db, status, "P-123", board);

        var result = await DeclareLicenceAsync(db, "p 123");

        Assert.Equal("Pending", result.Credential!.Status);
    }

    [Theory]
    [InlineData(CredentialStatus.Declared, "PGDB", false)]
    [InlineData(CredentialStatus.Declared, "EWRB", true)]
    [InlineData(CredentialStatus.Rejected, "EWRB", true)]
    public async Task An_inactive_holder_or_another_board_does_not_block(
        CredentialStatus status, string board, bool active)
    {
        var db = await SeedAsync();
        await AddOtherLicenceAsync(db, status, board: board, active: active);

        var result = await DeclareLicenceAsync(db);

        Assert.Equal("Declared", result.Credential!.Status);
    }

    [Fact]
    public async Task A_tradie_can_declare_their_own_number_again()
    {
        var db = await SeedAsync();
        await DeclareLicenceAsync(db);

        var again = await DeclareLicenceAsync(db);

        Assert.Equal("Declared", again.Credential!.Status);
    }

    [Fact]
    public async Task Backfill_declares_a_shared_number_only_once()
    {
        var db = await SeedAsync();
        var mine = Cred(CredentialType.License, CredentialStatus.Pending);
        mine.LicenceBoard = "PGDB";
        mine.LicenceNumber = "P123";
        mine.LicenceExpiresUtc = NextYear;
        db.TradieCredentials.Add(mine);
        await db.SaveChangesAsync();
        await AddOtherLicenceAsync(db, CredentialStatus.Pending, "p-123");

        await DeclaredVerification.BackfillAsync(db);

        var creds = await db.TradieCredentials.OrderBy(c => c.Id).ToListAsync();
        Assert.Equal(
            new[] { CredentialStatus.Declared, CredentialStatus.Pending },
            creds.Select(c => c.Status));
    }

    [Fact]
    public async Task New_profiles_follow_the_switch()
    {
        var db = await SeedAsync();
        var off = await DeclaredVerification.NewProfileAsync(db, "a");
        await SetAdminAsync(db, true);
        var on = await DeclaredVerification.NewProfileAsync(db, "b");

        Assert.True(off.IsVerified);
        Assert.Equal(VerificationSource.Auto, off.VerificationSource);
        Assert.False(on.IsVerified);
        Assert.Null(on.VerificationSource);
    }

    [Fact]
    public async Task Switching_queues_declared_and_auto_items_and_switching_off_approves_the_waiting()
    {
        var db = await SeedAsync(verified: false);
        await DeclaredVerification.BackfillAsync(db);
        await DeclareLicenceAsync(db);
        var queue = new ApplicationReviewService(db, new Audit(), new Notes(), new Blob(),
            new ConfigurationBuilder().Build(), NullLogger<ApplicationReviewService>.Instance);

        Assert.Empty((await queue.ListAsync("staff", 1, 20)).Items);
        await SetAdminAsync(db, true);
        Assert.Equal(1, Assert.Single((await queue.ListAsync("staff", 1, 20)).Items).PendingCount);
        Assert.Null(await CheckAsync(db));

        // Registered while staff checks were on, then they are switched off.
        var late = await DeclaredVerification.NewProfileAsync(db, "late");
        db.Users.Add(new ApplicationUser
        {
            Id = "late", UserName = "late", Email = "late@test.nz", FirstName = "L", LastName = "T",
            Role = UserRole.Tradie, IsActive = true, EmailVerified = true,
        });
        db.TradieProfiles.Add(late);
        await db.SaveChangesAsync();
        await SetAdminAsync(db, false);

        Assert.True(late.IsVerified);
    }

    [Fact]
    public async Task An_expired_declared_licence_stops_counting_and_is_announced()
    {
        var db = await SeedAsync();
        var cred = Cred(CredentialType.License, CredentialStatus.Declared, fileKey: null);
        cred.LicenceBoard = "PGDB";
        cred.LicenceNumber = "P1";
        cred.LicenceExpiresUtc = DateTime.UtcNow.AddHours(-1);
        db.TradieCredentials.Add(cred);
        await db.SaveChangesAsync();

        Assert.Equal(IneligibilityReason.NotLicensed, await CheckAsync(db));
        await new LicenceExpiryJob(db, new Notes(), NullLogger<LicenceExpiryJob>.Instance).ExecuteAsync();

        Assert.NotNull(cred.ExpiredNoticeSentUtc);
    }

    [Fact]
    public async Task A_verified_tradie_needs_no_upload_while_staff_checks_are_off()
    {
        var db = await SeedAsync();
        var off = await TradieReadiness.LoadAsync(db, "tr");
        await SetAdminAsync(db, true);
        var on = await TradieReadiness.LoadAsync(db, "tr");

        Assert.DoesNotContain(TradieReadiness.Credentials, off.Missing);
        Assert.Contains(TradieReadiness.Credentials, on.Missing);
    }
}

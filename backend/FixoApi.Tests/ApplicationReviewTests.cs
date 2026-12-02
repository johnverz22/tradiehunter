using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>13b A3/A4/A7 — SLA colour, claims, reason codes, audited override and bank check.</summary>
public class ApplicationReviewTests
{
    // ── The rules ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "green")]
    [InlineData(23, "green")]
    [InlineData(24, "amber")]
    [InlineData(47, "amber")]
    [InlineData(48, "red")]
    [InlineData(200, "red")]
    public void Sla_colour_follows_hours_waiting(int hours, string expected) =>
        Assert.Equal(expected, ApplicationReview.SlaColour(TimeSpan.FromHours(hours)));

    [Fact]
    public void A_claim_lapses_after_its_lifetime()
    {
        var now = DateTime.UtcNow;
        Assert.True(ApplicationReview.IsClaimLive("a", now.AddMinutes(-59), now));
        Assert.False(ApplicationReview.IsClaimLive("a", now.AddMinutes(-61), now));
        Assert.False(ApplicationReview.IsClaimLive(null, null, now));
    }

    [Fact]
    public void Only_a_live_claim_by_someone_else_blocks()
    {
        var now = DateTime.UtcNow;
        Assert.True(ApplicationReview.IsClaimedByOther("a", now.AddMinutes(-5), "b", now));
        Assert.False(ApplicationReview.IsClaimedByOther("a", now.AddMinutes(-5), "a", now));
        Assert.False(ApplicationReview.IsClaimedByOther("a", now.AddHours(-3), "b", now));
    }

    [Fact]
    public void Reject_codes_are_found_case_insensitively_and_unknown_ones_are_not()
    {
        Assert.Equal("name_mismatch", ApplicationReview.FindRejectCode(" NAME_MISMATCH ")!.Code);
        Assert.Null(ApplicationReview.FindRejectCode("nope"));
        Assert.Null(ApplicationReview.FindRejectCode(null));
        Assert.Equal(ApplicationReview.RejectCodes.Count,
            ApplicationReview.RejectCodes.Select(c => c.Code).Distinct().Count());
    }

    [Theory]
    [InlineData("other", null, false)]
    [InlineData("other", "   ", false)]
    [InlineData("other", "Photo is of a different person", true)]
    [InlineData("unreadable", null, true)]
    [InlineData("unreadable", "Too blurry", true)]
    [InlineData(null, "Free text only", true)]
    [InlineData("nope", null, false)]
    [InlineData(null, null, false)]
    public void A_rejection_needs_a_known_code_or_a_note_and_other_needs_a_note(string? code, string? note, bool ok) =>
        Assert.Equal(ok, ApplicationReview.RejectionError(code, note) is null);

    [Fact]
    public void The_reason_the_tradie_reads_combines_the_standard_wording_and_the_note()
    {
        var label = ApplicationReview.FindRejectCode("unreadable")!.Label;
        Assert.Equal(label, ApplicationReview.RejectionText("unreadable", null));
        Assert.Equal($"{label} Page 2 is cut off.", ApplicationReview.RejectionText("unreadable", " Page 2 is cut off. "));
        Assert.Equal("Free text only", ApplicationReview.RejectionText(null, "Free text only"));
        Assert.Equal("Different person", ApplicationReview.RejectionText("other", "Different person"));
        Assert.Equal("Typed note", ApplicationReview.RejectionText("nope", "Typed note"));
        Assert.Null(ApplicationReview.RejectionText(null, null));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void Override_keeps_a_tradie_verified(bool identity, bool over, bool expected) =>
        Assert.Equal(expected, ApplicationReview.IsVerified(identity, over));

    // ── Service ──────────────────────────────────────────────────────────────

    private sealed class Audit : IAuditLogService
    {
        public List<string> Actions { get; } = [];
        public Task LogAsync(string? userId, string action, string? entityType = null, string? entityId = null,
            object? oldValues = null, object? newValues = null, string? ipAddress = null, CancellationToken ct = default)
        { Actions.Add(action); return Task.CompletedTask; }
        public Task<FixoApi.DTOs.PagedResult<AuditLogDto>> QueryAsync(DateTime? f, DateTime? t, string? a,
            string? u, int p, int s, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Notes : INotificationService
    {
        public List<string> Events { get; } = [];
        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data = null,
            bool critical = false, string? emailSubject = null, string? emailBody = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data,
            CriticalNoticeModel emailNotice, bool critical = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SendPushToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default)
        { Events.Add(eventKey); return Task.CompletedTask; }
        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Blob : IBlobStorageService
    {
        public Task<string> UploadAsync(Stream c, string k, string t, string? container = null) => Task.FromResult(k);
        public Task DeleteAsync(string k, string? container = null) => Task.CompletedTask;
        public Task<Uri> GetReadSasUriAsync(string k, string? c, TimeSpan v) => Task.FromResult(new Uri($"https://example.test/{k}"));
        public Task<Uri> GenerateSignedUrl(string k, TimeSpan v, string? c = null) => Task.FromResult(new Uri($"https://example.test/{k}"));
    }

    private static (ApplicationReviewService Sut, FixoDbContext Db, Audit Audit, Notes Notes) Build()
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audit = new Audit();
        var notes = new Notes();
        var sut = new ApplicationReviewService(db, audit, notes, new Blob(),
            new ConfigurationBuilder().Build(), NullLogger<ApplicationReviewService>.Instance);
        return (sut, db, audit, notes);
    }

    private static ApplicationUser User(string id) => new()
    {
        Id = id, UserName = id, Email = $"{id}@test.nz", FirstName = id, LastName = "Test",
        Role = id.StartsWith("staff") ? UserRole.Staff : UserRole.Tradie, IsActive = true,
    };

    private static async Task<TradieProfile> SeedTradie(FixoDbContext db, bool verified = false, DateTime? submitted = null)
    {
        db.Users.AddRange(User("tr"), User("staff1"), User("staff2"));
        var p = new TradieProfile { Id = 1, UserId = "tr", TradeType = "Plumber", IsVerified = verified };
        db.TradieProfiles.Add(p);
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = 1, Type = CredentialType.Identity, Status = CredentialStatus.Pending,
            FileKey = "k", OriginalFileName = "id.jpg", SubmittedAtUtc = submitted ?? DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task Queue_lists_waiting_applications_with_sla_and_claim()
    {
        var (sut, db, _, _) = Build();
        await SeedTradie(db, submitted: DateTime.UtcNow.AddHours(-50));
        await sut.ClaimAsync("tr", "staff1", takeOver: false);

        var page = await sut.ListAsync("staff2", 1, 20);

        var item = Assert.Single(page.Items);
        Assert.Equal("red", item.Sla);
        Assert.Equal(1, item.PendingCount);
        Assert.Equal("staff1 Test", item.Claim!.ClaimedByName);
        Assert.False(item.Claim.IsMine);
    }

    [Fact]
    public async Task A_second_person_cannot_claim_until_the_first_lapses_or_it_is_taken_over()
    {
        var (sut, db, audit, _) = Build();
        var p = await SeedTradie(db);
        Assert.True((await sut.ClaimAsync("tr", "staff1", false)).Succeeded);

        var clash = await sut.ClaimAsync("tr", "staff2", false);
        Assert.True(clash.Conflict);

        Assert.True((await sut.ClaimAsync("tr", "staff2", takeOver: true)).Succeeded);
        Assert.Equal("staff2", p.ReviewClaimedById);
        Assert.Contains("application.take_over", audit.Actions);

        p.ReviewClaimedAtUtc = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        Assert.True((await sut.ClaimAsync("tr", "staff1", false)).Succeeded);
    }

    [Fact]
    public async Task Only_the_holder_can_release()
    {
        var (sut, db, _, _) = Build();
        var p = await SeedTradie(db);
        await sut.ClaimAsync("tr", "staff1", false);

        Assert.True((await sut.ReleaseAsync("tr", "staff2")).Conflict);
        Assert.True((await sut.ReleaseAsync("tr", "staff1")).Succeeded);
        Assert.Null(p.ReviewClaimedById);
    }

    [Fact]
    public async Task Override_needs_a_reason_and_is_audited()
    {
        var (sut, db, audit, notes) = Build();
        var p = await SeedTradie(db);

        Assert.NotNull((await sut.OverrideVerifyAsync("tr", "   ", "staff1")).Error);
        Assert.False(p.IsVerified);

        var ok = await sut.OverrideVerifyAsync("tr", "Checked ID in person", "staff1");

        Assert.True(ok.Succeeded);
        Assert.True(p.IsVerified);
        Assert.Equal("Checked ID in person", p.VerifiedOverrideReason);
        Assert.Equal("staff1", p.VerifiedOverrideById);
        Assert.Contains("user.verify_override", audit.Actions);
        Assert.Contains(NotificationEvents.UserVerified, notes.Events);
    }

    [Fact]
    public async Task Override_is_refused_when_already_verified_by_identity()
    {
        var (sut, db, _, _) = Build();
        await SeedTradie(db, verified: true);
        Assert.True((await sut.OverrideVerifyAsync("tr", "why not", "staff1")).Conflict);
    }

    [Fact]
    public async Task Revoking_returns_verification_to_the_identity_document_alone()
    {
        var (sut, db, audit, _) = Build();
        var p = await SeedTradie(db);
        await sut.OverrideVerifyAsync("tr", "in person", "staff1");

        Assert.NotNull((await sut.RevokeOverrideAsync("tr", "", "staff1")).Error);
        var r = await sut.RevokeOverrideAsync("tr", "Document was forged", "staff1");

        Assert.True(r.Succeeded);
        Assert.False(p.IsVerified);
        Assert.Null(p.VerifiedOverrideAtUtc);
        Assert.Contains("user.verify_override_revoke", audit.Actions);
        Assert.True((await sut.RevokeOverrideAsync("tr", "again", "staff1")).Conflict);
    }

    [Fact]
    public async Task Bank_verification_needs_payout_details_and_records_who_and_when()
    {
        var (sut, db, audit, _) = Build();
        var p = await SeedTradie(db);

        Assert.NotNull((await sut.VerifyBankAsync("tr", true, null, "staff1")).Error);

        p.BankAccountName = "T Test";
        p.BankAccountNumber = "12-3456-7890123-00";
        await db.SaveChangesAsync();

        Assert.True((await sut.VerifyBankAsync("tr", true, "Name matches ID", "staff1")).Succeeded);
        Assert.True(p.BankAccountVerified);
        Assert.Equal("staff1", p.BankVerifiedById);
        Assert.NotNull(p.BankVerifiedAtUtc);

        Assert.True((await sut.VerifyBankAsync("tr", false, null, "staff1")).Succeeded);
        Assert.False(p.BankAccountVerified);
        Assert.Null(p.BankVerifiedAtUtc);
        Assert.Equal(new[] { "bank.verify", "bank.unverify" }, audit.Actions);
    }

    [Fact]
    public async Task Detail_carries_reject_codes_and_eligibility_reason_codes()
    {
        var (sut, db, _, _) = Build();
        await SeedTradie(db);

        var d = (await sut.GetDetailAsync("tr", "staff1"))!;

        Assert.Equal(ApplicationReview.RejectCodes.Count, d.RejectReasonCodes.Count);
        Assert.Contains(d.EligibilityReasons, r => r.Code == "account_not_active");
        Assert.Contains(d.EligibilityReasons, r => r.Code == "no_location");
        Assert.Single(d.Credentials);
        Assert.StartsWith("https://example.test/", d.Credentials[0].DownloadUrl);
        Assert.Null(await sut.GetDetailAsync("missing", "staff1"));
    }
}

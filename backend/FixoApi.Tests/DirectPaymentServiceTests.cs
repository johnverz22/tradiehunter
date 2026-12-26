using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>
/// P13 (T9.3): the Direct receipt flow against an in-memory database. Part payment, overpayment,
/// duplicate hash, reject and resubmit, confirm to completion, auto-confirm and escalate.
/// </summary>
public class DirectPaymentServiceTests
{
    private sealed record Harness(
        FixoDbContext Db, DirectPaymentService Sut, RecordingJobStatus Status, FakeBlob Blob,
        FakeNotifications Notes, FakeDisputes Disputes, FakeAudit Audit, FakeFlags Flags);

    private static Harness Make(FixoDbContext db, int autoConfirmHours = 72)
    {
        var status = new RecordingJobStatus(db);
        var blob = new FakeBlob();
        var notes = new FakeNotifications();
        var disputes = new FakeDisputes(db);
        var audit = new FakeAudit();
        var flags = new FakeFlags();
        var sut = new DirectPaymentService(
            db, status, blob, notes, new FakeSettings(autoConfirmHours), disputes, audit, flags, new NoOpHub(),
            Microsoft.Extensions.Options.Options.Create(new PaymentOptions()), Microsoft.Extensions.Options.Options.Create(new LocaleOptions()),
            NullLogger<DirectPaymentService>.Instance);
        return new Harness(db, sut, status, blob, notes, disputes, audit, flags);
    }

    private static async Task<DirectPaymentReceipt> AddReceiptAsync(
        FixoDbContext db, decimal amount, DirectReceiptStatus status, DateTime? submittedAt = null, string? hash = null)
    {
        var r = new DirectPaymentReceipt
        {
            JobId = 1, HomeownerId = "ho", Amount = amount, Status = status,
            ReceiptFileKey = $"direct-payments/1/{Guid.NewGuid()}.png",
            ReceiptHash = hash ?? Guid.NewGuid().ToString("N"),
            SubmittedAtUtc = submittedAt ?? DateTime.UtcNow,
        };
        db.DirectPaymentReceipts.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    private static async Task<string> CodeOfAsync(Func<Task> act) =>
        (await Assert.ThrowsAsync<BusinessRuleException>(act)).Code;

    // ── Submit ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Part_payment_stores_a_receipt_and_moves_the_job_to_payment_review()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);

        var summary = await h.Sut.SubmitReceiptAsync(1, "ho", 100m, Receipt("bank-1"));

        Assert.Equal(JobStatus.PaymentReview, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(new[] { JobStatus.PaymentReview }, h.Status.Transitions.Select(t => t.To));
        Assert.Single(h.Blob.Uploaded);
        var row = await db.DirectPaymentReceipts.AsNoTracking().SingleAsync();
        Assert.Equal(100m, row.Amount);
        Assert.Equal(DirectReceiptStatus.Submitted, row.Status);
        Assert.Equal(64, row.ReceiptHash.Length);
        Assert.Equal(252m, summary.AmountDue);
        Assert.Equal(152m, summary.RemainingToSubmit);
        Assert.Contains(h.Notes.Sent, n => n.EventKey == NotificationEvents.DirectReceiptSubmitted && n.UserId == "tr");
    }

    [Fact]
    public async Task A_second_part_payment_can_be_submitted_while_the_first_is_waiting()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);

        await h.Sut.SubmitReceiptAsync(1, "ho", 100m, Receipt("bank-1"));
        await h.Sut.SubmitReceiptAsync(1, "ho", 50m, Receipt("bank-2"));

        Assert.Equal(2, await db.DirectPaymentReceipts.CountAsync());
        Assert.Single(h.Status.Transitions); // already in review, no second transition
    }

    [Fact]
    public async Task Paying_more_than_is_owed_is_an_overpayment()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);
        await AddReceiptAsync(db, 200m, DirectReceiptStatus.Confirmed);

        var code = await CodeOfAsync(() => h.Sut.SubmitReceiptAsync(1, "ho", 100m, Receipt("bank-1")));

        Assert.Equal("overpayment", code);
        Assert.Empty(h.Blob.Uploaded);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.005")]
    public async Task An_amount_that_is_not_dollars_and_cents_is_invalid(string amount)
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);

        var code = await CodeOfAsync(() => h.Sut.SubmitReceiptAsync(
            1, "ho", decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Receipt("x")));

        Assert.Equal("invalid_amount", code);
    }

    [Fact]
    public async Task The_same_receipt_image_cannot_back_two_receipts()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);
        await h.Sut.SubmitReceiptAsync(1, "ho", 100m, Receipt("same-bytes"));

        var code = await CodeOfAsync(() => h.Sut.SubmitReceiptAsync(1, "ho", 50m, Receipt("same-bytes")));

        Assert.Equal("duplicate_receipt", code);
        Assert.Equal(1, await db.DirectPaymentReceipts.CountAsync());
    }

    [Fact]
    public async Task A_hash_already_used_by_a_platform_payment_is_a_duplicate()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            ReceiptBytes("platform-receipt")));
        db.Payments.Add(new Payment { JobId = 1, Amount = 10m, ReceiptHash = hash });
        await db.SaveChangesAsync();

        var code = await CodeOfAsync(() => h.Sut.SubmitReceiptAsync(1, "ho", 50m, Receipt("platform-receipt")));

        Assert.Equal("duplicate_receipt", code);
    }

    [Fact]
    public async Task A_platform_job_is_refused_with_payment_mode_mismatch()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, mode: PaymentMode.Platform);
        var h = Make(db);

        var code = await CodeOfAsync(() => h.Sut.SubmitReceiptAsync(1, "ho", 50m, Receipt("x")));

        Assert.Equal("payment_mode_mismatch", code);
    }

    [Fact]
    public async Task Only_the_homeowner_can_submit_and_strangers_see_not_found()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => h.Sut.SubmitReceiptAsync(1, "tr", 50m, Receipt("a")));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => h.Sut.SubmitReceiptAsync(1, "other", 50m, Receipt("b")));
    }

    // ── Confirm / reject ─────────────────────────────────────────────────────

    [Fact]
    public async Task Confirming_the_full_amount_completes_the_job_and_lifts_the_overdue_flag()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var r = await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted);

        var summary = await h.Sut.ConfirmReceiptAsync(1, r.Id, "tr");

        Assert.Equal(JobStatus.Completed, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        var done = h.Status.Transitions.Single();
        Assert.Equal(("tr", UserRole.Tradie), (done.Actor, done.Role));
        Assert.Equal(new[] { "ho" }, h.Flags.Resolved);
        Assert.Equal(252m, summary.ConfirmedTotal);
        Assert.Contains(h.Notes.Sent, n => n.EventKey == NotificationEvents.DirectReceiptConfirmed && n.UserId == "ho");
    }

    [Fact]
    public async Task Confirming_a_part_payment_reopens_payment_for_the_balance()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var r = await AddReceiptAsync(db, 100m, DirectReceiptStatus.Submitted);

        var summary = await h.Sut.ConfirmReceiptAsync(1, r.Id, "tr");

        Assert.Equal(JobStatus.AwaitingPayment, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(152m, summary.RemainingToSubmit);
        Assert.Empty(h.Flags.Resolved);
    }

    [Fact]
    public async Task Confirming_while_another_receipt_waits_keeps_the_job_in_review()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var first = await AddReceiptAsync(db, 100m, DirectReceiptStatus.Submitted);
        await AddReceiptAsync(db, 50m, DirectReceiptStatus.Submitted);

        await h.Sut.ConfirmReceiptAsync(1, first.Id, "tr");

        Assert.Empty(h.Status.Transitions);
        Assert.Equal(JobStatus.PaymentReview, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Only_the_assigned_tradie_can_review()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var r = await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => h.Sut.ConfirmReceiptAsync(1, r.Id, "ho"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.ConfirmReceiptAsync(1, r.Id, "other"));
        Assert.Equal(DirectReceiptStatus.Submitted, (await db.DirectPaymentReceipts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task A_receipt_that_is_not_submitted_cannot_be_reviewed_again()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var r = await AddReceiptAsync(db, 100m, DirectReceiptStatus.Confirmed);

        var code = await CodeOfAsync(() => h.Sut.ConfirmReceiptAsync(1, r.Id, "tr"));

        Assert.Equal("receipt_not_submitted", code);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        var r = await AddReceiptAsync(db, 100m, DirectReceiptStatus.Submitted);

        var code = await CodeOfAsync(() => h.Sut.RejectReceiptAsync(1, r.Id, "tr", "  "));

        Assert.Equal("reason_required", code);
    }

    [Fact]
    public async Task Reject_then_resubmit_goes_back_through_review()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);
        await h.Sut.SubmitReceiptAsync(1, "ho", 252m, Receipt("bad-photo"));
        var first = await db.DirectPaymentReceipts.AsNoTracking().SingleAsync();

        var afterReject = await h.Sut.RejectReceiptAsync(1, first.Id, "tr", "Amount does not match");

        Assert.Equal(JobStatus.AwaitingPayment, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(1, afterReject.RejectionCount);
        Assert.Equal(252m, afterReject.RemainingToSubmit); // a rejected receipt no longer counts
        Assert.Contains(h.Notes.Sent, n => n.EventKey == NotificationEvents.DirectReceiptRejected && n.UserId == "ho");

        await h.Sut.SubmitReceiptAsync(1, "ho", 252m, Receipt("good-photo"));

        Assert.Equal(JobStatus.PaymentReview, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(2, await db.DirectPaymentReceipts.CountAsync());
        Assert.Equal("Amount does not match",
            (await db.DirectPaymentReceipts.AsNoTracking().OrderBy(r => r.Id).FirstAsync()).RejectReason);
    }

    [Fact]
    public async Task Two_rejections_suggest_escalation()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.AwaitingPayment);
        var h = Make(db);
        await AddReceiptAsync(db, 100m, DirectReceiptStatus.Rejected);
        await AddReceiptAsync(db, 100m, DirectReceiptStatus.Rejected);

        var summary = await h.Sut.GetSummaryAsync(1, "ho");

        Assert.True(summary.SuggestEscalation);
        Assert.True(summary.CanEscalate);
    }

    // ── Pay-to details ───────────────────────────────────────────────────────

    [Fact]
    public async Task Pay_to_details_go_to_the_homeowner_only_while_money_is_owed()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db);
        var h = Make(db);

        var homeowner = await h.Sut.GetSummaryAsync(1, "ho");
        var tradie = await h.Sut.GetSummaryAsync(1, "tr");

        Assert.NotNull(homeowner.PayTo);
        Assert.Equal("12-3456-7890123-00", homeowner.PayTo!.AccountNumber);
        Assert.Null(tradie.PayTo);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.GetSummaryAsync(1, "other"));

        // Fully covered: nothing left to pay, so the details are withheld.
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted);
        Assert.Null((await h.Sut.GetSummaryAsync(1, "ho")).PayTo);
    }

    // ── Auto-confirm (R3.7) ──────────────────────────────────────────────────

    [Fact]
    public async Task A_receipt_older_than_the_window_is_auto_confirmed_and_completes_the_job()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-80));

        var confirmed = await h.Sut.AutoConfirmDueAsync();

        Assert.Equal(1, confirmed);
        var row = await db.DirectPaymentReceipts.AsNoTracking().SingleAsync();
        Assert.Equal(DirectReceiptStatus.Confirmed, row.Status);
        Assert.True(row.AutoConfirmed);
        Assert.Null(row.ReviewedByTradieId);
        Assert.Equal(JobStatus.Completed, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        var t = h.Status.Transitions.Single();
        Assert.Equal((JobStatus.Completed, "system", UserRole.Staff), (t.To, t.Actor, t.Role));
        Assert.Contains(h.Notes.Sent, n => n.EventKey == NotificationEvents.DirectReceiptAutoConfirmed && n.UserId == "ho");
        Assert.Contains(h.Notes.Sent, n => n.EventKey == NotificationEvents.DirectReceiptAutoConfirmed && n.UserId == "tr");
    }

    [Fact]
    public async Task A_receipt_over_the_cap_waits_for_the_tradie_and_alerts_staff()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var job = await db.Jobs.SingleAsync();
        job.FinalAmount = 900m;
        await db.SaveChangesAsync();
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 600m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-80));

        Assert.Equal(0, await h.Sut.AutoConfirmDueAsync());

        Assert.Equal(DirectReceiptStatus.Submitted, (await db.DirectPaymentReceipts.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(1, h.Notes.StaffAlerts);
        var summary = await h.Sut.GetSummaryAsync(1, "tr");
        Assert.Null(summary.Receipts.Single().AutoConfirmAtUtc);
        Assert.NotEmpty(summary.Reference);
    }

    [Fact]
    public async Task A_receipt_inside_the_window_is_left_alone()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-10));

        Assert.Equal(0, await h.Sut.AutoConfirmDueAsync());
        Assert.Equal(DirectReceiptStatus.Submitted, (await db.DirectPaymentReceipts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task An_open_dispute_pauses_auto_confirm()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-80));
        db.Disputes.Add(new Dispute { JobId = 1, OpenedBy = "tr", Status = DisputeStatus.Open });
        await db.SaveChangesAsync();

        Assert.Equal(0, await h.Sut.AutoConfirmDueAsync());
        Assert.Equal(DirectReceiptStatus.Submitted, (await db.DirectPaymentReceipts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task A_resolved_dispute_no_longer_pauses_auto_confirm()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-80));
        db.Disputes.Add(new Dispute { JobId = 1, OpenedBy = "tr", Status = DisputeStatus.Resolved });
        await db.SaveChangesAsync();

        Assert.Equal(1, await h.Sut.AutoConfirmDueAsync());
    }

    [Fact]
    public async Task Auto_confirm_ignores_platform_jobs()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview, mode: PaymentMode.Platform);
        var h = Make(db, autoConfirmHours: 72);
        await AddReceiptAsync(db, 252m, DirectReceiptStatus.Submitted, DateTime.UtcNow.AddHours(-80));

        Assert.Equal(0, await h.Sut.AutoConfirmDueAsync());
    }

    // ── Escalate (R3.8) ──────────────────────────────────────────────────────

    [Fact]
    public async Task Escalating_opens_a_dispute_with_the_receipts_as_evidence_and_is_audited()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        var h = Make(db);
        await AddReceiptAsync(db, 100m, DirectReceiptStatus.Rejected);

        var summary = await h.Sut.EscalateAsync(1, "ho", "Tradie will not confirm");

        var dispute = await db.Disputes.AsNoTracking().SingleAsync();
        Assert.Equal("ho", dispute.OpenedBy);
        Assert.Contains("Tradie will not confirm", dispute.OpenReason);
        Assert.Contains("direct_payment.escalate", h.Audit.Actions);
        var evidence = Assert.Single(h.Disputes.EvidenceTexts);
        Assert.Contains("Receipt #", evidence);
        Assert.Contains("Rejected", evidence);
        Assert.True(summary.DisputeOpen);
        Assert.False(summary.CanEscalate);
    }

    [Fact]
    public async Task A_second_escalation_is_refused()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.AwaitingPayment);
        var h = Make(db);
        await h.Sut.EscalateAsync(1, "tr", null);

        var code = await CodeOfAsync(() => h.Sut.EscalateAsync(1, "ho", null));

        Assert.Equal("dispute_already_open", code);
    }

    [Fact]
    public async Task A_stranger_cannot_escalate()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.AwaitingPayment);
        var h = Make(db);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.EscalateAsync(1, "other", null));
        Assert.Empty(db.Disputes);
    }
}

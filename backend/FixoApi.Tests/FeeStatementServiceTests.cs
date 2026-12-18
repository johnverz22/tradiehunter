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
/// P13 (T9.5): weekly fee statements against an in-memory database. Period assignment, idempotence,
/// credit carry-over, receipts, verification, part payment, over-payment, overdue and the freeze.
/// </summary>
public class FeeStatementServiceTests
{
    // 21 Dec 2026 is a Monday, the default Fees.PeriodDay.
    private static readonly DateTime Monday = new(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);

    private static readonly PaymentSettingsSnapshot WithAccount = new()
    {
        Mode = PaymentMode.Direct, DueDays = 3,
        AccountName = "TradieHunter Ltd", AccountNumber = "01-0203-0405060-00", ReferenceFormat = "TH-{TradieCode}-{PeriodEnd}",
    };

    private sealed record Harness(
        FixoDbContext Db, FeeStatementService Sut, FakeBlob Blob, FakeNotifications Notes, FakeAudit Audit);

    private static Harness Make(FixoDbContext db, PaymentSettingsSnapshot? settings = null)
    {
        var blob = new FakeBlob();
        var notes = new FakeNotifications();
        var audit = new FakeAudit();
        var sut = new FeeStatementService(
            db, blob, notes, new FakeSettings(snapshot: settings ?? WithAccount), audit,
            Microsoft.Extensions.Options.Options.Create(new PaymentOptions()),
            Microsoft.Extensions.Options.Options.Create(new LocaleOptions()),
            NullLogger<FeeStatementService>.Instance);
        return new Harness(db, sut, blob, notes, audit);
    }

    /// <summary>A completed Direct job with a ledger entry. Job 1 is seeded by <see cref="SeedDirectJobAsync"/>.</summary>
    private static async Task AddEntryAsync(
        FixoDbContext db, int jobId, DateTime completedAt, decimal homeownerFee = 2m, decimal tradieFee = 4m,
        bool waived = false, string tradieId = "tr")
    {
        if (!await db.Jobs.AnyAsync(j => j.Id == jobId))
        {
            db.Jobs.Add(new Job
            {
                Id = jobId, HomeownerId = "ho", MatchedTradieId = tradieId, Title = $"Job {jobId}",
                Category = TradeCodes.Plumber, Status = JobStatus.Completed, FlowVersion = 2, PaymentMode = PaymentMode.Direct,
            });
        }
        db.FeeLedgerEntries.Add(new FeeLedgerEntry
        {
            JobId = jobId, TradieId = tradieId, LabourBase = 200m,
            HomeownerFee = waived ? 0m : homeownerFee, TradieFee = waived ? 0m : tradieFee,
            Waived = waived, CompletedAtUtc = completedAt,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A statement due in three days from the real clock, so submit/verify tests do not depend on the date.</summary>
    private static async Task<FeeStatement> AddStatementAsync(
        FixoDbContext db, decimal total, decimal credit = 0m, decimal verified = 0m,
        DateTime? dueAt = null, FeeStatementStatus status = FeeStatementStatus.Issued, string tradieId = "tr",
        DateTime? periodEnd = null)
    {
        var s = new FeeStatement
        {
            TradieId = tradieId, TotalDue = total, CreditApplied = credit, AmountVerified = verified,
            PeriodStartUtc = Monday.AddDays(-7), PeriodEndUtc = periodEnd ?? Monday.AddDays(-RandomDays()),
            DueAtUtc = dueAt ?? DateTime.UtcNow.AddDays(3), Status = status,
        };
        db.FeeStatements.Add(s);
        await db.SaveChangesAsync();
        return s;
    }

    private static int _seq;
    private static int RandomDays() => 7 * Interlocked.Increment(ref _seq);

    private static async Task<string> CodeOfAsync(Func<Task> act) =>
        (await Assert.ThrowsAsync<BusinessRuleException>(act)).Code;

    // ── Close the period ─────────────────────────────────────────────────────

    [Fact]
    public async Task Period_day_creates_one_statement_and_assigns_the_entries()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));          // 2 + 4
        await AddEntryAsync(db, 2, Monday.AddDays(-1), 1m, 2m);  // 1 + 2
        var h = Make(db);

        var issued = await h.Sut.CloseDuePeriodAsync(Monday);

        Assert.Equal(1, issued);
        var s = await db.FeeStatements.Include(x => x.Entries).SingleAsync();
        Assert.Equal("tr", s.TradieId);
        Assert.Equal(9m, s.TotalDue);
        Assert.Equal(0m, s.CreditApplied);
        Assert.Equal(FeeStatementStatus.Issued, s.Status);
        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc), s.PeriodEndUtc);
        Assert.Equal(Monday.AddDays(3), s.DueAtUtc);
        Assert.Equal(2, s.Entries.Count);
        Assert.All(await db.FeeLedgerEntries.ToListAsync(), e => Assert.Equal(s.Id, e.StatementId));
        Assert.Contains((NotificationEvents.FeeStatementIssued, "tr"), h.Notes.Sent);
    }

    [Fact]
    public async Task Other_days_do_nothing()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));
        var h = Make(db);

        Assert.Equal(0, await h.Sut.CloseDuePeriodAsync(Monday.AddDays(1)));

        Assert.Empty(db.FeeStatements);
        Assert.Null((await db.FeeLedgerEntries.SingleAsync()).StatementId);
    }

    [Fact]
    public async Task Running_twice_in_a_period_issues_only_one_statement()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));
        var h = Make(db);

        Assert.Equal(1, await h.Sut.CloseDuePeriodAsync(Monday));
        Assert.Equal(0, await h.Sut.CloseDuePeriodAsync(Monday.AddHours(1)));

        Assert.Single(db.FeeStatements);
        Assert.Single(h.Notes.Sent, n => n.EventKey == NotificationEvents.FeeStatementIssued);
    }

    [Fact]
    public async Task Waived_entries_and_jobs_completed_after_the_period_closed_are_left_out()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));                  // owed 6
        await AddEntryAsync(db, 2, Monday.AddDays(-2), waived: true);    // waived
        await AddEntryAsync(db, 3, Monday.AddHours(1));                  // after the period end
        var h = Make(db);

        await h.Sut.CloseDuePeriodAsync(Monday);

        var s = await db.FeeStatements.SingleAsync();
        Assert.Equal(6m, s.TotalDue);
        var entries = await db.FeeLedgerEntries.OrderBy(e => e.JobId).ToListAsync();
        Assert.Equal(s.Id, entries[0].StatementId);
        Assert.Null(entries[1].StatementId); // waived stays unassigned
        Assert.Null(entries[2].StatementId); // belongs to the next period
    }

    [Fact]
    public async Task No_statement_when_nothing_is_owed()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3), waived: true);
        var h = Make(db);

        Assert.Equal(0, await h.Sut.CloseDuePeriodAsync(Monday));
        Assert.Empty(db.FeeStatements);
        Assert.Empty(h.Notes.Sent);
    }

    [Fact]
    public async Task Each_tradie_gets_their_own_statement()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));
        await AddEntryAsync(db, 2, Monday.AddDays(-3), tradieId: "tr2");
        var h = Make(db);

        Assert.Equal(2, await h.Sut.CloseDuePeriodAsync(Monday));
        Assert.Equal(new[] { "tr", "tr2" }, (await db.FeeStatements.OrderBy(s => s.TradieId).ToListAsync()).Select(s => s.TradieId));
    }

    [Fact]
    public async Task Carried_credit_reduces_the_next_statement()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        // An earlier statement was paid 4 over.
        await AddStatementAsync(db, total: 6m, verified: 10m, status: FeeStatementStatus.Settled);
        await AddEntryAsync(db, 1, Monday.AddDays(-3), 3m, 6m); // owes 9
        var h = Make(db);

        await h.Sut.CloseDuePeriodAsync(Monday);

        var s = await db.FeeStatements.SingleAsync(x => x.PeriodEndUtc == new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(9m, s.TotalDue);
        Assert.Equal(4m, s.CreditApplied);
        Assert.Equal(FeeStatementStatus.Issued, s.Status);
        Assert.Equal(5m, FeeStatementRules.NetDue(s));
        // The credit is used up, so the next period finds none.
        Assert.Equal(0m, FeeStatementRules.AvailableCredit(await db.FeeStatements.AsNoTracking().ToListAsync()));
    }

    [Fact]
    public async Task Credit_that_covers_everything_settles_the_statement_at_once()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddStatementAsync(db, total: 6m, verified: 50m, status: FeeStatementStatus.Settled);
        await AddEntryAsync(db, 1, Monday.AddDays(-3)); // owes 6
        var h = Make(db);

        await h.Sut.CloseDuePeriodAsync(Monday);

        var s = await db.FeeStatements.SingleAsync(x => x.PeriodEndUtc == new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(6m, s.CreditApplied);
        Assert.Equal(FeeStatementStatus.Settled, s.Status);
        Assert.NotNull(s.SettledAtUtc);
        Assert.Equal(s.Id, (await db.FeeLedgerEntries.SingleAsync()).StatementId);
    }

    // ── Receipts ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Submitting_a_receipt_marks_the_statement_submitted_and_alerts_staff()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);

        var detail = await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("bank-1"));

        Assert.Equal("Submitted", detail.Status);
        Assert.Equal(1, detail.PendingReceiptCount);
        var row = Assert.Single(detail.Receipts);
        Assert.Equal(10m, row.DeclaredAmount);
        Assert.Equal("Submitted", row.Status);
        Assert.Single(h.Blob.Uploaded);
        Assert.Equal(1, h.Notes.StaffAlerts);
    }

    [Fact]
    public async Task The_same_receipt_image_is_refused_across_every_receipt_table()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 20m);
        var h = Make(db);
        await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("same-bytes"));

        Assert.Equal("duplicate_receipt", await CodeOfAsync(() =>
            h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("same-bytes"))));

        // A hash already used by a job payment receipt is also refused.
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("direct-bytes")));
        db.DirectPaymentReceipts.Add(new DirectPaymentReceipt
        {
            JobId = 1, HomeownerId = "ho", Amount = 5m, ReceiptFileKey = "k", ReceiptHash = hash,
        });
        await db.SaveChangesAsync();
        Assert.Equal("duplicate_receipt", await CodeOfAsync(() =>
            h.Sut.SubmitReceiptAsync("tr", s.Id, 5m, Receipt("direct-bytes"))));
    }

    [Fact]
    public async Task Bad_amounts_settled_statements_and_other_tradies_are_refused()
    {
        using var db = NewDb();
        var open = await AddStatementAsync(db, 10m);
        var settled = await AddStatementAsync(db, 10m, verified: 10m, status: FeeStatementStatus.Settled);
        var h = Make(db);

        Assert.Equal("invalid_amount", await CodeOfAsync(() => h.Sut.SubmitReceiptAsync("tr", open.Id, 0m, Receipt("a"))));
        Assert.Equal("invalid_amount", await CodeOfAsync(() => h.Sut.SubmitReceiptAsync("tr", open.Id, 1.234m, Receipt("b"))));
        Assert.Equal("statement_settled", await CodeOfAsync(() => h.Sut.SubmitReceiptAsync("tr", settled.Id, 5m, Receipt("c"))));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.SubmitReceiptAsync("other", open.Id, 5m, Receipt("d")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.GetTradieStatementAsync("other", open.Id));
        Assert.Empty(h.Blob.Uploaded);
    }

    // ── Verify and reject ────────────────────────────────────────────────────

    [Fact]
    public async Task Verifying_the_full_amount_settles_the_statement_and_is_audited()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);
        var submitted = await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("r1"));

        var detail = await h.Sut.VerifyReceiptAsync(s.Id, submitted.Receipts[0].Id, "staff-1", 10m);

        Assert.Equal("Settled", detail.Status);
        Assert.Equal(10m, detail.AmountVerified);
        Assert.Equal(0m, detail.Balance);
        Assert.NotNull(detail.SettledAtUtc);
        Assert.Equal(10m, Assert.Single(detail.Receipts).VerifiedAmount);
        Assert.Contains("fee_statement.verify", h.Audit.Actions);
        Assert.Contains((NotificationEvents.FeeReceiptVerified, "tr"), h.Notes.Sent);
    }

    [Fact]
    public async Task Staff_record_what_arrived_not_what_was_declared()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);
        var submitted = await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("r1"));

        var detail = await h.Sut.VerifyReceiptAsync(s.Id, submitted.Receipts[0].Id, "staff-1", 6m);

        Assert.Equal(6m, detail.AmountVerified);
        Assert.Equal(4m, detail.Balance);
        Assert.NotEqual("Settled", detail.Status);
        Assert.Equal(10m, detail.Receipts[0].DeclaredAmount);
    }

    [Fact]
    public async Task A_part_payment_leaves_the_balance_and_a_second_receipt_settles_it()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);

        var first = await h.Sut.SubmitReceiptAsync("tr", s.Id, 4m, Receipt("r1"));
        var afterFirst = await h.Sut.VerifyReceiptAsync(s.Id, first.Receipts[0].Id, "staff-1", 4m);
        Assert.Equal("Issued", afterFirst.Status);
        Assert.Equal(6m, afterFirst.Balance);

        var second = await h.Sut.SubmitReceiptAsync("tr", s.Id, 6m, Receipt("r2"));
        var done = await h.Sut.VerifyReceiptAsync(s.Id, second.Receipts.Single(r => r.Status == "Submitted").Id, "staff-1", 6m);
        Assert.Equal("Settled", done.Status);
        Assert.Equal(10m, done.AmountVerified);
    }

    [Fact]
    public async Task Over_payment_settles_and_becomes_credit_for_the_next_statement()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);
        var submitted = await h.Sut.SubmitReceiptAsync("tr", s.Id, 15m, Receipt("r1"));

        var detail = await h.Sut.VerifyReceiptAsync(s.Id, submitted.Receipts[0].Id, "staff-1", 15m);

        Assert.Equal("Settled", detail.Status);
        Assert.Equal(0m, detail.Balance);
        var fees = await h.Sut.GetTradieFeesAsync("tr");
        Assert.Equal(5m, fees.CreditAvailable);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_lets_the_tradie_upload_again()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);
        var submitted = await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("r1"));
        var rid = submitted.Receipts[0].Id;

        Assert.Equal("reason_required", await CodeOfAsync(() => h.Sut.RejectReceiptAsync(s.Id, rid, "staff-1", "  ")));

        var detail = await h.Sut.RejectReceiptAsync(s.Id, rid, "staff-1", "Amount does not match the bank line");

        Assert.Equal("Issued", detail.Status); // nothing waiting any more
        var row = Assert.Single(detail.Receipts);
        Assert.Equal("Rejected", row.Status);
        Assert.Equal("Amount does not match the bank line", row.RejectReason);
        Assert.Contains("fee_statement.reject", h.Audit.Actions);
        Assert.Contains((NotificationEvents.FeeReceiptRejected, "tr"), h.Notes.Sent);
        Assert.Equal("Submitted", (await h.Sut.SubmitReceiptAsync("tr", s.Id, 10m, Receipt("r2"))).Status);
    }

    [Fact]
    public async Task A_reviewed_receipt_cannot_be_reviewed_again()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db);
        var submitted = await h.Sut.SubmitReceiptAsync("tr", s.Id, 4m, Receipt("r1"));
        var rid = submitted.Receipts[0].Id;
        await h.Sut.VerifyReceiptAsync(s.Id, rid, "staff-1", 4m);

        Assert.Equal("receipt_not_submitted", await CodeOfAsync(() => h.Sut.VerifyReceiptAsync(s.Id, rid, "staff-1", 4m)));
        Assert.Equal("receipt_not_submitted", await CodeOfAsync(() => h.Sut.RejectReceiptAsync(s.Id, rid, "staff-1", "late")));
        Assert.Equal("invalid_amount", await CodeOfAsync(() => h.Sut.VerifyReceiptAsync(s.Id, rid, "staff-1", 0m)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Sut.VerifyReceiptAsync(s.Id, 9999, "staff-1", 1m));
    }

    // ── Overdue and freeze ───────────────────────────────────────────────────

    [Fact]
    public async Task Unpaid_statements_past_due_become_overdue_and_freeze_the_tradie()
    {
        using var db = NewDb();
        var late = await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddDays(-1));
        var fine = await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddDays(2), tradieId: "tr2");
        var h = Make(db);

        var changed = await h.Sut.MarkOverdueAsync(DateTime.UtcNow);

        Assert.Equal(1, changed);
        Assert.Equal(FeeStatementStatus.Overdue, (await db.FeeStatements.AsNoTracking().SingleAsync(s => s.Id == late.Id)).Status);
        Assert.Equal(FeeStatementStatus.Issued, (await db.FeeStatements.AsNoTracking().SingleAsync(s => s.Id == fine.Id)).Status);
        Assert.True((await h.Sut.GetTradieFeesAsync("tr")).Frozen);
        Assert.False((await h.Sut.GetTradieFeesAsync("tr2")).Frozen);
    }

    [Fact]
    public async Task A_part_payment_does_not_lift_overdue_but_paying_the_rest_does()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddDays(-1), status: FeeStatementStatus.Overdue);
        var h = Make(db);

        var first = await h.Sut.SubmitReceiptAsync("tr", s.Id, 4m, Receipt("r1"));
        Assert.Equal("Overdue", first.Status); // a receipt waiting for staff does not stop the freeze
        var part = await h.Sut.VerifyReceiptAsync(s.Id, first.Receipts[0].Id, "staff-1", 4m);
        Assert.Equal("Overdue", part.Status);
        Assert.True((await h.Sut.GetTradieFeesAsync("tr")).Frozen);

        var second = await h.Sut.SubmitReceiptAsync("tr", s.Id, 6m, Receipt("r2"));
        var done = await h.Sut.VerifyReceiptAsync(s.Id, second.Receipts.Single(r => r.Status == "Submitted").Id, "staff-1", 6m);

        Assert.Equal("Settled", done.Status);
        Assert.False((await h.Sut.GetTradieFeesAsync("tr")).Frozen); // the lift is automatic
    }

    // ── Reminders and the freeze notice ─────────────────────────────────────

    private static async Task<int> CountNotesAsync(Harness h, string eventKey) =>
        await Task.FromResult(h.Notes.Sent.Count(n => n.EventKey == eventKey));

    [Fact]
    public async Task Due_soon_reminder_goes_once_inside_the_last_24_hours()
    {
        using var db = NewDb();
        var now = DateTime.UtcNow;
        await AddStatementAsync(db, 10m, dueAt: now.AddHours(30));
        await AddStatementAsync(db, 10m, dueAt: now.AddHours(20), tradieId: "tr2");
        var h = Make(db);

        Assert.Equal(1, await h.Sut.SendRemindersAsync(now));
        Assert.Equal(0, await h.Sut.SendRemindersAsync(now.AddHours(1)));

        var sent = Assert.Single(h.Notes.Sent);
        Assert.Equal((NotificationEvents.FeeDueSoon, "tr2"), sent);
    }

    [Fact]
    public async Task Overdue_notice_alerts_staff_once_then_repeats_daily()
    {
        using var db = NewDb();
        var now = DateTime.UtcNow;
        await AddStatementAsync(db, 10m, dueAt: now.AddMinutes(-5));
        var h = Make(db);

        Assert.Equal(1, await h.Sut.SendRemindersAsync(now));
        Assert.Equal(1, h.Notes.StaffAlerts);

        Assert.Equal(0, await h.Sut.SendRemindersAsync(now.AddHours(1)));   // same day
        Assert.Equal(1, await h.Sut.SendRemindersAsync(now.AddHours(24)));  // next day
        Assert.Equal(2, await CountNotesAsync(h, NotificationEvents.FeeOverdue));
        Assert.Equal(1, h.Notes.StaffAlerts); // the freeze is announced to staff only once
    }

    [Fact]
    public async Task Paid_statements_get_no_reminders()
    {
        using var db = NewDb();
        var now = DateTime.UtcNow;
        await AddStatementAsync(db, 10m, verified: 10m, dueAt: now.AddHours(-2));
        await AddStatementAsync(db, 10m, credit: 10m, dueAt: now.AddHours(5), tradieId: "tr2");
        var h = Make(db);

        Assert.Equal(0, await h.Sut.SendRemindersAsync(now));
        Assert.Empty(h.Notes.Sent);
    }

    [Fact]
    public async Task A_statement_past_due_freezes_before_the_sweep_marks_it()
    {
        using var db = NewDb();
        await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddSeconds(-5)); // still Issued
        Assert.True(await TradieEligibility.HasOverdueFeesAsync(db, "tr"));
        Assert.False(await TradieEligibility.HasOverdueFeesAsync(db, "tr2"));
    }

    // ── Staff ledger (W7.2) ──────────────────────────────────────────────────

    [Fact]
    public async Task Ledger_filters_by_period_and_waived_and_totals_cover_every_match()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc));        // 2 + 4
        await AddEntryAsync(db, 2, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), waived: true);
        await AddEntryAsync(db, 3, new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc), 1m, 2m); // 1 + 2
        var h = Make(db);

        var all = await h.Sut.GetLedgerAsync(null, null, null, null, 1, 1);
        Assert.Equal(3, all.TotalCount);
        Assert.Single(all.Items);                          // paged
        Assert.Equal(3, all.Items[0].JobId);               // newest first
        Assert.Equal(9m, all.Totals.PlatformOwed);         // waived adds nothing; totals ignore paging
        Assert.Equal(1, all.Totals.WaivedCount);

        var december = await h.Sut.GetLedgerAsync(null,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            null, 1, 50);
        Assert.Equal(2, december.TotalCount);
        Assert.Equal(6m, december.Totals.PlatformOwed);

        var waived = await h.Sut.GetLedgerAsync(null, null, null, true, 1, 50);
        var row = Assert.Single(waived.Items);
        Assert.True(row.Waived);
        Assert.Equal(0m, row.PlatformOwed);
        Assert.Equal("T R", row.TradieName);

        Assert.Empty((await h.Sut.GetLedgerAsync("someone-else", null, null, null, 1, 50)).Items);
    }

    [Fact]
    public async Task Open_items_count_each_queue_the_menu_depends_on()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        var overdue = await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddDays(-1));
        await AddStatementAsync(db, 10m, dueAt: DateTime.UtcNow.AddDays(2), tradieId: "tr2");
        db.FeeStatementReceipts.Add(new FeeStatementReceipt
        {
            StatementId = overdue.Id, TradieId = "tr", DeclaredAmount = 10m, ReceiptFileKey = "k", ReceiptHash = "h1",
            Status = FeeReceiptStatus.Submitted, SubmittedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var open = await new AdminOpenItemsService(db).GetAsync();

        Assert.Equal(1, open.OverdueFeeStatements);
        Assert.Equal(1, open.PendingFeeReceipts);
        Assert.Equal(0, open.PendingPayments);
        Assert.Equal(0, open.PendingRefunds);
        Assert.Equal(0, open.PendingPayouts);
    }

    // ── Reading ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tradie_overview_shows_accrued_fees_and_the_pay_to_account()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(2));                   // accrued, not on a statement
        await AddEntryAsync(db, 2, Monday.AddDays(2), waived: true);     // waived: not counted
        await AddStatementAsync(db, 9m);
        var h = Make(db);

        var fees = await h.Sut.GetTradieFeesAsync("tr");

        Assert.Equal(6m, fees.AccruedAmount);
        Assert.Equal(1, fees.AccruedJobCount);
        Assert.Single(fees.Statements);
        Assert.False(fees.ContactSupport);
        Assert.Equal("TradieHunter Ltd", fees.FeeAccount!.AccountName);
    }

    [Fact]
    public async Task Missing_account_details_show_contact_support_and_never_a_placeholder()
    {
        using var db = NewDb();
        var s = await AddStatementAsync(db, 10m);
        var h = Make(db, new PaymentSettingsSnapshot { Mode = PaymentMode.Direct });

        var fees = await h.Sut.GetTradieFeesAsync("tr");
        var detail = await h.Sut.GetTradieStatementAsync("tr", s.Id);

        Assert.True(fees.ContactSupport);
        Assert.Null(fees.FeeAccount);
        Assert.True(detail.ContactSupport);
        Assert.Null(detail.PayTo);
    }

    [Fact]
    public async Task Statement_detail_lists_its_jobs_and_builds_the_reference()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        await AddEntryAsync(db, 1, Monday.AddDays(-3));
        var h = Make(db);
        await h.Sut.CloseDuePeriodAsync(Monday);
        var id = (await db.FeeStatements.SingleAsync()).Id;

        var detail = await h.Sut.GetTradieStatementAsync("tr", id);

        var entry = Assert.Single(detail.Entries);
        Assert.Equal(1, entry.JobId);
        Assert.Equal("Leaking tap", entry.JobTitle);
        Assert.Equal(6m, entry.PlatformOwed);
        Assert.Equal("TH-TR-20261221", detail.PayTo!.Reference);
        Assert.True(detail.CanSubmitReceipt);
        Assert.Equal(1, detail.JobCount);
        Assert.Null(detail.TradieId); // tradie names are staff-only
    }

    [Fact]
    public async Task Staff_list_filters_by_status_and_names_the_tradie()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db); // creates users ho, tr, other
        await AddStatementAsync(db, 10m);
        await AddStatementAsync(db, 8m, verified: 8m, status: FeeStatementStatus.Settled);
        var h = Make(db);

        var all = await h.Sut.ListAsync(null, 100);
        var settled = await h.Sut.ListAsync(FeeStatementStatus.Settled, 100);

        Assert.Equal(2, all.Count);
        var only = Assert.Single(settled);
        Assert.Equal("Settled", only.Status);
        Assert.Equal("tr", only.TradieId);
        Assert.Equal("T R", only.TradieName);
        Assert.False((await h.Sut.GetAsync(only.Id)).CanSubmitReceipt); // staff view never offers upload
    }
}

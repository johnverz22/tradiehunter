using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>
/// P13 (T9.4): a completed Direct job gets exactly one ledger entry and none of the Platform money side
/// effects (payout, cancellation fee, staff payment queue). Runs the real <see cref="JobStatusService"/>.
/// </summary>
public class DirectLedgerAndExclusionTests
{
    private static JobStatusService MakeStatusService(FixoDbContext db) => new(
        db,
        new NoOpHub(),
        null!,
        new NoOpHangfire(),
        Microsoft.Extensions.Options.Options.Create(new PaymentOptions()),
        Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = 2 }),
        NullLogger<JobStatusService>.Instance,
        null!,
        null!,
        new FakeNotifications(),
        Microsoft.Extensions.Options.Options.Create(new BrandOptions()));

    // ── Ledger (L4.1 / L4.2) ─────────────────────────────────────────────────

    [Fact]
    public async Task Completing_a_direct_job_writes_one_ledger_entry_with_the_stored_fees()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);

        await MakeStatusService(db).TransitionAsync(1, JobStatus.Completed, "tr", UserRole.Tradie);

        var entry = await db.FeeLedgerEntries.AsNoTracking().SingleAsync();
        Assert.Equal(1, entry.JobId);
        Assert.Equal("tr", entry.TradieId);
        Assert.Equal(200m, entry.LabourBase);
        Assert.Equal(2m, entry.HomeownerFee);
        Assert.Equal(4m, entry.TradieFee);
        Assert.False(entry.Waived);
        Assert.Null(entry.StatementId);
        Assert.Equal(JobStatus.Completed, (await db.Jobs.AsNoTracking().SingleAsync()).Status);

        // The status change still goes through IJobStatusService: one history row, actor Tradie.
        var history = await db.JobStatusHistory.AsNoTracking().SingleAsync();
        Assert.Equal((JobStatus.PaymentReview, JobStatus.Completed, UserRole.Tradie),
            (history.FromStatus, history.ToStatus, history.ActorRole));
    }

    [Fact]
    public async Task A_waived_trial_job_gets_a_zero_entry()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview, waived: true);

        await MakeStatusService(db).TransitionAsync(1, JobStatus.Completed, "tr", UserRole.Tradie);

        var entry = await db.FeeLedgerEntries.AsNoTracking().SingleAsync();
        Assert.True(entry.Waived);
        Assert.Equal(0m, entry.HomeownerFee);
        Assert.Equal(0m, entry.TradieFee);
    }

    [Fact]
    public async Task A_dispute_resolution_that_leads_to_completion_still_writes_the_entry()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Disputed);
        var svc = MakeStatusService(db);

        // v2 has no Disputed → Completed edge: staff send the agreed job back
        // into payment, then the normal Direct receipt path completes it.
        await svc.TransitionAsync(1, JobStatus.AwaitingPayment, "staff-1", UserRole.Staff);
        await svc.TransitionAsync(1, JobStatus.PaymentReview, "ho", UserRole.Homeowner);
        await svc.TransitionAsync(1, JobStatus.Completed, "tr", UserRole.Tradie);

        Assert.Equal(1, await db.FeeLedgerEntries.CountAsync());
    }

    [Fact]
    public async Task An_existing_entry_is_never_duplicated()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        db.FeeLedgerEntries.Add(new FeeLedgerEntry { JobId = 1, TradieId = "tr", LabourBase = 200m, TradieFee = 4m, HomeownerFee = 2m });
        await db.SaveChangesAsync();

        await MakeStatusService(db).TransitionAsync(1, JobStatus.Completed, "tr", UserRole.Tradie);

        Assert.Equal(1, await db.FeeLedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Leaving_the_job_incomplete_writes_nothing()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);

        // The tradie rejects: back to AwaitingPayment, not Completed.
        await MakeStatusService(db).TransitionAsync(1, JobStatus.AwaitingPayment, "tr", UserRole.Tradie);

        Assert.Empty(db.FeeLedgerEntries);
    }

    [Fact]
    public async Task Completing_a_direct_job_creates_no_payout()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);

        // The service provider is null here: a Direct job must not even try to reach the payout writer.
        await MakeStatusService(db).TransitionAsync(1, JobStatus.Completed, "tr", UserRole.Tradie);

        Assert.Empty(db.TradiePayouts);
    }

    // ── Cancellation fee (L4.4) ──────────────────────────────────────────────

    private static CancellationFeeService MakeFeeService(FixoDbContext db)
    {
        var audit = new FakeAudit();
        var settings = new PlatformSettings(
            db, Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = 2 }), audit);
        return new CancellationFeeService(
            db, settings, new FakeNotifications(), audit, NullLogger<CancellationFeeService>.Instance);
    }

    [Fact]
    public async Task A_direct_job_has_no_cancellation_fee_quote()
    {
        using var db = NewDb();
        var job = await SeedDirectJobAsync(db, JobStatus.Booked);
        job.EstimatedTotal = 400m;
        job.HourlyRate = 100m;
        job.StartedAtUtc = DateTime.UtcNow.AddHours(-1);
        await db.SaveChangesAsync();

        var quote = await MakeFeeService(db).GetQuoteAsync(1, "ho", ReasonCode.homeowner_changed_mind);

        Assert.True(quote.Waived);
        Assert.Equal(0m, quote.Fee);
    }

    [Fact]
    public async Task Cancelling_a_direct_job_saves_no_cancellation_fee()
    {
        using var db = NewDb();
        var job = await SeedDirectJobAsync(db, JobStatus.Booked);
        job.EstimatedTotal = 400m;
        job.HourlyRate = 100m;
        job.StartedAtUtc = DateTime.UtcNow.AddHours(-1);
        await db.SaveChangesAsync();

        var fee = await MakeFeeService(db).AssessAndSaveAsync(
            1, JobStatus.InProgress, ReasonCode.homeowner_changed_mind, "ho", DateTime.UtcNow);

        Assert.Null(fee);
        Assert.Empty(db.CancellationFees);
    }

    // ── Staff payment SLA (L4.5) ─────────────────────────────────────────────

    [Fact]
    public async Task The_staff_sla_alert_covers_platform_receipts_but_never_direct_ones()
    {
        using var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview, mode: PaymentMode.Direct);
        db.Jobs.Add(new Job
        {
            Id = 2, HomeownerId = "ho", MatchedTradieId = "tr", Title = "Platform job", Category = TradeCodes.Plumber,
            Status = JobStatus.PaymentReview, FlowVersion = 2, PaymentMode = PaymentMode.Platform,
        });
        var old = DateTime.UtcNow.AddMinutes(-90);
        db.Payments.Add(new Payment { JobId = 1, Amount = 252m, Status = PaymentStatus.Submitted, SubmittedAtUtc = old });
        db.Payments.Add(new Payment { JobId = 2, Amount = 100m, Status = PaymentStatus.Submitted, SubmittedAtUtc = old });
        await db.SaveChangesAsync();
        var notes = new FakeNotifications();

        await new FixoApi.Jobs.PaymentSlaJob(db, notes, NullLogger<FixoApi.Jobs.PaymentSlaJob>.Instance).ExecuteAsync();

        Assert.Equal(1, notes.StaffAlerts); // the Platform receipt only
    }
}

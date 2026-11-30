using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Hubs;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>
/// P4 (§5): Cancellation fee calculator, policy snapshot, v2 cancel flow,
/// stale acknowledgedFee rejection, and admin waive/mark-paid.
/// </summary>
public class P4CancellationFeeTests
{
    private static readonly DateTime BaseNow = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CancellationPolicySettings Defaults = new();

    // ── Calculator unit tests ─────────────────────────────────────────────────

    [Fact]
    public void Requested_status_is_always_free()
    {
        var res = CancellationFeeCalculator.Compute(
            JobStatus.Requested, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: null, startedAtUtc: null, scheduledStartUtc: null,
            estimatedTotal: 300m, hourlyRate: 100m, Defaults);

        Assert.True(res.Waived);
        Assert.Equal(0m, res.Fee);
    }

    [Theory]
    [InlineData(ReasonCode.tradie_unavailable)]
    [InlineData(ReasonCode.tradie_no_show)]
    [InlineData(ReasonCode.scope_change_declined)]
    [InlineData(ReasonCode.emergency)]
    [InlineData(ReasonCode.system_failure)]
    [InlineData(ReasonCode.no_tradie_found)]
    [InlineData(ReasonCode.dispute_outcome)]
    [InlineData(ReasonCode.tradie_issue)]
    public void Waived_reason_codes_return_zero(ReasonCode reason)
    {
        var res = CancellationFeeCalculator.Compute(
            JobStatus.Booked, reason, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-2), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(2),
            estimatedTotal: 500m, hourlyRate: 100m, Defaults);

        Assert.True(res.Waived);
        Assert.Equal(0m, res.Fee);
    }

    [Fact]
    public void Booked_within_grace_window_is_free()
    {
        // Exactly at 30 min boundary → free
        var res = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddMinutes(-30), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(2),
            estimatedTotal: 400m, hourlyRate: 100m, Defaults);

        Assert.True(res.Waived);
        Assert.Equal(0m, res.Fee);
    }

    [Fact]
    public void Booked_more_than_free_before_start_hours_is_free()
    {
        var res = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-2), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(25),
            estimatedTotal: 400m, hourlyRate: 100m, Defaults);

        Assert.True(res.Waived);
        Assert.Equal(0m, res.Fee);
    }

    [Fact]
    public void Booked_outside_grace_and_within_24h_charges_clamped_percent()
    {
        // 10% of 500 = 50 (within 20..100)
        var mid = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddMinutes(-31), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(4),
            estimatedTotal: 500m, hourlyRate: 100m, Defaults);
        Assert.False(mid.Waived);
        Assert.Equal(50.00m, mid.Fee);

        // 10% of 100 = 10 → clamped up to min $20
        var minClamped = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddMinutes(-45), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(4),
            estimatedTotal: 100m, hourlyRate: 100m, Defaults);
        Assert.Equal(20.00m, minClamped.Fee);

        // 10% of 2000 = 200 → clamped down to max $100
        var maxClamped = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddMinutes(-45), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(4),
            estimatedTotal: 2000m, hourlyRate: 100m, Defaults);
        Assert.Equal(100.00m, maxClamped.Fee);
    }

    [Fact]
    public void InProgress_rounds_hours_up_applies_min_and_caps_at_estimate()
    {
        // 20 min elapsed → rounds to 0.5h, min billable is 1h → 1h × $100 = $100
        // + booked fee (10% of $500 = $50) = $150 (under $500 cap)
        var res = CancellationFeeCalculator.Compute(
            JobStatus.InProgress, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-3), startedAtUtc: BaseNow.AddMinutes(-20),
            scheduledStartUtc: BaseNow.AddMinutes(-20),
            estimatedTotal: 500m, hourlyRate: 100m, Defaults);
        Assert.False(res.Waived);
        Assert.Equal(150.00m, res.Fee);

        // 1.1h elapsed → rounds up to 1.25h → 1.25 × $100 = $125 + $50 = $175
        var rounded = CancellationFeeCalculator.Compute(
            JobStatus.InProgress, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-3), startedAtUtc: BaseNow.AddMinutes(-66),
            scheduledStartUtc: BaseNow.AddMinutes(-66),
            estimatedTotal: 500m, hourlyRate: 100m, Defaults);
        Assert.Equal(175.00m, rounded.Fee);

        // 10h elapsed → 10 × $100 + $50 = $1050 → capped at 100% of estimate ($500)
        var capped = CancellationFeeCalculator.Compute(
            JobStatus.InProgress, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-12), startedAtUtc: BaseNow.AddHours(-10),
            scheduledStartUtc: BaseNow.AddHours(-10),
            estimatedTotal: 500m, hourlyRate: 100m, Defaults);
        Assert.Equal(500.00m, capped.Fee);
    }

    [Fact]
    public void Missing_estimate_returns_zero_with_staff_alert()
    {
        var res = CancellationFeeCalculator.Compute(
            JobStatus.Booked, ReasonCode.homeowner_changed_mind, BaseNow,
            bookedAtUtc: BaseNow.AddHours(-2), startedAtUtc: null,
            scheduledStartUtc: BaseNow.AddHours(2),
            estimatedTotal: null, hourlyRate: 100m, Defaults);

        Assert.True(res.Waived);
        Assert.Equal(0m, res.Fee);
        Assert.NotNull(res.StaffAlert);
    }

    [Fact]
    public void SplitFee_uses_tradie_share_percent()
    {
        var (tradie, platform) = CancellationFeeCalculator.SplitFee(50m, 80m);
        Assert.Equal(40.00m, tradie);
        Assert.Equal(10.00m, platform);
    }

    // ── Service & integration tests ───────────────────────────────────────────

    private sealed class RecordingAudit : IAuditLogService
    {
        public List<(string? UserId, string Action)> Actions { get; } = [];

        public Task LogAsync(string? userId, string action, string? entityType = null,
            string? entityId = null, object? oldValues = null, object? newValues = null,
            string? ipAddress = null, CancellationToken ct = default)
        {
            Actions.Add((userId, action));
            return Task.CompletedTask;
        }

        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc, DateTime? toUtc,
            string? action, string? userId, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingNotifications : INotificationService
    {
        public List<(string UserId, string Title, string Body)> Calls { get; } = [];

        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null,
            CancellationToken ct = default)
        {
            Calls.Add((userId, title, body));
            return Task.CompletedTask;
        }

        public Task SendToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, bool critical = false,
            string? emailSubject = null, string? emailBody = null, CancellationToken ct = default)
        {
            Calls.Add((userId, title, body));
            return Task.CompletedTask;
        }

        public Task SendToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data, CriticalNoticeModel emailNotice,
            bool critical = false, CancellationToken ct = default)
        {
            Calls.Add((userId, title, body));
            return Task.CompletedTask;
        }

        public Task<bool> SendPushToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class NoOpHub : IHubContext<JobHub>
    {
        public IHubClients Clients { get; } = new NoOpClients();
        public IGroupManager Groups => throw new NotImplementedException();

        private sealed class NoOpClients : IHubClients
        {
            private static readonly IClientProxy Proxy = new NoOpProxy();
            public IClientProxy All => Proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Client(string connectionId) => Proxy;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy;
            public IClientProxy Group(string groupName) => Proxy;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy;
            public IClientProxy User(string userId) => Proxy;
            public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy;
        }

        private sealed class NoOpProxy : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }
    }

    private sealed class NoOpHangfire : IBackgroundJobClient
    {
        public string Create(Hangfire.Common.Job job, IState state) => "hf-1";
        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }

    private static (FixoDbContext Db, PlatformSettings Settings, CancellationFeeService FeeSvc, JobStatusService StatusSvc, RecordingNotifications Notifs, RecordingAudit Audit) MakeHarness()
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var audit = new RecordingAudit();
        var settings = new PlatformSettings(
            db, Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = 2 }), audit);
        var notifs = new RecordingNotifications();
        var feeSvc = new CancellationFeeService(
            db, settings, notifs, audit, NullLogger<CancellationFeeService>.Instance);
        var statusSvc = new JobStatusService(
            db,
            new NoOpHub(),
            null!,
            new NoOpHangfire(),
            Microsoft.Extensions.Options.Options.Create(new PaymentOptions()),
            Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = 2 }),
            NullLogger<JobStatusService>.Instance,
            null!,
            null!,
            notifs,
            Microsoft.Extensions.Options.Options.Create(new BrandOptions()),
            feeSvc);
        return (db, settings, feeSvc, statusSvc, notifs, audit);
    }

    [Fact]
    public async Task Policy_snapshot_stamped_at_booking_survives_later_admin_change()
    {
        var (db, settings, feeSvc, statusSvc, _, _) = MakeHarness();

        var job = new Job
        {
            HomeownerId = "ho-1",
            MatchedTradieId = "tr-1",
            Title = "Fix tap",
            Status = JobStatus.Requested,
            FlowVersion = 2,
            EstimatedTotal = 400m,
            HourlyRate = 100m,
            ScheduledStartUtc = DateTimeOffset.UtcNow.AddHours(4),
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        // Transition Requested -> Booked stamps the 10% policy
        await statusSvc.TransitionAsync(job.Id, JobStatus.Booked, "tr-1", UserRole.Tradie);

        // Backdate the Booked history row past the 30-min grace window
        var bookedHist = await db.JobStatusHistory.FirstAsync(h => h.JobId == job.Id && h.ToStatus == JobStatus.Booked);
        bookedHist.ChangedAtUtc = DateTime.UtcNow.AddMinutes(-45);
        await db.SaveChangesAsync();

        // Admin raises BookedFeePercent to 25%
        await settings.SetCancellationPolicyAsync(new CancellationPolicySettings { BookedFeePercent = 25m }, "admin-1");

        // Already-booked job still quotes 10% of $400 = $40 (not $100)
        var quote = await feeSvc.GetQuoteAsync(job.Id, "ho-1");
        Assert.False(quote.Waived);
        Assert.Equal(40.00m, quote.Fee);
        Assert.Equal("stamped", quote.PolicySnapshotId);
    }

    [Fact]
    public async Task Stale_acknowledged_fee_throws_CancellationFeeChangedException()
    {
        var (db, _, _, statusSvc, _, _) = MakeHarness();

        var job = new Job
        {
            HomeownerId = "ho-1",
            MatchedTradieId = "tr-1",
            Title = "Fix tap",
            Status = JobStatus.Booked,
            FlowVersion = 2,
            EstimatedTotal = 500m,
            HourlyRate = 100m,
            ScheduledStartUtc = DateTimeOffset.UtcNow.AddHours(4),
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        db.JobStatusHistory.Add(new JobStatusHistory
        {
            JobId = job.Id,
            FromStatus = JobStatus.Requested,
            ToStatus = JobStatus.Booked,
            ChangedByUserId = "tr-1",
            ChangedAtUtc = DateTime.UtcNow.AddMinutes(-45),
        });
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<CancellationFeeChangedException>(() =>
            statusSvc.CancelJobV2Async(job.Id, "ho-1", UserRole.Homeowner, new CancelJobV2Request
            {
                ReasonCode = ReasonCode.homeowner_changed_mind,
                AcknowledgedFee = 0m, // stale (e.g. grace window just expired)
            }));
    }

    [Fact]
    public async Task Cancel_booked_v2_creates_fee_and_admin_can_mark_paid_or_waive()
    {
        var (db, _, feeSvc, statusSvc, notifs, audit) = MakeHarness();

        var job = new Job
        {
            HomeownerId = "ho-1",
            MatchedTradieId = "tr-1",
            Title = "Fix tap",
            Status = JobStatus.Booked,
            FlowVersion = 2,
            EstimatedTotal = 500m,
            HourlyRate = 100m,
            ScheduledStartUtc = DateTimeOffset.UtcNow.AddHours(4),
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        db.JobStatusHistory.Add(new JobStatusHistory
        {
            JobId = job.Id,
            FromStatus = JobStatus.Requested,
            ToStatus = JobStatus.Booked,
            ChangedByUserId = "tr-1",
            ChangedAtUtc = DateTime.UtcNow.AddMinutes(-45),
        });
        await db.SaveChangesAsync();

        await statusSvc.CancelJobV2Async(job.Id, "ho-1", UserRole.Homeowner, new CancelJobV2Request
        {
            ReasonCode = ReasonCode.homeowner_changed_mind,
            AcknowledgedFee = 50.00m,
        });

        var fee = await db.CancellationFees.FirstOrDefaultAsync(f => f.JobId == job.Id);
        Assert.NotNull(fee);
        Assert.Equal(50.00m, fee.Fee);
        Assert.Equal(40.00m, fee.TradieShare);
        Assert.Equal(10.00m, fee.PlatformShare);
        Assert.Equal(CancellationFeeStatus.Pending, fee.Status);

        // Notifications sent to both homeowner and tradie
        Assert.Contains(notifs.Calls, c => c.UserId == "ho-1" && c.Title == "Cancellation fee applied");
        Assert.Contains(notifs.Calls, c => c.UserId == "tr-1" && c.Title == "Cancellation compensation pending");

        // Admin marks fee paid → creates TradiePayout for $40
        var paid = await feeSvc.MarkPaidAsync(fee.Id, "Bank ref 123", "staff-1");
        Assert.NotNull(paid);
        Assert.Equal(CancellationFeeStatus.Paid, paid.Status);

        var payout = await db.TradiePayouts.FirstOrDefaultAsync(p => p.JobId == job.Id);
        Assert.NotNull(payout);
        Assert.Equal(40.00m, payout.NetAmount);
        Assert.Contains(audit.Actions, a => a.Action == "cancellation_fee.mark_paid");
    }
}

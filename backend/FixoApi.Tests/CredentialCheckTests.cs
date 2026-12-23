using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>P14 Phase 3 (C3.2-C3.6): the homeowner credential check.</summary>
public class CredentialCheckTests
{
    private sealed record Rig(
        FixoDbContext Db, Job Job, JobStatusService Status, CredentialCheckService Checks, FakeNotifications Notes);

    private static async Task<Rig> SetupAsync(
        bool requiresLicence = true, PaymentMode mode = PaymentMode.Platform,
        int flowVersion = 2, JobStatus status = JobStatus.Booked, bool withLicence = true)
    {
        var db = NewDb();
        var job = await SeedDirectJobAsync(db, status, mode: mode);
        job.ServiceId = 1;
        job.FlowVersion = flowVersion;
        db.Services.Add(new Service
        {
            Id = 1, Name = "Plumbing", CategoryId = 1, RequiresLicence = requiresLicence, LicenceBoard = "PGDB",
        });
        if (withLicence)
            db.TradieCredentials.Add(new TradieCredential
            {
                TradieProfileId = 1, Type = CredentialType.License, Status = CredentialStatus.Declared,
                LicenceBoard = "PGDB", LicenceNumber = "P123", OriginalFileName = "",
                LicenceExpiresUtc = DateTime.UtcNow.Date.AddYears(1),
            });
        await db.SaveChangesAsync();

        var notes = new FakeNotifications();
        var statusService = new JobStatusService(
            db, new NoOpHub(), null!, new NoOpHangfire(),
            Microsoft.Extensions.Options.Options.Create(new PaymentOptions()),
            Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = 2 }),
            NullLogger<JobStatusService>.Instance, new FakeFlags(), null!, notes,
            Microsoft.Extensions.Options.Options.Create(new BrandOptions()));
        return new Rig(db, job, statusService, new CredentialCheckService(db, statusService, notes), notes);
    }

    private static Task<JobDto> StartAsync(Rig r, string tradie = "tr") =>
        r.Status.TransitionAsync(r.Job.Id, JobStatus.InProgress, tradie, UserRole.Tradie);

    private static Task<CredentialCheckDto> ConfirmAsync(Rig r) =>
        r.Checks.RespondAsync(r.Job.Id, "ho", new CredentialCheckResponseRequest { Result = "Confirmed" });

    private static Task<CredentialCheckDto> RejectAsync(Rig r, string? reason = "No licence card") =>
        r.Checks.RespondAsync(r.Job.Id, "ho",
            new CredentialCheckResponseRequest { Result = "Rejected", Reason = reason });

    private static async Task SwitchAdminOnAsync(FixoDbContext db)
    {
        db.PlatformSettings.Add(new PlatformSetting { Key = VerificationSettingKeys.AdminEnabled, Value = "true" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Licensed_work_is_blocked_until_the_homeowner_confirms()
    {
        var r = await SetupAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync(r));
        Assert.Equal("credential_check_required", ex.Code);
        Assert.Equal(JobStatus.Booked, (await r.Db.Jobs.FindAsync(r.Job.Id))!.Status);

        var view = await ConfirmAsync(r);
        Assert.Equal("Confirmed", view.State);
        Assert.Equal("P123", view.Licence!.Number);
        Assert.True(view.Licence.SelfDeclared);
        Assert.Equal("https://www.pgdb.co.nz", view.Licence.RegisterUrl);

        await StartAsync(r);
        Assert.Equal(JobStatus.InProgress, (await r.Db.Jobs.FindAsync(r.Job.Id))!.Status);
    }

    [Fact]
    public async Task Unlicensed_work_is_offered_a_check_but_not_blocked()
    {
        var r = await SetupAsync(requiresLicence: false, withLicence: false);

        var view = await r.Checks.GetAsync(r.Job.Id, "ho");
        Assert.True(view.CanRespond);
        Assert.False(view.Required);
        Assert.Null(view.Licence);

        await StartAsync(r);
    }

    [Theory]
    [InlineData(PaymentMode.Platform)]
    [InlineData(PaymentMode.Direct)]
    public async Task Reject_cancels_with_no_fee_or_strike_and_makes_one_report(PaymentMode mode)
    {
        var r = await SetupAsync(mode: mode);

        var view = await RejectAsync(r);

        Assert.Equal("Rejected", view.State);
        var job = (await r.Db.Jobs.FindAsync(r.Job.Id))!;
        Assert.Equal(JobStatus.Cancelled, job.Status);
        Assert.Equal("ho", job.CancelledByUserId);
        Assert.Equal(ReasonCode.credential_not_verified, job.CancelReasonCode);
        Assert.Empty(r.Db.CancellationFees);
        Assert.Empty(r.Db.AccountFlags);
        Assert.Empty(r.Db.Refunds);
        Assert.Equal(0, (await r.Db.TradieProfiles.FindAsync(1))!.CancellationCount);

        var report = Assert.Single(r.Db.TradieReports);
        Assert.Equal("tr", report.TradieId);
        Assert.Equal(TradieReportType.CredentialRejected, report.Type);
        Assert.Equal("No licence card", report.Text);
        Assert.Equal(1, r.Notes.StaffAlerts);
        Assert.Contains((NotificationEvents.JobCancelled, "tr"), r.Notes.Sent);

        // The homeowner's words stay out of the history the tradie can see.
        Assert.Null((await r.Db.JobStatusHistory.SingleAsync()).Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Reject_needs_a_reason(string? reason)
    {
        var r = await SetupAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => RejectAsync(r, reason));

        Assert.Equal("invalid_credential_check", ex.Code);
        Assert.Empty(r.Db.TradieReports);
    }

    [Fact]
    public async Task A_missing_result_is_not_an_answer()
    {
        var r = await SetupAsync();

        await Assert.ThrowsAsync<BusinessRuleException>(
            () => r.Checks.RespondAsync(r.Job.Id, "ho", new CredentialCheckResponseRequest()));

        Assert.Empty(r.Db.JobCredentialChecks);
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("other")]
    public async Task Only_the_booking_homeowner_can_read_or_answer(string userId)
    {
        var r = await SetupAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => r.Checks.GetAsync(r.Job.Id, userId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => r.Checks.RespondAsync(
            r.Job.Id, userId, new CredentialCheckResponseRequest { Result = "Confirmed" }));
    }

    [Fact]
    public async Task Version_1_jobs_are_unaffected()
    {
        var r = await SetupAsync(flowVersion: 1);

        await Assert.ThrowsAsync<BusinessRuleException>(() => ConfirmAsync(r));
        await StartAsync(r);
    }

    [Fact]
    public async Task Switching_staff_review_on_stops_the_check_on_booked_jobs()
    {
        var r = await SetupAsync();
        await SwitchAdminOnAsync(r.Db);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => ConfirmAsync(r));
        Assert.Equal("credential_check_unavailable", ex.Code);
        await StartAsync(r);
    }

    [Fact]
    public async Task No_current_licence_means_confirm_is_refused_but_reject_works()
    {
        var r = await SetupAsync(withLicence: false);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => ConfirmAsync(r));
        Assert.Equal("licence_unavailable", ex.Code);

        await RejectAsync(r);
    }

    [Fact]
    public async Task A_confirmation_does_not_carry_to_a_different_tradie()
    {
        var r = await SetupAsync();
        await ConfirmAsync(r);

        var job = (await r.Db.Jobs.FindAsync(r.Job.Id))!;
        job.MatchedTradieId = "other";
        await r.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync(r, "other"));
    }

    [Fact]
    public async Task The_generic_cancel_cannot_use_the_fee_free_reason()
    {
        var r = await SetupAsync();
        var request = new CancelJobV2Request { ReasonCode = ReasonCode.credential_not_verified };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => r.Status.CancelJobV2Async(r.Job.Id, "ho", UserRole.Homeowner, request));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => r.Status.CancelJobAsync(r.Job.Id, "tr", UserRole.Tradie, request));

        Assert.Equal(JobStatus.Booked, (await r.Db.Jobs.FindAsync(r.Job.Id))!.Status);
    }

    [Fact]
    public async Task Job_detail_summary_follows_the_answer()
    {
        var r = await SetupAsync();

        var before = await CredentialChecks.SummaryAsync(r.Db, r.Job);
        Assert.True(before!.Required);
        Assert.Equal("Pending", before.State);

        await ConfirmAsync(r);

        Assert.Equal("Confirmed", (await CredentialChecks.SummaryAsync(r.Db, r.Job))!.State);
    }

    [Fact]
    public async Task Reminder_waits_for_the_interval_and_stops_after_confirm()
    {
        var r = await SetupAsync();
        r.Db.JobStatusHistory.Add(new JobStatusHistory
        {
            JobId = r.Job.Id, FromStatus = JobStatus.Requested, ToStatus = JobStatus.Booked,
            ChangedByUserId = "tr", ActorRole = UserRole.Tradie, ChangedAtUtc = DateTime.UtcNow.AddHours(-25),
        });
        await r.Db.SaveChangesAsync();
        var job = new CredentialCheckReminderJob(r.Db, new VerificationSettings(r.Db, new FakeAudit()),
            r.Notes, NullLogger<CredentialCheckReminderJob>.Instance);

        await job.ExecuteAsync();
        await job.ExecuteAsync(); // inside the interval: nothing more

        Assert.Single(r.Notes.Sent, s => s.EventKey == NotificationEvents.CredentialCheckReminder);
        Assert.Null((await r.Db.JobCredentialChecks.SingleAsync()).Result);

        await ConfirmAsync(r);
        (await r.Db.JobCredentialChecks.SingleAsync()).RemindedAtUtc = DateTime.UtcNow.AddDays(-3);
        await r.Db.SaveChangesAsync();
        await job.ExecuteAsync();

        Assert.Single(r.Notes.Sent, s => s.EventKey == NotificationEvents.CredentialCheckReminder);
    }
}

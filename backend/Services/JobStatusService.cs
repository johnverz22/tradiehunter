using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Options;
using FixoApi.Hubs;
using FixoApi.Jobs;
using FixoApi.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Hangfire;

namespace FixoApi.Services;

public class JobStatusService : IJobStatusService
{
    private readonly FixoDbContext _context;
    private readonly IHubContext<JobHub> _jobHub;
    private readonly PushNotificationService _push;
    private readonly IBackgroundJobClient _hangfire;
    private readonly IOptions<PaymentOptions> _paymentOptions;
    private readonly IOptions<JobFlowOptions> _jobFlowOptions;
    private readonly ILogger<JobStatusService> _logger;
    private readonly IAccountFlagService _accountFlagService;
    private readonly IServiceProvider _serviceProvider;
    private readonly INotificationService _notifications;
    private readonly BrandOptions _brand;
    private readonly ICancellationFeeService? _cancellationFee;
    private readonly JobGroupPruner? _pruner;

    public JobStatusService(
        FixoDbContext context,
        IHubContext<JobHub> jobHub,
        PushNotificationService push,
        IBackgroundJobClient hangfire,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<JobFlowOptions> jobFlowOptions,
        ILogger<JobStatusService> logger,
        IAccountFlagService accountFlagService,
        IServiceProvider serviceProvider,
        INotificationService notifications,
        IOptions<BrandOptions> brandOptions,
        ICancellationFeeService? cancellationFee = null,
        JobGroupPruner? pruner = null)
    {
        _pruner = pruner;
        _context = context;
        _jobHub = jobHub;
        _push = push;
        _hangfire = hangfire;
        _paymentOptions = paymentOptions;
        _jobFlowOptions = jobFlowOptions;
        _logger = logger;
        _accountFlagService = accountFlagService;
        _serviceProvider = serviceProvider;
        _notifications = notifications;
        _brand = brandOptions.Value;
        _cancellationFee = cancellationFee;
    }

    /// <summary>E8 email notice for a closed job (§4.2) — reason + "post it again" CTA
    /// when a web host exists. CTA omitted while FrontendBaseUrl is empty (§9 Q1).</summary>
    private CriticalNoticeModel JobClosedNotice(Job job, string reason)
    {
        var postAgainUrl = string.IsNullOrWhiteSpace(_brand.FrontendBaseUrl)
            ? null
            : _brand.FrontendBaseUrl.TrimEnd('/') + "/jobs/new";
        return new CriticalNoticeModel
        {
            Heading = $"Your job \"{job.Title}\" has been closed",
            Preheader = $"Reason: {reason}",
            Sections =
            [
                new EmailSection("What happened", $"Reason: {reason}"),
                new EmailSection("What you can do", "Your job details are saved — post it again any time from the app."),
            ],
            CtaLabel = postAgainUrl == null ? null : "Post a job again",
            CtaUrl = postAgainUrl,
            Brand = _brand,
        };
    }

    public async Task<JobDto> TransitionAsync(
        int jobId, JobStatus newStatus, string userId, UserRole actorRole, ReasonCode? reasonCode = null, string? note = null)
    {
        var job = await _context.Jobs
            .Include(j => j.Photos)
            .Include(j => j.MatchedTradie)
            .FirstOrDefaultAsync(j => j.Id == jobId)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        var from = job.Status;

        // Ensure transition is valid based on spec
        ValidateTransition(from, newStatus, actorRole, job.FlowVersion, job.PaymentMode);

        // P14 (C3.3): check-in and start both come through here.
        if (newStatus == JobStatus.InProgress && await CredentialChecks.BlocksStartAsync(_context, job))
            throw new BusinessRuleException(CredentialChecks.RequiredCode,
                "The homeowner needs to check your licence and confirm before you can start.");

        // Apply transition
        job.Status = newStatus;
        job.UpdatedAtUtc = DateTime.UtcNow;

        // Entering AwaitingPayment starts (or restarts) the homeowner's payment
        // clock. Stamp the deadline and arm the expiry job; PaymentExpiryJob
        // re-reads Job.PaymentDueAtUtc rather than trusting its own fire time, so
        // a rejection that pushes this edge re-baselines the window safely (P4-06).
        // v2 (P12-12): the expiry job no longer cancels finished work — it
        // switches to overdue reminders + account flag instead, so the same
        // schedule stays armed on both flow versions.
        if (newStatus == JobStatus.AwaitingPayment)
        {
            // P13: fees are fixed here, from the percentages stamped at creation.
            DirectJobFees.ApplyAtApproval(job);
            job.PaymentDueAtUtc = DateTime.UtcNow.AddHours(PaymentWindowHours());
            SchedulePaymentExpiry(jobId, job.PaymentDueAtUtc.Value);
            if (job.FlowVersion >= 2)
                SchedulePaymentDueSoon(jobId, job.PaymentDueAtUtc.Value);
        }
        else if (newStatus is not (JobStatus.PaymentReview or JobStatus.Expired))
        {
            // Booked / Cancelled / Completed — nothing outstanding to expire.
            job.PaymentDueAtUtc = null;
        }

        // P4 (§5): stamp the cancellation policy snapshot when a v2 job is booked,
        // so a later admin policy change never alters this job's cancellation terms.
        if (newStatus == JobStatus.Booked && job.FlowVersion >= 2 && _cancellationFee != null)
        {
            await _cancellationFee.StampPolicySnapshotAsync(jobId);
        }

        // P5-03: Schedule pre-job reminder when job becomes Booked. v1.7
        // (P12-03): only when the job actually has a start time — flexible
        // jobs have no schedule and get no reminder.
        if (newStatus == JobStatus.Booked)
        {
            if (job.ScheduledStartUtc.HasValue)
            {
                SchedulePreJobReminder(jobId, job.ScheduledStartUtc.Value);
            }
            else
            {
                _logger.LogInformation(
                    "Job {JobId} booked without a scheduled start (flexible) — no pre-job reminder.", jobId);
            }
        }
        // P5-03: Cancel pre-job reminder when leaving Booked status
        else if (from == JobStatus.Booked && !string.IsNullOrEmpty(job.ReminderJobIds))
        {
            CancelScheduledReminders(job);
        }

        if (newStatus == JobStatus.Cancelled && !string.IsNullOrEmpty(job.ReminderJobIds))
        {
            foreach (var hId in job.ReminderJobIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                try { _hangfire.Delete(hId); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not cancel reminder"); }
            }
            job.ReminderJobIds = null;
        }

        // Set timestamps
        if (newStatus == JobStatus.InProgress) job.StartedAtUtc = DateTime.UtcNow;
        if (newStatus == JobStatus.AwaitingConfirmation) job.EndedAtUtc = DateTime.UtcNow;
        
        // P5-04: Schedule auto-complete when job enters AwaitingConfirmation
        if (newStatus == JobStatus.AwaitingConfirmation)
        {
            ScheduleAutoComplete(jobId);
        }
        // P5-04: Cancel auto-complete when job leaves AwaitingConfirmation (confirmed or cancelled)
        else if (from == JobStatus.AwaitingConfirmation && !string.IsNullOrEmpty(job.AutoCompleteJobId))
        {
            try { _hangfire.Delete(job.AutoCompleteJobId); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not cancel auto-complete job"); }
            job.AutoCompleteJobId = null;
        }

        if (newStatus == JobStatus.Cancelled)
        {
            job.CancelledByUserId = userId;
            job.CancelReasonCode = reasonCode;
        }

        var history = new JobStatusHistory
        {
            JobId = jobId,
            FromStatus = from,
            ToStatus = newStatus,
            ChangedByUserId = userId,
            ActorRole = actorRole,
            ReasonCode = reasonCode,
            Reason = note,
            ChangedAtUtc = DateTime.UtcNow
        };
        _context.JobStatusHistory.Add(history);

        // P13 (L4.2): a completed Direct job owes the platform fee. The ledger row is added to the
        // same SaveChanges as the status change, so one transaction covers both. This is the only
        // place a job reaches Completed, which includes admin dispute outcomes.
        if (newStatus == JobStatus.Completed && job.PaymentMode == PaymentMode.Direct)
        {
            DirectJobFees.ApplyAtApproval(job);
            if (!await _context.FeeLedgerEntries.AnyAsync(e => e.JobId == jobId))
            {
                var entry = FeeLedgerRules.Build(job, DateTime.UtcNow);
                if (entry != null) _context.FeeLedgerEntries.Add(entry);
            }
        }

        await _context.SaveChangesAsync();

        // P1 QA §2A/2C: when the job leaves Requested state, close any pending
        // offers that were not the winning one (project jobs may have up to 3).
        // This is idempotent and best-effort — a failure logs but does not block
        // the transition.
        if (from == JobStatus.Requested)
        {
            var closeAs = newStatus == JobStatus.Booked
                ? OfferResponse.Superseded
                : OfferResponse.JobClosed;
            // For Booked, skip the accepted offer (it is already Accepted in the DB).
            // For Cancelled/Expired, close all Pending offers.
            var winnerOfferId = newStatus == JobStatus.Booked
                ? await _context.JobOffers
                    .Where(o => o.JobId == jobId && o.Response == OfferResponse.Accepted)
                    .Select(o => (int?)o.Id)
                    .FirstOrDefaultAsync()
                : null;

            await CloseOrphanedOffersAsync(jobId, closeAs, winnerOfferId);
        }

        if (newStatus == JobStatus.Cancelled && from == JobStatus.AwaitingPayment)
        {
            await _accountFlagService.ResolveOverdueFlagAsync(
                job.HomeownerId,
                userId,
                $"Job {job.Id} was cancelled.");
        }

        var payload = new JobStatusChangedPayload
        {
            JobId          = jobId,
            Status         = job.Status.ToString(),
            PreviousStatus = from.ToString(),
            ReasonCode     = reasonCode?.ToString(),
            Reason         = note,
        };

        await _jobHub.Clients.Group(JobHub.GroupName(jobId)).SendAsync("JobStatusChanged", payload);

        await NotifyTransitionPolicyAsync(job, newStatus, userId, actorRole);

        // P5-05: Send review prompt notification when job is completed
        if (newStatus == JobStatus.Completed)
        {
            await SendReviewPromptAsync(job);
        }

        // P10-04 / P12-13: create the payout when the job completes.
        // v1: the old confirm path (AwaitingConfirmation → Completed by the
        // homeowner). v2 (P12-13): the hook moved to the staff verify path
        // (PaymentReview → Completed). Both are transitions to Completed, so a
        // single hook covers them; FlowVersion only decides which edge is legal.
        // P13: a Direct job's money never reaches the platform, so there is nothing to pay out.
        if (newStatus == JobStatus.Completed && job.PaymentMode != PaymentMode.Direct)
        {
            using var scope = _serviceProvider.CreateScope();
            var payoutService = scope.ServiceProvider.GetRequiredService<FixoApi.Services.Payout.IPayoutService>();
            try
            {
                await payoutService.CreatePayoutAsync(job);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create payout for completed job {JobId}", jobId);
            }
        }

        // Determine if the actor is a tradie for address privacy (P5-01)
        var isTradieActor = actorRole == UserRole.Tradie;
        if (_pruner != null) await _pruner.PruneAsync(job.Id);

        return MapToDto(job, await CategoryTree.LoadAsync(_context), isTradieActor);
    }

    private void ValidateTransition(
        JobStatus from, JobStatus to, UserRole actorRole, int flowVersion, PaymentMode paymentMode)
    {
        // P12-10 / P12-27: the transition table is pure and unit-tested per edge
        // (JobFlowTransitions). Which table applies is decided by the FLOW
        // VERSION STORED ON THE JOB, not the global flag — in-flight legacy jobs
        // finish under the rules they were posted with (P12-27).
        if (!JobFlowTransitions.IsValid(from, to, actorRole, flowVersion, paymentMode))
            throw new InvalidOperationException($"Invalid transition from {from} to {to} by {actorRole}.");
    }

    /// <summary>
    /// Closes all Pending offers on a job that weren't accepted (P1 QA §2A/2C).
    /// Runs inside JobStatusService (not OfferService) to avoid a circular
    /// dependency — both share the same scoped DbContext.
    /// </summary>
    private async Task CloseOrphanedOffersAsync(
        int jobId, OfferResponse closeAs, int? winnerOfferId)
    {
        try
        {
            var orphans = await _context.JobOffers
                .Include(o => o.Job)
                .Where(o => o.JobId == jobId
                         && o.Response == OfferResponse.Pending
                         && (winnerOfferId == null || o.Id != winnerOfferId.Value))
                .ToListAsync();

            if (orphans.Count == 0) return;

            var eventType = closeAs == OfferResponse.Superseded ? "OfferSuperseded" : "OfferClosed";
            var notifEvent = closeAs == OfferResponse.Superseded
                ? NotificationEvents.OfferSuperseded
                : NotificationEvents.OfferExpired;

            foreach (var o in orphans)
            {
                o.Response = closeAs;
                if (!string.IsNullOrEmpty(o.HangfireJobId))
                {
                    try { _hangfire.Delete(o.HangfireJobId); }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not cancel timeout for orphaned offer {OfferId}.", o.Id);
                    }
                }
            }
            await _context.SaveChangesAsync();

            foreach (var o in orphans)
            {
                var payload = new OfferLifecyclePayload
                {
                    EventType    = eventType,
                    JobId        = jobId,
                    OfferId      = o.Id,
                    TradieId     = o.TradieId,
                    ExpiresAtUtc = o.ExpiresAtUtc,
                    JobTitle     = o.Job?.Title,
                };
                await _jobHub.Clients.User(o.TradieId).SendAsync("OfferLifecycleEvent", payload);

                var title = closeAs == OfferResponse.Superseded ? "Job taken" : "Request closed";
                var body  = closeAs == OfferResponse.Superseded
                    ? $"Another tradie accepted the job \"{o.Job?.Title}\"."
                    : $"The job \"{o.Job?.Title}\" is no longer available.";
                await _notifications.NotifyAsync(notifEvent, o.TradieId, title, body,
                    new Dictionary<string, string> { ["jobId"] = jobId.ToString(), ["offerId"] = o.Id.ToString() });
            }

            _logger.LogInformation(
                "CloseOrphanedOffers: closed {Count} pending offers on job {JobId} as {CloseAs}.",
                orphans.Count, jobId, closeAs);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to close orphaned offers for job {JobId}.", jobId);
        }
    }

    private int PaymentWindowHours() => Math.Max(0, _paymentOptions.Value.WindowHours);

    private void SchedulePaymentDueSoon(int jobId, DateTime dueAtUtc)
    {
        var hours = _paymentOptions.Value.DueSoonHours;
        // A window no longer than the lead time would warn at once; the approval notice covers that.
        if (hours <= 0 || hours >= PaymentWindowHours()) return;

        try
        {
            _hangfire.Schedule<PaymentReminderJob>(j => j.DueSoonAsync(jobId, dueAtUtc, hours), dueAtUtc.AddHours(-hours));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not schedule the payment due-soon reminder for job {JobId}.", jobId);
        }
    }

    private void SchedulePaymentExpiry(int jobId, DateTime dueAtUtc)
    {
        try
        {
            _hangfire.Schedule<PaymentExpiryJob>(j => j.ExecuteAsync(jobId), dueAtUtc);
            _logger.LogInformation("Armed payment expiry for job {JobId} at {DueAtUtc}.", jobId, dueAtUtc);
        }
        catch (Exception ex)
        {
            // Never fail the transition because scheduling did not land — an
            // unarmed job simply waits for staff to act on it manually.
            _logger.LogError(ex, "Could not schedule payment expiry for job {JobId}.", jobId);
        }
    }

    /// <summary>
    /// P5-03: Schedule a pre-job reminder 1 hour before the scheduled start time.
    /// </summary>
    private void SchedulePreJobReminder(int jobId, DateTimeOffset scheduledStartUtc)
    {
        if (scheduledStartUtc == default) return;

        var reminderAt = scheduledStartUtc.UtcDateTime.AddHours(-1);
        if (reminderAt <= DateTime.UtcNow) return; // Already past the reminder time

        try
        {
            var jobIdStr = _hangfire.Schedule<PreJobReminderJob>(j => j.ExecuteAsync(jobId), reminderAt);
            _logger.LogInformation("Scheduled pre-job reminder for job {JobId} at {ReminderAtUtc}.", jobId, reminderAt);

            // Store the Hangfire job ID so we can cancel it later
            var job = _context.Jobs.Find(jobId);
            if (job != null)
            {
                var existingIds = job.ReminderJobIds?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>();
                existingIds.Add(jobIdStr);
                job.ReminderJobIds = string.Join(",", existingIds);
                _context.SaveChanges();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not schedule pre-job reminder for job {JobId}.", jobId);
        }
    }

    /// <summary>
    /// P5-03: Cancel all scheduled reminders for a job.
    /// </summary>
    private void CancelScheduledReminders(Job job)
    {
        if (string.IsNullOrEmpty(job.ReminderJobIds)) return;

        foreach (var hId in job.ReminderJobIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            try { _hangfire.Delete(hId); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not cancel reminder"); }
        }
        job.ReminderJobIds = null;
    }

    /// <summary>
    /// P5-04: Schedule auto-complete after 48 hours in AwaitingConfirmation.
    /// </summary>
    private void ScheduleAutoComplete(int jobId)
    {
        var dueAt = DateTime.UtcNow.AddHours(48);

        try
        {
            var jobIdStr = _hangfire.Schedule<AutoCompleteJob>(j => j.ExecuteAsync(jobId), dueAt);
            _logger.LogInformation("Scheduled auto-complete for job {JobId} at {DueAtUtc}.", jobId, dueAt);

            var job = _context.Jobs.Find(jobId);
            if (job != null)
            {
                job.AutoCompleteJobId = jobIdStr;
                _context.SaveChanges();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not schedule auto-complete for job {JobId}.", jobId);
        }
    }

    // ── P6-02: Cancellation logic ─────────────────────────────────────────────

    /// <summary>
    /// Cancel a job with full business logic:
    /// - Homeowner cancel: calculates penalty and suggested refund, creates a Pending Refund record.
    /// - Tradie cancel: reverts job to Requested, increments tradie's cancellation counter,
    ///   re-triggers the matching engine (excluding the cancelling tradie).
    /// Sends push notifications to affected parties (P6-06).
    /// </summary>
    public async Task<JobDto> CancelJobAsync(int jobId, string userId, UserRole actorRole, CancelJobRequest request)
    {
        RefuseReservedReason(request.ReasonCode);
        var job = await _context.Jobs
            .Include(j => j.Photos)
            .Include(j => j.Payment)
            .FirstOrDefaultAsync(j => j.Id == jobId)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        if (actorRole == UserRole.Tradie)
        {
            return await HandleTradieCancellationAsync(job, userId, request);
        }
        else
        {
            return await HandleHomeownerCancellationAsync(job, userId, request);
        }
    }

    /// <summary>P14: this reason carries a fee-free cancellation and is only set by the credential check.</summary>
    private static void RefuseReservedReason(ReasonCode reason)
    {
        if (reason == ReasonCode.credential_not_verified)
            throw new InvalidOperationException("Use the credential check to reject a tradie's details.");
    }

    /// <summary>
    /// P4 (§5): v2-aware homeowner cancel that checks AcknowledgedFee against the
    /// server-computed quote before proceeding. If the fee has changed (time moved
    /// or policy updated since the homeowner viewed the quote) a typed 409 is thrown
    /// so the mobile client can re-show the new amount.
    /// </summary>
    public async Task<JobDto> CancelJobV2Async(int jobId, string userId, UserRole actorRole, CancelJobV2Request request)
    {
        RefuseReservedReason(request.ReasonCode);
        if (actorRole == UserRole.Tradie)
            return await CancelJobAsync(jobId, userId, actorRole, request);

        // For homeowners on v2 jobs, verify the acknowledged fee matches the current quote.
        var job = await _context.Jobs
            .Include(j => j.Photos)
            .Include(j => j.Payment)
            .FirstOrDefaultAsync(j => j.Id == jobId)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        if (job.FlowVersion >= 2 && request.AcknowledgedFee.HasValue
            && job.Status is JobStatus.Booked or JobStatus.InProgress
            && _cancellationFee != null)
        {
            var quote = await _cancellationFee.GetQuoteAsync(jobId, userId, request.ReasonCode);
            if (!quote.Waived && Math.Abs(quote.Fee - request.AcknowledgedFee.Value) > 0.01m)
            {
                throw new CancellationFeeChangedException(quote.Fee, quote);
            }
        }

        return await HandleHomeownerCancellationAsync(job, userId, request);
    }

    /// <summary>
    /// Homeowner cancellation. v1 (legacy): cancel and create a Pending refund;
    /// penalty applied if work has started. v2 (P12-14 / D4): nothing was paid
    /// upfront, so there is NO refund — the job simply cancels. Consequences are
    /// non-monetary (cancellation counters, account flags); the refund path
    /// remains only for post-payment disputes resolved in the homeowner's favour.
    /// </summary>
    private async Task<JobDto> HandleHomeownerCancellationAsync(Job job, string userId, CancelJobRequest request)
    {
        var from = job.Status;
        var allowedStatuses = new[]
        {
            JobStatus.Requested, JobStatus.AwaitingPayment, JobStatus.PaymentReview,
            JobStatus.Booked, JobStatus.InProgress, JobStatus.AwaitingConfirmation
        };
        if (!allowedStatuses.Contains(from))
            throw new InvalidOperationException($"Cannot cancel a job in status '{from}'.");

        var legacyFlow = job.FlowVersion < 2;

        // Calculate penalty and refund amounts — legacy flow only. Under v2 the
        // job is unpaid at this point, so any "refund" would invent money that
        // never changed hands (P12-14: no orphaned Refund rows).
        var payment = job.Payment;
        var totalPaid = payment?.Amount ?? job.EstimatedTotal ?? 0m;

        decimal hoursWorked = 0m;
        decimal hoursWorkedAmount = 0m;
        decimal penalty = 0m;
        decimal suggestedAmount = totalPaid;

        bool workStarted = from is JobStatus.InProgress or JobStatus.AwaitingConfirmation;

        if (legacyFlow && workStarted)
        {
            // Estimate hours worked from StartedAtUtc → now.
            if (job.StartedAtUtc.HasValue)
            {
                var elapsed = DateTime.UtcNow - job.StartedAtUtc.Value;
                hoursWorked = Math.Round((decimal)elapsed.TotalHours, 2);
            }
            hoursWorkedAmount = Math.Round(hoursWorked * job.HourlyRate, 2);
            // Penalty = hours worked amount (tradie keeps what they earned) + 10% platform fee.
            penalty = Math.Min(Math.Round(hoursWorkedAmount + totalPaid * 0.10m, 2), totalPaid);
            suggestedAmount = Math.Max(totalPaid - penalty, 0m);
        }
        else if (legacyFlow && from == JobStatus.Booked)
        {
            // Cancel before work: flat 10% platform penalty.
            penalty = Math.Round(totalPaid * 0.10m, 2);
            suggestedAmount = Math.Max(totalPaid - penalty, 0m);
        }

        // Transition job to Cancelled.
        job.Status = JobStatus.Cancelled;
        job.CancelledByUserId = userId;
        job.CancelReasonCode = request.ReasonCode;
        job.UpdatedAtUtc = DateTime.UtcNow;
        job.PaymentDueAtUtc = null;
        CancelJobReminders(job);

        var history = new JobStatusHistory
        {
            JobId = job.Id,
            FromStatus = from,
            ToStatus = JobStatus.Cancelled,
            ChangedByUserId = userId,
            ActorRole = UserRole.Homeowner,
            ReasonCode = request.ReasonCode,
            Reason = request.Notes,
            ChangedAtUtc = DateTime.UtcNow
        };
        _context.JobStatusHistory.Add(history);

        // Create Pending refund only on the LEGACY flow when payment was
        // collected (totalPaid > 0). v2 jobs are unpaid pre-completion — no
        // refund rows, ever (P12-14 / D4).
        if (legacyFlow && totalPaid > 0)
        {
            var refund = new Refund
            {
                JobId            = job.Id,
                PaymentId        = payment?.Id,
                SuggestedAmount  = suggestedAmount,
                FinalAmount      = suggestedAmount,    // pre-filled; admin adjusts on process
                Penalty          = penalty,
                HoursWorked      = hoursWorked,
                HoursWorkedAmount = hoursWorkedAmount,
                Status           = RefundStatus.Pending,
                CreatedAtUtc     = DateTime.UtcNow,
            };
            _context.Refunds.Add(refund);
            _logger.LogInformation(
                "Created Pending refund for job {JobId}: suggested={Suggested}, penalty={Penalty}.",
                job.Id, suggestedAmount, penalty);
        }

        await _context.SaveChangesAsync();

        // P1 QA §2: close any pending offers when HO cancels from Requested.
        if (from == JobStatus.Requested)
            await CloseOrphanedOffersAsync(job.Id, OfferResponse.JobClosed, null);

        // Broadcast status change via SignalR.
        await _jobHub.Clients.Group(JobHub.GroupName(job.Id)).SendAsync("JobStatusChanged", new JobStatusChangedPayload
        {
            JobId          = job.Id,
            Status         = JobStatus.Cancelled.ToString(),
            PreviousStatus = from.ToString(),
            ReasonCode     = request.ReasonCode.ToString(),
            Reason         = request.Notes,
        });

        // P6-06: Notify matched tradie that the homeowner cancelled.
        if (!string.IsNullOrEmpty(job.MatchedTradieId))
        {
            await SendPushToUserAsync(
                job.MatchedTradieId,
                "Job cancelled",
                $"The homeowner cancelled \"{job.Title}\" — your schedule is free.",
                new Dictionary<string, string>
                {
                    ["jobId"] = job.Id.ToString(),
                    ["type"]  = "job_cancelled_by_homeowner"
                });
        }

        // E8 wired (§4.2): the homeowner's own job is closed — email fallback
        // through the JobCancelled template ("post it again" CTA fits them).
        await _notifications.SendToUserAsync(
            job.HomeownerId,
            "Job cancelled",
            $"You cancelled \"{job.Title}\". Your job details are saved.",
            new Dictionary<string, string>
            {
                ["jobId"] = job.Id.ToString(),
                ["type"]  = CriticalNotificationTypes.JobCancelled,
            },
            JobClosedNotice(job, request.ReasonCode.ToString()),
            critical: true);

        // P4 (§5): Assess cancellation fee for v2 jobs (Booked or InProgress).
        if (job.FlowVersion >= 2 && from is JobStatus.Booked or JobStatus.InProgress && _cancellationFee != null)
        {
            try
            {
                await _cancellationFee.AssessAndSaveAsync(job.Id, from, request.ReasonCode, userId, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to assess cancellation fee for job {JobId}.", job.Id);
                // Best-effort: a failure here does not roll back the cancellation.
            }
        }

        if (_pruner != null) await _pruner.PruneAsync(job.Id);

        return MapToDto(job, await CategoryTree.LoadAsync(_context));
    }

    /// <summary>
    /// Tradie cancellation: revert job to Requested, increment tradie's cancel count,
    /// exclude this tradie and re-dispatch the next offer.
    /// </summary>
    private async Task<JobDto> HandleTradieCancellationAsync(Job job, string userId, CancelJobRequest request)
    {
        var from = job.Status;
        if (from is not (JobStatus.Booked or JobStatus.InProgress or JobStatus.AwaitingConfirmation))
            throw new InvalidOperationException($"Tradie cannot cancel a job in status '{from}'.");

        // Revert to Requested and clear the matched tradie.
        var cancellingTradieId = job.MatchedTradieId ?? userId;
        job.Status = JobStatus.Requested;
        job.MatchedTradieId = null;
        job.CancelledByUserId = userId;
        job.CancelReasonCode = request.ReasonCode;
        job.UpdatedAtUtc = DateTime.UtcNow;
        job.StartedAtUtc = null;
        CancelJobReminders(job);

        var history = new JobStatusHistory
        {
            JobId = job.Id,
            FromStatus = from,
            ToStatus = JobStatus.Requested,
            ChangedByUserId = userId,
            ActorRole = UserRole.Tradie,
            ReasonCode = request.ReasonCode,
            Reason = request.Notes,
            ChangedAtUtc = DateTime.UtcNow
        };
        _context.JobStatusHistory.Add(history);

        // Increment tradie's cancellation counter.
        var profile = await _context.TradieProfiles.FirstOrDefaultAsync(p => p.UserId == cancellingTradieId);
        if (profile != null)
        {
            profile.CancellationCount++;
            _logger.LogInformation(
                "Tradie {TradieId} cancellation count incremented to {Count}.",
                cancellingTradieId, profile.CancellationCount);
        }

        await _context.SaveChangesAsync();

        // Broadcast status change via SignalR.
        await _jobHub.Clients.Group(JobHub.GroupName(job.Id)).SendAsync("JobStatusChanged", new JobStatusChangedPayload
        {
            JobId          = job.Id,
            Status         = JobStatus.Requested.ToString(),
            PreviousStatus = from.ToString(),
            ReasonCode     = request.ReasonCode.ToString(),
            Reason         = request.Notes,
        });

        // P6-06: Notify homeowner that the tradie cancelled; job is being reassigned.
        // E5 structured email fallback (§4.2): sections, not flattened strings.
        await _notifications.SendToUserAsync(
            job.HomeownerId,
            "Your tradie cancelled",
            $"We're finding you a new tradie for \"{job.Title}\".",
            new Dictionary<string, string>
            {
                ["jobId"] = job.Id.ToString(),
                ["type"]  = "job_cancelled_by_tradie"
            },
            new CriticalNoticeModel
            {
                Heading = $"Update on your job \"{job.Title}\"",
                Preheader = "Your tradie cancelled — we're finding you a new one.",
                Sections =
                [
                    new EmailSection(
                        "What's happening",
                        $"Your tradie cancelled \"{job.Title}\". We're finding you a new tradie now — you'll get a notification when someone accepts."),
                    new EmailSection(
                        "Your payment",
                        "No money has been confirmed for this job yet. Nothing to do until we match a new tradie."),
                ],
                Brand = _brand,
            });

        // Re-dispatch the next offer, excluding the cancelling tradie.
        // The tradie is already excluded because they no longer have a Pending offer
        // (their offer is now effectively dead), so SendNextOfferAsync naturally
        // skips them. Kick it off via the Hangfire SendOfferJob.
        try
        {
            _hangfire.Enqueue<SendOfferJob>(j => j.ExecuteAsync(job.Id, userId));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not enqueue re-match for job {JobId} after tradie cancellation.", job.Id);
        }

        if (_pruner != null) await _pruner.PruneAsync(job.Id, cancellingTradieId);

        return MapToDto(job, await CategoryTree.LoadAsync(_context));
    }

    /// <summary>Cancel all scheduled Hangfire reminders for a job (inline helper).</summary>
    private void CancelJobReminders(Job job)
    {
        if (!string.IsNullOrEmpty(job.ReminderJobIds))
        {
            foreach (var hId in job.ReminderJobIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                try { _hangfire.Delete(hId); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not cancel reminder {HangfireId}.", hId); }
            }
            job.ReminderJobIds = null;
        }

        if (!string.IsNullOrEmpty(job.AutoCompleteJobId))
        {
            try { _hangfire.Delete(job.AutoCompleteJobId); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not cancel auto-complete job {HangfireId}.", ex.Message); }
            job.AutoCompleteJobId = null;
        }
    }

    // ── P6-06: Push notification helper ──────────────────────────────────────

    /// <summary>Send a push notification to all devices registered to a user.</summary>
    internal Task SendPushToUserAsync(string userId, string title, string body, Dictionary<string, string>? data = null) =>
        _notifications.SendPushToUserAsync(userId, title, body, data);

    private static JobDto MapToDto(Job job, CategoryTree tree, bool isTradie = false)
    {
        // Extract suburb as the first comma-separated segment of the address.
        var suburb = job.Address?.Split(',').FirstOrDefault()?.Trim() ?? "";

        // P5-01: Address privacy - mask exact address for tradies before Booked
        var showFullAddress = !isTradie || job.Status >= JobStatus.Booked;
        var addressToShow = showFullAddress ? job.Address : suburb;
        var latToShow = showFullAddress ? job.Location?.Y : null;
        var lngToShow = showFullAddress ? job.Location?.X : null;

        return new JobDto
        {
            Id               = job.Id,
            HomeownerId      = job.HomeownerId,
            Title            = job.Title,
            Category         = job.Category,
            CategoryId       = tree.CategoryIdOfService(job.ServiceId),
            CategoryPath     = tree.PathNames(tree.CategoryIdOfService(job.ServiceId)),
            Description      = job.Description,
            Urgency          = job.Urgency.ToString(),
            Status           = job.Status.ToString(),
            Address          = addressToShow,
            Suburb           = suburb,
            Latitude         = latToShow,
            Longitude        = lngToShow,
            CreatedAtUtc     = job.CreatedAtUtc,
            UpdatedAtUtc     = job.UpdatedAtUtc,
            ServiceId        = job.ServiceId,
            TimingPreference = job.TimingPreference.ToString(),
            ScheduledStartUtc = job.ScheduledStartUtc,
            ScheduledEndUtc  = job.ScheduledEndUtc,
            EstimatedHours   = job.EstimatedHours,
            HourlyRate       = job.HourlyRate,
            EstimatedTotal   = job.EstimatedTotal,
            FinalHours       = job.FinalHours,
            LabourAmount     = job.LabourAmount,
            AdjustmentsTotal = job.AdjustmentsTotal,
            FinalAmount      = job.FinalAmount,
            PaymentMode      = job.PaymentMode.ToString(),
            AmountDue        = DirectJobFees.AmountDue(job),
            HomeownerFee     = job.PaymentMode == PaymentMode.Direct ? job.FeeHomeownerAmount : null,
            FeeWaived        = job.PaymentMode == PaymentMode.Direct ? job.FeeWaived : null,
            CompletionSubmittedAtUtc = job.CompletionSubmittedAtUtc,
            JobType          = job.JobType.ToString(),
            AgreedPricingModel = job.AgreedPricingModel?.ToString(),
            FlowVersion      = job.FlowVersion,
            ReferenceCode    = job.ReferenceCode,
            MatchedTradieId  = job.MatchedTradieId,
            MatchedTradieName = string.IsNullOrWhiteSpace(job.MatchedTradie?.FullName) ? null : job.MatchedTradie.FullName,
            DisputeStatus    = job.DisputeStatus,
            Stage            = 0, // Not used in transition responses
            Photos           = [],
        };
    }

    /// <summary>
    /// P5-05: Send review prompt notification to both parties when job is completed.
    /// </summary>
    private async Task SendReviewPromptAsync(Job job)
    {
        var recipients = new[] { job.HomeownerId, job.MatchedTradieId }
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct()
            .ToList();

        foreach (var userId in recipients)
        {
            var role = userId == job.HomeownerId ? "homeowner" : "tradie";
            var title = "Job completed";
            var body = $"How did it go with \"{job.Title}\"? Leave a review.";

            await _notifications.SendPushToUserAsync(userId, title, body,
                new Dictionary<string, string>
                {
                    ["jobId"] = job.Id.ToString(),
                    ["type"] = "review_prompt",
                    ["role"] = role
                });
        }

        _logger.LogInformation("Sent review prompts for completed job {JobId}.", job.Id);
    }

    public async Task<JobDto> ReportNoShowAsync(int jobId, string userId, UserRole actorRole, ReportNoShowRequest request)
    {
        var job = await _context.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .FirstOrDefaultAsync(j => j.Id == jobId);
            
        if (job == null) throw new KeyNotFoundException($"Job {jobId} not found.");
        
        if (job.Status != JobStatus.Booked)
            throw new InvalidOperationException("Can only report a no-show for booked jobs.");

        if (actorRole == UserRole.Homeowner)
        {
            if (job.HomeownerId != userId) throw new UnauthorizedAccessException();
            
            // Log flag against tradie
            if (job.MatchedTradieId != null)
                await _accountFlagService.LogFlagAsync(job.MatchedTradieId, AccountFlagType.RepeatNoShow,
                    $"Reported by homeowner for job {jobId}", userId);
            
            // Notify tradie
            if (job.MatchedTradieId != null)
                await SendPushToUserAsync(job.MatchedTradieId, "No-show reported",
                    $"The homeowner reported you as a no-show for \"{job.Title}\".");
            
            if (request.CancelJob)
            {
                // v1 legacy: full refund when cancelled by homeowner due to
                // tradie no-show. v2 (P12-14/D4): nothing was paid, so no
                // refund — the non-monetary flag above is the consequence.
                if (job.FlowVersion < 2)
                {
                    var payment = await _context.Payments
                        .FirstOrDefaultAsync(p => p.JobId == jobId && p.Status == PaymentStatus.Verified);
                    if (payment != null)
                    {
                        _context.Refunds.Add(new Refund
                        {
                            JobId = jobId,
                            PaymentId = payment.Id,
                            SuggestedAmount = payment.Amount,
                            Status = RefundStatus.Pending,
                        });
                    }
                }

                return await TransitionAsync(jobId, JobStatus.Cancelled, userId, actorRole, ReasonCode.tradie_no_show);
            }
            else
            {
                // Revert to Requested to allow reassignment
                var noShowTradieId = job.MatchedTradieId;
                job.MatchedTradieId = null;
                var reopened = await TransitionAsync(jobId, JobStatus.Requested, userId, actorRole, ReasonCode.tradie_no_show);
                if (_pruner != null) await _pruner.PruneAsync(jobId, noShowTradieId);
                return reopened;
            }
        }
        else if (actorRole == UserRole.Tradie)
        {
            if (job.MatchedTradieId != userId) throw new UnauthorizedAccessException();
            
            // Log flag against homeowner
            await _accountFlagService.LogFlagAsync(job.HomeownerId, AccountFlagType.RepeatNoShow,
                $"Reported by tradie for job {jobId}", userId);
            
            // Notify homeowner
            await SendPushToUserAsync(job.HomeownerId, "No-show reported",
                $"The tradie reported you as a no-show for \"{job.Title}\".");
            
            // v1 legacy: partial refund — tradie gets 50% for time lost;
            // homeowner receives the remainder. v2 (P12-14/D4): non-monetary
            // consequences only — no invoiced fees, no refunds pre-payment.
            if (job.FlowVersion < 2)
            {
                var payment = await _context.Payments
                    .FirstOrDefaultAsync(p => p.JobId == jobId && p.Status == PaymentStatus.Verified);
                if (payment != null)
                {
                    var refundAmount = Math.Round(payment.Amount * 0.5m, 2);
                    _context.Refunds.Add(new Refund
                    {
                        JobId = jobId,
                        PaymentId = payment.Id,
                        SuggestedAmount = refundAmount,
                        Status = RefundStatus.Pending,
                    });
                }
            }
            
            return await TransitionAsync(jobId, JobStatus.Cancelled, userId, actorRole, ReasonCode.homeowner_no_show);
        }
        else
        {
            throw new UnauthorizedAccessException("Admin cannot report no-show directly.");
        }
    }

    public async Task RecordFlagAsync(int jobId, string userId, string reason, CancellationToken ct = default)
    {
        var job = await _context.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        var now = DateTime.UtcNow;
        job.IsFlagged = true;
        job.FlagReason = reason;
        job.FlaggedAtUtc = now;
        job.DisputeStatus = DisputeStatus.Open.ToString();
        job.UpdatedAtUtc = now;

        _context.JobStatusHistory.Add(new JobStatusHistory
        {
            JobId = job.Id,
            FromStatus = job.Status,
            ToStatus = job.Status,
            ChangedByUserId = userId,
            Reason = $"[Dispute/Flag] {reason}",
            ChangedAtUtc = now,
        });

        await _context.SaveChangesAsync(ct);

        await _jobHub.Clients.Group(JobHub.GroupName(job.Id)).SendAsync("JobStatusChanged", new JobStatusChangedPayload
        {
            JobId = job.Id,
            Status = job.Status.ToString(),
            PreviousStatus = job.Status.ToString(),
            Reason = reason,
        }, ct);
    }

    private async Task NotifyTransitionPolicyAsync(
        Job job, JobStatus newStatus, string actorUserId, UserRole actorRole)
    {
        var data = new Dictionary<string, string> { ["jobId"] = job.Id.ToString() };

        try
        {
            switch (newStatus)
            {
                case JobStatus.Booked:
                {
                    var title = "Job booked";
                    var body = $"\"{job.Title}\" is now booked.";
                    if (actorRole != UserRole.Homeowner && !string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(NotificationEvents.JobBooked, job.HomeownerId, title, body, data);
                    if (actorRole != UserRole.Tradie && !string.IsNullOrEmpty(job.MatchedTradieId))
                        await _notifications.NotifyAsync(NotificationEvents.JobBooked, job.MatchedTradieId, title, body, data);
                    // P14: both sides hear up front that licensed work waits for the check.
                    if (await CredentialChecks.BlocksStartAsync(_context, job))
                    {
                        await _notifications.NotifyAsync(NotificationEvents.CredentialCheckRequired, job.HomeownerId,
                            "Check your tradie's licence",
                            $"Before work starts on \"{job.Title}\", check your tradie's licence and confirm.", data);
                        await _notifications.NotifyAsync(NotificationEvents.CredentialCheckRequired, job.MatchedTradieId!,
                            "Homeowner check needed",
                            $"You can start \"{job.Title}\" once the homeowner has checked your licence.", data);
                    }
                    break;
                }
                case JobStatus.InProgress:
                {
                    if (actorUserId != job.HomeownerId && !string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(
                            NotificationEvents.JobInProgress,
                            job.HomeownerId,
                            "Work started",
                            $"Your tradie has started work on \"{job.Title}\".",
                            data);
                    break;
                }
                case JobStatus.AwaitingConfirmation:
                {
                    if (actorUserId != job.HomeownerId && !string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(
                            NotificationEvents.JobAwaitingConfirmation,
                            job.HomeownerId,
                            "Job ready to confirm",
                            $"Your tradie marked \"{job.Title}\" as finished. Please review and confirm.",
                            data);
                    break;
                }
                case JobStatus.AwaitingPayment:
                {
                    // P13: a tradie sending a Direct job back to AwaitingPayment (reject, part payment)
                    // is told to the homeowner by DirectPaymentService with the reason.
                    if (job.PaymentMode == PaymentMode.Direct && actorRole == UserRole.Tradie) break;
                    if (actorUserId != job.HomeownerId && !string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(
                            NotificationEvents.JobAwaitingPayment,
                            job.HomeownerId,
                            "Payment due",
                            $"Payment is now due for \"{job.Title}\".",
                            data);
                    break;
                }
                case JobStatus.PaymentReview:
                {
                    // P13: no staff review in Direct mode; the tradie gets a "confirm this receipt" message instead.
                    if (job.PaymentMode == PaymentMode.Direct) break;
                    if (actorUserId != job.MatchedTradieId && !string.IsNullOrEmpty(job.MatchedTradieId))
                        await _notifications.NotifyAsync(
                            NotificationEvents.JobPaymentReview,
                            job.MatchedTradieId,
                            "Payment under review",
                            $"The homeowner uploaded a payment receipt for \"{job.Title}\". Staff are verifying it.",
                            data);
                    break;
                }
                case JobStatus.Expired:
                {
                    if (!string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(
                            NotificationEvents.JobExpired,
                            job.HomeownerId,
                            "Job expired",
                            $"\"{job.Title}\" expired with no booking.",
                            data);
                    break;
                }
                case JobStatus.Cancelled:
                {
                    var title = "Job cancelled";
                    var body = $"\"{job.Title}\" has been cancelled.";
                    if (actorUserId != job.HomeownerId && !string.IsNullOrEmpty(job.HomeownerId))
                        await _notifications.NotifyAsync(NotificationEvents.JobCancelled, job.HomeownerId, title, body, data);
                    if (actorUserId != job.MatchedTradieId && !string.IsNullOrEmpty(job.MatchedTradieId))
                    {
                        var tradieBody = job.CancelReasonCode == ReasonCode.credential_not_verified
                            ? $"The homeowner did not confirm your details, so \"{job.Title}\" was cancelled."
                            : body;
                        await _notifications.NotifyAsync(NotificationEvents.JobCancelled, job.MatchedTradieId, title, tradieBody, data);
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Transition policy notification failed for job {JobId} -> {Status}.", job.Id, newStatus);
        }
    }
}

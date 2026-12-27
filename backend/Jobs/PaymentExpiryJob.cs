using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FixoApi.Jobs;

/// <summary>
/// v1 (P4-06): expires a job whose manual payment was never verified — the
/// homeowner's window elapsed, so the job drops out of the tradie's pipeline.
///
/// v2 (P12-12): work is DONE at this point, so expiring/cancelling is wrong.
/// The job instead becomes OVERDUE: the homeowner is reminded, and if the
/// window still lapses the account is flagged (OverduePayment — blocks posting
/// new jobs) and staff are notified for follow-up. The job itself stays in
/// AwaitingPayment so the payment can still land any time.
/// </summary>
public class PaymentExpiryJob
{
    /// <summary>Actor recorded on automated transitions, same as offer timeouts.</summary>
    internal const string SystemUserId = "system";

    private readonly FixoDbContext _context;
    private readonly IJobStatusService _jobStatus;
    private readonly INotificationService _notifications;
    private readonly IBackgroundJobClient _hangfire;
    private readonly ILogger<PaymentExpiryJob> _logger;
    private readonly PaymentOptions _options;

    public PaymentExpiryJob(
        FixoDbContext context,
        IJobStatusService jobStatus,
        INotificationService notifications,
        IBackgroundJobClient hangfire,
        ILogger<PaymentExpiryJob> logger,
        IOptions<PaymentOptions>? options = null)
    {
        _context       = context;
        _jobStatus     = jobStatus;
        _notifications = notifications;
        _hangfire      = hangfire;
        _logger        = logger;
        _options       = options?.Value ?? new PaymentOptions();
    }

    /// <summary>
    /// Called by Hangfire at the payment deadline. Side effects must fire exactly
    /// once, so retries are disabled — a re-run is a no-op by construction.
    /// </summary>
    [AutomaticRetry(Attempts = 3, OnlyOn = new[] { typeof(DbUpdateConcurrencyException) })]
    public async Task ExecuteAsync(int jobId)
    {
        var job = await _context.Jobs.FirstOrDefaultAsync(j => j.Id == jobId);
        if (job is null)
        {
            _logger.LogWarning("PaymentExpiryJob: job {JobId} not found — skipping.", jobId);
            return;
        }

        if (job.Status is not (JobStatus.AwaitingPayment or JobStatus.PaymentReview))
        {
            _logger.LogInformation(
                "PaymentExpiryJob: job {JobId} is {Status} — nothing to expire.", jobId, job.Status);
            return;
        }

        var payment = await _context.Payments.FirstOrDefaultAsync(p => p.JobId == jobId);
        if (payment?.Status == PaymentStatus.Verified)
        {
            _logger.LogInformation("PaymentExpiryJob: payment {PaymentId} verified — skipping.", payment.Id);
            return;
        }

        // The window was re-baselined (staff rejected the receipt) — come back later.
        if (job.PaymentDueAtUtc is { } dueAt && DateTime.UtcNow < dueAt)
        {
            _logger.LogInformation(
                "PaymentExpiryJob: deadline for job {JobId} moved to {DueAtUtc} — rescheduling.", jobId, dueAt);
            _hangfire.Schedule<PaymentExpiryJob>(j => j.ExecuteAsync(jobId), dueAt);
            return;
        }

        // P13 (R3.9): a receipt waiting on the tradie is not the homeowner being late.
        if (job.PaymentMode == PaymentMode.Direct && job.Status == JobStatus.PaymentReview)
        {
            _logger.LogInformation("PaymentExpiryJob: Direct job {JobId} has a receipt awaiting the tradie — not overdue.", jobId);
            return;
        }

        // ── v2 (P12-12): work is done — no cancelling. Chase the payment. ─────
        if (job.FlowVersion >= 2)
        {
            await HandleOverdueAsync(job, payment);
            return;
        }

        // ── v1 legacy: expire the job as before (P4-06) ──────────────────────
        if (payment is not null && payment.Status != PaymentStatus.Expired)
        {
            payment.Status       = PaymentStatus.Expired;
            payment.UpdatedAtUtc = DateTime.UtcNow;
            // Saved by the transition below (BE-14).
        }

        _logger.LogInformation(
            "PaymentExpiryJob: job {JobId} expired — payment window elapsed without verification.", jobId);

        // AwaitingPayment|PaymentReview → Expired. IJobStatusService writes the
        // history row and broadcasts over SignalR, so both clients see the job drop
        // out of the tradie's active pipeline — that is what frees the tradie.
        await _jobStatus.TransitionAsync(
            jobId, JobStatus.Expired, SystemUserId, UserRole.Staff,
            ReasonCode.no_payment, "Payment window elapsed without verification.");

        await NotifyAsync(job, "Job expired", $"{job.Title} expired — payment was not completed.");
    }

    /// <summary>
    /// v2 overdue policy (P12-12): flag the homeowner (OverduePayment — blocks
    /// posting/requesting new jobs), notify staff for follow-up, and tell both
    /// parties. The job stays in AwaitingPayment — payment can still land.
    /// </summary>
    private async Task HandleOverdueAsync(Job job, Payment? payment)
    {
        _logger.LogInformation(
            "PaymentExpiryJob: job {JobId} is overdue (flow v{Flow}) — flagging homeowner, job stays payable.",
            job.Id, job.FlowVersion);

        if (payment is not null && payment.Status != PaymentStatus.Expired)
        {
            payment.Status       = PaymentStatus.Expired;
            payment.UpdatedAtUtc = DateTime.UtcNow;
        }

        // P12-12: raise the OverduePayment flag. Unlike the strike-based flags,
        // ONE overdue payment is enough to block posting — the flag is created
        // with ThresholdHit=true immediately and stays until staff clear it
        // after the payment is verified.
        var existingFlag = await _context.AccountFlags.FirstOrDefaultAsync(f =>
            f.UserId == job.HomeownerId
            && f.Type == AccountFlagType.OverduePayment
            && !f.Resolved);
        if (existingFlag is null)
        {
            _context.AccountFlags.Add(new AccountFlag
            {
                UserId = job.HomeownerId,
                Type = AccountFlagType.OverduePayment,
                Counter = 1,
                ThresholdHit = true,
                CreatedBy = SystemUserId,
                Note = $"Payment for job {job.Id} overdue past the {job.PaymentDueAtUtc:u} window.",
                CreatedAtUtc = DateTime.UtcNow,
            });
        }
        else
        {
            existingFlag.Counter++;
            existingFlag.ThresholdHit = true;
            existingFlag.Note = string.IsNullOrEmpty(existingFlag.Note)
                ? $"Payment for job {job.Id} overdue."
                : $"{existingFlag.Note}\nPayment for job {job.Id} overdue.";
        }

        job.UpdatedAtUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        ScheduleReminders(job);

        // P13 (R3.9): in Direct mode the tradie, who can escalate, is told instead of staff.
        if (job.PaymentMode == PaymentMode.Direct)
        {
            await NotifyDirectOverdueAsync(job);
            return;
        }

        // Notify both sides.
        await NotifyAsync(job, "Payment overdue",
            $"\"{job.Title}\" — the payment window has passed. Upload your receipt now to avoid restrictions on your account.");

        var overdueAmount = payment?.Amount ?? job.FinalAmount ?? 0m;
        var currency = payment?.Currency ?? "NZD";
        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.PaymentOverdueStaff,
            EntityKey: $"job:{job.Id}",
            Heading: $"Payment overdue — job #{job.Id}",
            Body: $"Payment for \"{job.Title}\" (#{job.Id}) is overdue past its payment window; homeowner account has been flagged.",
            Rows:
            [
                new EmailSummaryRow("Job", $"{job.Title} (#{job.Id})"),
                new EmailSummaryRow("Amount", Money.Format(overdueAmount, currency), Emphasize: true),
            ],
            AdminPath: "/payments"));

        _logger.LogInformation(
            "PaymentExpiryJob: overdue payment for job {JobId} — staff notified (amount={Amount}).",
            job.Id, overdueAmount);
    }

    private void ScheduleReminders(Job job)
    {
        if (job.PaymentDueAtUtc is not { } dueAt) return;

        var jobId = job.Id;
        foreach (var hours in new[] { _options.FirstReminderHours, _options.SecondReminderHours }.Where(h => h > 0).Distinct())
        {
            try
            {
                _hangfire.Schedule<PaymentReminderJob>(j => j.ExecuteAsync(jobId, dueAt, hours), dueAt.AddHours(hours));
            }
            catch (Exception ex)
            {
                // The overdue notices below must still go out.
                _logger.LogError(ex, "Could not schedule a payment reminder for job {JobId}.", jobId);
            }
        }
    }

    /// <summary>
    /// P13 (R3.9): the homeowner has not paid within the window. Staff are not queued (SPECS §15 P13-D8);
    /// the tradie hears about it and can escalate to a dispute from the job.
    /// </summary>
    private async Task NotifyDirectOverdueAsync(Job job)
    {
        var data = new Dictionary<string, string> { ["jobId"] = job.Id.ToString() };
        if (!string.IsNullOrEmpty(job.HomeownerId))
            await _notifications.NotifyAsync(NotificationEvents.DirectPaymentOverdue, job.HomeownerId,
                "Payment overdue",
                $"\"{job.Title}\" — the payment window has passed. Pay your tradie and upload the receipt to avoid restrictions on your account.",
                data);
        if (!string.IsNullOrEmpty(job.MatchedTradieId))
            await _notifications.NotifyAsync(NotificationEvents.DirectPaymentOverdue, job.MatchedTradieId,
                "Homeowner payment overdue",
                $"The homeowner has not paid for \"{job.Title}\" within the window. If you cannot resolve it, escalate to staff from the job.",
                data);
    }

    /// <summary>Tell both parties. Best effort — never throws.</summary>
    private async Task NotifyAsync(Job job, string title, string body)
    {
        var recipients = new[] { job.HomeownerId, job.MatchedTradieId }
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct()
            .ToList();

        foreach (var userId in recipients)
        {
            await _notifications.SendPushToUserAsync(userId, title, body,
                new Dictionary<string, string> { ["jobId"] = job.Id.ToString() });
        }
    }
}

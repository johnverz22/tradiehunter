using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Hubs;
using FixoApi.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Services;

/// <inheritdoc cref="IDirectPaymentService"/>
public class DirectPaymentService : IDirectPaymentService
{
    internal const string SystemUserId = "system";
    private static readonly TimeSpan ReceiptSasLifetime = TimeSpan.FromMinutes(15);

    private readonly FixoDbContext _db;
    private readonly IJobStatusService _jobStatus;
    private readonly IBlobStorageService _blob;
    private readonly INotificationService _notifications;
    private readonly IPaymentSettings _settings;
    private readonly IDisputeService _disputes;
    private readonly IAuditLogService _audit;
    private readonly IAccountFlagService _flags;
    private readonly IHubContext<JobHub> _jobHub;
    private readonly IOptions<PaymentOptions> _paymentOptions;
    private readonly IOptions<LocaleOptions> _locale;
    private readonly ILogger<DirectPaymentService> _logger;

    public DirectPaymentService(
        FixoDbContext db,
        IJobStatusService jobStatus,
        IBlobStorageService blob,
        INotificationService notifications,
        IPaymentSettings settings,
        IDisputeService disputes,
        IAuditLogService audit,
        IAccountFlagService flags,
        IHubContext<JobHub> jobHub,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<LocaleOptions> locale,
        ILogger<DirectPaymentService> logger)
    {
        _db = db;
        _jobStatus = jobStatus;
        _blob = blob;
        _notifications = notifications;
        _settings = settings;
        _disputes = disputes;
        _audit = audit;
        _flags = flags;
        _jobHub = jobHub;
        _paymentOptions = paymentOptions;
        _locale = locale;
        _logger = logger;
    }

    private string ReceiptsContainer => _paymentOptions.Value.PaymentsContainer;

    // ── Read ─────────────────────────────────────────────────────────────────

    public async Task<DirectPaymentSummaryDto> GetSummaryAsync(int jobId, string userId, CancellationToken ct = default)
    {
        var job = await LoadPartyJobAsync(jobId, userId, ct);
        RequireDirect(job);
        return await BuildSummaryAsync(job, userId, ct);
    }

    // ── Homeowner: submit ────────────────────────────────────────────────────

    public async Task<DirectPaymentSummaryDto> SubmitReceiptAsync(
        int jobId, string homeownerUserId, decimal amount, ReceiptUpload receipt, CancellationToken ct = default)
    {
        var job = await LoadPartyJobAsync(jobId, homeownerUserId, ct);
        if (job.HomeownerId != homeownerUserId)
            throw new UnauthorizedAccessException("Only the homeowner can submit a receipt.");
        RequireDirect(job);

        if (job.Status is not (JobStatus.AwaitingPayment or JobStatus.PaymentReview))
            throw new BusinessRuleException("job_not_awaiting_payment",
                $"Job {jobId} is '{job.Status}' — a receipt can only be submitted while payment is due.");

        var amountDue = DirectJobFees.AmountDue(job)
            ?? throw new BusinessRuleException("amount_due_unavailable", "The amount due is not set for this job yet.");

        if (amount <= 0m || amount != Math.Round(amount, 2))
            throw new BusinessRuleException("invalid_amount", "Enter the amount you sent, in dollars and cents.");

        var receipts = await _db.DirectPaymentReceipts.Where(r => r.JobId == jobId).ToListAsync(ct);
        if (DirectReceiptRules.WouldOverpay(amountDue, receipts, amount))
            throw new BusinessRuleException("overpayment",
                $"That would be more than is owed. The most you can submit now is {Format(DirectReceiptRules.Remaining(amountDue, receipts))}.");

        // Buffer once: the same bytes feed the duplicate check and the upload.
        byte[] bytes;
        await using (var buffer = new MemoryStream())
        {
            await receipt.Content.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var hash = Convert.ToHexString(SHA256.HashData(bytes));

        // Same rule as job payments (P4-03): one bank screenshot backs exactly one receipt, across every receipt table.
        var duplicate = await _db.DirectPaymentReceipts.AnyAsync(r => r.ReceiptHash == hash, ct)
                        || await _db.Payments.AnyAsync(p => p.ReceiptHash == hash, ct)
                        || await _db.FeeStatementReceipts.AnyAsync(r => r.ReceiptHash == hash, ct);
        if (duplicate)
            throw new BusinessRuleException("duplicate_receipt", ReceiptMessages.Duplicate);

        ValidatedUpload validated;
        try
        {
            validated = FileUploadValidator.ValidateBytes(bytes, receipt.FileName, allowPdf: true);
        }
        catch (ArgumentException ex)
        {
            throw new BusinessRuleException("invalid_file", ex.Message);
        }

        var key = $"direct-payments/{jobId}/{Guid.NewGuid()}{validated.Extension}";
        using (var content = new MemoryStream(validated.Bytes, writable: false))
        {
            await _blob.UploadAsync(content, key, validated.ContentType, ReceiptsContainer);
        }

        var row = new DirectPaymentReceipt
        {
            JobId = jobId,
            HomeownerId = homeownerUserId,
            Amount = amount,
            ReceiptFileKey = key,
            ReceiptHash = hash,
            Status = DirectReceiptStatus.Submitted,
            SubmittedAtUtc = DateTime.UtcNow,
        };
        _db.DirectPaymentReceipts.Add(row);
        // Writing the job too makes two simultaneous submissions conflict, so they cannot overpay.
        job.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException dbEx) when (dbEx is not DbUpdateConcurrencyException)
        {
            // Lost a race on the unique hash index. Drop the orphaned blob and report it as a duplicate.
            _db.Entry(row).State = EntityState.Detached;
            try { await _blob.DeleteAsync(key, ReceiptsContainer); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not delete orphaned receipt blob {Key}", key); }
            throw new BusinessRuleException("duplicate_receipt", ReceiptMessages.Duplicate);
        }

        _logger.LogInformation(
            "Direct receipt {ReceiptId} ({Amount}) submitted for job {JobId} by {UserId}.",
            row.Id, amount, jobId, homeownerUserId);

        // A second part payment can arrive while the first is still waiting; the job is already in review then.
        if (job.Status == JobStatus.AwaitingPayment)
            await _jobStatus.TransitionAsync(jobId, JobStatus.PaymentReview, homeownerUserId, UserRole.Homeowner,
                note: $"Direct payment receipt submitted ({Format(amount)}).");

        await NotifyAsync(NotificationEvents.DirectReceiptSubmitted, job.MatchedTradieId,
            "Payment receipt to confirm",
            $"The homeowner uploaded a receipt for {Format(amount)} on \"{job.Title}\". " +
            $"Confirm it once the money has arrived. Look for reference {_paymentOptions.Value.BuildReference(jobId)} on your bank statement.",
            job, row, ct);
        await BroadcastAsync(job.Id, row, ct);

        job = await ReloadAsync(jobId, ct);
        return await BuildSummaryAsync(job, homeownerUserId, ct);
    }

    // ── Tradie: confirm / reject ─────────────────────────────────────────────

    public async Task<DirectPaymentSummaryDto> ConfirmReceiptAsync(
        int jobId, int receiptId, string tradieUserId, CancellationToken ct = default)
    {
        var (job, row) = await LoadForReviewAsync(jobId, receiptId, tradieUserId, ct);

        var now = DateTime.UtcNow;
        row.Status = DirectReceiptStatus.Confirmed;
        row.RejectReason = null;
        row.ReviewedAtUtc = now;
        row.ReviewedByTradieId = tradieUserId;

        await ApplyJobEffectAsync(job, tradieUserId, UserRole.Tradie, "Direct payment confirmed.", ct);

        await NotifyAsync(NotificationEvents.DirectReceiptConfirmed, job.HomeownerId,
            "Payment confirmed",
            $"Your tradie confirmed your payment of {Format(row.Amount)} for \"{job.Title}\".",
            job, row, ct);
        await BroadcastAsync(job.Id, row, ct);

        job = await ReloadAsync(jobId, ct);
        return await BuildSummaryAsync(job, tradieUserId, ct);
    }

    public async Task<DirectPaymentSummaryDto> RejectReceiptAsync(
        int jobId, int receiptId, string tradieUserId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("reason_required", "A reason is required when rejecting a receipt.");

        var (job, row) = await LoadForReviewAsync(jobId, receiptId, tradieUserId, ct);

        row.Status = DirectReceiptStatus.Rejected;
        row.RejectReason = reason.Trim();
        row.ReviewedAtUtc = DateTime.UtcNow;
        row.ReviewedByTradieId = tradieUserId;

        await ApplyJobEffectAsync(job, tradieUserId, UserRole.Tradie, $"Direct payment receipt rejected: {row.RejectReason}", ct);

        await NotifyAsync(NotificationEvents.DirectReceiptRejected, job.HomeownerId,
            "Receipt rejected",
            $"Your tradie rejected the receipt for \"{job.Title}\": {row.RejectReason}. You can upload a new one or escalate to staff.",
            job, row, ct);
        await BroadcastAsync(job.Id, row, ct);

        job = await ReloadAsync(jobId, ct);
        return await BuildSummaryAsync(job, tradieUserId, ct);
    }

    // ── System: auto-confirm (R3.7) ──────────────────────────────────────────

    public async Task<int> AutoConfirmDueAsync(CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var cutoff = DateTime.UtcNow.AddHours(-Math.Max(1, settings.AutoConfirmHours));

        var dueIds = await _db.DirectPaymentReceipts
            .Where(r => r.Status == DirectReceiptStatus.Submitted
                        && r.SubmittedAtUtc <= cutoff
                        && r.Job.PaymentMode == PaymentMode.Direct
                        && r.Job.Status == JobStatus.PaymentReview)
            .OrderBy(r => r.SubmittedAtUtc)
            .Select(r => r.Id)
            .ToListAsync(ct);

        var confirmed = 0;
        foreach (var id in dueIds)
        {
            try
            {
                if (await AutoConfirmOneAsync(id, cutoff, ct)) confirmed++;
            }
            catch (Exception ex)
            {
                // One bad receipt must not stop the rest; the next run retries it.
                _logger.LogError(ex, "Auto-confirm failed for direct receipt {ReceiptId}.", id);
                _db.ChangeTracker.Clear();
            }
        }
        return confirmed;
    }

    private async Task<bool> AutoConfirmOneAsync(int receiptId, DateTime cutoff, CancellationToken ct)
    {
        // Re-read: the tradie may have confirmed or rejected, or a dispute may have opened, since the list was built.
        var row = await _db.DirectPaymentReceipts.Include(r => r.Job).ThenInclude(j => j.Homeowner)
            .Include(r => r.Job).ThenInclude(j => j.MatchedTradie)
            .FirstOrDefaultAsync(r => r.Id == receiptId, ct);
        if (row is null || row.Status != DirectReceiptStatus.Submitted || row.SubmittedAtUtc > cutoff) return false;

        var job = row.Job;
        if (job.PaymentMode != PaymentMode.Direct || job.Status != JobStatus.PaymentReview) return false;
        if (await HasOpenDisputeAsync(job.Id, ct)) return false;

        var receipts = await _db.DirectPaymentReceipts.Where(r => r.JobId == job.Id).ToListAsync(ct);
        if (!DirectReceiptRules.AutoConfirmable(receipts).Contains(row.Id))
        {
            await AlertStaffAboveCapAsync(job, row, ct);
            return false;
        }

        row.Status = DirectReceiptStatus.Confirmed;
        row.AutoConfirmed = true;
        row.ReviewedAtUtc = DateTime.UtcNow;

        // The system acts as Staff, like the other scheduled jobs.
        await ApplyJobEffectAsync(job, SystemUserId, UserRole.Staff,
            "Direct payment auto-confirmed: the tradie did not respond in time.", ct);

        _logger.LogInformation("Direct receipt {ReceiptId} on job {JobId} auto-confirmed.", row.Id, job.Id);

        var body = $"The receipt for {Format(row.Amount)} on \"{job.Title}\" was confirmed automatically because it was not reviewed in time.";
        await NotifyAsync(NotificationEvents.DirectReceiptAutoConfirmed, job.HomeownerId, "Payment auto-confirmed", body, job, row, ct);
        await NotifyAsync(NotificationEvents.DirectReceiptAutoConfirmed, job.MatchedTradieId, "Payment auto-confirmed",
            body + " If the money did not arrive, open a dispute.", job, row, ct);
        await BroadcastAsync(job.Id, row, ct);
        return true;
    }

    /// <summary>
    /// BE-21: a receipt above the cap waits for the tradie however long that takes, so staff are
    /// told once when the window has passed.
    /// </summary>
    private async Task AlertStaffAboveCapAsync(Job job, DirectPaymentReceipt row, CancellationToken ct)
    {
        // The stored alert is the "already told" marker; the in-memory dedup window is not enough.
        var entityId = row.Id.ToString();
        if (await _db.StaffNotifications.AnyAsync(n =>
                n.Type == NotificationEvents.DirectReceiptAboveCapStaff && n.EntityId == entityId, ct))
            return;

        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.DirectReceiptAboveCapStaff,
            EntityKey: $"directreceipt:{row.Id}",
            Heading: $"Direct receipt needs the tradie — job #{job.Id}",
            Body: $"The receipt for {Format(row.Amount)} on \"{job.Title}\" (#{job.Id}) has not been reviewed. " +
                  $"It is over the {Format(DirectReceiptRules.AutoConfirmCap)} auto-confirm limit for a job, so it will not confirm itself. " +
                  "Follow up with the tradie.",
            AdminPath: $"/jobs/{job.Id}"), ct);
    }

    // ── Escalate (R3.8) ──────────────────────────────────────────────────────

    public async Task<DirectPaymentSummaryDto> EscalateAsync(
        int jobId, string userId, string? note, CancellationToken ct = default)
    {
        var job = await LoadPartyJobAsync(jobId, userId, ct);
        RequireDirect(job);

        if (job.Status is not (JobStatus.AwaitingPayment or JobStatus.PaymentReview))
            throw new BusinessRuleException("job_not_awaiting_payment",
                $"Job {jobId} is '{job.Status}' — payment can only be escalated while it is due.");

        if (await _db.Disputes.AnyAsync(d => d.JobId == jobId, ct))
            throw new BusinessRuleException("dispute_already_open", "A dispute is already open for this job.");

        var receipts = await _db.DirectPaymentReceipts.Where(r => r.JobId == jobId)
            .OrderBy(r => r.SubmittedAtUtc).ToListAsync(ct);
        var reason = string.IsNullOrWhiteSpace(note)
            ? "Direct payment: the homeowner and tradie could not agree on the payment."
            : $"Direct payment: {note.Trim()}";

        var dispute = await _disputes.OpenDisputeAsync(jobId, userId,
            new CreateDisputeRequest { JobId = jobId, Reason = reason });

        // The receipt images stay in the payments container for staff; the evidence row lists them.
        await _disputes.AddEvidenceTextAsync(dispute.Id, userId, new AddEvidenceTextRequest
        {
            TextContent = DescribeReceipts(job, receipts),
        });

        await _audit.LogAsync(userId, "direct_payment.escalate", "Job", jobId.ToString(),
            null, new { JobId = jobId, DisputeId = dispute.Id, ReceiptCount = receipts.Count }, ct: ct);

        job = await ReloadAsync(jobId, ct);
        return await BuildSummaryAsync(job, userId, ct);
    }

    private string DescribeReceipts(Job job, IReadOnlyList<DirectPaymentReceipt> receipts)
    {
        var lines = new List<string>
        {
            $"Direct payment for job #{job.Id}. Amount due {Format(DirectJobFees.AmountDue(job) ?? 0m)}.",
        };
        if (receipts.Count == 0) lines.Add("No receipts have been submitted.");
        foreach (var r in receipts)
        {
            var line = $"Receipt #{r.Id}: {Format(r.Amount)}, {r.Status}, submitted {r.SubmittedAtUtc:u}";
            if (r.AutoConfirmed) line += ", auto-confirmed";
            if (!string.IsNullOrWhiteSpace(r.RejectReason)) line += $", rejected because: {r.RejectReason}";
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    // ── Staff: resolve a disputed payment ────────────────────────────────────

    public async Task ApplyStaffDecisionAsync(
        int jobId, DirectDisputeDecision decision, string staffUserId, string? note, CancellationToken ct = default)
    {
        var job = await _db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");
        if (!DirectReceiptRules.NeedsStaffDecision(job.PaymentMode, job.Status))
            throw new BusinessRuleException("payment_decision_not_applicable",
                "This job is not waiting on a direct payment.");

        var receipts = await _db.DirectPaymentReceipts.Where(r => r.JobId == jobId).ToListAsync(ct);
        var pending = receipts.Where(r => r.Status == DirectReceiptStatus.Submitted).ToList();
        note = note?.Trim();
        var hasNote = !string.IsNullOrEmpty(note);

        if (decision == DirectDisputeDecision.NotPaid && !hasNote)
            throw new BusinessRuleException("reason_required", "Add a note saying why the payment is not accepted.");
        if (decision == DirectDisputeDecision.Paid && !hasNote)
        {
            var covered = DirectReceiptRules.ConfirmedTotal(receipts) + DirectReceiptRules.SubmittedTotal(receipts);
            if (covered < (DirectJobFees.AmountDue(job) ?? 0m))
                throw new BusinessRuleException("reason_required",
                    "The receipts total less than the amount due. Add a note saying why the job counts as paid.");
        }

        // The receipt changes are saved by the transition, in the same SaveChanges as the status.
        var now = DateTime.UtcNow;
        foreach (var r in pending)
        {
            r.ReviewedAtUtc = now;
            if (decision == DirectDisputeDecision.Paid)
            {
                r.Status = DirectReceiptStatus.Confirmed;
                continue;
            }
            r.Status = DirectReceiptStatus.Rejected;
            var reason = hasNote ? note! : "Staff closed the job unpaid.";
            r.RejectReason = reason.Length > 500 ? reason[..500] : reason;
        }

        var history = $"[Admin dispute resolution] {decision}" + (hasNote ? $": {note}" : string.Empty);
        JobStatus? target = decision switch
        {
            DirectDisputeDecision.Paid => JobStatus.Completed,
            DirectDisputeDecision.CloseUnpaid => JobStatus.Cancelled,
            _ => job.Status == JobStatus.PaymentReview ? JobStatus.AwaitingPayment : null,
        };

        if (target is { } to)
            await _jobStatus.TransitionAsync(jobId, to, staffUserId, UserRole.Staff, note: history);
        else
            await _db.SaveChangesAsync(ct);

        if (decision != DirectDisputeDecision.NotPaid)
            await _flags.ResolveOverdueFlagAsync(job.HomeownerId, staffUserId,
                $"Direct payment dispute on job {jobId} resolved.");

        foreach (var r in pending) await BroadcastAsync(jobId, r, ct);
    }

    public async Task<List<DirectReceiptDto>> ListReceiptsForStaffAsync(int jobId, CancellationToken ct = default)
    {
        var job = await _db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");
        RequireDirect(job);
        // Not the homeowner, so the pay-to details stay out.
        return (await BuildSummaryAsync(job, "staff", ct)).Receipts;
    }

    // ── Shared pieces ────────────────────────────────────────────────────────

    /// <summary>
    /// Moves the job after a review, from the receipts as they now stand, and saves the caller's receipt
    /// change with it. The tracked receipt already carries its new status, so the totals include it.
    /// </summary>
    private async Task ApplyJobEffectAsync(Job job, string actorId, UserRole actorRole, string note, CancellationToken ct)
    {
        var amountDue = DirectJobFees.AmountDue(job) ?? 0m;
        var receipts = await _db.DirectPaymentReceipts.Where(r => r.JobId == job.Id).ToListAsync(ct);
        // BE-14: every review writes the job, so two reviews of the same job cannot both pass.
        job.UpdatedAtUtc = DateTime.UtcNow;

        switch (DirectReceiptRules.EffectOfReview(amountDue, receipts))
        {
            case DirectReceiptRules.JobEffect.Complete:
                await _jobStatus.TransitionAsync(job.Id, JobStatus.Completed, actorId, actorRole, note: note);
                // Paid in full: lift an OverduePayment flag raised while this was late (as job payments do).
                await _flags.ResolveOverdueFlagAsync(job.HomeownerId, actorId,
                    $"Direct payment for job {job.Id} confirmed.");
                break;
            case DirectReceiptRules.JobEffect.ReopenPayment:
                await _jobStatus.TransitionAsync(job.Id, JobStatus.AwaitingPayment, actorId, actorRole, note: note);
                break;
            default:
                await _db.SaveChangesAsync(ct);
                break;
        }
    }

    private async Task<Job> LoadPartyJobAsync(int jobId, string userId, CancellationToken ct)
    {
        var job = await _db.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        // Same not-found as a missing job, so the endpoint never leaks that a job exists.
        if (job.HomeownerId != userId && job.MatchedTradieId != userId)
            throw new KeyNotFoundException($"Job {jobId} not found.");
        return job;
    }

    private async Task<Job> ReloadAsync(int jobId, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        return await _db.Jobs.Include(j => j.Homeowner).Include(j => j.MatchedTradie)
            .FirstAsync(j => j.Id == jobId, ct);
    }

    private async Task<(Job Job, DirectPaymentReceipt Row)> LoadForReviewAsync(
        int jobId, int receiptId, string tradieUserId, CancellationToken ct)
    {
        var job = await LoadPartyJobAsync(jobId, tradieUserId, ct);
        if (job.MatchedTradieId != tradieUserId)
            throw new UnauthorizedAccessException("Only the assigned tradie can confirm or reject a receipt.");
        RequireDirect(job);

        var row = await _db.DirectPaymentReceipts.FirstOrDefaultAsync(r => r.Id == receiptId && r.JobId == jobId, ct)
            ?? throw new KeyNotFoundException($"Receipt {receiptId} not found.");
        if (row.Status != DirectReceiptStatus.Submitted)
            throw new BusinessRuleException("receipt_not_submitted",
                $"Receipt {receiptId} is '{row.Status}' — only a submitted receipt can be reviewed.");
        if (job.Status != JobStatus.PaymentReview)
            throw new BusinessRuleException("job_not_in_payment_review",
                $"Job {jobId} is '{job.Status}' — it is not waiting on a receipt review.");
        return (job, row);
    }

    private static void RequireDirect(Job job)
    {
        if (job.PaymentMode != PaymentMode.Direct)
            throw new BusinessRuleException("payment_mode_mismatch",
                "This job is paid through the platform, not directly to the tradie.");
    }

    private Task<bool> HasOpenDisputeAsync(int jobId, CancellationToken ct) =>
        _db.Disputes.AnyAsync(d => d.JobId == jobId && d.Status != DisputeStatus.Resolved, ct);

    private string Format(decimal amount) => FixoApi.Email.Money.Format(amount, _locale.Value.DefaultCurrency);

    private async Task<DirectPaymentSummaryDto> BuildSummaryAsync(Job job, string viewerId, CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);
        var receipts = await _db.DirectPaymentReceipts.AsNoTracking()
            .Where(r => r.JobId == job.Id).OrderBy(r => r.SubmittedAtUtc).ToListAsync(ct);
        var amountDue = DirectJobFees.AmountDue(job) ?? 0m;
        var rejections = receipts.Count(r => r.Status == DirectReceiptStatus.Rejected);
        var disputeOpen = await HasOpenDisputeAsync(job.Id, ct);
        var isHomeowner = job.HomeownerId == viewerId;
        var payable = job.Status is JobStatus.AwaitingPayment or JobStatus.PaymentReview;
        var remaining = DirectReceiptRules.Remaining(amountDue, receipts);
        var autoConfirmable = DirectReceiptRules.AutoConfirmable(receipts);
        var reference = _paymentOptions.Value.BuildReference(job.Id);

        var dto = new DirectPaymentSummaryDto
        {
            JobId = job.Id,
            JobStatus = job.Status.ToString(),
            Currency = _locale.Value.DefaultCurrency,
            AmountDue = amountDue,
            FinalAmount = job.FinalAmount ?? 0m,
            HomeownerFee = job.FeeHomeownerAmount ?? 0m,
            FeeWaived = job.FeeWaived,
            ConfirmedTotal = DirectReceiptRules.ConfirmedTotal(receipts),
            SubmittedTotal = DirectReceiptRules.SubmittedTotal(receipts),
            RemainingToSubmit = remaining,
            RejectionCount = rejections,
            CanSubmitReceipt = isHomeowner && payable && remaining > 0m,
            CanEscalate = payable && !await _db.Disputes.AnyAsync(d => d.JobId == job.Id, ct),
            SuggestEscalation = rejections >= DirectReceiptRules.SuggestEscalationAfterRejections,
            DisputeOpen = disputeOpen,
            Reference = reference,
        };

        foreach (var r in receipts)
        {
            string? url = null;
            try
            {
                url = (await _blob.GetReadSasUriAsync(r.ReceiptFileKey, ReceiptsContainer, ReceiptSasLifetime)).ToString();
            }
            catch (Exception ex)
            {
                // A missing blob must not hide the rest of the payment.
                _logger.LogError(ex, "Could not issue SAS for direct receipt {ReceiptId}", r.Id);
            }

            dto.Receipts.Add(new DirectReceiptDto
            {
                Id = r.Id,
                JobId = r.JobId,
                Amount = r.Amount,
                Status = r.Status.ToString(),
                RejectReason = r.RejectReason,
                AutoConfirmed = r.AutoConfirmed,
                SubmittedAtUtc = r.SubmittedAtUtc,
                ReviewedAtUtc = r.ReviewedAtUtc,
                AutoConfirmAtUtc = autoConfirmable.Contains(r.Id)
                    ? DirectReceiptRules.AutoConfirmAt(r.SubmittedAtUtc, settings.AutoConfirmHours)
                    : null,
                ReceiptUrl = url,
            });
        }

        // The tradie's bank details go to the job's homeowner only, and only while money is still owed.
        if (isHomeowner && payable && remaining > 0m && job.MatchedTradieId != null)
        {
            var bank = await _db.TradieProfiles.AsNoTracking()
                .Where(p => p.UserId == job.MatchedTradieId)
                .Select(p => new { p.BankAccountName, p.BankAccountNumber })
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(bank?.BankAccountName) && !string.IsNullOrWhiteSpace(bank.BankAccountNumber))
            {
                dto.PayTo = new DirectPayToDto
                {
                    AccountName = bank.BankAccountName!,
                    AccountNumber = bank.BankAccountNumber!,
                    Reference = reference,
                };
            }
        }

        return dto;
    }

    private async Task NotifyAsync(
        string eventKey, string? userId, string title, string body, Job job, DirectPaymentReceipt row, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(userId)) return;
        await _notifications.NotifyAsync(eventKey, userId, title, body,
            new Dictionary<string, string>
            {
                ["jobId"] = job.Id.ToString(),
                ["receiptId"] = row.Id.ToString(),
            }, ct: ct);
    }

    private async Task BroadcastAsync(int jobId, DirectPaymentReceipt row, CancellationToken ct)
    {
        try
        {
            await _jobHub.Clients.Group(JobHub.GroupName(jobId)).SendAsync("DirectReceiptChanged", new
            {
                JobId = jobId,
                ReceiptId = row.Id,
                Status = row.Status.ToString(),
                row.AutoConfirmed,
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR broadcast failed for direct receipt {ReceiptId}.", row.Id);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FixoApi.Services.Payout;

public class PayoutService : IPayoutService
{
    private readonly FixoDbContext _context;
    private readonly PayoutOptions _options;
    private readonly LocaleOptions _locale;
    private readonly INotificationService _notifications;
    private readonly ILogger<PayoutService> _logger;

    public PayoutService(
        FixoDbContext context,
        IOptions<PayoutOptions> options,
        IOptions<LocaleOptions> locale,
        INotificationService notifications,
        ILogger<PayoutService> logger)
    {
        _context = context;
        _options = options.Value;
        _locale = locale.Value;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task CreatePayoutAsync(Job job)
    {
        if (job.MatchedTradieId == null)
            throw new InvalidOperationException("Job has no matched tradie.");

        var profile = await _context.TradieProfiles
            .FirstOrDefaultAsync(p => p.UserId == job.MatchedTradieId);

        if (profile == null)
            throw new InvalidOperationException("Tradie profile not found.");

        // v1.7 (P12-13): gross = FinalAmount (labour + approved adjustments) —
        // what the homeowner actually pays. Legacy jobs without a FinalAmount
        // fall back to the stored estimate.
        var grossAmount = job.FinalAmount
            ?? job.EstimatedTotal
            ?? 0m;

        // D5: the commission base is configurable — LabourOnly (default) keeps
        // pass-through materials out of the commission calculation.
        var labourBase = job.LabourAmount ?? grossAmount;
        var commissionPercent = _options.CommissionPercent;
        var commissionAmount = JobMoney.ComputeCommission(
            grossAmount, labourBase, commissionPercent, _options.CommissionAppliesTo);
        var netAmount = grossAmount - commissionAmount;

        var payout = new TradiePayout
        {
            TradieId = job.MatchedTradieId,
            JobId = job.Id,
            GrossAmount = grossAmount,
            CommissionPercent = commissionPercent,
            CommissionAmount = commissionAmount,
            NetAmount = netAmount,
            Status = PayoutStatus.Pending,
            BankAccountName = profile.BankAccountName,
            BankAccountNumber = profile.BankAccountNumber
        };

        if (string.IsNullOrWhiteSpace(profile.BankAccountNumber))
        {
            _logger.LogWarning("Tradie {TradieId} has no bank details. Payout for job {JobId} remains Pending.", profile.UserId, job.Id);
        }

        _context.TradiePayouts.Add(payout);
        await _context.SaveChangesAsync();

        // Include commission amounts in push per P10-04
        await SendPushToUserAsync(job.MatchedTradieId, "Job completed",
            $"You'll receive ${netAmount:F2} after the ${commissionAmount:F2} fee, in your next payout.",
            job.Id);
    }

    public async Task<PayoutBatch?> CreateBatchAsync()
    {
        var withDetails = await _context.TradiePayouts
            .Where(p => p.Status == PayoutStatus.Pending && !string.IsNullOrWhiteSpace(p.BankAccountNumber))
            .ToListAsync();

        // 13b A11: only tradies whose account name staff have checked (A7) are paid. The rest stay
        // Pending and join a later batch once verified; staff are told how many are held.
        var tradieIds = withDetails.Select(p => p.TradieId).Distinct().ToList();
        var verifiedIds = await _context.TradieProfiles
            .Where(p => p.BankAccountVerified && tradieIds.Contains(p.UserId))
            .Select(p => p.UserId)
            .ToListAsync();
        var pendingPayouts = withDetails.Where(p => verifiedIds.Contains(p.TradieId)).ToList();
        var held = withDetails.Where(p => !verifiedIds.Contains(p.TradieId)).ToList();

        if (held.Count > 0)
        {
            var heldTradies = held.Select(p => p.TradieId).Distinct().Count();
            await _notifications.SendToStaffAsync(new StaffAlert(
                EventKey: NotificationEvents.PayoutBatchReady,
                EntityKey: $"payout-held:{DateTime.UtcNow:yyyyMMdd}",
                Heading: "Payouts held: bank account not checked",
                Body: $"{held.Count} payout(s) for {heldTradies} tradie(s) were left out of the batch because the bank account name has not been checked. Open the tradie and use \"Account name matches\".",
                Rows:
                [
                    new EmailSummaryRow("Held payouts", held.Count.ToString()),
                    new EmailSummaryRow("Tradies", heldTradies.ToString()),
                    new EmailSummaryRow("Total held", Money.Format(held.Sum(p => p.NetAmount), _locale.DefaultCurrency), Emphasize: true),
                ],
                AdminPath: "/payouts",
                DedupWindow: TimeSpan.FromDays(1)));
        }

        if (!pendingPayouts.Any())
        {
            _logger.LogInformation("No pending payouts ready (bank details present and account checked). Skipping batch creation.");
            return null;
        }

        var batch = new PayoutBatch
        {
            PeriodStartUtc = DateTime.UtcNow.AddDays(-7), // Approximation
            PeriodEndUtc = DateTime.UtcNow,
            TotalAmount = pendingPayouts.Sum(p => p.NetAmount),
            PayoutCount = pendingPayouts.Count,
            Status = PayoutBatchStatus.Open
        };

        _context.PayoutBatches.Add(batch);

        foreach (var payout in pendingPayouts)
        {
            payout.PayoutBatchId = batch.Id;
            payout.Status = PayoutStatus.Scheduled;
        }

        await _context.SaveChangesAsync();

        _logger.LogInformation("Created PayoutBatch {BatchId} with {Count} payouts.", batch.Id, batch.PayoutCount);

        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.PayoutBatchReady,
            EntityKey: $"payout-batch:{batch.Id}",
            Heading: "Payout batch ready",
            Body: $"Payout batch {batch.Id} was created with {batch.PayoutCount} payout(s) ready to process.",
            Rows:
            [
                new EmailSummaryRow("Batch", batch.Id.ToString()),
                new EmailSummaryRow("Payouts", batch.PayoutCount.ToString()),
                new EmailSummaryRow("Total", Money.Format(batch.TotalAmount, _locale.DefaultCurrency), Emphasize: true),
            ],
            AdminPath: "/payouts"));

        return batch;
    }

    public async Task<bool> ProcessPayoutAsync(Guid payoutId, string transferReference, string adminId)
    {
        var payout = await _context.TradiePayouts
            .Include(p => p.PayoutBatch!).ThenInclude(b => b.Payouts)
            .FirstOrDefaultAsync(p => p.Id == payoutId);

        if (payout == null || payout.Status == PayoutStatus.Processed)
            return false;

        payout.Status = PayoutStatus.Processed;
        payout.TransferReference = transferReference;
        payout.ProcessedById = adminId;
        payout.ProcessedAtUtc = DateTime.UtcNow;

        // BE-14: the payout and its batch are saved together. The batch row is written even when
        // the batch stays open, so two "last" payouts processed at once cannot both miss completion.
        var batch = payout.PayoutBatch;
        var batchCompleted = false;
        if (batch != null)
        {
            batchCompleted = batch.Payouts.All(p => p.Status == PayoutStatus.Processed);
            if (batchCompleted)
            {
                batch.Status = PayoutBatchStatus.Completed;
                batch.CompletedAtUtc = DateTime.UtcNow;
            }
            else
            {
                _context.Entry(batch).Property(b => b.Status).IsModified = true;
            }
        }

        await _context.SaveChangesAsync();

        await SendPushToUserAsync(payout.TradieId, "Payout processed", 
            $"Your payout of ${payout.NetAmount:F2} has been processed. Ref: {transferReference}.", payout.JobId);

        if (batchCompleted)
            await NotifyBatchCompletedAsync(batch!);

        return true;
    }

    public async Task<PagedResult<PayoutQueueItemDto>> GetPendingPayoutsAsync(int page, int pageSize)
    {
        var query = PayoutQueueProjection()
            .Where(p => p.Status == PayoutStatus.Pending || p.Status == PayoutStatus.Scheduled)
            .OrderBy(p => p.CreatedAtUtc);

        var total = await query.CountAsync();
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        return new PagedResult<PayoutQueueItemDto>
        {
            Items = await ToQueueItemsAsync(rows),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<PagedResult<PayoutBatchSummaryDto>> GetBatchesAsync(int page, int pageSize)
    {
        var query = _context.PayoutBatches
            .AsNoTracking()
            .OrderByDescending(b => b.CreatedAtUtc);

        var total = await query.CountAsync();
        var batches = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var items = batches.Select(b => new PayoutBatchSummaryDto
        {
            Id = b.Id,
            PeriodStartUtc = b.PeriodStartUtc,
            PeriodEndUtc = b.PeriodEndUtc,
            TotalAmount = b.TotalAmount,
            PayoutCount = b.PayoutCount,
            ProcessedCount = b.Payouts.Count(p => p.Status == PayoutStatus.Processed),
            Status = b.Status.ToString(),
            CreatedAtUtc = b.CreatedAtUtc,
            CompletedAtUtc = b.CompletedAtUtc
        }).ToList();

        return new PagedResult<PayoutBatchSummaryDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<PayoutBatchDetailDto?> GetBatchAsync(Guid batchId)
    {
        var batch = await _context.PayoutBatches
            .AsNoTracking()
            .Include(b => b.Payouts)
            .ThenInclude(p => p.Tradie)
            .FirstOrDefaultAsync(b => b.Id == batchId);

        if (batch == null) return null;

        return new PayoutBatchDetailDto
        {
            Id = batch.Id,
            PeriodStartUtc = batch.PeriodStartUtc,
            PeriodEndUtc = batch.PeriodEndUtc,
            TotalAmount = batch.TotalAmount,
            PayoutCount = batch.PayoutCount,
            ProcessedCount = batch.Payouts.Count(p => p.Status == PayoutStatus.Processed),
            Status = batch.Status.ToString(),
            CreatedAtUtc = batch.CreatedAtUtc,
            CompletedAtUtc = batch.CompletedAtUtc,
            Payouts = await ToQueueItemsAsync(batch.Payouts)
        };
    }
    public async Task<bool> CompleteBatchAsync(Guid batchId)
    {
        var batch = await _context.PayoutBatches
            .Include(b => b.Payouts)
            .FirstOrDefaultAsync(b => b.Id == batchId);

        if (batch == null) return false;

        // A batch closes only once every payout in it has actually gone out the door.
        if (batch.Payouts.Any(p => p.Status != PayoutStatus.Processed))
        {
            return false;
        }

        if (batch.Status != PayoutBatchStatus.Completed)
        {
            batch.Status = PayoutBatchStatus.Completed;
            batch.CompletedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await NotifyBatchCompletedAsync(batch);
        }

        return true;
    }

    private Task NotifyBatchCompletedAsync(PayoutBatch batch) =>
        _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.PayoutBatchCompleted,
            EntityKey: $"payout-batch:{batch.Id}",
            Heading: "Payout batch completed",
            Body: $"All {batch.PayoutCount} payout(s) in batch {batch.Id} have been processed.",
            Rows:
            [
                new EmailSummaryRow("Batch", batch.Id.ToString()),
                new EmailSummaryRow("Payouts", batch.PayoutCount.ToString()),
                new EmailSummaryRow("Total", Money.Format(batch.TotalAmount, _locale.DefaultCurrency), Emphasize: true),
            ],
            AdminPath: "/payouts"));

    /// <summary>
    /// Shared projection for every read that leaves the admin API, so the full
    /// <c>ApplicationUser</c> navigation and the untruncated account number are
    /// never serialised to a client.
    /// </summary>
    private IQueryable<TradiePayout> PayoutQueueProjection() =>
        _context.TradiePayouts
            .AsNoTracking()
            .Include(p => p.Tradie);

    /// <summary>
    /// Maps payout rows onto the admin DTO. Job titles are fetched in one lookup
    /// rather than through the navigation so both call sites can pass an
    /// un-tracked list.
    /// </summary>
    private async Task<List<PayoutQueueItemDto>> ToQueueItemsAsync(IEnumerable<TradiePayout> payouts)
    {
        var rows = payouts.ToList();
        var tradieIdsForRows = rows.Select(p => p.TradieId).Distinct().ToList();
        var bankVerifiedIds = await _context.TradieProfiles
            .AsNoTracking()
            .Where(p => p.BankAccountVerified && tradieIdsForRows.Contains(p.UserId))
            .Select(p => p.UserId)
            .ToListAsync();
        var jobIds = rows.Select(p => p.JobId).Distinct().ToList();
        var jobs = await _context.Jobs
            .AsNoTracking()
            .Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.Title, j.ReferenceCode })
            .ToDictionaryAsync(j => j.Id);

        return rows.Select(p =>
        {
            var job = jobs.GetValueOrDefault(p.JobId);
            return new PayoutQueueItemDto
            {
                Id = p.Id,
                TradieId = p.TradieId,
                TradieName = p.Tradie?.FullName ?? p.TradieId,
                JobId = p.JobId,
                JobReferenceCode = job?.ReferenceCode ?? string.Empty,
                JobTitle = job?.Title ?? $"Job {p.JobId}",
                GrossAmount = p.GrossAmount,
                CommissionPercent = p.CommissionPercent,
                CommissionAmount = p.CommissionAmount,
                NetAmount = p.NetAmount,
                Status = p.Status.ToString(),
                PayoutBatchId = p.PayoutBatchId,
                BankAccountName = p.BankAccountName,
                BankAccountLast4 = Last4Digits(p.BankAccountNumber),
                HasBankDetails = !string.IsNullOrWhiteSpace(p.BankAccountNumber),
                BankAccountVerified = bankVerifiedIds.Contains(p.TradieId),
                CreatedAtUtc = p.CreatedAtUtc,
                ProcessedAtUtc = p.ProcessedAtUtc,
                TransferReference = p.TransferReference
};
        }).ToList();
    }
    /// <summary>
    /// NZ account numbers are stored formatted (XX-XXXX-XXXXXXX-XX); staff match
    /// them against a statement by the trailing digits only.
    /// </summary>
    private static string? Last4Digits(string? accountNumber)
    {
        if (string.IsNullOrWhiteSpace(accountNumber)) return null;

        var digits = new string(accountNumber.Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return null;

        return digits.Length <= 4 ? digits : digits[^4..];
    }
    
    private Task SendPushToUserAsync(string userId, string title, string body, int jobId) =>
        _notifications.SendPushToUserAsync(userId, title, body, new Dictionary<string, string> { { "jobId", jobId.ToString() } });
}

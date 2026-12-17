using System.Text.Json;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FixoApi.Services;

/// <summary>
/// P4 (§5): Implements cancellation fee logic for v2 jobs. Pure calculator +
/// DB persistence + notification hook + admin fee management.
/// </summary>
public class CancellationFeeService : ICancellationFeeService
{
    private readonly FixoDbContext _context;
    private readonly IPlatformSettings _settings;
    private readonly INotificationService _notifications;
    private readonly IAuditLogService _audit;
    private readonly ILogger<CancellationFeeService> _logger;

    private static readonly JsonSerializerOptions JsonOpts =
        new() { WriteIndented = false };

    public CancellationFeeService(
        FixoDbContext context,
        IPlatformSettings settings,
        INotificationService notifications,
        IAuditLogService audit,
        ILogger<CancellationFeeService> logger)
    {
        _context       = context;
        _settings      = settings;
        _notifications = notifications;
        _audit         = audit;
        _logger        = logger;
    }

    // ── GetQuoteAsync ─────────────────────────────────────────────────────────

    public async Task<CancellationQuoteDto> GetQuoteAsync(
        int jobId, string requestingUserId, ReasonCode? reasonCode = null, CancellationToken ct = default)
    {
        var job = await _context.Jobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        if (job.HomeownerId != requestingUserId)
            throw new UnauthorizedAccessException("Only the homeowner can request a cancellation quote.");

        if (job.FlowVersion < 2)
            return CancellationQuoteDto.CreateWaived("Legacy job — no fee under v1.");

        // P13 (L4.4): in Direct mode money never passes through the platform, so there is nothing to collect.
        if (job.PaymentMode == PaymentMode.Direct)
            return CancellationQuoteDto.CreateWaived("Direct payment job — no cancellation fee.");

        var policy = await PolicyForJobAsync(job, ct);
        var effectiveReason = reasonCode ?? job.CancelReasonCode ?? ReasonCode.homeowner_changed_mind;
        var result = CancellationFeeCalculator.Compute(
            status:            job.Status,
            reasonCode:        effectiveReason,
            now:               DateTime.UtcNow,
            bookedAtUtc:       BookedAtUtc(job),
            startedAtUtc:      job.StartedAtUtc,
            scheduledStartUtc: job.ScheduledStartUtc,
            estimatedTotal:    job.EstimatedTotal,
            hourlyRate:        job.HourlyRate,
            settings:          policy);

        var (tradieShare, platformShare) = CancellationFeeCalculator.SplitFee(result.Fee, policy.TradieSharePercent);

        return new CancellationQuoteDto
        {
            Fee              = result.Fee,
            TradieShare      = tradieShare,
            PlatformShare    = platformShare,
            Waived           = result.Waived,
            WaiverReason     = result.WaiverReason,
            StaffAlert       = result.StaffAlert,
            Breakdown        = result.Breakdown.Select(b => new FeeBreakdownLineDto(b.Label, b.Amount)).ToList(),
            PolicySnapshotId = job.CancellationPolicySnapshotJson != null ? "stamped" : "live",
        };
    }

    // ── StampPolicySnapshotAsync ──────────────────────────────────────────────

    public async Task StampPolicySnapshotAsync(int jobId, CancellationToken ct = default)
    {
        var job = await _context.Jobs.FindAsync([jobId], ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        if (job.FlowVersion < 2 || job.CancellationPolicySnapshotJson != null)
            return; // only stamp v2, only once

        var policy = await _settings.GetCancellationPolicyAsync(ct);
        job.CancellationPolicySnapshotJson = JsonSerializer.Serialize(policy, JsonOpts);
    }

    // ── AssessAndSaveAsync ────────────────────────────────────────────────────

    public async Task<CancellationFee?> AssessAndSaveAsync(
        int jobId, JobStatus statusBeforeCancel, ReasonCode reasonCode, string actorUserId, DateTime now, CancellationToken ct = default)
    {
        var job = await _context.Jobs
            .Include(j => j.CancellationFee)
            .FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job {jobId} not found.");

        if (job.FlowVersion < 2)
            return null;

        // P13 (L4.4): no cancellation fee for Direct jobs.
        if (job.PaymentMode == PaymentMode.Direct)
            return null;

        if (job.CancellationFee != null)
        {
            _logger.LogWarning("CancellationFee already exists for job {JobId}.", jobId);
            return job.CancellationFee;
        }

        var policy = await PolicyForJobAsync(job, ct);
        var result = CancellationFeeCalculator.Compute(
            status:            statusBeforeCancel,
            reasonCode:        reasonCode,
            now:               now,
            bookedAtUtc:       BookedAtUtc(job),
            startedAtUtc:      job.StartedAtUtc,
            scheduledStartUtc: job.ScheduledStartUtc,
            estimatedTotal:    job.EstimatedTotal,
            hourlyRate:        job.HourlyRate,
            settings:          policy);

        if (result.Waived)
        {
            _logger.LogInformation(
                "Cancellation fee waived for job {JobId}: {Reason}", jobId, result.WaiverReason);
            if (result.StaffAlert != null)
            {
                _logger.LogWarning("CancellationFee staff alert for job {JobId}: {Alert}", jobId, result.StaffAlert);
            }
            return null;
        }

        var (tradieShare, platformShare) = CancellationFeeCalculator.SplitFee(result.Fee, policy.TradieSharePercent);

        var fee = new CancellationFee
        {
            JobId              = jobId,
            Fee                = result.Fee,
            TradieShare        = tradieShare,
            PlatformShare      = platformShare,
            BreakdownJson      = JsonSerializer.Serialize(result.Breakdown, JsonOpts),
            PolicySnapshotJson = job.CancellationPolicySnapshotJson ?? JsonSerializer.Serialize(policy, JsonOpts),
            Status             = CancellationFeeStatus.Pending,
            DueAtUtc           = now.AddDays(7),
            CreatedAtUtc       = now,
            UpdatedAtUtc       = now,
        };

        _context.CancellationFees.Add(fee);
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation(
            "CancellationFee created for job {JobId}: fee={Fee}, tradieShare={TradieShare}.",
            jobId, fee.Fee, fee.TradieShare);

        await _notifications.SendToUserAsync(
            job.HomeownerId,
            "Cancellation fee applied",
            $"A cancellation fee of ${result.Fee:0.00} applies to \"{job.Title}\". Please pay by {fee.DueAtUtc:dd MMM yyyy}.",
            new Dictionary<string, string>
            {
                ["jobId"] = jobId.ToString(),
                ["type"]  = "cancellation_fee",
                ["fee"]   = result.Fee.ToString("F2"),
            },
            critical: false);

        if (!string.IsNullOrEmpty(job.MatchedTradieId))
        {
            await _notifications.SendToUserAsync(
                job.MatchedTradieId,
                "Cancellation compensation pending",
                $"The homeowner cancelled \"{job.Title}\". A compensation of ${tradieShare:0.00} is pending once the fee is verified.",
                new Dictionary<string, string>
                {
                    ["jobId"] = jobId.ToString(),
                    ["type"]  = "cancellation_tradie_compensation",
                },
                critical: false);
        }

        return fee;
    }

    // ── Admin: list, waive, mark-paid ─────────────────────────────────────────

    public async Task<PagedResult<AdminCancellationFeeDto>> GetFeesAsync(
        string? status = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var query = _context.CancellationFees
            .AsNoTracking()
            .Include(f => f.Job)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(f => f.Status == status);

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(f => f.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<AdminCancellationFeeDto>
        {
            Items      = rows.Select(MapToAdminDto).ToList(),
            TotalCount = total,
            Page       = page,
            PageSize   = pageSize,
        };
    }

    public async Task<AdminCancellationFeeDto?> WaiveAsync(
        int feeId, string reason, string actorUserId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is required to waive a cancellation fee.", nameof(reason));

        var fee = await _context.CancellationFees
            .Include(f => f.Job)
            .FirstOrDefaultAsync(f => f.Id == feeId, ct);

        if (fee == null) return null;

        if (fee.Status != CancellationFeeStatus.Pending)
            throw new InvalidOperationException($"Cannot waive fee in status '{fee.Status}'.");

        var before = new { fee.Status, fee.WaivedReason };
        fee.Status           = CancellationFeeStatus.Waived;
        fee.WaivedReason     = reason.Trim();
        fee.ActionedByUserId = actorUserId;
        fee.UpdatedAtUtc     = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);

        await _audit.LogAsync(actorUserId, "cancellation_fee.waive", "CancellationFee", fee.Id.ToString(),
            before, new { fee.Status, fee.WaivedReason }, ct: ct);

        await _notifications.SendToUserAsync(
            fee.Job.HomeownerId,
            "Cancellation fee waived",
            $"The ${fee.Fee:0.00} cancellation fee for \"{fee.Job.Title}\" has been waived.",
            new Dictionary<string, string>
            {
                ["jobId"] = fee.JobId.ToString(),
                ["type"]  = "cancellation_fee_waived",
            },
            critical: false);

        return MapToAdminDto(fee);
    }

    public async Task<AdminCancellationFeeDto?> MarkPaidAsync(
        int feeId, string? note, string actorUserId, CancellationToken ct = default)
    {
        var fee = await _context.CancellationFees
            .Include(f => f.Job)
            .FirstOrDefaultAsync(f => f.Id == feeId, ct);

        if (fee == null) return null;

        if (fee.Status != CancellationFeeStatus.Pending)
            throw new InvalidOperationException($"Cannot mark fee as paid in status '{fee.Status}'.");

        var before = new { fee.Status };
        fee.Status           = CancellationFeeStatus.Paid;
        fee.ActionedByUserId = actorUserId;
        fee.UpdatedAtUtc     = DateTime.UtcNow;

        // Create TradiePayout for the tradie's compensation share so it enters the payout batch
        if (fee.TradieShare > 0 && !string.IsNullOrEmpty(fee.Job.MatchedTradieId))
        {
            var profile = await _context.TradieProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == fee.Job.MatchedTradieId, ct);

            _context.TradiePayouts.Add(new TradiePayout
            {
                TradieId          = fee.Job.MatchedTradieId,
                JobId             = fee.JobId,
                GrossAmount       = fee.Fee,
                CommissionPercent = fee.Fee > 0 ? Math.Round(fee.PlatformShare / fee.Fee * 100m, 2) : 0m,
                CommissionAmount  = fee.PlatformShare,
                NetAmount         = fee.TradieShare,
                Status            = PayoutStatus.Pending,
                BankAccountName   = profile?.BankAccountName,
                BankAccountNumber = profile?.BankAccountNumber,
            });
        }

        await _context.SaveChangesAsync(ct);

        await _audit.LogAsync(actorUserId, "cancellation_fee.mark_paid", "CancellationFee", fee.Id.ToString(),
            before, new { fee.Status, Note = note }, ct: ct);

        if (fee.TradieShare > 0 && !string.IsNullOrEmpty(fee.Job.MatchedTradieId))
        {
            await _notifications.SendToUserAsync(
                fee.Job.MatchedTradieId,
                "Cancellation compensation approved",
                $"Your ${fee.TradieShare:0.00} compensation for \"{fee.Job.Title}\" is queued for your next payout.",
                new Dictionary<string, string>
                {
                    ["jobId"] = fee.JobId.ToString(),
                    ["type"]  = "cancellation_tradie_compensation_ready",
                },
                critical: false);
        }

        return MapToAdminDto(fee);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<CancellationPolicySettings> PolicyForJobAsync(Job job, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(job.CancellationPolicySnapshotJson))
        {
            try
            {
                var snap = JsonSerializer.Deserialize<CancellationPolicySettings>(job.CancellationPolicySnapshotJson);
                if (snap != null) return snap;
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Could not deserialise CancellationPolicySnapshot for job {JobId}; using live settings.", job.Id);
            }
        }
        return await _settings.GetCancellationPolicyAsync(ct);
    }

    private DateTime? BookedAtUtc(Job job)
    {
        return _context.JobStatusHistory
            .AsNoTracking()
            .Where(h => h.JobId == job.Id && h.ToStatus == JobStatus.Booked)
            .OrderBy(h => h.ChangedAtUtc)
            .Select(h => (DateTime?)h.ChangedAtUtc)
            .FirstOrDefault()
            ?? job.UpdatedAtUtc;
    }

    internal static AdminCancellationFeeDto MapToAdminDto(CancellationFee fee)
    {
        var breakdown = new List<FeeBreakdownLineDto>();
        if (!string.IsNullOrEmpty(fee.BreakdownJson))
        {
            try
            {
                var lines = JsonSerializer.Deserialize<List<CancellationFeeCalculator.FeeBreakdownLine>>(fee.BreakdownJson);
                if (lines != null)
                    breakdown = lines.Select(l => new FeeBreakdownLineDto(l.Label, l.Amount)).ToList();
            }
            catch { /* ignore malformed json */ }
        }

        return new AdminCancellationFeeDto
        {
            Id              = fee.Id,
            JobId           = fee.JobId,
            JobTitle        = fee.Job?.Title ?? string.Empty,
            HomeownerId     = fee.Job?.HomeownerId ?? string.Empty,
            MatchedTradieId = fee.Job?.MatchedTradieId,
            Fee             = fee.Fee,
            TradieShare     = fee.TradieShare,
            PlatformShare   = fee.PlatformShare,
            Status          = fee.Status,
            WaivedReason    = fee.WaivedReason,
            CreatedAtUtc    = fee.CreatedAtUtc,
            DueAtUtc        = fee.DueAtUtc,
            Breakdown       = breakdown,
        };
    }
}

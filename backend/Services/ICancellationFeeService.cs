using FixoApi.DTOs;
using FixoApi.Enums;

namespace FixoApi.Services;

/// <summary>
/// P4 (§5): Thrown when the homeowner's acknowledged cancellation fee no longer
/// matches the server-computed quote (e.g. grace window expired or policy changed).
/// Mapped to 409 cancellation_fee_changed with the fresh quote.
/// </summary>
public sealed class CancellationFeeChangedException : InvalidOperationException
{
    public decimal NewFee { get; }
    public CancellationQuoteDto NewQuote { get; }

    public CancellationFeeChangedException(decimal newFee, CancellationQuoteDto newQuote)
        : base($"Cancellation fee changed to ${newFee:0.00}.")
    {
        NewFee = newFee;
        NewQuote = newQuote;
    }
}

/// <summary>
/// P4 (§5): Computes, persists, and manages cancellation fees for v2 jobs.
/// </summary>
public interface ICancellationFeeService
{
    /// <summary>
    /// Compute (but do not save) the cancellation fee for a job. Used by
    /// GET /api/jobs/{id}/cancellation-quote before the homeowner confirms.
    /// </summary>
    Task<CancellationQuoteDto> GetQuoteAsync(
        int jobId, string requestingUserId, ReasonCode? reasonCode = null, CancellationToken ct = default);

    /// <summary>
    /// Stamp the policy snapshot on a newly booked job.
    /// Called inside JobStatusService.TransitionAsync when the job enters Booked.
    /// </summary>
    Task StampPolicySnapshotAsync(int jobId, CancellationToken ct = default);

    /// <summary>
    /// Assess, persist, and notify parties about the cancellation fee.
    /// Called from HandleHomeownerCancellationAsync after the job is Cancelled.
    /// <paramref name="statusBeforeCancel"/> is the job's status immediately before cancellation
    /// (Booked or InProgress). Returns the saved CancellationFee (or null if waived).
    /// </summary>
    Task<FixoApi.Models.CancellationFee?> AssessAndSaveAsync(
        int jobId,
        JobStatus statusBeforeCancel,
        ReasonCode reasonCode,
        string actorUserId,
        DateTime now,
        CancellationToken ct = default);

    /// <summary>Admin: list cancellation fees (paged, optional status filter).</summary>
    Task<PagedResult<AdminCancellationFeeDto>> GetFeesAsync(
        string? status = null, int page = 1, int pageSize = 20, CancellationToken ct = default);

    /// <summary>Admin: waive a pending cancellation fee with mandatory reason (audited).</summary>
    Task<AdminCancellationFeeDto?> WaiveAsync(
        int feeId, string reason, string actorUserId, CancellationToken ct = default);

    /// <summary>Admin: mark a pending cancellation fee as paid and create tradie compensation payout.</summary>
    Task<AdminCancellationFeeDto?> MarkPaidAsync(
        int feeId, string? note, string actorUserId, CancellationToken ct = default);
}

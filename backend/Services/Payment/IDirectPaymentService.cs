using System.Collections.Generic;
using FixoApi.DTOs;
using System.Threading;
using System.Threading.Tasks;

using FixoApi.Enums;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15, R3.2): the Direct-mode money flow. The homeowner pays the tradie and uploads a
/// receipt; the assigned tradie confirms or rejects it. Every job status change goes through
/// <see cref="IJobStatusService"/>. Errors are <see cref="FixoApi.DTOs.BusinessRuleException"/>s
/// with stable codes (<c>payment_mode_mismatch</c>, <c>overpayment</c>, <c>duplicate_receipt</c>, ...);
/// a caller who is not a party gets <see cref="System.Collections.Generic.KeyNotFoundException"/>,
/// and a party without the right role gets <see cref="System.UnauthorizedAccessException"/>.
/// </summary>
public interface IDirectPaymentService
{
    /// <summary>Amounts, receipts and (to the homeowner only) the pay-to details. Homeowner or assigned tradie.</summary>
    Task<DirectPaymentSummaryDto> GetSummaryAsync(int jobId, string userId, CancellationToken ct = default);

    /// <summary>Homeowner declares an amount and uploads the receipt. AwaitingPayment → PaymentReview.</summary>
    Task<DirectPaymentSummaryDto> SubmitReceiptAsync(
        int jobId, string homeownerUserId, decimal amount, ReceiptUpload receipt, CancellationToken ct = default);

    /// <summary>Assigned tradie confirms; completes the job when confirmed receipts reach the amount due.</summary>
    Task<DirectPaymentSummaryDto> ConfirmReceiptAsync(
        int jobId, int receiptId, string tradieUserId, CancellationToken ct = default);

    /// <summary>Assigned tradie rejects with a reason; the homeowner may resubmit.</summary>
    Task<DirectPaymentSummaryDto> RejectReceiptAsync(
        int jobId, int receiptId, string tradieUserId, string reason, CancellationToken ct = default);

    /// <summary>
    /// Confirms every Submitted receipt older than <c>Fees.AutoConfirmHours</c> on a Direct job with no
    /// open dispute (R3.7). Returns how many were confirmed.
    /// </summary>
    Task<int> AutoConfirmDueAsync(CancellationToken ct = default);

    /// <summary>Either party opens a dispute with the receipts as evidence (R3.8). Pauses auto-confirm.</summary>
    Task<DirectPaymentSummaryDto> EscalateAsync(
        int jobId, string userId, string? note, CancellationToken ct = default);

    /// <summary>
    /// Applies the payment decision that resolves a disputed Direct job: settles the pending receipts and
    /// moves the job to <c>Completed</c>, <c>AwaitingPayment</c> or <c>Cancelled</c>. Call it before the
    /// dispute is stamped resolved, so a refusal leaves the dispute open.
    /// </summary>
    Task ApplyStaffDecisionAsync(
        int jobId, DirectDisputeDecision decision, string staffUserId, string? note, CancellationToken ct = default);

    /// <summary>Staff view of a Direct job's receipts, with short-lived image links.</summary>
    Task<List<DirectReceiptDto>> ListReceiptsForStaffAsync(int jobId, CancellationToken ct = default);
}

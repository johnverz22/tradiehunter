using FixoApi.Enums;
using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15, R3.3/R3.4): the money arithmetic and the "what happens to the job next"
/// decision for Direct receipts. Pure, so every edge has a unit test without a database.
/// </summary>
public static class DirectReceiptRules
{
    /// <summary>What a receipt's review does to the job.</summary>
    public enum JobEffect
    {
        /// <summary>Stay in <c>PaymentReview</c>: other receipts are still waiting.</summary>
        None,
        /// <summary>Back to <c>AwaitingPayment</c>: nothing left to review and a balance remains.</summary>
        ReopenPayment,
        /// <summary>Confirmed receipts cover the amount due.</summary>
        Complete,
    }

    public static decimal ConfirmedTotal(IEnumerable<DirectPaymentReceipt> receipts) =>
        receipts.Where(r => r.Status == DirectReceiptStatus.Confirmed).Sum(r => r.Amount);

    public static decimal SubmittedTotal(IEnumerable<DirectPaymentReceipt> receipts) =>
        receipts.Where(r => r.Status == DirectReceiptStatus.Submitted).Sum(r => r.Amount);

    /// <summary>How much more a homeowner may declare: AmountDue less Submitted and Confirmed, never negative.</summary>
    public static decimal Remaining(decimal amountDue, IEnumerable<DirectPaymentReceipt> receipts)
    {
        var list = receipts as IReadOnlyCollection<DirectPaymentReceipt> ?? receipts.ToList();
        return Math.Max(0m, amountDue - ConfirmedTotal(list) - SubmittedTotal(list));
    }

    /// <summary>R3.3: the sum of Submitted and Confirmed receipts may not exceed AmountDue.</summary>
    public static bool WouldOverpay(decimal amountDue, IEnumerable<DirectPaymentReceipt> receipts, decimal newAmount)
    {
        var list = receipts as IReadOnlyCollection<DirectPaymentReceipt> ?? receipts.ToList();
        return ConfirmedTotal(list) + SubmittedTotal(list) + newAmount > amountDue;
    }

    /// <summary>
    /// The job effect once <paramref name="reviewed"/> has been confirmed or rejected. The caller
    /// has already applied the new status to <paramref name="reviewed"/> (or it is in the list).
    /// </summary>
    public static JobEffect EffectOfReview(decimal amountDue, IReadOnlyCollection<DirectPaymentReceipt> receipts)
    {
        if (ConfirmedTotal(receipts) >= amountDue) return JobEffect.Complete;
        var anyWaiting = receipts.Any(r => r.Status == DirectReceiptStatus.Submitted);
        return anyWaiting ? JobEffect.None : JobEffect.ReopenPayment;
    }

    /// <summary>
    /// BE-21 (owner decision O0.4): the most, in NZD, the system confirms on one job without the
    /// tradie. It counts per job so that splitting a payment into small receipts does not get past it.
    /// </summary>
    public const decimal AutoConfirmCap = 500m;

    /// <summary>The Submitted receipts that fit under <see cref="AutoConfirmCap"/>, oldest first.</summary>
    public static HashSet<int> AutoConfirmable(IReadOnlyCollection<DirectPaymentReceipt> receipts)
    {
        var total = receipts
            .Where(r => r.Status == DirectReceiptStatus.Confirmed && r.AutoConfirmed)
            .Sum(r => r.Amount);
        var ids = new HashSet<int>();
        foreach (var r in receipts.Where(r => r.Status == DirectReceiptStatus.Submitted)
                     .OrderBy(r => r.SubmittedAtUtc).ThenBy(r => r.Id))
        {
            if (total + r.Amount > AutoConfirmCap) continue;
            total += r.Amount;
            ids.Add(r.Id);
        }
        return ids;
    }

    /// <summary>The moment a Submitted receipt is auto-confirmed.</summary>
    public static DateTime AutoConfirmAt(DateTime submittedAtUtc, int autoConfirmHours) =>
        submittedAtUtc.AddHours(Math.Max(1, autoConfirmHours));

    /// <summary>
    /// A dispute on such a job cannot be closed without saying what happened to the money: the dispute
    /// never changed the job's status, so closing it alone would let auto-confirm pick up where it left off.
    /// </summary>
    public static bool NeedsStaffDecision(PaymentMode paymentMode, JobStatus status) =>
        paymentMode == PaymentMode.Direct && status is JobStatus.AwaitingPayment or JobStatus.PaymentReview;

    /// <summary>After two rejections on one job the app offers "Escalate to staff" prominently.</summary>
    public const int SuggestEscalationAfterRejections = 2;
}

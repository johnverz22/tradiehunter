using FixoApi.Enums;
using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15, L4.2): builds the ledger entry for a Direct job that has just completed.
/// Pure so the "waived gets a zero entry" and "Platform gets none" rules are unit-tested.
/// </summary>
public static class FeeLedgerRules
{
    /// <summary>
    /// Null for Platform jobs and for a job with no matched tradie. Waived jobs return zero fees
    /// whatever the stored amounts say.
    /// </summary>
    public static FeeLedgerEntry? Build(Job job, DateTime completedAtUtc)
    {
        if (job.PaymentMode != PaymentMode.Direct) return null;
        if (string.IsNullOrEmpty(job.MatchedTradieId)) return null;

        return new FeeLedgerEntry
        {
            JobId = job.Id,
            TradieId = job.MatchedTradieId,
            LabourBase = job.LabourAmount ?? 0m,
            HomeownerFee = job.FeeWaived ? 0m : job.FeeHomeownerAmount ?? 0m,
            TradieFee = job.FeeWaived ? 0m : job.FeeTradieAmount ?? 0m,
            Waived = job.FeeWaived,
            CompletedAtUtc = completedAtUtc,
        };
    }
}

using FixoApi.Enums;
using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15): the two points where a job's fee fields are written, and the
/// amount the homeowner owes. Never touches <c>FinalAmount</c>.
/// </summary>
public static class DirectJobFees
{
    /// <summary>Stamp at creation. Direct only when the setting says so and the job runs flow v2.</summary>
    public static void Stamp(Job job, PaymentSettingsSnapshot settings)
    {
        job.PaymentMode = settings.Mode == PaymentMode.Direct && job.FlowVersion == 2
            ? PaymentMode.Direct
            : PaymentMode.Platform;
        job.FeeHomeownerPercent = settings.HomeownerPercent;
        job.FeeTradiePercent = settings.TradiePercent;
        job.FeeWaived = settings.TrialActive;
    }

    /// <summary>Compute and store the amounts once; a no-op for Platform jobs or when already stored.</summary>
    public static void ApplyAtApproval(Job job)
    {
        if (job.PaymentMode != PaymentMode.Direct || job.LabourAmount == null) return;
        if (job.FeeHomeownerAmount != null) return;

        var fees = PlatformFeeCalculator.Compute(
            job.LabourAmount.Value, job.FeeHomeownerPercent, job.FeeTradiePercent, job.FeeWaived);
        job.FeeHomeownerAmount = fees.HomeownerFee;
        job.FeeTradieAmount = fees.TradieFee;
    }

    /// <summary>FinalAmount plus the homeowner fee; null until both are known, and for Platform jobs.</summary>
    public static decimal? AmountDue(Job job) =>
        job.PaymentMode == PaymentMode.Direct
            ? job.FinalAmount + job.FeeHomeownerAmount
            : null;
}

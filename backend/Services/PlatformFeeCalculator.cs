namespace FixoApi.Services;

/// <summary>Result of <see cref="PlatformFeeCalculator.Compute"/>. All amounts decimal(18,2).</summary>
public readonly record struct PlatformFeeResult(
    decimal LabourBase, decimal HomeownerFee, decimal TradieFee)
{
    /// <summary>What the tradie owes the platform for the job (SPECS §15).</summary>
    public decimal PlatformOwed => HomeownerFee + TradieFee;
}

/// <summary>
/// P13 (SPECS §15 Money): pure direct-mode fee maths. Labour only: the caller passes the
/// labour amount, so materials and adjustments are never charged. Each portion is rounded
/// to the cent, away from zero, and both are zero when the fee is waived.
/// </summary>
public static class PlatformFeeCalculator
{
    public static PlatformFeeResult Compute(
        decimal labourAmount, decimal homeownerPercent, decimal tradiePercent, bool waived)
    {
        if (labourAmount < 0) throw new ArgumentOutOfRangeException(nameof(labourAmount), "Must be >= 0.");
        if (homeownerPercent < 0) throw new ArgumentOutOfRangeException(nameof(homeownerPercent), "Must be >= 0.");
        if (tradiePercent < 0) throw new ArgumentOutOfRangeException(nameof(tradiePercent), "Must be >= 0.");

        var labour = decimal.Round(labourAmount, 2, MidpointRounding.AwayFromZero);
        if (waived) return new PlatformFeeResult(labour, 0m, 0m);

        return new PlatformFeeResult(
            labour,
            Portion(labour, homeownerPercent),
            Portion(labour, tradiePercent));
    }

    private static decimal Portion(decimal labour, decimal percent) =>
        decimal.Round(labour * percent / 100m, 2, MidpointRounding.AwayFromZero);
}

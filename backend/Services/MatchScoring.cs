using FixoApi.Services.Payout;

namespace FixoApi.Services;

/// <summary>
/// 13b R1: the factor values for one tradie on one job, each from 0 (worst) to 1 (best).
/// Stored with offers in R2 so staff can explain and tune the order.
/// </summary>
public readonly record struct MatchFactors(
    double Distance,
    double Rating,
    double Hours,
    double Responsiveness,
    double Reliability,
    double Trust,
    double Load);

/// <summary>
/// 13b R1: the ranking rule, with no database access so it can be tested on plain numbers.
/// Hard gates (<see cref="TradieEligibility"/>) run first; this only orders who is left.
/// Weights are starting values to tune, not measured ones (13a audit).
/// </summary>
public static class MatchScoring
{
    public const double WeightDistance = 0.30;
    public const double WeightRating = 0.25;
    public const double WeightHours = 0.15;
    public const double WeightResponsiveness = 0.10;
    public const double WeightReliability = 0.10;
    public const double WeightTrust = 0.05;
    public const double WeightLoad = 0.05;

    /// <summary>A tradie with no history scores this on responsiveness and reliability.</summary>
    public const double ResponsivenessPrior = 0.75;
    public const double ReliabilityPrior = 0.85;

    /// <summary>How many past outcomes it takes for history to outweigh the prior.</summary>
    public const double PriorStrength = 5;

    private const double InsuranceShareOfTrust = 0.6;
    private const int CertificationsForFullTrust = 2;

    /// <summary>
    /// Weighted sum. A job with no scheduled time has no hours fit and no load to measure, so
    /// those two weights are dropped and the rest are scaled up to still add to 1.
    /// </summary>
    public static double Score(MatchFactors f, bool jobIsScheduled)
    {
        var weighted = WeightDistance * f.Distance
                     + WeightRating * f.Rating
                     + WeightResponsiveness * f.Responsiveness
                     + WeightReliability * f.Reliability
                     + WeightTrust * f.Trust;
        var total = WeightDistance + WeightRating + WeightResponsiveness + WeightReliability + WeightTrust;

        if (jobIsScheduled)
        {
            weighted += WeightHours * f.Hours + WeightLoad * f.Load;
            total += WeightHours + WeightLoad;
        }

        return weighted / total;
    }

    /// <summary>Share of good outcomes, pulled toward <paramref name="prior"/> while the history is short.</summary>
    public static double Smooth(int good, int total, double prior) =>
        (good + prior * PriorStrength) / (total + PriorStrength);

    /// <summary>
    /// Offers the tradie answered (accepted or declined) out of those that ended in an answer or a
    /// timeout. Withdrawn, superseded and closed offers are not the tradie's doing and are not passed in.
    /// </summary>
    public static double Responsiveness(int answered, int offered) =>
        Smooth(answered, offered, ResponsivenessPrior);

    /// <summary>Completed jobs out of completed plus those the tradie cancelled after being matched.</summary>
    public static double Reliability(int completed, int cancelledByTradie) =>
        Smooth(completed, completed + cancelledByTradie, ReliabilityPrior);

    /// <summary>Insurance counts most; approved certifications fill the rest, capped at two.</summary>
    public static double Trust(bool hasInsurance, int approvedCertifications) =>
        (hasInsurance ? InsuranceShareOfTrust : 0)
        + (1 - InsuranceShareOfTrust) * Math.Min(1.0, (double)approvedCertifications / CertificationsForFullTrust);

    /// <summary>Less booked work that day scores higher: 0 jobs is 1, 1 job is 0.5, 2 jobs is 0.33.</summary>
    public static double Load(int bookedThatDay) => 1.0 / (1 + Math.Max(0, bookedThatDay));

    /// <summary>
    /// 1 when the job sits inside one of the tradie's working windows that day, 0.5 when they work
    /// that day but not at that time, 0 when they do not work that day. Compared in New Zealand time,
    /// the zone working hours are entered in. A job with no end is treated as one hour long.
    /// </summary>
    public static double HoursFit(
        IEnumerable<(int Weekday, TimeSpan Start, TimeSpan End)> windows,
        DateTimeOffset jobStart,
        DateTimeOffset? jobEnd)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(EarningsWeek.TimeZoneId);
        var localStart = TimeZoneInfo.ConvertTime(jobStart, zone);
        var localEnd = TimeZoneInfo.ConvertTime(jobEnd ?? jobStart.AddHours(1), zone);
        var weekday = (int)localStart.DayOfWeek; // 0 = Sunday

        var today = windows.Where(w => w.Weekday == weekday).ToList();
        if (today.Count == 0) return 0;

        // A job that runs past midnight cannot sit inside a single day's window.
        var startsAt = localStart.TimeOfDay;
        var endsAt = localEnd.Date == localStart.Date ? localEnd.TimeOfDay : TimeSpan.MaxValue;
        return today.Any(w => startsAt >= w.Start && endsAt <= w.End) ? 1.0 : 0.5;
    }
}

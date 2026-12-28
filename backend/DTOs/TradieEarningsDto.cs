namespace FixoApi.DTOs;

public sealed class TradieEarningsDto
{
    public DateTime PeriodStartUtc { get; init; }
    public DateTime PeriodEndUtc { get; init; }

    /// <summary>First day of the week as a calendar date in <see cref="TimeZone"/> (yyyy-MM-dd).</summary>
    public string PeriodStartDate { get; init; } = string.Empty;

    /// <summary>Last day of the week, inclusive, as a calendar date in <see cref="TimeZone"/> (yyyy-MM-dd).</summary>
    public string PeriodEndDate { get; init; } = string.Empty;
    public DateTime AsOfUtc { get; init; }
    public string TimeZone { get; init; } = "Pacific/Auckland";
    public string EarnedNet { get; init; } = "0.00";
    public string ProcessedNet { get; init; } = "0.00";
    public string PendingNet { get; init; } = "0.00";
    public string FailedNet { get; init; } = "0.00";
}

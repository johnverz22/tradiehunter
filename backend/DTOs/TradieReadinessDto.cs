namespace FixoApi.DTOs;

/// <summary>One setup item and whether the tradie has finished it.</summary>
public sealed class ReadinessItemDto
{
    /// <summary>Stable code: work_area, hours, trades_rates, credentials, payout, business_profile.</summary>
    public string Code { get; init; } = string.Empty;
    public bool Done { get; init; }
    /// <summary>Required items block going live; optional ones do not.</summary>
    public bool Required { get; init; }
    /// <summary>Short machine-readable hint when not done (e.g. rejected, pending, missing).</summary>
    public string? Detail { get; init; }
}

/// <summary>
/// Account state and missing items, read by the app and by admin so both show
/// the same answer (13b S1).
/// </summary>
public sealed class TradieReadinessDto
{
    /// <summary>incomplete | waiting_for_review | action_needed | live</summary>
    public string State { get; init; } = TradieReadinessStates.Incomplete;
    public IReadOnlyList<ReadinessItemDto> Items { get; init; } = Array.Empty<ReadinessItemDto>();
    /// <summary>Codes of required items that are not done.</summary>
    public IReadOnlyList<string> Missing { get; init; } = Array.Empty<string>();
    /// <summary>P13: codes that stop new work although setup is complete (<c>fees_overdue</c>).</summary>
    public IReadOnlyList<string> Blocks { get; init; } = Array.Empty<string>();
}

public static class TradieReadinessStates
{
    public const string Incomplete = "incomplete";
    public const string WaitingForReview = "waiting_for_review";
    public const string ActionNeeded = "action_needed";
    public const string Live = "live";
}

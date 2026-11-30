using FixoApi.Enums;

namespace FixoApi.Services;

/// <summary>
/// P4 (§5): Pure, deterministic cancellation-fee calculator for v2 jobs.
/// No clock reads — caller passes <paramref name="now"/> so the function is
/// exhaustively unit-testable without mocking.
/// All amounts are decimal(18,2). Rounding: MidpointRounding.AwayFromZero.
/// </summary>
public static class CancellationFeeCalculator
{
    // ── Waived reason codes ───────────────────────────────────────────────────

    private static readonly HashSet<string> DefaultWaivedCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ReasonCode.tradie_unavailable.ToString(),
        ReasonCode.tradie_no_show.ToString(),
        ReasonCode.scope_change_declined.ToString(),
        ReasonCode.emergency.ToString(),
        ReasonCode.system_failure.ToString(),
        ReasonCode.no_tradie_found.ToString(),
        ReasonCode.dispute_outcome.ToString(),
        ReasonCode.tradie_issue.ToString(),
    };

    /// <summary>
    /// One line in the fee breakdown returned to the client.
    /// </summary>
    public readonly record struct FeeBreakdownLine(string Label, decimal Amount);

    /// <summary>
    /// Full result: the fee the homeowner owes, an auditable breakdown, and
    /// whether it was waived (and why).
    /// </summary>
    public readonly record struct CancellationFeeResult(
        decimal Fee,
        IReadOnlyList<FeeBreakdownLine> Breakdown,
        bool Waived,
        string? WaiverReason,
        string? StaffAlert);

    /// <summary>
    /// Compute the cancellation fee for a v2 job.
    /// </summary>
    /// <param name="status">Current job status at the moment of cancellation.</param>
    /// <param name="reasonCode">Cancellation reason — waived codes return 0.</param>
    /// <param name="now">UTC now (injected by caller).</param>
    /// <param name="bookedAtUtc">When the job became Booked. Required for Booked status.</param>
    /// <param name="startedAtUtc">When work started. Required for InProgress status.</param>
    /// <param name="scheduledStartUtc">The planned start time. Used for the free-before-start window.</param>
    /// <param name="estimatedTotal">The homeowner's estimate or the accepted quote amount (nullable).</param>
    /// <param name="hourlyRate">Rate snapshot on the job.</param>
    /// <param name="settings">Policy settings — read once per request and passed in.</param>
    /// <param name="extraWaivedCodes">Admin-configured extra waived codes (from PlatformSettings).</param>
    public static CancellationFeeResult Compute(
        JobStatus status,
        ReasonCode reasonCode,
        DateTime now,
        DateTime? bookedAtUtc,
        DateTime? startedAtUtc,
        DateTimeOffset? scheduledStartUtc,
        decimal? estimatedTotal,
        decimal hourlyRate,
        CancellationPolicySettings settings,
        IEnumerable<string>? extraWaivedCodes = null)
    {
        // ── 1. Requested or not cancellable ───────────────────────────────────

        if (status == JobStatus.Requested)
            return Waived("Job was not yet booked.");

        if (status is JobStatus.AwaitingConfirmation or JobStatus.AwaitingPayment
                or JobStatus.PaymentReview or JobStatus.Completed or JobStatus.Cancelled
                or JobStatus.Expired or JobStatus.Disputed)
            return Waived("Job state does not permit a fee.");

        // ── 2. Waived reason codes ─────────────────────────────────────────────

        var waivedCodes = new HashSet<string>(DefaultWaivedCodes, StringComparer.OrdinalIgnoreCase);
        if (settings.WaivedReasonCodes is { Length: > 0 })
        {
            foreach (var c in settings.WaivedReasonCodes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                waivedCodes.Add(c);
        }
        if (extraWaivedCodes != null)
            foreach (var c in extraWaivedCodes) waivedCodes.Add(c);

        if (waivedCodes.Contains(reasonCode.ToString()))
            return Waived($"Reason code '{reasonCode}' is waived.");

        // ── 3. Base amount: estimate, or fall back to 0 with a staff alert ───

        decimal baseAmount;
        string? staffAlert = null;
        if (estimatedTotal.HasValue && estimatedTotal.Value > 0)
        {
            baseAmount = estimatedTotal.Value;
        }
        else
        {
            // The spec says: if no estimate, fee = 0 and staff are notified.
            staffAlert = "No estimate or quote amount — cancellation fee cannot be calculated. Manual review required.";
            return new CancellationFeeResult(0m, [], Waived: true, WaiverReason: "No estimate amount.", StaffAlert: staffAlert);
        }

        // ── 4. Booked status ──────────────────────────────────────────────────

        if (status == JobStatus.Booked)
        {
            var bookedAt = bookedAtUtc ?? now; // defensive

            // Grace window: within N minutes of booking → free
            if ((now - bookedAt).TotalMinutes <= settings.GraceMinutes)
                return Waived($"Cancelled within {settings.GraceMinutes}-minute grace window.");

            // Free-before-start window: > N hours before scheduled start → free
            if (scheduledStartUtc.HasValue &&
                (scheduledStartUtc.Value.UtcDateTime - now).TotalHours > settings.FreeBeforeStartHours)
                return Waived($"Cancelled more than {settings.FreeBeforeStartHours} hours before start.");

            // Otherwise: BookedFeePercent, clamped BookedFeeMin..BookedFeeMax
            var raw = Round(baseAmount * (settings.BookedFeePercent / 100m));
            var fee = Clamp(raw, settings.BookedFeeMin, Math.Min(settings.BookedFeeMax, baseAmount));

            return new CancellationFeeResult(
                fee,
                [
                    new("Cancellation fee", fee),
                    new("Based on estimate", baseAmount),
                ],
                Waived: false,
                WaiverReason: null,
                StaffAlert: null);
        }

        // ── 5. InProgress status ──────────────────────────────────────────────

        if (status == JobStatus.InProgress)
        {
            var startedAt = startedAtUtc ?? now;
            var elapsedHours = (decimal)(now - startedAt).TotalHours;
            if (elapsedHours < 0) elapsedHours = 0;

            // Round up to the next configured interval (default: 0.25 h)
            var roundedHours = RoundUpHours(elapsedHours, settings.HoursRounding);
            var billableHours = Math.Max(roundedHours, settings.MinBillableHours);

            var labourFee = Round(billableHours * hourlyRate);

            // Booked component (always applies when cancelling InProgress)
            var bookedAt = bookedAtUtc ?? startedAt;
            var bookedRaw = Round(baseAmount * (settings.BookedFeePercent / 100m));
            var bookedFee = Clamp(bookedRaw, settings.BookedFeeMin, Math.Min(settings.BookedFeeMax, baseAmount));

            var totalUncapped = Round(labourFee + bookedFee);
            var cap = Round(baseAmount * (settings.CapPercentOfEstimate / 100m));
            var fee = Math.Min(totalUncapped, cap);

            return new CancellationFeeResult(
                fee,
                [
                    new($"Labour ({billableHours:0.##} h × ${hourlyRate:0.00}/h)", labourFee),
                    new("Booking cancellation fee", bookedFee),
                    new("Cap applied", cap),
                    new("Total cancellation fee", fee),
                ],
                Waived: false,
                WaiverReason: null,
                StaffAlert: null);
        }

        return Waived("Unrecognised status — no fee applied.");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static CancellationFeeResult Waived(string reason) =>
        new(0m, [], Waived: true, WaiverReason: reason, StaffAlert: null);

    private static decimal Round(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal Clamp(decimal value, decimal min, decimal max) =>
        Math.Max(min, Math.Min(max, value));

    /// <summary>
    /// Round <paramref name="hours"/> up to the next multiple of
    /// <paramref name="interval"/>. E.g. 1.1 h with 0.25 interval → 1.25 h.
    /// </summary>
    public static decimal RoundUpHours(decimal hours, decimal interval)
    {
        if (interval <= 0) return hours;
        return Math.Ceiling(hours / interval) * interval;
    }

    /// <summary>
    /// Split the fee into the tradie's share and the platform's share.
    /// </summary>
    public static (decimal TradieShare, decimal PlatformShare) SplitFee(
        decimal fee, decimal tradieSharePercent)
    {
        var tradie  = Round(fee * (tradieSharePercent / 100m));
        var platform = Round(fee - tradie);
        return (tradie, platform);
    }
}

/// <summary>
/// Snapshot of P4 cancellation policy settings — read once per request,
/// stamped on the job at booking time, and passed to the calculator.
/// All fields are value types so a default instance is safe.
/// </summary>
public sealed class CancellationPolicySettings
{
    // ── Booked window ─────────────────────────────────────────────────────────

    /// <summary>Minutes after booking in which a cancel is free (default 30).</summary>
    public int GraceMinutes { get; init; } = 30;

    /// <summary>Hours before scheduled start at which a cancel is still free (default 24).</summary>
    public int FreeBeforeStartHours { get; init; } = 24;

    // ── Booked fee ────────────────────────────────────────────────────────────

    /// <summary>Fee as % of estimated total when Booked (default 10).</summary>
    public decimal BookedFeePercent { get; init; } = 10m;

    /// <summary>Minimum booked fee in dollars (default 20).</summary>
    public decimal BookedFeeMin { get; init; } = 20m;

    /// <summary>Maximum booked fee in dollars (default 100).</summary>
    public decimal BookedFeeMax { get; init; } = 100m;

    // ── InProgress fee ────────────────────────────────────────────────────────

    /// <summary>Minimum billable hours when InProgress (default 1).</summary>
    public decimal MinBillableHours { get; init; } = 1m;

    /// <summary>Rounding interval for elapsed hours (default 0.25 = 15 min).</summary>
    public decimal HoursRounding { get; init; } = 0.25m;

    /// <summary>InProgress fee cap as % of estimated total (default 100).</summary>
    public decimal CapPercentOfEstimate { get; init; } = 100m;

    // ── Split ─────────────────────────────────────────────────────────────────

    /// <summary>Tradie's share of the fee (default 80 %).</summary>
    public decimal TradieSharePercent { get; init; } = 80m;

    // ── Waiver ────────────────────────────────────────────────────────────────

    /// <summary>Comma-separated extra reason codes to waive beyond the built-in list.</summary>
    public string? WaivedReasonCodes { get; init; }
}

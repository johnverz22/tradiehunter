using System.Linq.Expressions;
using FixoApi.Enums;
using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15 Fee statements, F5.2/F5.5): the money arithmetic and status decisions for weekly
/// fee statements. Pure, so period assignment, credit carry-over and the Overdue rule are unit-tested
/// without a database.
/// </summary>
public static class FeeStatementRules
{
    /// <summary>What the tradie owes the platform for one job: both portions. Waived entries owe nothing.</summary>
    public static decimal PlatformOwed(FeeLedgerEntry entry) =>
        entry.Waived ? 0m : entry.HomeownerFee + entry.TradieFee;

    /// <summary>True on the configured weekday (UTC), when a statement period closes.</summary>
    public static bool IsPeriodDay(DateTime nowUtc, DayOfWeek periodDay) => nowUtc.DayOfWeek == periodDay;

    /// <summary>A period closes at the start of the UTC day the job runs on, so a run at 02:00 is stable.</summary>
    public static DateTime PeriodEnd(DateTime nowUtc) =>
        DateTime.SpecifyKind(nowUtc.Date, DateTimeKind.Utc);

    public static DateTime DueAt(DateTime issuedAtUtc, int dueDays) =>
        issuedAtUtc.AddDays(Math.Max(1, dueDays));

    /// <summary>What the tradie has to pay: the total less credit used, never negative.</summary>
    public static decimal NetDue(decimal totalDue, decimal creditApplied) =>
        Math.Max(0m, totalDue - creditApplied);

    public static decimal NetDue(FeeStatement s) => NetDue(s.TotalDue, s.CreditApplied);

    /// <summary>Still to pay after verified payments, never negative.</summary>
    public static decimal Balance(FeeStatement s) => Math.Max(0m, NetDue(s) - s.AmountVerified);

    /// <summary>Money paid beyond what was owed on this statement. It carries to the next one.</summary>
    public static decimal Surplus(FeeStatement s) => Math.Max(0m, s.AmountVerified - NetDue(s));

    /// <summary>Sum of the amounts staff verified as received.</summary>
    public static decimal VerifiedTotal(IEnumerable<FeeStatementReceipt> receipts) =>
        receipts.Where(r => r.Status == FeeReceiptStatus.Verified).Sum(r => r.VerifiedAmount ?? 0m);

    /// <summary>
    /// Credit a tradie can still use: every statement's surplus, less the credit already applied to
    /// statements. Derived, so there is nothing to keep in step.
    /// </summary>
    public static decimal AvailableCredit(IEnumerable<FeeStatement> statements)
    {
        var list = statements as IReadOnlyCollection<FeeStatement> ?? statements.ToList();
        return Math.Max(0m, list.Sum(s => Surplus(s)) - list.Sum(s => s.CreditApplied));
    }

    /// <summary>How much of the available credit goes against a new statement total.</summary>
    public static decimal CreditToApply(decimal totalDue, decimal availableCredit) =>
        Math.Max(0m, Math.Min(totalDue, availableCredit));

    /// <summary>
    /// The status a statement should have right now. Settled wins; then Overdue once the due moment has
    /// passed with a balance left (a receipt waiting for staff does not stop the freeze); then
    /// Submitted while a receipt waits; otherwise Issued.
    /// </summary>
    public static FeeStatementStatus StatusFor(
        decimal netDue, decimal amountVerified, DateTime dueAtUtc, bool anyReceiptWaiting, DateTime nowUtc)
    {
        if (amountVerified >= netDue) return FeeStatementStatus.Settled;
        if (nowUtc > dueAtUtc) return FeeStatementStatus.Overdue;
        return anyReceiptWaiting ? FeeStatementStatus.Submitted : FeeStatementStatus.Issued;
    }

    /// <summary>Status from a statement and its receipts as they stand.</summary>
    public static FeeStatementStatus StatusFor(
        FeeStatement s, IEnumerable<FeeStatementReceipt> receipts, DateTime nowUtc) =>
        StatusFor(NetDue(s), VerifiedTotal(receipts), s.DueAtUtc,
            receipts.Any(r => r.Status == FeeReceiptStatus.Submitted), nowUtc);

    /// <summary>
    /// Due date passed with money still owing. Worked out from the figures rather than the stored status,
    /// so the freeze does not wait for the next overdue sweep.
    /// </summary>
    public static bool IsPastDue(FeeStatement s, DateTime nowUtc) => nowUtc > s.DueAtUtc && Balance(s) > 0m;

    /// <summary><see cref="IsPastDue"/> as a query filter.</summary>
    public static Expression<Func<FeeStatement, bool>> PastDue(DateTime nowUtc) =>
        s => s.DueAtUtc < nowUtc && s.TotalDue - s.CreditApplied > s.AmountVerified;

    /// <summary>A tradie is frozen (SPECS P13-D7) while any statement is past due and unpaid.</summary>
    public static bool IsFrozen(IEnumerable<FeeStatement> statements, DateTime nowUtc) =>
        statements.Any(s => IsPastDue(s, nowUtc));

    /// <summary>
    /// A short stable code to quote on a transfer. Derived from the user id, so no new column is needed:
    /// the first eight letters or digits, upper case.
    /// </summary>
    public static string TradieCode(string tradieId)
    {
        var chars = tradieId.Where(char.IsLetterOrDigit).Take(8).ToArray();
        return new string(chars).ToUpperInvariant();
    }

    public const string DefaultReferenceFormat = "FEE{TradieCode}"; // 11 characters: NZ bank reference fields hold 12

    /// <summary>
    /// Renders <c>Fees.ReferenceFormat</c> (blank means the default). <c>{TradieCode}</c> and
    /// <c>{PeriodEnd}</c> (yyyyMMdd) are replaced.
    /// </summary>
    public static string BuildReference(string? format, string tradieId, DateTime periodEndUtc)
    {
        var f = string.IsNullOrWhiteSpace(format) ? DefaultReferenceFormat : format;
        return f.Replace("{TradieCode}", TradieCode(tradieId), StringComparison.Ordinal)
                .Replace("{PeriodEnd}", periodEndUtc.ToString("yyyyMMdd"), StringComparison.Ordinal);
    }
}

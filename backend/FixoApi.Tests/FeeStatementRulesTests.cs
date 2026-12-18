using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P13 (T9.5): the pure statement arithmetic, status decisions and credit carry-over.</summary>
public class FeeStatementRulesTests
{
    private static readonly DateTime Due = new(2026, 12, 24, 2, 0, 0, DateTimeKind.Utc);

    private static FeeStatement Statement(decimal total, decimal credit = 0m, decimal verified = 0m) => new()
    {
        TotalDue = total, CreditApplied = credit, AmountVerified = verified, DueAtUtc = Due,
    };

    private static FeeStatementReceipt Receipt(FeeReceiptStatus status, decimal? verified = null) => new()
    {
        Status = status, VerifiedAmount = verified, DeclaredAmount = verified ?? 10m,
    };

    // ── Entries and period ───────────────────────────────────────────────────

    [Fact]
    public void Platform_owed_is_both_portions_and_zero_when_waived()
    {
        Assert.Equal(6m, FeeStatementRules.PlatformOwed(new FeeLedgerEntry { HomeownerFee = 2m, TradieFee = 4m }));
        Assert.Equal(0m, FeeStatementRules.PlatformOwed(new FeeLedgerEntry { HomeownerFee = 2m, TradieFee = 4m, Waived = true }));
    }

    [Fact]
    public void Period_closes_only_on_the_configured_weekday()
    {
        var monday = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
        Assert.True(FeeStatementRules.IsPeriodDay(monday, DayOfWeek.Monday));
        Assert.False(FeeStatementRules.IsPeriodDay(monday, DayOfWeek.Tuesday));
        Assert.False(FeeStatementRules.IsPeriodDay(monday.AddDays(1), DayOfWeek.Monday));
    }

    [Fact]
    public void Period_end_is_the_start_of_the_utc_day_and_due_is_dueDays_later()
    {
        var run = new DateTime(2026, 12, 21, 2, 0, 5, DateTimeKind.Utc);
        var end = FeeStatementRules.PeriodEnd(run);
        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(DateTimeKind.Utc, end.Kind);
        Assert.Equal(run.AddDays(3), FeeStatementRules.DueAt(run, 3));
        Assert.Equal(run.AddDays(1), FeeStatementRules.DueAt(run, 0)); // never less than a day
    }

    // ── Balance, surplus, credit ─────────────────────────────────────────────

    [Fact]
    public void Net_due_balance_and_surplus_follow_credit_and_verified_money()
    {
        var s = Statement(total: 10m, credit: 3m, verified: 4m);
        Assert.Equal(7m, FeeStatementRules.NetDue(s));
        Assert.Equal(3m, FeeStatementRules.Balance(s));
        Assert.Equal(0m, FeeStatementRules.Surplus(s));

        var over = Statement(total: 10m, credit: 3m, verified: 9m);
        Assert.Equal(0m, FeeStatementRules.Balance(over));
        Assert.Equal(2m, FeeStatementRules.Surplus(over));
    }

    [Fact]
    public void Credit_larger_than_the_total_never_makes_a_negative_net()
    {
        Assert.Equal(0m, FeeStatementRules.NetDue(5m, 9m));
    }

    [Fact]
    public void Verified_total_counts_only_verified_receipts()
    {
        var receipts = new[]
        {
            Receipt(FeeReceiptStatus.Verified, 4m),
            Receipt(FeeReceiptStatus.Verified, 1.50m),
            Receipt(FeeReceiptStatus.Submitted),
            Receipt(FeeReceiptStatus.Rejected),
        };
        Assert.Equal(5.50m, FeeStatementRules.VerifiedTotal(receipts));
    }

    [Fact]
    public void Available_credit_is_surplus_less_credit_already_used()
    {
        // S1 overpaid by 4; S2 used 3 of it; 1 is left. S3 is short and adds none.
        var s1 = Statement(total: 6m, verified: 10m);
        var s2 = Statement(total: 8m, credit: 3m, verified: 5m);
        var s3 = Statement(total: 9m, verified: 2m);

        Assert.Equal(1m, FeeStatementRules.AvailableCredit(new[] { s1, s2, s3 }));
        Assert.Equal(0m, FeeStatementRules.AvailableCredit(Array.Empty<FeeStatement>()));
    }

    [Fact]
    public void Credit_to_apply_is_capped_by_the_total_and_by_what_is_available()
    {
        Assert.Equal(4m, FeeStatementRules.CreditToApply(totalDue: 9m, availableCredit: 4m));
        Assert.Equal(9m, FeeStatementRules.CreditToApply(totalDue: 9m, availableCredit: 20m));
        Assert.Equal(0m, FeeStatementRules.CreditToApply(totalDue: 9m, availableCredit: 0m));
    }

    // ── Status ───────────────────────────────────────────────────────────────

    [Fact]
    public void Status_is_issued_then_submitted_while_a_receipt_waits()
    {
        var before = Due.AddDays(-1);
        Assert.Equal(FeeStatementStatus.Issued, FeeStatementRules.StatusFor(10m, 0m, Due, false, before));
        Assert.Equal(FeeStatementStatus.Submitted, FeeStatementRules.StatusFor(10m, 0m, Due, true, before));
    }

    [Fact]
    public void Status_is_overdue_after_the_due_moment_with_a_balance_even_if_a_receipt_waits()
    {
        var after = Due.AddMinutes(1);
        Assert.Equal(FeeStatementStatus.Overdue, FeeStatementRules.StatusFor(10m, 4m, Due, false, after));
        Assert.Equal(FeeStatementStatus.Overdue, FeeStatementRules.StatusFor(10m, 0m, Due, true, after));
    }

    [Fact]
    public void Status_is_settled_once_verified_money_covers_the_net_due_even_when_late()
    {
        Assert.Equal(FeeStatementStatus.Settled, FeeStatementRules.StatusFor(10m, 10m, Due, false, Due.AddDays(9)));
        Assert.Equal(FeeStatementStatus.Settled, FeeStatementRules.StatusFor(10m, 12m, Due, false, Due.AddDays(-1)));
        Assert.Equal(FeeStatementStatus.Settled, FeeStatementRules.StatusFor(0m, 0m, Due, false, Due.AddDays(-1)));
    }

    [Fact]
    public void Status_from_a_statement_reads_its_receipts()
    {
        var s = Statement(total: 10m);
        var receipts = new[] { Receipt(FeeReceiptStatus.Verified, 10m) };
        Assert.Equal(FeeStatementStatus.Settled, FeeStatementRules.StatusFor(s, receipts, Due.AddDays(-1)));

        var waiting = new[] { Receipt(FeeReceiptStatus.Submitted) };
        Assert.Equal(FeeStatementStatus.Submitted, FeeStatementRules.StatusFor(s, waiting, Due.AddDays(-1)));
    }

    [Fact]
    public void Only_an_unpaid_statement_past_its_due_date_freezes_a_tradie()
    {
        var now = new DateTime(2026, 12, 24, 2, 0, 5, DateTimeKind.Utc);
        FeeStatement S(DateTime due, decimal total = 10m, decimal verified = 0m) =>
            new() { DueAtUtc = due, TotalDue = total, AmountVerified = verified };

        Assert.False(FeeStatementRules.IsFrozen(new[]
        {
            S(now.AddHours(1)),                  // not due yet
            S(now.AddDays(-1), verified: 10m),   // paid in full
            S(now.AddDays(-1), total: 0m),       // nothing owed
        }, now));
        Assert.True(FeeStatementRules.IsFrozen(new[] { S(now.AddDays(-1), verified: 9.99m) }, now));
        // Due at 02:00:00 and swept at 02:00:05 the same day: frozen at once, no wait for the sweep.
        Assert.True(FeeStatementRules.IsFrozen(new[] { S(now.AddSeconds(-5)) }, now));
    }

    // ── Reference ────────────────────────────────────────────────────────────

    [Fact]
    public void Reference_replaces_both_placeholders_and_falls_back_to_the_default_format()
    {
        var end = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
        const string id = "a1b2c3d4-0000-1111-2222-333344445555";

        Assert.Equal("A1B2C3D4", FeeStatementRules.TradieCode(id));
        Assert.Equal("TH-A1B2C3D4-20261221", FeeStatementRules.BuildReference("TH-{TradieCode}-{PeriodEnd}", id, end));
        Assert.Equal("FEEA1B2C3D4", FeeStatementRules.BuildReference(null, id, end));
        Assert.Equal("FEEA1B2C3D4", FeeStatementRules.BuildReference("  ", id, end));
        Assert.Equal("Fees", FeeStatementRules.BuildReference("Fees", id, end));
    }
}

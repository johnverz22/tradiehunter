using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P13 (R3.3 / R3.4, T9.3): receipt arithmetic and the job effect of a review.</summary>
public class DirectReceiptRulesTests
{
    private static DirectPaymentReceipt R(decimal amount, DirectReceiptStatus status) =>
        new() { Amount = amount, Status = status };

    [Fact]
    public void Remaining_CountsSubmittedAndConfirmed_NotRejected()
    {
        var receipts = new[]
        {
            R(100m, DirectReceiptStatus.Confirmed),
            R(50m, DirectReceiptStatus.Submitted),
            R(80m, DirectReceiptStatus.Rejected),
        };

        Assert.Equal(102m, DirectReceiptRules.Remaining(252m, receipts));
    }

    [Fact]
    public void Remaining_NeverNegative()
    {
        Assert.Equal(0m, DirectReceiptRules.Remaining(10m, new[] { R(20m, DirectReceiptStatus.Confirmed) }));
    }

    [Theory]
    [InlineData("40.00", false)]
    [InlineData("40.01", true)]
    [InlineData("100.00", true)]
    public void WouldOverpay_IsStrictlyGreaterThanAmountDue(string newAmount, bool overpays)
    {
        var receipts = new[] { R(60m, DirectReceiptStatus.Confirmed) };

        Assert.Equal(overpays, DirectReceiptRules.WouldOverpay(
            100m, receipts, decimal.Parse(newAmount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Review_ConfirmedCoversAmountDue_Completes()
    {
        var receipts = new[] { R(252m, DirectReceiptStatus.Confirmed) };

        Assert.Equal(DirectReceiptRules.JobEffect.Complete, DirectReceiptRules.EffectOfReview(252m, receipts));
    }

    [Fact]
    public void Review_PartPaymentWithBalanceAndNothingWaiting_ReopensPayment()
    {
        var receipts = new[] { R(100m, DirectReceiptStatus.Confirmed) };

        Assert.Equal(DirectReceiptRules.JobEffect.ReopenPayment, DirectReceiptRules.EffectOfReview(252m, receipts));
    }

    [Fact]
    public void Review_AnotherReceiptStillWaiting_StaysInReview()
    {
        var receipts = new[] { R(100m, DirectReceiptStatus.Confirmed), R(50m, DirectReceiptStatus.Submitted) };

        Assert.Equal(DirectReceiptRules.JobEffect.None, DirectReceiptRules.EffectOfReview(252m, receipts));
    }

    [Fact]
    public void Review_AllRejected_ReopensPayment()
    {
        var receipts = new[] { R(252m, DirectReceiptStatus.Rejected) };

        Assert.Equal(DirectReceiptRules.JobEffect.ReopenPayment, DirectReceiptRules.EffectOfReview(252m, receipts));
    }

    [Fact]
    public void AutoConfirmAt_AddsHours_AtLeastOne()
    {
        var t = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal(t.AddHours(72), DirectReceiptRules.AutoConfirmAt(t, 72));
        Assert.Equal(t.AddHours(1), DirectReceiptRules.AutoConfirmAt(t, 0));
    }
}

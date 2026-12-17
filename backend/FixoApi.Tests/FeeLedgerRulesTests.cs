using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P13 (L4.2, T9.4): what the ledger entry for a completed job holds.</summary>
public class FeeLedgerRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 1, 0, 0, DateTimeKind.Utc);

    private static Job DirectJob(bool waived = false) => new()
    {
        Id = 42,
        FlowVersion = 2,
        PaymentMode = PaymentMode.Direct,
        MatchedTradieId = "tradie-1",
        LabourAmount = 200m,
        FinalAmount = 250m,
        FeeWaived = waived,
        FeeHomeownerAmount = 2m,
        FeeTradieAmount = 4m,
    };

    [Fact]
    public void Direct_Job_GetsEntryWithStoredAmounts()
    {
        var entry = FeeLedgerRules.Build(DirectJob(), Now);

        Assert.NotNull(entry);
        Assert.Equal(42, entry!.JobId);
        Assert.Equal("tradie-1", entry.TradieId);
        Assert.Equal(200m, entry.LabourBase);
        Assert.Equal(2m, entry.HomeownerFee);
        Assert.Equal(4m, entry.TradieFee);
        Assert.False(entry.Waived);
        Assert.Equal(Now, entry.CompletedAtUtc);
        Assert.Null(entry.StatementId);
    }

    [Fact]
    public void Waived_Job_GetsZeroEntry_EvenIfAmountsAreStored()
    {
        var entry = FeeLedgerRules.Build(DirectJob(waived: true), Now);

        Assert.NotNull(entry);
        Assert.True(entry!.Waived);
        Assert.Equal(0m, entry.HomeownerFee);
        Assert.Equal(0m, entry.TradieFee);
        Assert.Equal(200m, entry.LabourBase);
    }

    [Fact]
    public void Platform_Job_GetsNoEntry()
    {
        var job = DirectJob();
        job.PaymentMode = PaymentMode.Platform;

        Assert.Null(FeeLedgerRules.Build(job, Now));
    }

    [Fact]
    public void Job_WithoutTradie_GetsNoEntry()
    {
        var job = DirectJob();
        job.MatchedTradieId = null;

        Assert.Null(FeeLedgerRules.Build(job, Now));
    }

    [Fact]
    public void MissingAmounts_AreZero_NotNull()
    {
        var job = DirectJob();
        job.LabourAmount = null;
        job.FeeHomeownerAmount = null;
        job.FeeTradieAmount = null;

        var entry = FeeLedgerRules.Build(job, Now);

        Assert.Equal(0m, entry!.LabourBase);
        Assert.Equal(0m, entry.HomeownerFee);
        Assert.Equal(0m, entry.TradieFee);
    }
}

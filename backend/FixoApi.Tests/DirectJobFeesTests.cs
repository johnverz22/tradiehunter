using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

public class DirectJobFeesTests
{
    private static PaymentSettingsSnapshot Direct(bool trial = false) =>
        new() { Mode = PaymentMode.Direct, HomeownerPercent = 1m, TradiePercent = 2m, TrialActive = trial };

    private static Job Approved(PaymentSettingsSnapshot settings, int flow = 2)
    {
        var job = new Job { FlowVersion = flow, LabourAmount = 200m, AdjustmentsTotal = 50m, FinalAmount = 250m };
        DirectJobFees.Stamp(job, settings);
        return job;
    }

    [Theory]
    [InlineData(1, PaymentMode.Platform)]
    [InlineData(2, PaymentMode.Direct)]
    public void Stamp_UsesDirectOnlyOnFlowV2(int flow, PaymentMode expected) =>
        Assert.Equal(expected, Approved(Direct(), flow).PaymentMode);

    [Fact]
    public void Approval_ChargesLabourOnly_AndKeepsFinalAmount()
    {
        var job = Approved(Direct());

        DirectJobFees.ApplyAtApproval(job);

        Assert.Equal(2m, job.FeeHomeownerAmount);
        Assert.Equal(4m, job.FeeTradieAmount);
        Assert.Equal(252m, DirectJobFees.AmountDue(job));
        Assert.Equal(250m, job.FinalAmount);
    }

    [Fact]
    public void Approval_WaivedJob_StoresZero()
    {
        var job = Approved(Direct(trial: true));

        DirectJobFees.ApplyAtApproval(job);

        Assert.Equal(0m, job.FeeHomeownerAmount);
        Assert.Equal(250m, DirectJobFees.AmountDue(job));
    }

    [Fact]
    public void Approval_PlatformJob_StoresNothing()
    {
        var job = Approved(new PaymentSettingsSnapshot());

        DirectJobFees.ApplyAtApproval(job);

        Assert.Null(job.FeeHomeownerAmount);
        Assert.Null(DirectJobFees.AmountDue(job));
    }

    [Fact]
    public void Approval_IsComputedOnce()
    {
        var job = Approved(Direct());
        DirectJobFees.ApplyAtApproval(job);
        job.LabourAmount = 1000m;

        DirectJobFees.ApplyAtApproval(job);

        Assert.Equal(2m, job.FeeHomeownerAmount);
    }
}

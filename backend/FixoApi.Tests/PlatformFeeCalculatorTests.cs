using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P13 (T9.1): labour-only direct-mode fee maths.</summary>
public class PlatformFeeCalculatorTests
{
    [Fact]
    public void DefaultOnePercentEach()
    {
        var r = PlatformFeeCalculator.Compute(200m, 1m, 1m, waived: false);
        Assert.Equal(200m, r.LabourBase);
        Assert.Equal(2m, r.HomeownerFee);
        Assert.Equal(2m, r.TradieFee);
        Assert.Equal(4m, r.PlatformOwed);
    }

    [Fact]
    public void WaivedIsZeroButKeepsLabourBase()
    {
        var r = PlatformFeeCalculator.Compute(200m, 1m, 1m, waived: true);
        Assert.Equal(200m, r.LabourBase);
        Assert.Equal(0m, r.HomeownerFee);
        Assert.Equal(0m, r.TradieFee);
        Assert.Equal(0m, r.PlatformOwed);
    }

    [Theory]
    [InlineData("100.50", "1", "1.01")]   // 1.005 -> 1.01 (away from zero)
    [InlineData("0.50", "1", "0.01")]     // 0.005 -> 0.01
    [InlineData("33.33", "1", "0.33")]    // 0.3333 -> 0.33
    [InlineData("250", "2.5", "6.25")]
    [InlineData("0", "5", "0")]
    public void RoundsEachPortionToTheCentAwayFromZero(string labour, string percent, string expected)
    {
        var r = PlatformFeeCalculator.Compute(decimal.Parse(labour), decimal.Parse(percent), decimal.Parse(percent), false);
        Assert.Equal(decimal.Parse(expected), r.HomeownerFee);
        Assert.Equal(decimal.Parse(expected), r.TradieFee);
    }

    [Fact]
    public void PortionsAreIndependent()
    {
        var r = PlatformFeeCalculator.Compute(1000m, 2m, 0m, false);
        Assert.Equal(20m, r.HomeownerFee);
        Assert.Equal(0m, r.TradieFee);
    }

    [Fact]
    public void NegativeInputsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformFeeCalculator.Compute(-1m, 1m, 1m, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformFeeCalculator.Compute(1m, -1m, 1m, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformFeeCalculator.Compute(1m, 1m, -1m, false));
    }
}

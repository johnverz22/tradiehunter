using FixoApi.Services;
using Xunit;

public class InsuranceServiceLinkTests
{
    [Theory]
    [InlineData(true, new int[0], true)]   // flag only, nothing on file
    [InlineData(true, new[] { 0 }, true)]  // general certificate (0 stands for no service)
    [InlineData(true, new[] { 1 }, true)]  // linked to this service
    [InlineData(true, new[] { 2 }, false)] // linked to another service only
    [InlineData(true, new[] { 2, 0 }, true)]
    [InlineData(false, new[] { 1 }, false)]
    public void Cover_follows_the_service_link(bool hasInsurance, int[] links, bool expected) =>
        Assert.Equal(expected, InsuranceRules.Covers(
            hasInsurance, links.Select(l => l == 0 ? (int?)null : l).ToList(), serviceId: 1));
}

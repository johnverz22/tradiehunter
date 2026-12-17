using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>13b A8 — the admin card uses the same codes as the eligibility rule (F3.1).</summary>
public class EligibilityReasonTests
{
    private static readonly IReadOnlyList<TradieCredential> NoLicences = [];

    [Fact]
    public void Every_eligibility_rule_reason_has_a_distinct_snake_case_code()
    {
        var codes = Enum.GetValues<IneligibilityReason>().Select(EligibilityReasons.Code).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^[a-z_]+$", c));
        Assert.Equal("not_licensed", EligibilityReasons.Code(IneligibilityReason.NotLicensed));
    }

    [Fact]
    public void A_ready_tradie_has_no_reasons()
    {
        var rates = new[] { new RateFact(1, "Plumbing", false, null) };
        Assert.Empty(EligibilityReasons.ForProfile(true, true, true, true, true, rates, NoLicences));
    }

    [Fact]
    public void Each_problem_gets_its_own_code()
    {
        var reasons = EligibilityReasons.ForProfile(
            isActive: false, isVerified: false, isAvailable: false, online: false,
            hasLocation: false, rates: [], heldLicences: NoLicences);

        var codes = reasons.Select(r => r.Code).ToList();
        Assert.Contains("account_not_active", codes);
        Assert.Contains("unavailable", codes);
        Assert.Contains("no_location", codes);
        Assert.Contains("no_rate_for_service", codes);
        Assert.DoesNotContain("offline", codes); // unavailable already explains it
    }

    [Fact]
    public void Available_but_offline_is_reported_as_offline()
    {
        var rates = new[] { new RateFact(1, "Plumbing", false, null) };
        var r = EligibilityReasons.ForProfile(true, true, true, online: false, true, rates, NoLicences);
        Assert.Equal("offline", Assert.Single(r).Code);
    }

    [Fact]
    public void A_licence_from_the_wrong_board_leaves_the_service_not_licensed()
    {
        var rates = new[] { new RateFact(7, "Plumbing", true, "PGDB") };
        var ewrb = new TradieCredential { Type = CredentialType.License, LicenceBoard = "EWRB" };

        var r = Assert.Single(EligibilityReasons.ForProfile(true, true, true, true, true, rates, [ewrb]));

        Assert.Equal("not_licensed", r.Code);
        Assert.Equal(7, r.ServiceId);
        Assert.Contains("PGDB", r.Message);

        var pgdb = new TradieCredential { Type = CredentialType.License, LicenceBoard = "PGDB" };
        Assert.Empty(EligibilityReasons.ForProfile(true, true, true, true, true, rates, [pgdb]));
    }

    [Theory]
    [InlineData(true, false, true)]   // Direct job, no bank details: blocked
    [InlineData(true, true, false)]   // Direct job, has bank details: fine
    [InlineData(false, false, false)] // Platform job: payout details are not needed up front
    public void No_payment_details_only_blocks_when_required(bool required, bool hasDetails, bool blocked)
    {
        var rates = new[] { new RateFact(1, "Plumbing", false, null) };

        var reasons = EligibilityReasons.ForProfile(
            true, true, true, true, true, rates, NoLicences,
            requirePaymentDetails: required, hasPaymentDetails: hasDetails);

        Assert.Equal(blocked, reasons.Any(r => r.Code == "no_payment_details"));
    }
}

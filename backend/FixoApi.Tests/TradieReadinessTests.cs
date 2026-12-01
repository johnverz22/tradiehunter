using FixoApi.DTOs;
using FixoApi.Services;
using FixoApi.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FixoApi.Tests;

/// <summary>13b S1 — the readiness state and missing items.</summary>
public class TradieReadinessTests
{
    private static ReadinessFacts Complete(
        int pending = 1, int rejected = 0, int approved = 0,
        bool verified = false, bool active = true) => new(
        HasLocation: true, ScheduleDays: 5, HasTrade: true, RateCount: 2,
        PendingCredentials: pending, RejectedCredentials: rejected, ApprovedCredentials: approved,
        HasPayoutDetails: true, HasBusinessProfile: true,
        IsVerified: verified, IsActive: active);

    [Fact]
    public void Nothing_done_is_incomplete_and_lists_every_required_item()
    {
        var r = TradieReadiness.Evaluate(new ReadinessFacts(
            false, 0, false, 0, 0, 0, 0, false, false, false, true));
        Assert.Equal(TradieReadinessStates.Incomplete, r.State);
        Assert.Equal(
            new[] { "work_area", "hours", "trades_rates", "credentials", "payout" },
            r.Missing);
    }

    [Fact]
    public async Task A_new_tradie_with_no_profile_row_is_incomplete_not_an_error()
    {
        await using var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var r = await TradieReadiness.LoadAsync(db, "nobody");
        Assert.Equal(TradieReadinessStates.Incomplete, r.State);
        Assert.Contains("work_area", r.Missing);
    }

    [Fact]
    public void Business_profile_is_optional()
    {
        var r = TradieReadiness.Evaluate(Complete() with { HasBusinessProfile = false });
        Assert.DoesNotContain("business_profile", r.Missing);
        Assert.Equal(TradieReadinessStates.WaitingForReview, r.State);
    }

    [Fact]
    public void Everything_submitted_but_not_verified_waits_for_review()
    {
        var r = TradieReadiness.Evaluate(Complete());
        Assert.Equal(TradieReadinessStates.WaitingForReview, r.State);
        Assert.Empty(r.Missing);
    }

    [Fact]
    public void Only_rejected_documents_means_action_needed()
    {
        var r = TradieReadiness.Evaluate(Complete(pending: 0, rejected: 1));
        Assert.Equal(TradieReadinessStates.ActionNeeded, r.State);
        var creds = Assert.Single(r.Items, i => i.Code == "credentials");
        Assert.False(creds.Done);
        Assert.Equal("rejected", creds.Detail);
    }

    [Fact]
    public void A_rejected_file_beside_an_approved_one_does_not_block()
    {
        var r = TradieReadiness.Evaluate(Complete(pending: 0, rejected: 1, approved: 1, verified: true));
        Assert.Equal(TradieReadinessStates.Live, r.State);
    }

    [Fact]
    public void Verified_and_complete_is_live()
    {
        var r = TradieReadiness.Evaluate(Complete(pending: 0, approved: 1, verified: true));
        Assert.Equal(TradieReadinessStates.Live, r.State);
    }

    [Fact]
    public void Deactivated_account_is_never_live()
    {
        var r = TradieReadiness.Evaluate(Complete(pending: 0, approved: 1, verified: true, active: false));
        Assert.NotEqual(TradieReadinessStates.Live, r.State);
    }

    [Fact]
    public void Verified_but_missing_a_required_item_is_not_live()
    {
        var r = TradieReadiness.Evaluate(
            Complete(pending: 0, approved: 1, verified: true) with { ScheduleDays = 0 });
        Assert.Equal(TradieReadinessStates.Incomplete, r.State);
        Assert.Equal(new[] { "hours" }, r.Missing);
    }
}

/// <summary>13b S8 — the tradie's own radius narrows, never widens, the search radius.</summary>
public class EffectiveRadiusTests
{
    [Theory]
    [InlineData(25_000, 10, 10_000)]   // tradie narrower than the platform
    [InlineData(25_000, 40, 25_000)]   // tradie wider: platform still caps
    [InlineData(25_000, 0, 25_000)]    // unset
    [InlineData(50_000, 25, 25_000)]
    public void Effective_radius_is_the_smaller_positive_limit(
        double searchMetres, int serviceKm, double expected) =>
        Assert.Equal(expected, FixoApi.Services.Geo.EffectiveRadiusMetres(searchMetres, serviceKm));
}

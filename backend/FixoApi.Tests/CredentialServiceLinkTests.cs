using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Credentials tied to a service: what can be linked, what counts, and the staff warning.</summary>
public class CredentialServiceLinkTests
{
    private static readonly CredentialServiceRules.ServiceFact Plumbing =
        new(1, "Plumbing", true, "PGDB", false, null);
    private static readonly CredentialServiceRules.ServiceFact Electrical =
        new(2, "Electrical", true, "EWRB", false, null);
    private static readonly CredentialServiceRules.ServiceFact Carpentry =
        new(3, "Carpentry", false, null, true, "Certification");
    private static readonly IReadOnlyList<CredentialServiceRules.ServiceFact> All = [Plumbing, Electrical, Carpentry];

    private static IReadOnlySet<int> Offers(params int[] ids) => ids.ToHashSet();

    [Theory]
    [InlineData(CredentialType.License, true)]
    [InlineData(CredentialType.Insurance, true)]
    [InlineData(CredentialType.Certification, true)]
    [InlineData(CredentialType.Identity, false)]
    [InlineData(CredentialType.Other, false)]
    public void Only_trade_documents_can_link_to_a_service(CredentialType type, bool expected) =>
        Assert.Equal(expected, CredentialServiceRules.CanLinkToService(type));

    [Fact]
    public void Required_types_round_trip_and_ignore_licence_and_insurance()
    {
        Assert.Equal("Certification,Other",
            CredentialServiceRules.Serialise([CredentialType.Other, CredentialType.Certification, CredentialType.Certification]));
        Assert.Null(CredentialServiceRules.Serialise([]));
        Assert.Equal([CredentialType.Certification], CredentialServiceRules.ParseRequired("Certification,License,bogus"));

        var (types, error) = CredentialServiceRules.ParseRequest(["License"]);
        Assert.Null(types);
        Assert.NotNull(error);
    }

    [Fact]
    public void A_licence_linked_to_one_service_does_not_cover_another()
    {
        var c = new TradieCredential { ServiceId = 1 };
        Assert.True(LicenceRules.CoversService(c, 1, legacyFallback: false));
        Assert.False(LicenceRules.CoversService(c, 2, legacyFallback: true));
    }

    [Fact]
    public void An_unlinked_licence_covers_any_service_only_while_the_legacy_fallback_is_on()
    {
        var legacy = new TradieCredential { ServiceId = null };
        Assert.True(LicenceRules.CoversService(legacy, 2, legacyFallback: true));
        Assert.False(LicenceRules.CoversService(legacy, 2, legacyFallback: false));
    }

    [Fact]
    public void Ewrb_licence_with_plumbing_offered_warns_about_the_board()
    {
        var warning = CredentialServiceRules.EligibilityWarning(
            CredentialType.License, 1, "EWRB", Offers(1), All);
        Assert.Contains("PGDB", warning);
    }

    [Fact]
    public void A_linked_licence_warns_when_the_tradie_does_not_offer_that_service()
    {
        var warning = CredentialServiceRules.EligibilityWarning(
            CredentialType.License, 1, "PGDB", Offers(3), All);
        Assert.Contains("Plumbing", warning);
    }

    [Fact]
    public void An_unlinked_licence_warns_when_nothing_it_could_cover_is_offered()
    {
        var warning = CredentialServiceRules.EligibilityWarning(
            CredentialType.License, null, "PGDB", Offers(2, 3), All);
        Assert.Contains("Plumbing", warning);
        Assert.Null(CredentialServiceRules.EligibilityWarning(
            CredentialType.License, null, "PGDB", Offers(1), All));
    }

    [Fact]
    public void Identity_and_other_never_warn()
    {
        Assert.Null(CredentialServiceRules.EligibilityWarning(CredentialType.Identity, null, null, Offers(), All));
        Assert.Null(CredentialServiceRules.EligibilityWarning(CredentialType.Other, null, null, Offers(), All));
    }
}

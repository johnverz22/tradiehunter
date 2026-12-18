using FixoApi.Data;
using FixoApi.Enums;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace FixoApi.Services;

/// <summary>Why a tradie cannot take a piece of work.</summary>
public enum IneligibilityReason
{
    AccountNotActive,
    Unavailable,
    NoRateForService,
    NotLicensed,
    Blocked,
    OutOfArea,
    NoInsurance,
    /// <summary>A credential type staff require for this service (for example a certification) is not approved.</summary>
    MissingCredential,
    /// <summary>P13: a Direct-mode job pays the tradie straight into their account, so payout details must be on file.</summary>
    NoPaymentDetails,
    /// <summary>P13: a platform fee statement is past due and unpaid. Stops new work only.</summary>
    FeesOverdue,
}

/// <summary>
/// The one rule for "may this tradie be asked, quote or be booked". Callers turn the
/// reason into their own error; they must not tell a homeowner about a block.
/// </summary>
public static class TradieEligibility
{
    /// <summary>Radius used when Matching:RadiusKm is not configured.</summary>
    public const double DefaultRadiusKm = 25.0;

    /// <summary>
    /// Checks for a tradie being asked to take new work: account, availability, rate,
    /// licence, block and radius. The radius check is skipped when the job has no location.
    /// Pass <paramref name="requireAvailability"/> as false for a tradie answering an
    /// invitation: they were available when invited.
    /// </summary>
    public static async Task<IneligibilityReason?> CheckNewWorkAsync(
        FixoDbContext db, string tradieId, string homeownerId, int serviceId,
        Point? jobLocation, double radiusKm, bool requireAvailability = true,
        bool requirePaymentDetails = false)
    {
        var profile = await db.TradieProfiles
            .Where(p => p.UserId == tradieId)
            .Select(p => new { p.IsVerified, p.IsAvailable, p.Location, p.ServiceRadiusKm, IsActive = p.User.IsActive })
            .FirstOrDefaultAsync();

        if (profile is null || !profile.IsVerified || !profile.IsActive)
            return IneligibilityReason.AccountNotActive;
        if (await HasOverdueFeesAsync(db, tradieId))
            return IneligibilityReason.FeesOverdue;
        if (requireAvailability && !profile.IsAvailable)
            return IneligibilityReason.Unavailable;

        var hasRate = await db.TradieRates
            .AnyAsync(r => r.TradieProfile.UserId == tradieId && r.ServiceId == serviceId);
        if (!hasRate)
            return IneligibilityReason.NoRateForService;

        var trust = await CheckLicenceAndBlockAsync(db, tradieId, homeownerId, serviceId);
        if (trust != null)
            return trust;

        if (requirePaymentDetails && !await HasPaymentDetailsAsync(db, tradieId))
            return IneligibilityReason.NoPaymentDetails;

        if (jobLocation != null &&
            (profile.Location == null ||
             Geo.HaversineMetres(profile.Location, jobLocation) >
             Geo.EffectiveRadiusMetres(radiusKm * 1000.0, profile.ServiceRadiusKm)))
            return IneligibilityReason.OutOfArea;

        return null;
    }

    /// <summary>
    /// Re-check at the moment of booking, for things that can change after the tradie
    /// was asked: account, licence and block.
    /// </summary>
    public static async Task<IneligibilityReason?> CheckBookingAsync(
        FixoDbContext db, string tradieId, string homeownerId, int serviceId,
        bool requirePaymentDetails = false)
    {
        var active = await db.TradieProfiles
            .AnyAsync(p => p.UserId == tradieId && p.IsVerified && p.User.IsActive);
        if (!active)
            return IneligibilityReason.AccountNotActive;
        if (await HasOverdueFeesAsync(db, tradieId))
            return IneligibilityReason.FeesOverdue;

        var trust = await CheckLicenceAndBlockAsync(db, tradieId, homeownerId, serviceId);
        if (trust != null)
            return trust;

        return requirePaymentDetails && !await HasPaymentDetailsAsync(db, tradieId)
            ? IneligibilityReason.NoPaymentDetails
            : null;
    }

    /// <summary>
    /// P13 (Z6.2): the freeze. Applies to every new job, whichever way it is paid, and lifts by itself
    /// once nothing past due is left unpaid.
    /// </summary>
    public static Task<bool> HasOverdueFeesAsync(FixoDbContext db, string tradieId) =>
        db.FeeStatements.Where(FeeStatementRules.PastDue(DateTime.UtcNow)).AnyAsync(s => s.TradieId == tradieId);

    /// <summary>
    /// P13 (R3.6): the tradie's payout account (name and number) doubles as the pay-to account on a
    /// Direct job, so both must be filled in. Whether the payout bank check has verified them is not
    /// required here: the homeowner pays that account either way.
    /// </summary>
    public static Task<bool> HasPaymentDetailsAsync(FixoDbContext db, string tradieId) =>
        db.TradieProfiles.AnyAsync(p => p.UserId == tradieId
            && p.BankAccountName != null && p.BankAccountName != ""
            && p.BankAccountNumber != null && p.BankAccountNumber != "");

    private static async Task<IneligibilityReason?> CheckLicenceAndBlockAsync(
        FixoDbContext db, string tradieId, string homeownerId, int serviceId)
    {
        var gates = await db.Services
            .Where(s => s.Id == serviceId)
            .Select(s => new { s.RequiresLicence, s.LicenceBoard, s.RequiresInsurance, s.RequiredCredentialTypes })
            .FirstOrDefaultAsync();
        var licenceService = gates is { RequiresLicence: true } ? gates : null;
        if (licenceService != null)
        {
            var licBoard = LicenceRules.NormaliseBoard(licenceService.LicenceBoard);
            var licNow = DateTime.UtcNow;
            var licLegacy = LicenceRules.LegacyFallbackEnabled;
            var licensed = await db.TradieCredentials.AnyAsync(c =>
                c.TradieProfile.UserId == tradieId &&
                c.Status == CredentialStatus.Approved &&
                c.Type == CredentialType.License &&
                (c.ServiceId == serviceId || (c.ServiceId == null && licLegacy)) &&
                (licBoard == null || c.LicenceBoard == licBoard) &&
                (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > licNow));
            if (!licensed)
                return IneligibilityReason.NotLicensed;
        }

        // 13b A10: a service staff marked "requires insurance" needs a current approved certificate.
        // HasInsurance is kept in step with the certificates (review and the expiry job).
        if (gates is { RequiresInsurance: true })
        {
            if (!await InsuranceRules.CoversAsync(db, tradieId, serviceId))
                return IneligibilityReason.NoInsurance;
        }

        if (!await HoldsRequiredCredentialsAsync(db, tradieId, serviceId, gates?.RequiredCredentialTypes))
            return IneligibilityReason.MissingCredential;

        var blocked = await db.UserBlocks.AnyAsync(b =>
            (b.BlockerId == homeownerId && b.BlockedId == tradieId) ||
            (b.BlockerId == tradieId && b.BlockedId == homeownerId));
        return blocked ? IneligibilityReason.Blocked : null;
    }

    /// <summary>
    /// Extra credential types staff require for a service (Certification / Other). A credential linked to
    /// a different service does not count; unlinked ones count while the legacy fallback is on (Other is
    /// never linked, so it always counts).
    /// </summary>
    public static async Task<bool> HoldsRequiredCredentialsAsync(
        FixoDbContext db, string tradieId, int serviceId, string? requiredCredentialTypes)
    {
        var requiredTypes = CredentialServiceRules.ParseRequired(requiredCredentialTypes);
        if (requiredTypes.Count == 0) return true;

        var reqNow = DateTime.UtcNow;
        var reqLegacy = LicenceRules.LegacyFallbackEnabled;
        foreach (var requiredType in requiredTypes)
        {
            var holds = await db.TradieCredentials.AnyAsync(c =>
                c.TradieProfile.UserId == tradieId &&
                c.Status == CredentialStatus.Approved &&
                c.Type == requiredType &&
                (c.ServiceId == serviceId || (c.ServiceId == null && (reqLegacy || requiredType == CredentialType.Other))) &&
                (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > reqNow));
            if (!holds) return false;
        }
        return true;
    }
}

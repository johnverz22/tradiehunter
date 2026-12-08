using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// Whether a tradie's insurance covers one service. A certificate with no service is general cover.
/// Certificates linked to services cover only those. With no current certificate on file the
/// <see cref="TradieProfile.HasInsurance"/> flag alone decides, as before the link existed.
/// </summary>
public static class InsuranceRules
{
    public static bool Covers(bool hasInsurance, IReadOnlyCollection<int?> currentLinks, int serviceId) =>
        hasInsurance && (currentLinks.Count == 0 || currentLinks.Any(l => l == null || l == serviceId));

    /// <summary>Service links of the approved, unexpired certificates among already loaded credentials.</summary>
    public static List<int?> CurrentLinks(IEnumerable<TradieCredential> credentials, DateTime nowUtc) =>
        credentials
            .Where(c => c.Type == CredentialType.Insurance && c.Status == CredentialStatus.Approved &&
                        (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > nowUtc))
            .Select(c => c.ServiceId)
            .ToList();

    public static Task<List<int?>> LoadCurrentLinksAsync(
        FixoDbContext db, string tradieId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return db.TradieCredentials
            .Where(c => c.TradieProfile.UserId == tradieId &&
                        c.Type == CredentialType.Insurance &&
                        c.Status == CredentialStatus.Approved &&
                        (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > now))
            .Select(c => c.ServiceId)
            .ToListAsync(ct);
    }

    public static async Task<bool> CoversAsync(FixoDbContext db, string tradieId, int serviceId)
    {
        var insured = await db.TradieProfiles.AnyAsync(p => p.UserId == tradieId && p.HasInsurance);
        return Covers(insured, await LoadCurrentLinksAsync(db, tradieId), serviceId);
    }
}

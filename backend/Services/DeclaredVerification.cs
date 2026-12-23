using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>What a tradie states about a credential when there is no staff check.</summary>
public sealed record CredentialDeclaration(
    string? LicenceBoard = null, string? LicenceClass = null, string? LicenceNumber = null, DateTime? ExpiresOn = null);

/// <summary>
/// P14 (SPECS §16): approval without staff. Identity is approved automatically and complete
/// uploads become <see cref="CredentialStatus.Declared"/>. A staff rejection is never undone.
/// </summary>
public static class DeclaredVerification
{
    public const int MaxBoardLength = 20;
    public const int MaxClassLength = 50;
    public const int MaxNumberLength = 50;

    /// <summary>A new tradie profile, already verified while staff verification is off.</summary>
    public static async Task<TradieProfile> NewProfileAsync(
        FixoDbContext db, string userId, CancellationToken ct = default)
    {
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(db, ct);
        return new TradieProfile
        {
            UserId = userId,
            IsVerified = !adminEnabled,
            VerificationSource = adminEnabled ? null : Enums.VerificationSource.Auto,
        };
    }

    /// <summary>An Identity document was rejected and none is approved.</summary>
    public static async Task<bool> IdentityRejectedAsync(
        FixoDbContext db, int profileId, CancellationToken ct = default)
    {
        var statuses = await db.TradieCredentials
            .Where(c => c.TradieProfileId == profileId && c.Type == CredentialType.Identity)
            .Select(c => c.Status)
            .ToListAsync(ct);
        return statuses.Contains(CredentialStatus.Rejected) && !statuses.Contains(CredentialStatus.Approved);
    }

    /// <summary>Staff already rejected a licence with this number, so declaring it again needs them.</summary>
    public static async Task<bool> LicenceNumberRejectedAsync(
        FixoDbContext db, int profileId, string number, CancellationToken ct = default)
    {
        var rejected = await db.TradieCredentials
            .Where(c => c.TradieProfileId == profileId && c.Type == CredentialType.License &&
                        c.Status == CredentialStatus.Rejected && c.LicenceNumber != null)
            .Select(c => c.LicenceNumber!)
            .ToListAsync(ct);
        return rejected.Any(n => string.Equals(n.Trim(), number.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether a credential has what it needs to count without a staff check.</summary>
    public static bool IsComplete(TradieCredential c, DateTime nowUtc) => c.Type switch
    {
        CredentialType.License =>
            !string.IsNullOrWhiteSpace(c.LicenceBoard) && !string.IsNullOrWhiteSpace(c.LicenceNumber) &&
            c.LicenceExpiresUtc > nowUtc,
        CredentialType.Insurance => c.LicenceExpiresUtc > nowUtc,
        CredentialType.Identity => !string.IsNullOrEmpty(c.FileKey),
        _ => true,
    };

    /// <summary>
    /// Applies a declaration to a new credential. Returns an error message, or null when accepted.
    /// An upload with no details at all is accepted and left incomplete (older app builds).
    /// </summary>
    public static string? Apply(TradieCredential cred, CredentialDeclaration d, DateTime nowUtc)
    {
        var hasFile = !string.IsNullOrEmpty(cred.FileKey);
        var board = LicenceRules.NormaliseBoard(d.LicenceBoard);
        var number = d.LicenceNumber?.Trim();
        var licenceClass = d.LicenceClass?.Trim();
        var isLicence = cred.Type == CredentialType.License;
        var isInsurance = cred.Type == CredentialType.Insurance;

        if (cred.Type == CredentialType.Identity && !hasFile)
            return "Identity needs a file.";
        if (!isLicence && !isInsurance) return null;

        var anyDetail = d.ExpiresOn != null ||
                        (isLicence && (board != null || !string.IsNullOrEmpty(number)));
        if (!anyDetail && hasFile) return null;

        if (isLicence && (board == null || string.IsNullOrEmpty(number) || d.ExpiresOn == null))
            return "A licence needs the board, licence number and expiry date.";
        if (isInsurance && d.ExpiresOn == null)
            return "Insurance needs the expiry date on the certificate.";
        if (isLicence && (board!.Length > MaxBoardLength || number!.Length > MaxNumberLength ||
                          licenceClass?.Length > MaxClassLength))
            return "One of the licence details is too long.";

        var expires = LicenceRules.ExpiryInstant(d.ExpiresOn!.Value);
        if (expires <= nowUtc)
            return isLicence ? "That licence has already expired." : "That insurance certificate has already expired.";

        cred.LicenceExpiresUtc = expires;
        if (isLicence)
        {
            cred.LicenceBoard = board;
            cred.LicenceNumber = number;
            cred.LicenceClass = string.IsNullOrEmpty(licenceClass) ? null : licenceClass;
        }
        return null;
    }

    /// <summary>
    /// E2.4: approves unverified tradies staff have not decided on, and turns complete pending
    /// uploads into declared ones. Safe to run any number of times. Does nothing while staff
    /// verification is on.
    /// </summary>
    public static async Task<(int Profiles, int Credentials)> BackfillAsync(
        FixoDbContext db, CancellationToken ct = default)
    {
        if (await VerificationSettings.IsAdminEnabledAsync(db, ct)) return (0, 0);
        var now = DateTime.UtcNow;

        var unverified = await db.TradieProfiles
            .Where(p => !p.IsVerified &&
                        (p.VerificationSource == null || p.VerificationSource != Enums.VerificationSource.Staff))
            .ToListAsync(ct);
        var approved = 0;
        foreach (var p in unverified)
        {
            if (await IdentityRejectedAsync(db, p.Id, ct)) continue;
            p.IsVerified = true;
            p.VerificationSource = Enums.VerificationSource.Auto;
            approved++;
        }

        var pending = await db.TradieCredentials
            .Include(c => c.TradieProfile)
            .Where(c => c.Status == CredentialStatus.Pending)
            .ToListAsync(ct);
        var declared = 0;
        foreach (var c in pending)
        {
            if (!IsComplete(c, now)) continue;
            if (c.Type == CredentialType.Identity && await IdentityRejectedAsync(db, c.TradieProfileId, ct)) continue;
            if (c.Type == CredentialType.License &&
                await LicenceNumberRejectedAsync(db, c.TradieProfileId, c.LicenceNumber!, ct)) continue;
            c.Status = CredentialStatus.Declared;
            if (c.Type == CredentialType.Insurance) c.TradieProfile.HasInsurance = true;
            declared++;
        }

        if (approved + declared > 0) await db.SaveChangesAsync(ct);
        return (approved, declared);
    }
}

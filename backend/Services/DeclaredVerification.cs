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
/// uploads become <see cref="CredentialStatus.Declared"/>. A staff rejection is never undone:
/// after one, that kind of credential waits for staff until they approve one.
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

    /// <summary>
    /// BE-20: staff rejected a credential of this type and have not approved one since.
    /// Per type, not per service, because the tradie chooses the service link on upload.
    /// </summary>
    public static async Task<bool> TypeRejectedAsync(
        FixoDbContext db, int profileId, CredentialType type, CancellationToken ct = default)
    {
        var reviewed = await db.TradieCredentials
            .Where(c => c.TradieProfileId == profileId && c.Type == type &&
                        (c.Status == CredentialStatus.Rejected || c.Status == CredentialStatus.Approved))
            .Select(c => new { c.Status, c.ReviewedAtUtc })
            .ToListAsync(ct);

        DateTime? Latest(CredentialStatus status) => reviewed
            .Where(c => c.Status == status)
            .Select(c => (DateTime?)(c.ReviewedAtUtc ?? DateTime.MinValue))
            .Max();

        var rejected = Latest(CredentialStatus.Rejected);
        if (rejected == null) return false;
        var approved = Latest(CredentialStatus.Approved);
        return approved == null || approved <= rejected;
    }

    /// <summary>
    /// BE-20: staff rejected this licence number on any account, or another active tradie already
    /// holds it, so declaring it needs staff. A rejected row with no board matches on number alone.
    /// </summary>
    public static async Task<bool> LicenceNumberNeedsStaffAsync(
        FixoDbContext db, int profileId, string? board, string number, CancellationToken ct = default)
    {
        var numbers = await db.TradieCredentials
            .Where(c => c.Type == CredentialType.License && c.LicenceNumber != null &&
                        ((c.Status == CredentialStatus.Rejected &&
                          (c.LicenceBoard == board || c.LicenceBoard == null)) ||
                         (c.LicenceBoard == board && c.TradieProfileId != profileId &&
                          c.TradieProfile.User.IsActive &&
                          (c.Status == CredentialStatus.Declared || c.Status == CredentialStatus.Approved))))
            .Select(c => c.LicenceNumber!)
            .ToListAsync(ct);
        var wanted = ComparableNumber(number);
        return numbers.Any(n => ComparableNumber(n) == wanted);
    }

    /// <summary>"E 123-4" and "e1234" are the same licence.</summary>
    private static string ComparableNumber(string number) =>
        new(number.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// BE-20: whether a new or waiting credential must be decided by staff. Also covers a manual
    /// verification staff removed, which leaves the profile unverified with a Staff decision.
    /// </summary>
    public static async Task<bool> NeedsStaffAsync(
        FixoDbContext db, TradieCredential c, CancellationToken ct = default)
    {
        if (await TypeRejectedAsync(db, c.TradieProfileId, c.Type, ct)) return true;
        if (c.Type == CredentialType.License && c.LicenceNumber != null &&
            await LicenceNumberNeedsStaffAsync(db, c.TradieProfileId, c.LicenceBoard, c.LicenceNumber, ct))
            return true;
        if (c.Type != CredentialType.Identity) return false;
        return await db.TradieProfiles.AnyAsync(p => p.Id == c.TradieProfileId && !p.IsVerified &&
                                                     p.VerificationSource == Enums.VerificationSource.Staff, ct);
    }

    /// <summary>Whether a credential has what it needs to count without a staff check.</summary>
    public static bool IsComplete(TradieCredential c, DateTime nowUtc) => c.Type switch
    {
        CredentialType.License =>
            !string.IsNullOrWhiteSpace(c.LicenceBoard) && !string.IsNullOrWhiteSpace(c.LicenceNumber) &&
            c.LicenceExpiresUtc > nowUtc,
        CredentialType.Insurance => c.LicenceExpiresUtc > nowUtc,
        // Identity, certifications and anything else have no details to declare, only the file.
        _ => !string.IsNullOrEmpty(c.FileKey),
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

        // BE-20: only an active account with a confirmed email is approved without staff.
        var unverified = await db.TradieProfiles
            .Where(p => !p.IsVerified && p.User.IsActive && p.User.EmailVerified &&
                        (p.VerificationSource == null || p.VerificationSource != Enums.VerificationSource.Staff))
            .ToListAsync(ct);
        var approved = 0;
        foreach (var p in unverified)
        {
            if (await TypeRejectedAsync(db, p.Id, CredentialType.Identity, ct)) continue;
            p.IsVerified = true;
            p.VerificationSource = Enums.VerificationSource.Auto;
            approved++;
        }

        var pending = await db.TradieCredentials
            .Include(c => c.TradieProfile)
            .Where(c => c.Status == CredentialStatus.Pending &&
                        c.TradieProfile.User.IsActive && c.TradieProfile.User.EmailVerified)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);
        var declared = 0;
        // Nothing is saved until the end, so the query above cannot see numbers declared in this run.
        var claimed = new Dictionary<(string? Board, string Number), int>();
        foreach (var c in pending)
        {
            if (!IsComplete(c, now)) continue;
            if (await NeedsStaffAsync(db, c, ct)) continue;
            if (c.Type == CredentialType.License)
            {
                var key = (c.LicenceBoard, ComparableNumber(c.LicenceNumber!));
                if (!claimed.TryAdd(key, c.TradieProfileId) && claimed[key] != c.TradieProfileId) continue;
            }
            c.Status = CredentialStatus.Declared;
            if (c.Type == CredentialType.Insurance) c.TradieProfile.HasInsurance = true;
            declared++;
        }

        if (approved + declared > 0) await db.SaveChangesAsync(ct);
        return (approved, declared);
    }
}

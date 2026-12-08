using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// 13b A2 — what makes a licence count for a service. An approved licence must come from the
/// board the service names (an EWRB licence cannot open plumbing) and must not have expired.
/// A service with no board set accepts a licence from any board. The same conditions are written
/// inline in the EF queries (they need to translate to SQL); this is the in-memory twin and the
/// place the rule is defined.
/// </summary>
public static class LicenceRules
{
    /// <summary>
    /// Credentials linked to a service count only for that service. A licence with no service link
    /// (uploaded before the link existed) still counts by board while this is true. Set from
    /// <c>Matching:LegacyLicenceFallback</c> at startup (default true); switch it off once staff have
    /// linked the existing licences. EF queries read this value into a local first.
    /// </summary>
    public static bool LegacyFallbackEnabled { get; set; } = true;

    /// <summary>In-memory twin of the inline <c>ServiceId == x || (ServiceId == null &amp;&amp; legacy)</c> test.</summary>
    public static bool CoversService(TradieCredential c, int serviceId, bool legacyFallback) =>
        c.ServiceId == serviceId || (c.ServiceId == null && legacyFallback);

    public static string? NormaliseBoard(string? board) =>
        string.IsNullOrWhiteSpace(board) ? null : board.Trim().ToUpperInvariant();

    /// <summary>A licence is valid through its expiry day, so it stops counting at the end of that day (UTC).</summary>
    public static DateTime ExpiryInstant(DateTime expiresOn) =>
        DateTime.SpecifyKind(expiresOn.Date.AddDays(1), DateTimeKind.Utc);

    public static bool Satisfies(TradieCredential c, string? serviceBoard, DateTime nowUtc, int? serviceId = null) =>
        (serviceId == null || CoversService(c, serviceId.Value, LegacyFallbackEnabled)) &&
        c.Status == Enums.CredentialStatus.Approved &&
        c.Type == Enums.CredentialType.License &&
        (serviceBoard == null || c.LicenceBoard == serviceBoard) &&
        (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > nowUtc);

    /// <summary>
    /// 13b A9: an approved Insurance certificate counts for the badge until its expiry day ends.
    /// A certificate approved before expiry dates existed has no date and keeps counting.
    /// Insurance reuses <c>LicenceExpiresUtc</c> as its expiry date; the licence rules above only
    /// look at <c>License</c> credentials, so the two never mix.
    /// </summary>
    public static bool IsCurrentInsurance(TradieCredential c, DateTime nowUtc) =>
        c.Status == Enums.CredentialStatus.Approved &&
        c.Type == Enums.CredentialType.Insurance &&
        (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > nowUtc);
}

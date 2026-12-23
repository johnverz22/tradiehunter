using FixoApi.Enums;
using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// P14 (E2.2): the one rule for which credential statuses count towards matching, quoting and
/// badges. <c>Declared</c> counts whatever the staff setting says: switching staff review back on
/// keeps declared items working while they wait in the queue.
/// </summary>
public static class CredentialStatuses
{
    public static bool Counts(CredentialStatus status) =>
        status is CredentialStatus.Approved or CredentialStatus.Declared;

    /// <summary>
    /// SQL twin of <see cref="Counts"/>. Assign it to a local before using it inside another query,
    /// so EF inlines it.
    /// </summary>
    public static IQueryable<TradieCredential> WhereCounts(this IQueryable<TradieCredential> credentials) =>
        credentials.Where(c => c.Status == CredentialStatus.Approved || c.Status == CredentialStatus.Declared);

    /// <summary>What staff still have to look at. Declared items join only while staff review is on.</summary>
    public static IQueryable<TradieCredential> WhereAwaitingReview(
        this IQueryable<TradieCredential> credentials, bool adminEnabled) =>
        adminEnabled
            ? credentials.Where(c => c.Status == CredentialStatus.Pending || c.Status == CredentialStatus.Declared)
            : credentials.Where(c => c.Status == CredentialStatus.Pending);
}

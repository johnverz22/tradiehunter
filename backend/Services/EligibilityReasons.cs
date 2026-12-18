using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>One reason a tradie is not offered work, as the admin eligibility card shows it (13b A8).</summary>
public sealed record EligibilityReason(string Code, string Message, int? ServiceId = null, string? ServiceName = null);

/// <summary>A priced service with the facts the licence rule needs.</summary>
public sealed record RateFact(int ServiceId, string ServiceName, bool RequiresLicence, string? LicenceBoard,
    bool RequiresInsurance = false);

/// <summary>
/// 13b A8 — the codes used by <see cref="TradieEligibility"/> (F3.1), written as stable strings,
/// plus the profile-level reasons the card adds because it has no job to check against.
/// </summary>
public static class EligibilityReasons
{
    public const string AccountNotActive = "account_not_active";
    public const string Unavailable = "unavailable";
    public const string NoRateForService = "no_rate_for_service";
    public const string NotLicensed = "not_licensed";
    public const string Blocked = "blocked";
    public const string OutOfArea = "out_of_area";
    public const string NoInsurance = "no_insurance";
    public const string MissingCredential = "missing_credential";
    /// <summary>P13: payout bank details missing; only blocks Direct-mode jobs.</summary>
    public const string NoPaymentDetails = "no_payment_details";

    /// <summary>P13: unpaid platform fees past their due date; no new work until paid.</summary>
    public const string FeesOverdue = "fees_overdue";

    public const string FeesOverdueMessage = "Platform fees are overdue. New work is paused until they are paid.";

    // Profile-level only: there is no job location or homeowner to test against here.
    public const string NoLocation = "no_location";
    public const string Offline = "offline";

    public static string Code(IneligibilityReason reason) => reason switch
    {
        IneligibilityReason.AccountNotActive => AccountNotActive,
        IneligibilityReason.Unavailable => Unavailable,
        IneligibilityReason.NoRateForService => NoRateForService,
        IneligibilityReason.NotLicensed => NotLicensed,
        IneligibilityReason.Blocked => Blocked,
        IneligibilityReason.OutOfArea => OutOfArea,
        IneligibilityReason.NoInsurance => NoInsurance,
        IneligibilityReason.MissingCredential => MissingCredential,
        IneligibilityReason.NoPaymentDetails => NoPaymentDetails,
        IneligibilityReason.FeesOverdue => FeesOverdue,
        _ => reason.ToString(),
    };

    /// <summary>
    /// Why this tradie would not be suggested right now. Empty means offerable. Mirrors the
    /// gates in <see cref="TradieEligibility"/> that do not depend on a particular job.
    /// </summary>
    public static IReadOnlyList<EligibilityReason> ForProfile(
        bool isActive, bool isVerified, bool isAvailable, bool online, bool hasLocation,
        IReadOnlyList<RateFact> rates, IReadOnlyList<TradieCredential> heldLicences,
        bool hasInsurance = true, IReadOnlyCollection<int?>? insuranceLinks = null,
        bool requirePaymentDetails = false, bool hasPaymentDetails = true, bool feesOverdue = false)
    {
        var reasons = new List<EligibilityReason>();
        if (!isActive)
            reasons.Add(new(AccountNotActive, "Account is deactivated."));
        if (feesOverdue)
            reasons.Add(new(FeesOverdue, FeesOverdueMessage));
        if (!isVerified)
            reasons.Add(new(AccountNotActive, "Not verified: no approved Identity document and not verified by staff."));
        if (!isAvailable)
            reasons.Add(new(Unavailable, "Tradie has switched availability off in the app."));
        else if (!online)
            reasons.Add(new(Offline, "Tradie is marked available but app is currently offline."));
        if (!hasLocation)
            reasons.Add(new(NoLocation, "No service location set."));
        if (rates.Count == 0)
            reasons.Add(new(NoRateForService, "No services/rates listed."));
        // P13 (R3.6): only while Direct mode is on. The tradie is paid straight into this account.
        if (requirePaymentDetails && !hasPaymentDetails)
            reasons.Add(new(NoPaymentDetails, "Add your bank account details to take direct-payment jobs."));

        foreach (var r in rates.Where(r => r.RequiresLicence))
        {
            var board = LicenceRules.NormaliseBoard(r.LicenceBoard);
            if (heldLicences.Any(c => LicenceRules.CoversService(c, r.ServiceId, LicenceRules.LegacyFallbackEnabled) &&
                                      (board == null || c.LicenceBoard == board))) continue;
            var needs = board == null ? "a valid licence" : $"a valid {board} licence";
            reasons.Add(new(NotLicensed, $"{r.ServiceName} is hidden until {needs} is approved.",
                r.ServiceId, r.ServiceName));
        }

        // 13b A10: services that require insurance stay hidden until a current certificate is approved.
        foreach (var r in rates.Where(r =>
                     r.RequiresInsurance && !InsuranceRules.Covers(hasInsurance, insuranceLinks ?? [], r.ServiceId)))
            reasons.Add(new(NoInsurance, $"{r.ServiceName} is hidden until a current insurance certificate is approved.",
                r.ServiceId, r.ServiceName));
        return reasons;
    }

    /// <summary>
    /// Splits the reasons into profile-level blocks (no <see cref="EligibilityReason.ServiceId"/>)
    /// and per-service blocks, then counts how many of the tradie's services remain offerable.
    /// A tradie is offerable when no profile-level reason applies and at least one service is
    /// not blocked — matching what <see cref="TradieEligibility"/> would allow per job.
    /// </summary>
    public static (bool ProfileBlocked, int OfferableServiceCount) Offerability(
        IReadOnlyList<EligibilityReason> reasons, IEnumerable<int> serviceIds)
    {
        var blocked = reasons.Where(r => r.ServiceId.HasValue)
            .Select(r => r.ServiceId!.Value).ToHashSet();
        var offerable = serviceIds.Distinct().Count(id => !blocked.Contains(id));
        return (reasons.Any(r => r.ServiceId == null), offerable);
    }
}

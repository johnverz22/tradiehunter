using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>Plain facts about a tradie, gathered once so the rule below is testable without a database.</summary>
public sealed record ReadinessFacts(
    bool HasLocation,
    int ScheduleDays,
    bool HasTrade,
    int RateCount,
    int PendingCredentials,
    int RejectedCredentials,
    int ApprovedCredentials,
    bool HasPayoutDetails,
    bool HasBusinessProfile,
    bool IsVerified,
    bool IsActive,
    // 13b D3: an Identity document (pending or approved) is needed before review can start.
    // Defaults to true so callers that do not care (and verified legacy tradies) are unaffected.
    bool IdentitySubmitted = true,
    bool FeesOverdue = false,
    // P14: with staff verification off, being verified is enough; uploads are optional.
    bool StaffReview = true);

/// <summary>
/// 13b S1 — one answer to "where is this tradie in setup". The app checklist and the
/// admin eligibility card both read it.
/// </summary>
public static class TradieReadiness
{
    public const string WorkArea = "work_area";
    public const string Hours = "hours";
    public const string TradesRates = "trades_rates";
    public const string Credentials = "credentials";
    public const string Payout = "payout";
    public const string BusinessProfile = "business_profile";

    public static TradieReadinessDto Evaluate(ReadinessFacts f)
    {
        var credentialsDone = f.StaffReview
            ? f.PendingCredentials + f.ApprovedCredentials > 0 && f.IdentitySubmitted
            : f.IsVerified;
        string? credentialsDetail = null;
        if (f.RejectedCredentials > 0 && f.ApprovedCredentials == 0)
            credentialsDetail = "rejected";
        else if (!credentialsDone)
            credentialsDetail = f.IdentitySubmitted ? "missing" : "identity_missing";
        else if (f.ApprovedCredentials == 0)
            credentialsDetail = "pending";

        var items = new List<ReadinessItemDto>
        {
            Item(WorkArea, f.HasLocation, true, f.HasLocation ? null : "missing"),
            Item(Hours, f.ScheduleDays > 0, true, f.ScheduleDays > 0 ? null : "missing"),
            Item(TradesRates, f.HasTrade && f.RateCount > 0, true,
                f.HasTrade && f.RateCount > 0 ? null : "missing"),
            Item(Credentials, credentialsDone && credentialsDetail != "rejected", true, credentialsDetail),
            Item(Payout, f.HasPayoutDetails, true, f.HasPayoutDetails ? null : "missing"),
            Item(BusinessProfile, f.HasBusinessProfile, false, f.HasBusinessProfile ? null : "missing"),
        };

        var missing = items.Where(i => i.Required && !i.Done).Select(i => i.Code).ToList();

        string state;
        if (f.IsVerified && f.IsActive && missing.Count == 0)
            state = TradieReadinessStates.Live;
        else if (f.RejectedCredentials > 0 && f.ApprovedCredentials == 0)
            state = TradieReadinessStates.ActionNeeded;
        else if (missing.Count == 0)
            state = TradieReadinessStates.WaitingForReview;
        else
            state = TradieReadinessStates.Incomplete;

        return new TradieReadinessDto
        {
            State = state, Items = items, Missing = missing,
            Blocks = f.FeesOverdue ? [EligibilityReasons.FeesOverdue] : [],
        };
    }

    public static async Task<TradieReadinessDto> LoadAsync(FixoDbContext db, string userId)
    {
        var p = await db.TradieProfiles
            .Where(x => x.UserId == userId)
            .Select(x => new
            {
                x.Id,
                x.Location,
                x.TradeType,
                x.BusinessName,
                x.BankAccountName,
                x.BankAccountNumber,
                x.IsVerified,
                IsActive = x.User.IsActive,
            })
            .FirstOrDefaultAsync();
        // A brand-new tradie has no profile row yet (PUT /api/profile creates it):
        // everything is still to do, which is the honest answer rather than a 404.
        var staffReview = await VerificationSettings.IsAdminEnabledAsync(db);
        if (p is null)
            return Evaluate(new ReadinessFacts(
                false, 0, false, 0, 0, 0, 0, false, false, false, true, StaffReview: staffReview));

        var scheduleDays = await db.TradieSchedules.CountAsync(s => s.TradieProfileId == p.Id);
        var rateCount = await db.TradieRates.CountAsync(r => r.TradieProfileId == p.Id);
        var hasIdentity = await db.TradieCredentials.AnyAsync(c =>
            c.TradieProfileId == p.Id && c.Type == CredentialType.Identity &&
            (c.Status == CredentialStatus.Pending || c.Status == CredentialStatus.Approved ||
             c.Status == CredentialStatus.Declared));
        var creds = await db.TradieCredentials
            .Where(c => c.TradieProfileId == p.Id)
            .GroupBy(c => c.Status)
            .Select(g => new { Status = g.Key, N = g.Count() })
            .ToListAsync();
        int N(CredentialStatus s) => creds.FirstOrDefault(c => c.Status == s)?.N ?? 0;

        return Evaluate(new ReadinessFacts(
            HasLocation: p.Location != null,
            ScheduleDays: scheduleDays,
            HasTrade: !string.IsNullOrWhiteSpace(p.TradeType),
            RateCount: rateCount,
            PendingCredentials: N(CredentialStatus.Pending),
            RejectedCredentials: N(CredentialStatus.Rejected),
            ApprovedCredentials: N(CredentialStatus.Approved) + N(CredentialStatus.Declared),
            HasPayoutDetails: !string.IsNullOrWhiteSpace(p.BankAccountName) &&
                              !string.IsNullOrWhiteSpace(p.BankAccountNumber),
            HasBusinessProfile: !string.IsNullOrWhiteSpace(p.BusinessName),
            IsVerified: p.IsVerified,
            IsActive: p.IsActive,
            // A tradie who is already verified keeps access without re-uploading (13b D4).
            IdentitySubmitted: hasIdentity || p.IsVerified,
            FeesOverdue: await TradieEligibility.HasOverdueFeesAsync(db, userId),
            StaffReview: staffReview));
    }

    private static ReadinessItemDto Item(string code, bool done, bool required, string? detail) =>
        new() { Code = code, Done = done, Required = required, Detail = done ? null : detail };
}

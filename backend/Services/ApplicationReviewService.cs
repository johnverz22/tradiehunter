using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

public interface IApplicationReviewService
{
    Task<PagedResult<ApplicationListItemDto>> ListAsync(string staffId, int page, int pageSize);
    Task<ApplicationDetailDto?> GetDetailAsync(string tradieUserId, string staffId);
    Task<ApplicationActionResult> ClaimAsync(string tradieUserId, string staffId, bool takeOver);
    Task<ApplicationActionResult> ReleaseAsync(string tradieUserId, string staffId);
    Task<ApplicationActionResult> OverrideVerifyAsync(string tradieUserId, string reason, string staffId);
    Task<ApplicationActionResult> RevokeOverrideAsync(string tradieUserId, string reason, string staffId);
    Task<ApplicationActionResult> VerifyBankAsync(string tradieUserId, bool verified, string? note, string staffId);
}

/// <summary>
/// 13b A3/A4/A7 — the staff application review: who is waiting and for how long, a soft claim so two
/// people do not review the same tradie, the audited manual-verification override, and the payout
/// account check. Every change is written to the audit log.
/// </summary>
public class ApplicationReviewService : IApplicationReviewService
{
    private readonly FixoDbContext _db;
    private readonly IAuditLogService _audit;
    private readonly INotificationService _notifications;
    private readonly IBlobStorageService _blob;
    private readonly string _credentialsContainer;
    private readonly ILogger<ApplicationReviewService> _logger;

    public ApplicationReviewService(
        FixoDbContext db, IAuditLogService audit, INotificationService notifications,
        IBlobStorageService blob, IConfiguration config, ILogger<ApplicationReviewService> logger)
    {
        _db = db;
        _audit = audit;
        _notifications = notifications;
        _blob = blob;
        _credentialsContainer = config["AzureBlob:CredentialsContainer"] ?? "th-credentials";
        _logger = logger;
    }

    // ── Queue ────────────────────────────────────────────────────────────────

    public async Task<PagedResult<ApplicationListItemDto>> ListAsync(string staffId, int page, int pageSize)
    {
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_db);
        var open = await _db.TradieCredentials
            .WhereAwaitingReview(adminEnabled)
            .GroupBy(c => c.TradieProfileId)
            .Select(g => new { ProfileId = g.Key, Oldest = g.Min(c => c.SubmittedAtUtc), Count = g.Count() })
            .ToListAsync();
        var waiting = open.ToDictionary(w => w.ProfileId, w => (w.Oldest, w.Count));

        // P14 E2.7: auto-approved tradies wait too, with or without documents.
        if (adminEnabled)
        {
            var auto = await _db.TradieProfiles
                .Where(p => p.VerificationSource == VerificationSource.Auto && p.IsVerified && p.User.EmailVerified)
                .Select(p => new { p.Id, p.User.CreatedAtUtc })
                .ToListAsync();
            foreach (var a in auto)
                waiting[a.Id] = waiting.TryGetValue(a.Id, out var w)
                    ? (w.Oldest < a.CreatedAtUtc ? w.Oldest : a.CreatedAtUtc, w.Count)
                    : (a.CreatedAtUtc, 0);
        }

        var total = waiting.Count;
        var rows = waiting
            .Select(w => new { ProfileId = w.Key, w.Value.Oldest, w.Value.Count })
            .OrderBy(w => w.Oldest).ThenBy(w => w.ProfileId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToList();

        var ids = rows.Select(r => r.ProfileId).ToList();
        var profiles = await _db.TradieProfiles
            .Include(p => p.User)
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        var names = await StaffNamesAsync(profiles.Values.Select(p => p.ReviewClaimedById));
        var now = DateTime.UtcNow;

        var items = new List<ApplicationListItemDto>();
        foreach (var r in rows)
        {
            if (!profiles.TryGetValue(r.ProfileId, out var p)) continue;
            var wait = ApplicationReview.Waiting(r.Oldest, now);
            var readiness = await TradieReadiness.LoadAsync(_db, p.UserId);
            items.Add(new ApplicationListItemDto
            {
                TradieUserId = p.UserId,
                TradieName = p.User.FullName,
                TradieEmail = p.User.Email ?? string.Empty,
                TradeType = p.TradeType,
                BusinessName = p.BusinessName,
                State = readiness.State,
                PendingCount = r.Count,
                OldestSubmittedAtUtc = r.Oldest,
                WaitingMinutes = (int)wait.TotalMinutes,
                Sla = ApplicationReview.SlaColour(wait),
                Claim = ToClaim(p, staffId, now, names),
            });
        }

        return new PagedResult<ApplicationListItemDto>
        {
            Items = items, TotalCount = total, Page = page, PageSize = pageSize,
        };
    }

    // ── One application ──────────────────────────────────────────────────────

    public async Task<ApplicationDetailDto?> GetDetailAsync(string tradieUserId, string staffId)
    {
        var p = await _db.TradieProfiles.Include(x => x.User)
            .FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return null;

        var creds = await _db.TradieCredentials
            .Where(c => c.TradieProfileId == p.Id)
            .OrderByDescending(c => c.Id)
            .ToListAsync();
        var rates = await _db.TradieRates.Include(r => r.Service)
            .Where(r => r.TradieProfileId == p.Id).ToListAsync();

        var now = DateTime.UtcNow;
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_db);
        var oldestPending = creds
            .Where(c => c.Status == CredentialStatus.Pending ||
                        (adminEnabled && c.Status == CredentialStatus.Declared))
            .Select(c => (DateTime?)c.SubmittedAtUtc).Min();
        if (adminEnabled && p.VerificationSource == VerificationSource.Auto &&
            (oldestPending is null || p.User.CreatedAtUtc < oldestPending))
            oldestPending = p.User.CreatedAtUtc;
        var wait = ApplicationReview.Waiting(oldestPending, now);
        var serviceFacts = await CredentialServiceRules.LoadFactsAsync(_db);
        var offeredServiceIds = rates.Select(r => r.ServiceId).ToHashSet();
        var held = creds.Where(c => c.Type == CredentialType.License && CredentialStatuses.Counts(c.Status) &&
                                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > now)).ToList();

        var names = await StaffNamesAsync(new[] { p.ReviewClaimedById, p.VerifiedOverrideById });

        // An applicant is not "online" yet, so offline is not a useful reason here.
        var feesOverdue = await TradieEligibility.HasOverdueFeesAsync(_db, p.UserId);
        var eligibilityReasons = EligibilityReasons.ForProfile(
                p.User.IsActive, p.IsVerified, p.IsAvailable, online: true, p.Location != null,
                rates.Select(r => new RateFact(r.ServiceId, r.Service.Name, r.Service.RequiresLicence, r.Service.LicenceBoard, r.Service.RequiresInsurance)).ToList(),
                held, p.HasInsurance, InsuranceRules.CurrentLinks(creds, now),
                feesOverdue: feesOverdue).ToList();
        var (profileBlocked, offerableCount) = EligibilityReasons.Offerability(
            eligibilityReasons, rates.Select(r => r.ServiceId));

        var credDtos = new List<ApplicationCredentialDto>();
        foreach (var c in creds)
        {
            string url;
            try
            {
                url = c.FileKey == null ? string.Empty : (await _blob.GetReadSasUriAsync(c.FileKey, _credentialsContainer, TimeSpan.FromMinutes(15))).ToString();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not sign credential {CredentialId}.", c.Id);
                url = string.Empty;
            }
            credDtos.Add(new ApplicationCredentialDto
            {
                Id = c.Id, Type = c.Type.ToString(), Status = c.Status.ToString(),
                OriginalFileName = c.OriginalFileName, RejectReason = c.RejectReason,
                RejectReasonCode = c.RejectReasonCode, ReviewedAtUtc = c.ReviewedAtUtc,
                SubmittedAtUtc = c.SubmittedAtUtc, LicenceBoard = c.LicenceBoard,
                LicenceClass = c.LicenceClass, LicenceNumber = c.LicenceNumber,
                LicenceExpiresUtc = c.LicenceExpiresUtc, DownloadUrl = url,
                ServiceId = c.ServiceId,
                ServiceName = serviceFacts.FirstOrDefault(f => f.Id == c.ServiceId)?.Name,
                EligibilityWarning = CredentialServiceRules.EligibilityWarning(
                    c.Type, c.ServiceId, c.LicenceBoard, offeredServiceIds, serviceFacts),
            });
        }

        string? masked = null;
        if (!string.IsNullOrWhiteSpace(p.BankAccountNumber))
        {
            var digits = new string(p.BankAccountNumber.Where(char.IsDigit).ToArray());
            masked = digits.Length >= 4 ? $"••••{digits[^4..]}" : "••••";
        }

        return new ApplicationDetailDto
        {
            TradieUserId = p.UserId,
            TradieName = p.User.FullName,
            TradieEmail = p.User.Email ?? string.Empty,
            Phone = p.User.PhoneNumber,
            TradeType = p.TradeType,
            BusinessName = p.BusinessName,
            RegistrationNumber = p.RegistrationNumber,
            IsVerified = p.IsVerified,
            VerificationSource = p.VerificationSource?.ToString(),
            Readiness = await TradieReadiness.LoadAsync(_db, p.UserId),
            WaitingMinutes = (int)wait.TotalMinutes,
            Sla = ApplicationReview.SlaColour(wait),
            Claim = ToClaim(p, staffId, now, names),
            Credentials = credDtos,
            EligibilityReasons = eligibilityReasons
                .Select(r => new EligibilityReasonDto
                {
                    Code = r.Code, Message = r.Message, ServiceId = r.ServiceId, ServiceName = r.ServiceName,
                }).ToList(),
            IsOfferable = !profileBlocked && offerableCount > 0,
            OfferableServiceCount = offerableCount,
            ServiceCount = rates.Select(r => r.ServiceId).Distinct().Count(),
            VerifiedOverrideReason = p.VerifiedOverrideReason,
            VerifiedOverrideAtUtc = p.VerifiedOverrideAtUtc,
            VerifiedOverrideByName = p.VerifiedOverrideById != null && names.TryGetValue(p.VerifiedOverrideById, out var n) ? n : null,
            BankAccountName = p.BankAccountName,
            BankAccountMasked = masked,
            BankAccountVerified = p.BankAccountVerified,
            BankVerifiedAtUtc = p.BankVerifiedAtUtc,
            RejectReasonCodes = ApplicationReview.RejectCodes
                .Select(c => new RejectReasonCodeDto { Code = c.Code, Label = c.Label }).ToList(),
        };
    }

    // ── Claim ────────────────────────────────────────────────────────────────

    public async Task<ApplicationActionResult> ClaimAsync(string tradieUserId, string staffId, bool takeOver)
    {
        var p = await _db.TradieProfiles.FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return ApplicationActionResult.Missing();

        var now = DateTime.UtcNow;
        var other = ApplicationReview.IsClaimedByOther(p.ReviewClaimedById, p.ReviewClaimedAtUtc, staffId, now);
        if (other && !takeOver)
            return ApplicationActionResult.Clash("Another staff member is already reviewing this application.");

        var before = new { p.ReviewClaimedById, p.ReviewClaimedAtUtc };
        p.ReviewClaimedById = staffId;
        p.ReviewClaimedAtUtc = now;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(staffId, other ? "application.take_over" : "application.claim",
            "TradieProfile", tradieUserId, before, new { p.ReviewClaimedById, p.ReviewClaimedAtUtc });
        return ApplicationActionResult.Ok();
    }

    public async Task<ApplicationActionResult> ReleaseAsync(string tradieUserId, string staffId)
    {
        var p = await _db.TradieProfiles.FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return ApplicationActionResult.Missing();

        if (ApplicationReview.IsClaimedByOther(p.ReviewClaimedById, p.ReviewClaimedAtUtc, staffId, DateTime.UtcNow))
            return ApplicationActionResult.Clash("Only the staff member who claimed this application can release it.");

        var before = new { p.ReviewClaimedById, p.ReviewClaimedAtUtc };
        p.ReviewClaimedById = null;
        p.ReviewClaimedAtUtc = null;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(staffId, "application.release", "TradieProfile", tradieUserId, before, null);
        return ApplicationActionResult.Ok();
    }

    // ── A4: audited verification override ────────────────────────────────────

    public async Task<ApplicationActionResult> OverrideVerifyAsync(string tradieUserId, string reason, string staffId)
    {
        var note = reason?.Trim() ?? string.Empty;
        if (note.Length == 0) return ApplicationActionResult.Invalid("A reason is required to verify a tradie by hand.");
        if (note.Length > ApplicationReview.MaxNoteLength)
            return ApplicationActionResult.Invalid($"The reason must be {ApplicationReview.MaxNoteLength} characters or fewer.");

        var p = await _db.TradieProfiles.FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return ApplicationActionResult.Missing();

        var wasVerified = p.IsVerified;
        // P14: an automatic approval can be confirmed by hand.
        if (wasVerified && p.VerifiedOverrideAtUtc == null && p.VerificationSource != VerificationSource.Auto)
            return ApplicationActionResult.Clash("This tradie is already verified by an approved Identity document.");

        var before = new { p.IsVerified, p.VerifiedOverrideReason, p.VerifiedOverrideById, p.VerifiedOverrideAtUtc };
        p.IsVerified = true;
        p.VerificationSource = VerificationSource.Staff;
        p.VerifiedOverrideReason = note;
        p.VerifiedOverrideById = staffId;
        p.VerifiedOverrideAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(staffId, "user.verify_override", "TradieProfile", tradieUserId, before,
            new { p.IsVerified, p.VerifiedOverrideReason, p.VerifiedOverrideById, p.VerifiedOverrideAtUtc });
        _logger.LogInformation("Tradie {UserId} verified by override from staff {StaffId}", tradieUserId, staffId);

        if (!wasVerified)
        {
            await _notifications.NotifyAsync(
                NotificationEvents.UserVerified, tradieUserId,
                "Account verified", "Your tradie account has been verified by our team.",
                new Dictionary<string, string> { ["type"] = NotificationEvents.UserVerified });
        }
        return ApplicationActionResult.Ok();
    }

    public async Task<ApplicationActionResult> RevokeOverrideAsync(string tradieUserId, string reason, string staffId)
    {
        var note = reason?.Trim() ?? string.Empty;
        if (note.Length == 0) return ApplicationActionResult.Invalid("A reason is required to remove a manual verification.");
        if (note.Length > ApplicationReview.MaxNoteLength)
            return ApplicationActionResult.Invalid($"The reason must be {ApplicationReview.MaxNoteLength} characters or fewer.");

        var p = await _db.TradieProfiles.FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return ApplicationActionResult.Missing();
        // P14: removing an automatic approval is allowed too, and counts as a staff rejection.
        if (p.VerifiedOverrideAtUtc == null && p.VerificationSource != VerificationSource.Auto)
            return ApplicationActionResult.Clash("This tradie has no manual verification to remove.");

        var hasApprovedIdentity = await _db.TradieCredentials.AnyAsync(c =>
            c.TradieProfileId == p.Id && c.Type == CredentialType.Identity && c.Status == CredentialStatus.Approved);

        var before = new { p.IsVerified, p.VerifiedOverrideReason, p.VerifiedOverrideById, p.VerifiedOverrideAtUtc };
        p.VerifiedOverrideReason = null;
        p.VerifiedOverrideById = null;
        p.VerifiedOverrideAtUtc = null;
        p.IsVerified = ApplicationReview.IsVerified(hasApprovedIdentity, hasOverride: false);
        p.VerificationSource = VerificationSource.Staff;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(staffId, "user.verify_override_revoke", "TradieProfile", tradieUserId, before,
            new { p.IsVerified, Reason = note });
        return ApplicationActionResult.Ok();
    }

    // ── A7: payout account check ─────────────────────────────────────────────

    public async Task<ApplicationActionResult> VerifyBankAsync(
        string tradieUserId, bool verified, string? note, string staffId)
    {
        var p = await _db.TradieProfiles.FirstOrDefaultAsync(x => x.UserId == tradieUserId);
        if (p is null) return ApplicationActionResult.Missing();

        var trimmed = note?.Trim();
        if (trimmed is { Length: > ApplicationReview.MaxNoteLength })
            return ApplicationActionResult.Invalid($"The note must be {ApplicationReview.MaxNoteLength} characters or fewer.");
        if (verified && (string.IsNullOrWhiteSpace(p.BankAccountName) || string.IsNullOrWhiteSpace(p.BankAccountNumber)))
            return ApplicationActionResult.Invalid("This tradie has not added payout details yet.");

        var before = new { p.BankAccountVerified, p.BankVerifiedById, p.BankVerifiedAtUtc };
        p.BankAccountVerified = verified;
        p.BankVerifiedById = verified ? staffId : null;
        p.BankVerifiedAtUtc = verified ? DateTime.UtcNow : null;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(staffId, verified ? "bank.verify" : "bank.unverify", "TradieProfile", tradieUserId,
            before, new { p.BankAccountVerified, p.BankVerifiedById, p.BankVerifiedAtUtc, Note = trimmed });
        return ApplicationActionResult.Ok();
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static ApplicationClaimDto? ToClaim(
        Models.TradieProfile p, string staffId, DateTime now, IReadOnlyDictionary<string, string> names)
    {
        if (!ApplicationReview.IsClaimLive(p.ReviewClaimedById, p.ReviewClaimedAtUtc, now)) return null;
        return new ApplicationClaimDto
        {
            ClaimedById = p.ReviewClaimedById!,
            ClaimedByName = names.TryGetValue(p.ReviewClaimedById!, out var n) ? n : "Staff",
            ClaimedAtUtc = p.ReviewClaimedAtUtc!.Value,
            IsMine = p.ReviewClaimedById == staffId,
        };
    }

    private async Task<Dictionary<string, string>> StaffNamesAsync(IEnumerable<string?> ids)
    {
        var distinct = ids.Where(i => !string.IsNullOrEmpty(i)).Select(i => i!).Distinct().ToList();
        if (distinct.Count == 0) return new Dictionary<string, string>();
        return await _db.Users.Where(u => distinct.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName })
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim());
    }
}

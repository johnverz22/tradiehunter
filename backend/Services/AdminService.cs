using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Email;
using FixoApi.Options;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text;

namespace FixoApi.Services;

/// <summary>
/// Admin service — all read/write operations for the admin dashboard.
/// Follows Controller Purity: controllers call this service; no EF in controllers.
/// </summary>
public partial class AdminService : IAdminService
{
    private readonly FixoDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IEmailSender _emailSender;
    private readonly TokenService _tokenService;
    private readonly IBlobStorageService _blob;
    private readonly IPhotoUrlSigner _photoSigner; // §4: signed photo URLs
    private readonly string _credentialsContainer;
    private readonly IOptions<LocaleOptions> _locale;
    private readonly INotificationService _notifications;
    private readonly IJobStatusService _jobStatusService;
    private readonly IDirectPaymentService? _directPayments;
    private readonly IAuditLogService _audit;
    private readonly ILogger<AdminService> _logger;
    private readonly BrandOptions _brand;
    private readonly ITradiePresenceService? _presence;
    private readonly UserSessionValidator? _sessionValidator;
    private readonly HubConnectionRegistry? _hubRegistry;

    public AdminService(
        FixoDbContext db,
        UserManager<ApplicationUser> userManager,
        IEmailSender emailSender,
        TokenService tokenService,
        IBlobStorageService blob,
        IPhotoUrlSigner photoSigner,
        IConfiguration config,
        IOptions<LocaleOptions> locale,
        INotificationService notifications,
        IJobStatusService jobStatusService,
        IAuditLogService audit,
        ILogger<AdminService> logger,
        IOptions<BrandOptions>? brand = null,
        ITradiePresenceService? presence = null,
        IDirectPaymentService? directPayments = null,
        UserSessionValidator? sessionValidator = null,
        HubConnectionRegistry? hubRegistry = null)
    {
        _db = db;
        _userManager = userManager;
        _emailSender = emailSender;
        _tokenService = tokenService;
        _blob = blob;
        _photoSigner = photoSigner;
        _credentialsContainer = config["AzureBlob:CredentialsContainer"] ?? "th-credentials";
        _locale = locale;
        _notifications = notifications;
        _jobStatusService = jobStatusService;
        _directPayments = directPayments;
        _audit = audit;
        _logger = logger;
        _brand = brand?.Value ?? new BrandOptions();
        _presence = presence;
        _sessionValidator = sessionValidator;
        _hubRegistry = hubRegistry;
    }

    // ── Stats ──────────────────────────────────────────────────────────────────

    public async Task<AdminStatsDto> GetStatsAsync()
    {
        var todayUtc = DateTime.UtcNow.Date;

        var totalUsers = await _db.Users.CountAsync();
        var todaySignups = await _db.Users
            .Where(u => u.CreatedAtUtc >= todayUtc)
            .CountAsync();

        var activeJobStatuses = new[]
        {
            JobStatus.Requested, JobStatus.Requested, JobStatus.AwaitingPayment,
            JobStatus.Booked, JobStatus.InProgress
        };

        var activeJobs = await _db.Jobs
            .Where(j => activeJobStatuses.Contains(j.Status))
            .CountAsync();

        var pendingDisputes = await _db.Jobs
            .Where(j => j.IsFlagged && j.DisputeStatus == "Open")
            .CountAsync();

        // Jobs by status
        var jobsByStatus = await _db.Jobs
            .GroupBy(j => j.Status)
            .Select(g => new { Status = g.Key.ToString(), Count = g.Count() })
            .ToListAsync();

        // Signups over last 30 days
        var thirtyDaysAgo = DateTime.UtcNow.AddDays(-30);
        var signupsRaw = await _db.Users
            .Where(u => u.CreatedAtUtc >= thirtyDaysAgo)
            .GroupBy(u => u.CreatedAtUtc.Date)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToListAsync();

        // Fill in zeroes for days with no signups
        var signupsOverTime = new Dictionary<string, int>();
        for (int i = 29; i >= 0; i--)
        {
            var day = DateTime.UtcNow.AddDays(-i).Date;
            var key = day.ToString("yyyy-MM-dd");
            signupsOverTime[key] = signupsRaw.FirstOrDefault(s => s.Date == day)?.Count ?? 0;
        }

        return new AdminStatsDto
        {
            TotalUsers = totalUsers,
            ActiveJobs = activeJobs,
            PendingDisputes = pendingDisputes,
            TodaySignups = todaySignups,
            JobsByStatus = jobsByStatus.ToDictionary(x => x.Status, x => x.Count),
            SignupsOverTime = signupsOverTime,
        };
    }

    // ── Users ──────────────────────────────────────────────────────────────────

    public async Task<PagedResult<AdminUserListItemDto>> GetUsersAsync(
        string? search, string? role, bool? isActive, int page, int pageSize, string? sortBy, bool sortDesc,
        bool flaggedOnly = false)
    {
        var query = _db.Users.AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var lower = search.ToLower();
            query = query.Where(u =>
                u.FirstName.ToLower().Contains(lower) ||
                u.LastName.ToLower().Contains(lower) ||
                (u.Email != null && u.Email.ToLower().Contains(lower)));
        }

        if (!string.IsNullOrWhiteSpace(role) && Enum.TryParse<UserRole>(role, true, out var parsedRole))
            query = query.Where(u => u.Role == parsedRole);

        if (isActive.HasValue)
            query = query.Where(u => u.IsActive == isActive.Value);

        // "Flagged accounts only": at least one unresolved account flag.
        if (flaggedOnly)
            query = query.Where(u => _db.AccountFlags.Any(f => f.UserId == u.Id && !f.Resolved));

        // Sort
        query = sortBy?.ToLower() switch
        {
            "email" => sortDesc ? query.OrderByDescending(u => u.Email) : query.OrderBy(u => u.Email),
            "role" => sortDesc ? query.OrderByDescending(u => u.Role) : query.OrderBy(u => u.Role),
            "createdat" or "created" => sortDesc
                ? query.OrderByDescending(u => u.CreatedAtUtc)
                : query.OrderBy(u => u.CreatedAtUtc),
            _ => sortDesc ? query.OrderByDescending(u => u.CreatedAtUtc) : query.OrderBy(u => u.CreatedAtUtc),
        };

        var total = await query.CountAsync();

        var users = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // Load tradie profile IsVerified flags in one query
        var userIds = users.Select(u => u.Id).ToList();
        var tradieProfiles = await _db.TradieProfiles
            .Where(tp => userIds.Contains(tp.UserId))
            .ToDictionaryAsync(tp => tp.UserId);

        var jobCounts = await _db.Jobs
            .Where(j => userIds.Contains(j.HomeownerId))
            .GroupBy(j => j.HomeownerId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count);

        var items = users.Select(u =>
        {
            tradieProfiles.TryGetValue(u.Id, out var tp);
            jobCounts.TryGetValue(u.Id, out var jc);
            return MapToListItem(u, tp, jc);
        }).ToList();

        return new PagedResult<AdminUserListItemDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminUserDetailDto?> GetUserDetailAsync(string userId)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null) return null;

        var tradieProfile = await _db.TradieProfiles.FirstOrDefaultAsync(tp => tp.UserId == userId);
        var isTradie = user.Role == UserRole.Tradie;

        // Jobs the user took part in, whichever side they were on.
        var involved = _db.Jobs.Where(j => j.HomeownerId == userId || j.MatchedTradieId == userId);

        var jobCount = await _db.Jobs.CountAsync(j => j.HomeownerId == userId);
        var completedCount = await involved.CountAsync(j =>
            j.Status == JobStatus.Completed &&
            (isTradie ? j.MatchedTradieId == userId : j.HomeownerId == userId));
        var disputeCount = await involved.CountAsync(j => j.IsFlagged);

        var recentJobs = await involved
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .OrderByDescending(j => j.CreatedAtUtc)
            .Take(10)
            .ToListAsync();

        // Reviews the user received that are visible to the public (same rules as the app profile).
        var now = DateTime.UtcNow;
        var visibleReviews = _db.Reviews
            .Where(r => r.RevieweeId == userId
                        && r.Status == ReviewStatus.Visible
                        && (!r.RevealAfterUtc.HasValue || r.RevealAfterUtc.Value <= now));

        var ratingCounts = await visibleReviews
            .GroupBy(r => r.Rating)
            .Select(g => new { Rating = g.Key, Count = g.Count() })
            .ToListAsync();
        var reviewCount = ratingCounts.Sum(x => x.Count);
        var avgRating = reviewCount > 0
            ? ratingCounts.Sum(x => x.Rating * x.Count) / (double)reviewCount
            : 0;

        var recentReviews = await visibleReviews
            .Include(r => r.Reviewer)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(10)
            .ToListAsync();

        var topReviews = await visibleReviews
            .Include(r => r.Reviewer)
            .OrderByDescending(r => r.Rating)
            .ThenByDescending(r => r.CreatedAtUtc)
            .Take(5)
            .ToListAsync();

        var dto = new AdminUserDetailDto
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            Role = user.Role.ToString(),
            IsActive = user.IsActive,
            IsVerified = tradieProfile?.IsVerified ?? false,
            VerificationSource = tradieProfile?.VerificationSource?.ToString(),
            CreatedAtUtc = user.CreatedAtUtc,
            JobCount = jobCount,
            CompletedJobCount = completedCount,
            DisputeCount = disputeCount,
            PhoneNumber = user.PhoneNumber,
            EmailVerified = user.EmailVerified,
            EmailBouncedAtUtc = user.EmailBouncedAtUtc,
            TradeType = tradieProfile?.TradeType,
            BusinessName = tradieProfile?.BusinessName,
            AverageRating = Math.Round(avgRating, 1),
            ReviewCount = reviewCount,
            RatingBreakdown = Enumerable.Range(1, 5).ToDictionary(
                star => star.ToString(),
                star => ratingCounts.FirstOrDefault(x => x.Rating == star)?.Count ?? 0),
            RecentJobs = recentJobs.Select(j => new AdminJobSummaryDto
            {
                Id = j.Id,
                Title = j.Title,
                Category = j.Category,
                Status = j.Status.ToString(),
                HomeownerName = j.Homeowner?.FullName ?? string.Empty,
                TradeName = j.MatchedTradie?.FullName,
                CreatedAtUtc = j.CreatedAtUtc,
                UpdatedAtUtc = j.UpdatedAtUtc,
            }).ToList(),
            TopReviews = topReviews.Select(MapReview).ToList(),
            RecentReviews = recentReviews.Select(MapReview).ToList(),
        };

        dto.Flags = (await _db.AccountFlags
                .Where(f => f.UserId == userId)
                .OrderByDescending(f => f.CreatedAtUtc)
                .ToListAsync())
            .Select(f => new AdminAccountFlagDto
            {
                Id = f.Id,
                UserId = f.UserId,
                Type = f.Type.ToString(),
                Counter = f.Counter,
                ThresholdHit = f.ThresholdHit,
                CreatedBy = f.CreatedBy,
                CreatedAtUtc = f.CreatedAtUtc,
                Note = f.Note,
                Resolved = f.Resolved,
                ResolvedAtUtc = f.ResolvedAtUtc,
            }).ToList();

        await FillAccountStatusNotesAsync(dto, user);

        if (tradieProfile is not null)
            dto.TradieDetails = await BuildTradieDetailsAsync(user, tradieProfile);

        return dto;
    }

    private static AdminReviewSummaryDto MapReview(Review r) => new()
    {
        Id = r.Id,
        JobId = r.JobId,
        ReviewerName = r.Reviewer.FullName,
        Rating = r.Rating,
        Comment = r.Comment,
        CreatedAtUtc = r.CreatedAtUtc,
    };

    /// <summary>
    /// The deactivation/reactivation notes live in the audit log (append-only), so the page
    /// shows exactly what staff recorded without a schema change.
    /// </summary>
    private async Task FillAccountStatusNotesAsync(AdminUserDetailDto dto, ApplicationUser user)
    {
        var entries = await _db.AuditLogs
            .Where(a => a.EntityType == "ApplicationUser" && a.EntityId == user.Id
                        && (a.Action == "user.deactivate" || a.Action == "user.reactivate"))
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(10)
            .ToListAsync();

        async Task<AdminAccountStatusNoteDto?> ToNoteAsync(AuditLog? entry, string field)
        {
            if (entry is null) return null;
            string? note = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(entry.NewValues))
                {
                    using var doc = JsonDocument.Parse(entry.NewValues);
                    foreach (var prop in doc.RootElement.EnumerateObject())
                        if (string.Equals(prop.Name, field, StringComparison.OrdinalIgnoreCase))
                            note = prop.Value.GetString();
                }
            }
            catch (JsonException) { /* legacy entry without a note */ }

            string? byName = null;
            if (!string.IsNullOrEmpty(entry.UserId))
                byName = (await _db.Users.FindAsync(entry.UserId))?.FullName;

            return new AdminAccountStatusNoteDto
            {
                Note = note ?? string.Empty,
                ByName = byName,
                AtUtc = entry.CreatedAtUtc,
            };
        }

        var lastDeactivation = entries.FirstOrDefault(e => e.Action == "user.deactivate");
        var lastReactivation = entries.FirstOrDefault(e => e.Action == "user.reactivate");

        if (!user.IsActive)
            dto.Deactivation = await ToNoteAsync(lastDeactivation, "reason");
        dto.Reactivation = await ToNoteAsync(lastReactivation, "note");
    }

    private async Task<AdminTradieDetailsDto> BuildTradieDetailsAsync(ApplicationUser user, TradieProfile tp)
    {
        var credentials = await _db.TradieCredentials
            .Where(c => c.TradieProfileId == tp.Id)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        var rates = await _db.TradieRates
            .Include(r => r.Service)
            .Where(r => r.TradieProfileId == tp.Id)
            .OrderBy(r => r.Service.Name)
            .ToListAsync();

        var schedule = await _db.TradieSchedules
            .Where(s => s.TradieProfileId == tp.Id)
            .OrderBy(s => s.Weekday).ThenBy(s => s.StartTime)
            .ToListAsync();

        var serviceFacts = await CredentialServiceRules.LoadFactsAsync(_db);
        var offeredServiceIds = rates.Select(r => r.ServiceId).ToHashSet();

        var downloadUrls = new Dictionary<int, string>();
        foreach (var c in credentials)
            downloadUrls[c.Id] = c.FileKey == null ? string.Empty : (await _blob.GetReadSasUriAsync(
                c.FileKey, _credentialsContainer, TimeSpan.FromMinutes(15)))?.ToString() ?? string.Empty;

        var nowUtc = DateTime.UtcNow;
        var heldLicences = credentials.Where(c =>
            c.Type == CredentialType.License && CredentialStatuses.Counts(c.Status) &&
            (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > nowUtc)).ToList();

        var presenceStatus = _presence != null
            ? (await _presence.GetPresenceAsync([tp.UserId])).GetValueOrDefault(tp.UserId)
            : new TradiePresenceStatus(tp.IsAvailable, tp.LastSeenAtUtc);

        // Mirrors the gates in MatchingService so staff can see why a tradie is not suggested.
        var issues = new List<string>();
        if (!user.IsActive) issues.Add("Account is deactivated.");
        if (!tp.IsVerified) issues.Add("Not verified: no approved Identity document and not verified by staff.");
        if (!tp.IsAvailable) issues.Add("Tradie has switched availability off in the app.");
        else if (!presenceStatus.Online) issues.Add("Tradie is marked available but app is currently offline.");
        if (tp.Location is null) issues.Add("No service location set.");
        if (rates.Count == 0) issues.Add("No services/rates listed.");
        // 13b A2: a licence only counts for a service whose board it matches, and while unexpired.
        var licenceServices = rates
            .Where(r => r.Service.RequiresLicence)
            .Where(r =>
            {
                var board = LicenceRules.NormaliseBoard(r.Service.LicenceBoard);
                return !heldLicences.Any(c => LicenceRules.CoversService(c, r.ServiceId, LicenceRules.LegacyFallbackEnabled) &&
                                              (board == null || c.LicenceBoard == board));
            })
            .Select(r => r.Service.Name).ToList();
        if (licenceServices.Count > 0)
            issues.Add($"Licence-gated services ({string.Join(", ", licenceServices)}) are hidden until a valid licence from the right board is approved.");
        var insuranceLinks = InsuranceRules.CurrentLinks(credentials, nowUtc);
        var insuranceServices = rates
            .Where(r => r.Service.RequiresInsurance &&
                        !InsuranceRules.Covers(tp.HasInsurance, insuranceLinks, r.ServiceId))
            .Select(r => r.Service.Name).ToList();
        if (insuranceServices.Count > 0)
            issues.Add($"Insurance-gated services ({string.Join(", ", insuranceServices)}) are hidden until a current insurance certificate is approved.");

        string? masked = null;
        if (!string.IsNullOrWhiteSpace(tp.BankAccountNumber))
        {
            var digits = new string(tp.BankAccountNumber.Where(char.IsDigit).ToArray());
            masked = digits.Length >= 4 ? $"••••{digits[^4..]}" : "••••";
        }

        var feesOverdue = await TradieEligibility.HasOverdueFeesAsync(_db, user.Id);
        if (feesOverdue) issues.Add(EligibilityReasons.FeesOverdueMessage);

        var eligibilityReasons = EligibilityReasons.ForProfile(
                user.IsActive, tp.IsVerified, tp.IsAvailable, presenceStatus.Online, tp.Location != null,
                rates.Select(r => new RateFact(r.ServiceId, r.Service.Name, r.Service.RequiresLicence, r.Service.LicenceBoard, r.Service.RequiresInsurance)).ToList(),
                heldLicences, tp.HasInsurance, insuranceLinks, feesOverdue: feesOverdue).ToList();
        var (profileBlocked, offerableCount) = EligibilityReasons.Offerability(
            eligibilityReasons, rates.Select(r => r.ServiceId));

        return new AdminTradieDetailsDto
        {
            Bio = tp.Bio,
            RegistrationNumber = tp.RegistrationNumber,
            IsAvailable = tp.IsAvailable,
            Online = presenceStatus.Online,
            LastSeenAtUtc = presenceStatus.LastSeenAtUtc,
            HasInsurance = tp.HasInsurance,
            IsGstRegistered = tp.IsGstRegistered,
            Address = tp.Address,
            ServiceRadiusKm = tp.ServiceRadiusKm,
            CancellationCount = tp.CancellationCount,
            BankAccountName = tp.BankAccountName,
            BankAccountMasked = masked,
            BankAccountVerified = tp.BankAccountVerified,
            Credentials = credentials.Select(c => new AdminCredentialDto
            {
                Id = c.Id,
                Type = c.Type.ToString(),
                Status = c.Status.ToString(),
                OriginalFileName = c.OriginalFileName,
                RejectReason = c.RejectReason,
                RejectReasonCode = c.RejectReasonCode,
                ReviewedAtUtc = c.ReviewedAtUtc,
                SubmittedAtUtc = c.SubmittedAtUtc,
                LicenceBoard = c.LicenceBoard,
                LicenceClass = c.LicenceClass,
                LicenceNumber = c.LicenceNumber,
                LicenceExpiresUtc = c.LicenceExpiresUtc,
                ServiceId = c.ServiceId,
                ServiceName = serviceFacts.FirstOrDefault(f => f.Id == c.ServiceId)?.Name,
                EligibilityWarning = CredentialServiceRules.EligibilityWarning(
                    c.Type, c.ServiceId, c.LicenceBoard, offeredServiceIds, serviceFacts),
                DownloadUrl = downloadUrls[c.Id],
            }).ToList(),
            Rates = rates.Select(r => new AdminTradieRateDto
            {
                ServiceId = r.ServiceId,
                ServiceName = r.Service.Name,
                RequiresLicence = r.Service.RequiresLicence,
                HourlyRate = r.HourlyRate,
            }).ToList(),
            Schedule = schedule.Select(s => new AdminScheduleSlotDto
            {
                Weekday = s.Weekday,
                StartTime = s.StartTime.ToString(@"hh\:mm"),
                EndTime = s.EndTime.ToString(@"hh\:mm"),
            }).ToList(),
            IsOfferable = !profileBlocked && offerableCount > 0,
            OfferableServiceCount = offerableCount,
            EligibilityIssues = issues,
            EligibilityReasons = eligibilityReasons
                .Select(r => new EligibilityReasonDto
                {
                    Code = r.Code, Message = r.Message, ServiceId = r.ServiceId, ServiceName = r.ServiceName,
                }).ToList(),
            VerifiedOverrideReason = tp.VerifiedOverrideReason,
            VerifiedOverrideAtUtc = tp.VerifiedOverrideAtUtc,
            BankVerifiedAtUtc = tp.BankVerifiedAtUtc,
        };
    }

    public async Task<UserStatusChangeResult?> DeactivateUserAsync(string userId, string reason, string? adminUserId = null)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null) return null;

        var note = reason.Trim();
        var before = new { user.Id, user.IsActive };
        user.IsActive = false;

        // Block login by locking the account via ASP.NET Identity
        await _userManager.SetLockoutEnabledAsync(user, true);
        await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);

        await _db.SaveChangesAsync();

        // Refresh tokens would otherwise keep the session alive until they expire.
        var liveTokens = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.ConsumedAtUtc == null)
            .ToListAsync();
        if (liveTokens.Count > 0)
        {
            var revokedAt = DateTime.UtcNow;
            foreach (var t in liveTokens) t.ConsumedAtUtc = revokedAt;
            await _db.SaveChangesAsync();
        }

        _sessionValidator?.Invalidate(userId);
        _hubRegistry?.AbortUser(userId);

        var emailSent = false;
        // P8-06: account suspension is critical — email fallback even without push.
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            try
            {
                await _emailSender.SendAccountSuspendedAsync(user.Email!, user.FullName);
                emailSent = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Suspension email to {Email} failed.", user.Email);
            }
        }

        await _audit.LogAsync(adminUserId, "user.deactivate", "ApplicationUser", userId, before,
            new { user.Id, user.IsActive, Reason = note, EmailSent = emailSent });
        _logger.LogInformation("User {UserId} deactivated by admin", userId);
        return new UserStatusChangeResult { EmailSent = emailSent };
    }

    public async Task<UserStatusChangeResult?> WarnUserAsync(
        string userId, string reason, string? adminUserId = null, int? reportId = null)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null) return null;

        var note = reason.Trim();

        TradieReport? report = null;
        if (reportId is { } rid)
        {
            report = await _db.TradieReports.FirstOrDefaultAsync(r => r.Id == rid && r.TradieId == userId)
                ?? throw new ArgumentException("That report is not about this user.");
            if (await _db.UserWarnings.AnyAsync(w => w.ReportId == rid))
                throw new ArgumentException("A warning was already issued from this report.");
        }

        var flag = await _db.AccountFlags.FirstOrDefaultAsync(f =>
            f.UserId == userId && f.Type == AccountFlagType.Manual && !f.Resolved);
        if (flag is null)
        {
            flag = new AccountFlag { UserId = userId, Type = AccountFlagType.Manual, Counter = 1, CreatedBy = adminUserId, Note = note };
            _db.AccountFlags.Add(flag);
        }
        else
        {
            flag.Counter++;
            flag.Note = string.IsNullOrEmpty(flag.Note) ? note : $"{flag.Note}\n{note}";
        }
        if (flag.Counter >= 3) flag.ThresholdHit = true;
        if (report is { ReviewedAtUtc: null })
        {
            report.ReviewedAtUtc = DateTime.UtcNow;
            report.ReviewedById = adminUserId;
        }
        await _db.SaveChangesAsync();

        UserWarning? warning = null;
        if (!await VerificationSettings.IsAdminEnabledAsync(_db))
        {
            var days = await VerificationSettings.DisputeWindowDaysAsync(_db);
            var now = DateTime.UtcNow;
            warning = new UserWarning
            {
                UserId = userId,
                ReportId = report?.Id,
                FlagId = flag.Id,
                Reason = note.Length > 2000 ? note[..2000] : note,
                IssuedById = adminUserId,
                IssuedAtUtc = now,
                DisputeDeadlineUtc = now.AddDays(days),
            };
            _db.UserWarnings.Add(warning);
            await _db.SaveChangesAsync();

            var isTradie = user.Role == UserRole.Tradie;
            await _notifications.NotifyAsync(
                isTradie ? NotificationEvents.WarningIssued : NotificationEvents.WarningIssuedHomeowner,
                userId,
                "Warning on your account",
                isTradie
                    ? $"Open the warning to read the reason. You can dispute it for {days} days."
                    : "Our team has issued a warning on your account. Check your email for the reason.",
                new Dictionary<string, string> { ["warningId"] = warning.Id.ToString() });
        }

        var emailSent = false;
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            try
            {
                await _emailSender.SendCriticalNoticeAsync(user.Email!, new CriticalNoticeModel
                {
                    Heading = $"A warning about your {_brand.AppName} account",
                    Preheader = "Please read this message from our team.",
                    Sections =
                    [
                        new EmailSection("What happened", $"Hi {user.FullName}, our team has issued a warning on your account."),
                        new EmailSection("Reason", note),
                        new EmailSection("What you can do", $"Repeated issues can lead to suspension. Questions? Contact {_brand.SupportEmail} ({_brand.SupportHoursDisplay})."),
                    ],
                    Brand = _brand,
                });
                emailSent = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Warning email to {Email} failed.", user.Email);
            }
        }

        await _audit.LogAsync(adminUserId, "user.warn", "ApplicationUser", userId, null,
            new { user.Id, Reason = note, EmailSent = emailSent, ReportId = reportId, WarningId = warning?.Id });
        return new UserStatusChangeResult { EmailSent = emailSent };
    }

    public Task<UserStatusChangeResult?> SuspendUserAsync(string userId, string reason, string? adminUserId = null) =>
        DeactivateUserAsync(userId, $"Suspended: {reason.Trim()}", adminUserId);

    public async Task<int?> ResolveUserFlagsAsync(string userId, string? adminUserId = null)
    {
        if (await _db.Users.FindAsync(userId) is null) return null;

        var open = await _db.AccountFlags.Where(f => f.UserId == userId && !f.Resolved).ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var f in open)
        {
            f.Resolved = true;
            f.ResolvedAtUtc = now;
        }
        await _db.SaveChangesAsync();
        await _audit.LogAsync(adminUserId, "user.flags.resolve", "ApplicationUser", userId, null, new { Resolved = open.Count });
        return open.Count;
    }

    public async Task<UserStatusChangeResult?> ReactivateUserAsync(string userId, string note, string? adminUserId = null)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null) return null;

        var before = new { user.Id, user.IsActive };
        user.IsActive = true;

        // Undo the lockout applied on deactivation so login works again.
        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);
        await _db.SaveChangesAsync();
        _sessionValidator?.Invalidate(userId);

        var emailSent = false;
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            try
            {
                await _emailSender.SendCriticalNoticeAsync(user.Email!, new CriticalNoticeModel
                {
                    Heading = $"Your {_brand.AppName} account has been reactivated",
                    Preheader = "You can log in again.",
                    Sections =
                    [
                        new EmailSection("What happened", $"Hi {user.FullName}, our team has reactivated your {_brand.AppName} account."),
                        new EmailSection("What you can do", "Log in again as usual. If anything looks wrong, contact " +
                            $"{_brand.SupportEmail} ({_brand.SupportHoursDisplay})."),
                    ],
                    Brand = _brand,
                });
                emailSent = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reactivation email to {Email} failed.", user.Email);
            }
        }

        await _audit.LogAsync(adminUserId, "user.reactivate", "ApplicationUser", userId, before,
            new { user.Id, user.IsActive, Note = note.Trim(), EmailSent = emailSent });
        _logger.LogInformation("User {UserId} reactivated by admin", userId);
        return new UserStatusChangeResult { EmailSent = emailSent };
    }

    // ── Staff invites (P1-05) ─────────────────────────────────────────────────

    public async Task<StaffInviteResult> InviteStaffAsync(StaffInviteRequest request, string? adminUserId = null)
    {
        if (request.Role is not (UserRole.Staff or UserRole.Superadmin))
            return new StaffInviteResult { Succeeded = false, Error = "Role must be Staff or Superadmin." };

        var existing = await _userManager.FindByEmailAsync(request.Email);
        if (existing is not null)
        {
            // Already active (or already has a password) — not inviteable.
            if (existing.IsActive || await _userManager.HasPasswordAsync(existing))
                return new StaffInviteResult { Succeeded = false, Conflict = true, Error = "A user with this email already exists." };

            // Pending invite that never completed — rotate the token and resend.
            await SendInviteTokenAsync(existing);
            await _audit.LogAsync(adminUserId, "staff.invite", "ApplicationUser", existing.Id, null,
                new { existing.Id, existing.Email, Role = existing.Role.ToString(), Resent = true });
            _logger.LogInformation("Staff invite re-sent to {Email}", request.Email);
            return new StaffInviteResult { Succeeded = true };
        }

        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            Role = request.Role,
            AuthProvider = "password",
            EmailVerified = false,
            IsActive = false, // activated on set-password
        };

        var result = await _userManager.CreateAsync(user);
        if (!result.Succeeded)
            return new StaffInviteResult
            {
                Succeeded = false,
                Error = string.Join(", ", result.Errors.Select(e => e.Description)),
            };

        await SendInviteTokenAsync(user);
        await _audit.LogAsync(adminUserId, "staff.invite", "ApplicationUser", user.Id, null,
            new { user.Id, user.Email, Role = user.Role.ToString(), Resent = false });
        _logger.LogInformation("Staff invite sent to {Email} with role {Role}", request.Email, request.Role);
        return new StaffInviteResult { Succeeded = true };
    }

    public async Task<SetStaffPasswordResult> SetStaffPasswordAsync(SetStaffPasswordRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return new SetStaffPasswordResult { Succeeded = false, Error = "Invalid email or token." };

        if (user.Role is not (UserRole.Staff or UserRole.Superadmin))
            return new SetStaffPasswordResult { Succeeded = false, Error = "Invalid email or token." };

        if (await _userManager.HasPasswordAsync(user))
            return new SetStaffPasswordResult { Succeeded = false, Error = "Account is already activated. Please log in." };

        string rawToken;
        try
        {
            rawToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
        }
        catch
        {
            return new SetStaffPasswordResult { Succeeded = false, Error = "Invalid email or token." };
        }

        var result = await _userManager.ResetPasswordAsync(user, rawToken, request.NewPassword);
        if (!result.Succeeded)
            return new SetStaffPasswordResult
            {
                Succeeded = false,
                Error = string.Join(", ", result.Errors.Select(e => e.Description)),
            };

        user.EmailVerified = true;
        user.EmailVerifiedAtUtc = DateTime.UtcNow;
        user.IsActive = true;
        await _userManager.UpdateAsync(user);

        // The invitee is the actor: the emailed token authorises this call, there is no signed-in admin.
        await _audit.LogAsync(user.Id, "staff.activate", "ApplicationUser", user.Id, null,
            new { user.Id, user.Email, Role = user.Role.ToString() });
        _logger.LogInformation("Staff account activated for {Email}", request.Email);
        return new SetStaffPasswordResult { Succeeded = true, Token = _tokenService.CreateToken(user) };
    }

    private async Task SendInviteTokenAsync(ApplicationUser user)
    {
        var rawToken = await _userManager.GeneratePasswordResetTokenAsync(user);
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(rawToken));
        await _emailSender.SendStaffInviteAsync(user.Email!, encoded);
    }

    // ── Jobs ───────────────────────────────────────────────────────────────────

    public async Task<PagedResult<AdminJobSummaryDto>> GetJobsAsync(
        string? status, string? search, int page, int pageSize, string? sortBy, bool sortDesc)
    {
        var query = _db.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<JobStatus>(status, true, out var parsedStatus))
            query = query.Where(j => j.Status == parsedStatus);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var lower = search.ToLower();
            query = query.Where(j =>
                j.Title.ToLower().Contains(lower) ||
                (j.Address != null && j.Address.ToLower().Contains(lower)));
        }

        query = sortBy?.ToLower() switch
        {
            "status" => sortDesc ? query.OrderByDescending(j => j.Status) : query.OrderBy(j => j.Status),
            "category" => sortDesc ? query.OrderByDescending(j => j.Category) : query.OrderBy(j => j.Category),
            "updatedat" => sortDesc ? query.OrderByDescending(j => j.UpdatedAtUtc) : query.OrderBy(j => j.UpdatedAtUtc),
            _ => sortDesc ? query.OrderByDescending(j => j.CreatedAtUtc) : query.OrderBy(j => j.CreatedAtUtc),
        };

        var total = await query.CountAsync();

        var jobs = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<AdminJobSummaryDto>
        {
            Items = jobs.Select(j => new AdminJobSummaryDto
            {
                Id = j.Id,
                Title = j.Title,
                Category = j.Category,
                Status = j.Status.ToString(),
                HomeownerName = j.Homeowner.FullName,
                TradeName = j.MatchedTradie?.FullName,
                CreatedAtUtc = j.CreatedAtUtc,
                UpdatedAtUtc = j.UpdatedAtUtc,
            }).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminJobDetailDto?> GetJobDetailAsync(int jobId)
    {
        var job = await _db.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .Include(j => j.Photos)
            .Include(j => j.ChatMessages).ThenInclude(m => m.Sender)
            .Include(j => j.StatusHistory)
            .Include(j => j.CancellationFee)
            .Include(j => j.Offers).ThenInclude(o => o.Tradie)
            .FirstOrDefaultAsync(j => j.Id == jobId);

        if (job is null) return null;

        // Load changedBy names for status history
        var changedByIds = job.StatusHistory.Select(h => h.ChangedByUserId).Distinct().ToList();
        var changedByUsers = await _db.Users
            .Where(u => changedByIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        // §4: sign photo URLs for admin view.
        var photos = new List<JobPhotoDto>(job.Photos.Count);
        foreach (var p in job.Photos)
        {
            try
            {
                photos.Add(new JobPhotoDto
                {
                    Id = p.Id,
                    Url = await _photoSigner.SignAsync(p.BlobKey),
                    OriginalFileName = p.OriginalFileName,
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "AdminService: could not sign photo URL for blob {BlobKey} — omitting.", p.BlobKey);
            }
        }

        var isDirect = job.PaymentMode == PaymentMode.Direct;
        var directReceipts = isDirect && _directPayments is not null
            ? await _directPayments.ListReceiptsForStaffAsync(job.Id)
            : new List<DirectReceiptDto>();

        return new AdminJobDetailDto
        {
            PaymentMode = job.PaymentMode.ToString(),
            FeeWaived = isDirect ? job.FeeWaived : null,
            HomeownerFee = isDirect ? job.FeeHomeownerAmount : null,
            TradieFee = isDirect ? job.FeeTradieAmount : null,
            AmountDue = isDirect ? DirectJobFees.AmountDue(job) : null,
            DirectReceipts = directReceipts,
            HasDispute = job.IsFlagged,
            Id = job.Id,
            Title = job.Title,
            Category = job.Category,
            Status = job.Status.ToString(),
            HomeownerName = job.Homeowner.FullName,
            HomeownerId = job.HomeownerId,
            TradeName = job.MatchedTradie?.FullName,
            MatchedTradieId = job.MatchedTradieId,
            Description = job.Description,
            Urgency = job.Urgency.ToString(),
            Address = job.Address,
            ScheduledStart = job.ScheduledStart,
            ScheduleStatus = job.ScheduleStatus.ToString(),
            CreatedAtUtc = job.CreatedAtUtc,
            UpdatedAtUtc = job.UpdatedAtUtc,
            Photos = photos,
            ChatTranscript = job.ChatMessages
                .OrderBy(m => m.SentAtUtc)
                .Select(m => new AdminChatMessageDto
                {
                    Id = m.Id,
                    SenderId = m.SenderId,
                    SenderName = m.Sender.FullName,
                    Content = m.Content,
                    SentAtUtc = m.SentAtUtc,
                    ReadAtUtc = m.ReadAtUtc,
                }).ToList(),
            StatusHistory = job.StatusHistory
                .OrderBy(h => h.ChangedAtUtc)
                .Select(h => new AdminStatusHistoryDto
                {
                    Id = h.Id,
                    FromStatus = h.FromStatus.ToString(),
                    ToStatus = h.ToStatus.ToString(),
                    ChangedByUserId = h.ChangedByUserId,
                    ChangedByName = changedByUsers.GetValueOrDefault(h.ChangedByUserId),
                    ChangedAtUtc = h.ChangedAtUtc,
                    Reason = h.Reason,
                }).ToList(),
            CancellationFee = job.CancellationFee != null
                ? CancellationFeeService.MapToAdminDto(job.CancellationFee)
                : null,
            Offers = job.Offers
                .OrderBy(o => o.OfferedAtUtc)
                .ThenBy(o => o.Id)
                .Select(o => new AdminJobOfferDto
                {
                    Id = o.Id,
                    TradieId = o.TradieId,
                    TradieName = o.Tradie.FullName,
                    OfferedAtUtc = o.OfferedAtUtc,
                    RespondedAtUtc = o.RespondedAtUtc,
                    Response = o.Response.ToString(),
                    Stage = o.Stage.ToString(),
                    MatchScore = o.MatchScore,
                    Match = MatchSnapshot.TryParse(o.MatchFactorsJson),
                }).ToList(),
        };
    }

    // ── Disputes ───────────────────────────────────────────────────────────────

    public async Task<PagedResult<AdminDisputeListItemDto>> GetDisputesAsync(
        string? disputeStatus, int page, int pageSize)
    {
        var query = _db.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .Where(j => j.IsFlagged)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(disputeStatus) && disputeStatus != "All")
            query = query.Where(j => j.DisputeStatus == disputeStatus);

        var total = await query.CountAsync();

        var jobs = await query
            .OrderByDescending(j => j.FlaggedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<AdminDisputeListItemDto>
        {
            Items = jobs.Select(j => new AdminDisputeListItemDto
            {
                JobId = j.Id,
                JobTitle = j.Title,
                HomeownerName = j.Homeowner.FullName,
                TradieName = j.MatchedTradie?.FullName,
                Status = j.Status.ToString(),
                DisputeStatus = j.DisputeStatus,
                FlagReason = j.FlagReason,
                FlaggedAtUtc = j.FlaggedAtUtc ?? j.UpdatedAtUtc,
            }).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminDisputeDetailDto?> GetDisputeDetailAsync(int jobId)
    {
        var job = await _db.Jobs
            .Include(j => j.Homeowner)
            .Include(j => j.MatchedTradie)
            .Include(j => j.ChatMessages).ThenInclude(m => m.Sender)
            .FirstOrDefaultAsync(j => j.Id == jobId && j.IsFlagged);

        if (job is null) return null;

        var dto = new AdminDisputeDetailDto
        {
            JobId = job.Id,
            JobTitle = job.Title,
            HomeownerName = job.Homeowner.FullName,
            TradieName = job.MatchedTradie?.FullName,
            Status = job.Status.ToString(),
            DisputeStatus = job.DisputeStatus,
            FlagReason = job.FlagReason,
            FlaggedAtUtc = job.FlaggedAtUtc ?? job.UpdatedAtUtc,
            ChatTranscript = job.ChatMessages
                .OrderBy(m => m.SentAtUtc)
                .Select(m => new AdminChatMessageDto
                {
                    Id = m.Id,
                    SenderId = m.SenderId,
                    SenderName = m.Sender.FullName,
                    Content = m.Content,
                    SentAtUtc = m.SentAtUtc,
                    ReadAtUtc = m.ReadAtUtc,
                }).ToList(),
        };

        if (job.PaymentMode == PaymentMode.Direct)
        {
            dto.NeedsPaymentDecision = DirectReceiptRules.NeedsStaffDecision(job.PaymentMode, job.Status);
            dto.AmountDue = DirectJobFees.AmountDue(job);
            dto.ReceiptsTotal = (await _db.DirectPaymentReceipts.AsNoTracking()
                    .Where(r => r.JobId == jobId && r.Status != DirectReceiptStatus.Rejected)
                    .Select(r => r.Amount).ToListAsync())
                .Sum();
        }

        dto.HomeownerDetail = await GetUserDetailAsync(job.HomeownerId);
        if (job.MatchedTradieId is not null)
            dto.TradieDetail = await GetUserDetailAsync(job.MatchedTradieId);

        return dto;
    }

    public async Task<bool> ResolveDisputeAsync(int jobId, ResolveDisputeRequest request, string adminUserId)
    {
        var job = await _db.Jobs.FindAsync(jobId);
        if (job is null || !job.IsFlagged) return false;

        var before = new { job.Id, Status = job.Status.ToString(), job.DisputeStatus };

        // Web admin contract (SPECS §8): resolve with an outcome — full /
        // partial / none. Refund outcomes need the refund queue (plan 12 U4.7).
        if (!string.IsNullOrWhiteSpace(request.Outcome))
        {
            // "None" (web "No Action") closes the dispute with no refund outcome.
            DisputeOutcome? outcome = null;
            if (!request.Outcome.Trim().Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse<DisputeOutcome>(request.Outcome, ignoreCase: true, out var parsed)
                    || parsed == DisputeOutcome.Null)
                    throw new InvalidOperationException($"Unknown dispute outcome '{request.Outcome}'.");
                if (parsed is DisputeOutcome.FullRefund or DisputeOutcome.PartialRefund)
                    throw new InvalidOperationException("Refund outcomes are not supported yet.");
                outcome = parsed;
            }

            await ApplyPaymentDecisionAsync(job, request.PaymentDecision, adminUserId, request.Note);

            job.DisputeStatus = "Resolved";
            job.DisputeNote = request.Note;
            job.UpdatedAtUtc = DateTime.UtcNow;
            await StampDisputeResolutionAsync(jobId, DisputeStatus.Resolved, outcome, adminUserId, request.Note);
            await _db.SaveChangesAsync();
        }
        else
        {
            switch (request.Action)
            {
                case "Resolved":
                    await ApplyPaymentDecisionAsync(job, request.PaymentDecision, adminUserId, request.Note);
                    job.DisputeStatus = "Resolved";
                    break;
                case "Escalated":
                    job.DisputeStatus = "Escalated";
                    break;
                case "CancelJob":
                    // A Direct job waiting for payment is cancelled by the "close unpaid" decision.
                    if (DirectReceiptRules.NeedsStaffDecision(job.PaymentMode, job.Status))
                    {
                        await ApplyPaymentDecisionAsync(
                            job, nameof(DirectDisputeDecision.CloseUnpaid), adminUserId, request.Note);
                        job.DisputeStatus = "Resolved";
                        job.DisputeNote = request.Note;
                        job.UpdatedAtUtc = DateTime.UtcNow;
                        await StampDisputeResolutionAsync(jobId, DisputeStatus.Resolved, null, adminUserId, request.Note);
                        await _db.SaveChangesAsync();
                        break;
                    }
                    job.DisputeStatus = "Resolved";
                    job.DisputeNote = request.Note;
                    job.UpdatedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                    await StampDisputeResolutionAsync(jobId, DisputeStatus.Resolved, null, adminUserId, request.Note);
                    await _db.SaveChangesAsync();
                    await _jobStatusService.TransitionAsync(
                        job.Id, JobStatus.Cancelled, adminUserId, UserRole.Staff,
                        null, $"[Admin dispute resolution] {request.Note}");
                    break;
                default:
                    _logger.LogWarning("Unknown dispute action {Action}", request.Action);
                    return false;
            }

            if (request.Action != "CancelJob")
            {
                job.DisputeNote = request.Note;
                job.UpdatedAtUtc = DateTime.UtcNow;
                if (request.Action == "Resolved")
                    await StampDisputeResolutionAsync(jobId, DisputeStatus.Resolved, null, adminUserId, request.Note);
                await _db.SaveChangesAsync();
            }
        }

        var resolution = request.Action ?? request.Outcome;
        await _audit.LogAsync(adminUserId, "dispute.resolve", "Job", jobId.ToString(),
            before, new { job.Id, Status = job.Status.ToString(), job.DisputeStatus, request.Action, request.Outcome, request.PaymentDecision, request.Note });
        _logger.LogInformation("Dispute for job {JobId} resolved with action {Action} by admin {AdminId}",
            jobId, resolution, adminUserId);

        var outcomeText = resolution switch
        {
            "CancelJob" => "The job has been cancelled.",
            "Escalated" => "The dispute has been escalated for further review.",
            _ => "The dispute has been resolved.",
        };
        var notifyData = new Dictionary<string, string>
        {
            ["jobId"] = job.Id.ToString(),
            ["action"] = resolution ?? string.Empty,
        };
        var body = string.IsNullOrWhiteSpace(request.Note)
            ? $"Dispute update for \"{job.Title}\": {outcomeText}"
            : $"Dispute update for \"{job.Title}\": {outcomeText} Note: {request.Note}";

        await _notifications.NotifyAsync(
            NotificationEvents.DisputeResolved, job.HomeownerId, "Dispute update", body, notifyData);
        if (!string.IsNullOrEmpty(job.MatchedTradieId))
        {
            await _notifications.NotifyAsync(
                NotificationEvents.DisputeResolved, job.MatchedTradieId, "Dispute update", body, notifyData);
        }

        return true;
    }

    /// <summary>P13: settles the money first, so a refused decision leaves the dispute open.</summary>
    private async Task ApplyPaymentDecisionAsync(Job job, string? decision, string adminUserId, string? note)
    {
        if (!DirectReceiptRules.NeedsStaffDecision(job.PaymentMode, job.Status)) return;

        if (!Enum.TryParse<DirectDisputeDecision>(decision, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
            throw new InvalidOperationException(
                "Choose a payment decision (Paid, NotPaid or CloseUnpaid) to resolve this direct-payment dispute.");
        if (_directPayments is null)
            throw new InvalidOperationException("Direct payments are not available.");

        await _directPayments.ApplyStaffDecisionAsync(job.Id, parsed, adminUserId, note);
    }

    /// <summary>
    /// Stamps the Disputes row opened via POST /api/disputes so the entity's
    /// Status/Outcome/Decided* fields reflect the admin resolution. No-op when
    /// the job was flagged without a Disputes row.
    /// </summary>
    private async Task StampDisputeResolutionAsync(
        int jobId, DisputeStatus status, DisputeOutcome? outcome, string adminUserId, string? note)
    {
        var dispute = await _db.Disputes.FirstOrDefaultAsync(d => d.JobId == jobId);
        if (dispute is null) return;

        dispute.Status = status;
        if (outcome.HasValue) dispute.Outcome = outcome.Value;
        dispute.DecidedBy = adminUserId;
        dispute.DecidedAtUtc = DateTime.UtcNow;
        dispute.DecisionNote = note;
        dispute.ResolvedAtUtc = DateTime.UtcNow;
    }

    // ── Credential verification (P1-07) ─────────────────────────────────────────

    public async Task<PagedResult<PendingCredentialDto>> GetPendingCredentialsAsync(int page, int pageSize)
    {
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_db);
        var query = _db.TradieCredentials
            .Include(c => c.TradieProfile).ThenInclude(tp => tp.User)
            .WhereAwaitingReview(adminEnabled)
            .OrderBy(c => c.SubmittedAtUtc).ThenBy(c => c.Id);

        var total = await query.CountAsync();

        var creds = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var items = new List<PendingCredentialDto>();
        foreach (var c in creds)
            items.Add(await MapToPendingCredentialDtoAsync(c));

        return new PagedResult<PendingCredentialDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<ReviewCredentialResult> ReviewCredentialAsync(
        int credentialId, ReviewCredentialRequest request, string adminUserId)
    {
        if (!Enum.TryParse<CredentialStatus>(request.Status, true, out var status)
            || status is not (CredentialStatus.Approved or CredentialStatus.Rejected))
            return new ReviewCredentialResult { Error = "Status must be Approved or Rejected." };

        var cred = await _db.TradieCredentials
            .Include(c => c.TradieProfile).ThenInclude(tp => tp.User)
            .FirstOrDefaultAsync(c => c.Id == credentialId);

        if (cred is null)
            return new ReviewCredentialResult { NotFound = true };

        // 13b A3: someone else is already reviewing this application.
        var nowForClaim = DateTime.UtcNow;
        if (ApplicationReview.IsClaimedByOther(cred.TradieProfile.ReviewClaimedById,
                cred.TradieProfile.ReviewClaimedAtUtc, adminUserId, nowForClaim))
            return new ReviewCredentialResult
            {
                Conflict = true,
                Error = "Another staff member is reviewing this application. Take it over first.",
            };

        var rejectCode = status == CredentialStatus.Rejected
            ? ApplicationReview.FindRejectCode(request.RejectReasonCode)
            : null;
        var rejectText = ApplicationReview.RejectionText(request.RejectReasonCode, request.RejectReason);
        if (status == CredentialStatus.Rejected)
        {
            var rejectionError = ApplicationReview.RejectionError(request.RejectReasonCode, request.RejectReason);
            if (rejectionError != null)
                return new ReviewCredentialResult { Error = rejectionError };
        }

        // 13b A1/A2: approving a licence records what was checked and when it runs out.
        string? licBoard = null;
        DateTime? licExpires = null;
        if (status == CredentialStatus.Approved && cred.Type == CredentialType.License)
        {
            licBoard = LicenceRules.NormaliseBoard(request.LicenceBoard);
            if (licBoard == null || string.IsNullOrWhiteSpace(request.LicenceNumber) ||
                request.LicenceExpiresOn is null)
                return new ReviewCredentialResult
                {
                    Error = "Approving a licence needs the board, licence number and expiry date.",
                };
            licExpires = LicenceRules.ExpiryInstant(request.LicenceExpiresOn.Value);
            if (licExpires <= DateTime.UtcNow)
                return new ReviewCredentialResult { Error = "That licence has already expired." };
        }

        // 13b A9: approving an insurance certificate records when it runs out (same field and rule
        // as a licence, but no board or number).
        if (status == CredentialStatus.Approved && cred.Type == CredentialType.Insurance)
        {
            if (request.LicenceExpiresOn is null)
                return new ReviewCredentialResult { Error = "Approving insurance needs the expiry date on the certificate." };
            licExpires = LicenceRules.ExpiryInstant(request.LicenceExpiresOn.Value);
            if (licExpires <= DateTime.UtcNow)
                return new ReviewCredentialResult { Error = "That insurance certificate has already expired." };
        }

        // Staff can tie an older upload to the trade it covers while reviewing. Identity and Other never carry one.
        var linkServiceId = cred.ServiceId;
        if (request.ServiceId is int requestedServiceId)
        {
            if (!CredentialServiceRules.CanLinkToService(cred.Type))
                return new ReviewCredentialResult { Error = $"A {cred.Type} credential cannot be linked to a service." };
            if (!await _db.Services.AnyAsync(s => s.Id == requestedServiceId))
                return new ReviewCredentialResult { Error = "That service does not exist." };
            linkServiceId = requestedServiceId;
        }

        var before = new
        {
            cred.Id, Status = cred.Status.ToString(), cred.RejectReason,
            cred.LicenceBoard, cred.LicenceNumber, cred.LicenceExpiresUtc, cred.ServiceId,
        };
        cred.ServiceId = linkServiceId;
        cred.Status = status;
        // A rejection keeps what the tradie declared, so the same licence cannot be declared again.
        if (status == CredentialStatus.Approved)
        {
            cred.LicenceBoard = licBoard;
            cred.LicenceClass = licBoard == null ? null : request.LicenceClass?.Trim();
            cred.LicenceNumber = licBoard == null ? null : request.LicenceNumber!.Trim();
            cred.LicenceExpiresUtc = licExpires;
        }
        cred.ReviewedById = adminUserId;
        cred.ReviewedAtUtc = DateTime.UtcNow;
        cred.RejectReason = status == CredentialStatus.Rejected ? rejectText : null;
        cred.RejectReasonCode = status == CredentialStatus.Rejected ? rejectCode?.Code : null;
        // A stale expiry notice must not suppress reminders for a re-approved licence.
        cred.ExpiryReminderStage = 0;
        cred.ExpiredNoticeSentUtc = null;

        // 13b D3/D4: identity alone decides whether a tradie is verified. A licence only unlocks
        // licensed services, and reviewing any other document never changes verification, so a
        // verified tradie keeps access while a new document is re-checked. Only an Identity review
        // moves the flag: approving verifies, and a rejection removes it only when no other
        // approved Identity remains.
        // NOTE: the review itself must be saved first — AnyAsync queries the
        // database, not the change tracker, so it would miss the row above.
        await _db.SaveChangesAsync();
        if (cred.Type == CredentialType.Identity)
        {
            var hasApprovedIdentity = await _db.TradieCredentials.AnyAsync(c =>
                c.TradieProfileId == cred.TradieProfileId &&
                c.Type == CredentialType.Identity && c.Status == CredentialStatus.Approved);
            // 13b A4: a staff override keeps the tradie verified whatever this review decided.
            cred.TradieProfile.IsVerified = ApplicationReview.IsVerified(
                hasApprovedIdentity, cred.TradieProfile.VerifiedOverrideAtUtc != null);
            // P14: a staff decision, which the automatic approval must not undo.
            cred.TradieProfile.VerificationSource = VerificationSource.Staff;
        }
            
        // P10-09: Insurance Badge logic
        var insuranceNow = DateTime.UtcNow;
        cred.TradieProfile.HasInsurance = await _db.TradieCredentials.WhereCounts().AnyAsync(c =>
            c.TradieProfileId == cred.TradieProfileId && c.Type == CredentialType.Insurance &&
            (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > insuranceNow));
            
        await _db.SaveChangesAsync();

        _logger.LogInformation("Credential {CredentialId} reviewed as {Status} by admin {AdminId}",
            credentialId, status, adminUserId);

        await _audit.LogAsync(adminUserId, "credential.review", "TradieCredential", credentialId.ToString(),
            before, new
            {
                cred.Id, Status = cred.Status.ToString(), cred.RejectReason, cred.RejectReasonCode, cred.ReviewedById,
                cred.LicenceBoard, cred.LicenceNumber, cred.LicenceExpiresUtc, cred.ServiceId,
            });

        var dto = await MapToPendingCredentialDtoAsync(cred);

        var approved = status == CredentialStatus.Approved;
        var credTypeLabel = cred.Type.ToString();
        var pushTitle = approved
            ? $"{credTypeLabel} credential approved"
            : $"{credTypeLabel} credential rejected";
        var pushBody = approved
            ? $"Our team reviewed and approved your {credTypeLabel} credential."
            : string.IsNullOrWhiteSpace(cred.RejectReason)
                ? $"Our team couldn't approve your {credTypeLabel} credential. Please upload an updated document."
                : $"Our team couldn't approve your {credTypeLabel} credential: {cred.RejectReason}";

        try
        {
            await _notifications.SendPushToUserAsync(
                dto.TradieUserId,
                pushTitle,
                pushBody,
                new Dictionary<string, string>
                {
                    ["type"] = NotificationEvents.CredentialDecision,
                    ["credentialId"] = cred.Id.ToString(),
                    ["status"] = cred.Status.ToString(),
                });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CredentialDecision push for credential {CredentialId} failed.", cred.Id);
        }

        if (!string.IsNullOrWhiteSpace(dto.TradieEmail))
        {
            try
            {
                await _emailSender.SendCredentialDecisionAsync(
                    dto.TradieEmail,
                    credTypeLabel,
                    approved,
                    cred.RejectReason,
                    cred.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CredentialDecision email for credential {CredentialId} failed.", cred.Id);
            }
        }
        return new ReviewCredentialResult
        {
            Succeeded = true,
            Credential = new ReviewedCredentialDto
            {
                Id = dto.Id,
                Type = dto.Type,
                TradieUserId = dto.TradieUserId,
                TradieName = dto.TradieName,
                TradieEmail = dto.TradieEmail,
                TradeType = dto.TradeType,
                BusinessName = dto.BusinessName,
                OriginalFileName = dto.OriginalFileName,
                SubmittedAtUtc = dto.SubmittedAtUtc,
                LicenceBoard = dto.LicenceBoard,
                LicenceClass = dto.LicenceClass,
                LicenceNumber = dto.LicenceNumber,
                LicenceExpiresUtc = dto.LicenceExpiresUtc,
                ServiceId = dto.ServiceId,
                ServiceName = dto.ServiceName,
                EligibilityWarning = dto.EligibilityWarning,
                DownloadUrl = dto.DownloadUrl,
                Status = cred.Status.ToString(),
                RejectReason = cred.RejectReason,
                ReviewedById = cred.ReviewedById,
                ReviewedAtUtc = cred.ReviewedAtUtc,
                TradieIsVerified = cred.TradieProfile.IsVerified,
            },
        };
    }

    private async Task<PendingCredentialDto> MapToPendingCredentialDtoAsync(TradieCredential c)
    {
        var (serviceName, warning) = await ServiceLinkInfoAsync(c);
        return new PendingCredentialDto
        {
            Id = c.Id,
            Type = c.Type.ToString(),
            TradieUserId = c.TradieProfile.UserId,
            TradieName = c.TradieProfile.User.FullName,
            TradieEmail = c.TradieProfile.User.Email ?? string.Empty,
            TradeType = c.TradieProfile.TradeType,
            BusinessName = c.TradieProfile.BusinessName,
            OriginalFileName = c.OriginalFileName,
            SubmittedAtUtc = c.SubmittedAtUtc,
            LicenceBoard = c.LicenceBoard,
            LicenceClass = c.LicenceClass,
            LicenceNumber = c.LicenceNumber,
            LicenceExpiresUtc = c.LicenceExpiresUtc,
            ServiceId = c.ServiceId,
            ServiceName = serviceName,
            EligibilityWarning = warning,
            DownloadUrl = c.FileKey == null ? string.Empty : (await _blob.GetReadSasUriAsync(
                c.FileKey, _credentialsContainer, TimeSpan.FromMinutes(15))).ToString(),
        };
    }

    /// <summary>
    /// The linked service's name and the warning staff see when the credential does not line up with
    /// the services the tradie offers (the EWRB-licence-but-plumbing case).
    /// </summary>
    private async Task<(string? ServiceName, string? Warning)> ServiceLinkInfoAsync(TradieCredential c)
    {
        var facts = await CredentialServiceRules.LoadFactsAsync(_db);
        var offered = (await _db.TradieRates.AsNoTracking()
            .Where(r => r.TradieProfileId == c.TradieProfileId)
            .Select(r => r.ServiceId).ToListAsync()).ToHashSet();
        return (facts.FirstOrDefault(f => f.Id == c.ServiceId)?.Name,
            CredentialServiceRules.EligibilityWarning(c.Type, c.ServiceId, c.LicenceBoard, offered, facts));
    }

    // ── Service requirements (13b D1/D2) ───────────────────────────────────────

    public async Task<AdminServiceDto?> UpdateServiceRequirementsAsync(
        int serviceId, UpdateServiceRequirementsRequest request, string adminUserId)
    {
        var service = await _db.Services.FirstOrDefaultAsync(s => s.Id == serviceId);
        if (service is null) return null;

        var (board, requiredTypes) = ResolveRequirements(request.RequiresLicence, request.LicenceBoard,
            request.RequiredCredentialTypes, service.RequiredCredentialTypes);

        var before = new { service.RequiresLicence, service.LicenceBoard, service.RequiresInsurance, service.RequiredCredentialTypes };
        service.RequiresLicence = request.RequiresLicence;
        service.LicenceBoard = board;
        service.RequiresInsurance = request.RequiresInsurance;
        service.RequiredCredentialTypes = requiredTypes;
        await _db.SaveChangesAsync();

        await _audit.LogAsync(adminUserId, "service.requirements", "Service", serviceId.ToString(), before,
            new { service.RequiresLicence, service.LicenceBoard, service.RequiresInsurance, service.RequiredCredentialTypes });

        return ToAdminServiceDto(service, await CategoryTree.LoadAsync(_db));
    }

    // ── Settings ───────────────────────────────────────────────────────────────

    public Task<AdminSettingsDto> GetSettingsAsync()
    {
        var locale = _locale.Value;
        return Task.FromResult(new AdminSettingsDto
        {
            Currency = locale.DefaultCurrency,
            CurrencySymbol = locale.CurrencySymbol,
            Timezone = locale.DefaultTimezone,
            PhoneFormat = locale.PhoneCountryCode,
            DefaultMatchRadiusKm = 25m,
            FeatureChatEnabled = true,
            FeatureReviewsEnabled = true,
            FeatureSchedulingEnabled = true,
        });
    }

    public async Task<AdminSettingsDto> UpdateSettingsAsync(AdminSettingsDto dto, string? adminUserId = null)
    {
        var before = new AdminSettingsDto
        {
            Currency = _locale.Value.DefaultCurrency,
            CurrencySymbol = _locale.Value.CurrencySymbol,
            Timezone = _locale.Value.DefaultTimezone,
            PhoneFormat = _locale.Value.PhoneCountryCode,
        };
        var locale = _locale.Value;
        locale.DefaultCurrency = dto.Currency;
        locale.CurrencySymbol = dto.CurrencySymbol;
        locale.DefaultTimezone = dto.Timezone;
        locale.PhoneCountryCode = dto.PhoneFormat;

        await Task.CompletedTask;
        _logger.LogInformation("Admin updated locale settings: currency={Currency}, tz={Tz}",
            dto.Currency, dto.Timezone);

        await _audit.LogAsync(adminUserId, "settings.update", "AdminSettings", null, before, dto);

        return dto;
    }

    // ── Metrics ────────────────────────────────────────────────────────────────

    public async Task<AdminMetricsDto> GetMetricsAsync()
    {
        return new AdminMetricsDto
        {
            Last7Days  = await CalculateMetricsAsync(DateTime.UtcNow.AddDays(-7)),
            Last30Days = await CalculateMetricsAsync(DateTime.UtcNow.AddDays(-30)),
            AllTime    = await CalculateMetricsAsync(DateTime.MinValue),
        };
    }

    private async Task<MetricsWindowDto> CalculateMetricsAsync(DateTime windowStart)
    {
        // ── Total signups in window ────────────────────────────────────────────
        var signups = await _db.Users
            .Where(u => u.CreatedAtUtc >= windowStart)
            .ToListAsync();

        var signupIds = signups.Select(u => u.Id).ToHashSet();
        int totalSignups = signups.Count;

        // ── Activation rate: signups → first job within 24h ───────────────────
        int activatedCount = 0;
        if (signupIds.Count > 0)
        {
            var firstJobTimes = await _db.Jobs
                .Where(j => signupIds.Contains(j.HomeownerId))
                .GroupBy(j => j.HomeownerId)
                .Select(g => new { UserId = g.Key, FirstJobAt = g.Min(j => j.CreatedAtUtc) })
                .ToListAsync();

            var signupTimeByUser = signups.ToDictionary(u => u.Id, u => u.CreatedAtUtc);

            activatedCount = firstJobTimes.Count(x =>
                signupTimeByUser.TryGetValue(x.UserId, out var signupAt) &&
                (x.FirstJobAt - signupAt).TotalHours <= 24);
        }

        double activationRate = totalSignups > 0
            ? Math.Round((double)activatedCount / totalSignups * 100, 1)
            : 0;

        // ── Match-to-confirmation time ────────────────────────────────────────
        // Find jobs created in window that reached Confirmed status
        var confirmedTransitions = await _db.JobStatusHistory
            .Include(h => h.Job)
            .Where(h =>
                h.ToStatus == JobStatus.Booked &&
                h.ChangedAtUtc >= windowStart &&
                h.Job.CreatedAtUtc >= windowStart)
            .ToListAsync();

        double avgMatchToConfirmHours = 0;
        if (confirmedTransitions.Count > 0)
        {
            var totalHours = confirmedTransitions
                .Sum(h => (h.ChangedAtUtc - h.Job.CreatedAtUtc).TotalHours);
            avgMatchToConfirmHours = Math.Round(totalHours / confirmedTransitions.Count, 1);
        }

        // ── Tradie response rate ──────────────────────────────────────────────
        // Jobs that reached Matched status (notification sent) in window
        var matchedJobs = await _db.Jobs
            .Where(j => j.Status != JobStatus.Requested &&
                        j.Status != JobStatus.Requested &&
                        j.CreatedAtUtc >= windowStart)
            .ToListAsync();

        int totalMatched = matchedJobs.Count;
        // A response is when job moved past Matched to Confirmed or Cancelled
        int responded = matchedJobs.Count(j =>
            j.Status == JobStatus.Booked ||
            j.Status == JobStatus.InProgress ||
            j.Status == JobStatus.Completed ||
            j.Status == JobStatus.Cancelled);

        double tradieResponseRate = totalMatched > 0
            ? Math.Round((double)responded / totalMatched * 100, 1)
            : 0;

        // ── Review completion rate ─────────────────────────────────────────────
        var completedJobs = await _db.Jobs
            .Include(j => j.Reviews)
            .Where(j => j.Status == JobStatus.Completed && j.CreatedAtUtc >= windowStart)
            .ToListAsync();

        int totalCompleted = completedJobs.Count;
        int bothReviewed = completedJobs.Count(j => j.Reviews.Count >= 2);

        double reviewCompletionRate = totalCompleted > 0
            ? Math.Round((double)bothReviewed / totalCompleted * 100, 1)
            : 0;

        // ── P8-08: match → AwaitingPayment time (offer accepted) ───────────────
        var awaitingPaymentTransitions = await _db.JobStatusHistory
            .Include(h => h.Job)
            .Where(h =>
                h.ToStatus == JobStatus.AwaitingPayment &&
                h.ChangedAtUtc >= windowStart &&
                h.Job.CreatedAtUtc >= windowStart)
            .ToListAsync();

        double avgMatchToAwaitingPaymentHours = 0;
        if (awaitingPaymentTransitions.Count > 0)
        {
            var totalHours = awaitingPaymentTransitions
                .Sum(h => (h.ChangedAtUtc - h.Job.CreatedAtUtc).TotalHours);
            avgMatchToAwaitingPaymentHours = Math.Round(totalHours / awaitingPaymentTransitions.Count, 1);
        }

        // ── P8-08: payment verification time (Submitted → Verified/Rejected) ──
        var verifiedPayments = await _db.Payments
            .Where(p => p.SubmittedAtUtc != null
                && p.SubmittedAtUtc >= windowStart
                && (p.VerifiedAtUtc != null || p.Status == PaymentStatus.Rejected))
            .ToListAsync();

        double avgPaymentVerificationHours = 0;
        if (verifiedPayments.Count > 0)
        {
            var totalHours = verifiedPayments.Sum(p =>
                ((p.VerifiedAtUtc ?? p.UpdatedAtUtc) - p.SubmittedAtUtc!.Value).TotalHours);
            avgPaymentVerificationHours = Math.Round(totalHours / verifiedPayments.Count, 1);
        }

        // ── Total jobs in window ──────────────────────────────────────────────
        var totalJobs = await _db.Jobs.CountAsync(j => j.CreatedAtUtc >= windowStart);

        return new MetricsWindowDto
        {
            ActivationRatePct = activationRate,
            AvgMatchToConfirmationHours = avgMatchToConfirmHours,
            AvgMatchToAwaitingPaymentHours = avgMatchToAwaitingPaymentHours,
            AvgPaymentVerificationHours = avgPaymentVerificationHours,
            TradieResponseRatePct = tradieResponseRate,
            ReviewCompletionRatePct = reviewCompletionRate,
            TotalJobs = totalJobs,
            TotalSignups = totalSignups,
        };
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static AdminUserListItemDto MapToListItem(
        ApplicationUser u, TradieProfile? tp, int jobCount) =>
        new()
        {
            Id = u.Id,
            FullName = u.FullName,
            Email = u.Email ?? string.Empty,
            Role = u.Role.ToString(),
            IsActive = u.IsActive,
            IsVerified = tp?.IsVerified ?? false,
            VerificationSource = tp?.VerificationSource?.ToString(),
            CreatedAtUtc = u.CreatedAtUtc,
            JobCount = jobCount,
        };

    // ── Refunds (P6-04 / P6-05) ───────────────────────────────────────────────

    /// <summary>
    /// Returns a page of refunds with Status == Pending, oldest first.
    /// Includes job and homeowner details for the admin queue view.
    /// </summary>
    public async Task<PagedResult<RefundSummaryDto>> GetPendingRefundsAsync(int page, int pageSize)
    {
        var query = _db.Refunds
            .Include(r => r.Job)
                .ThenInclude(j => j.Homeowner)
            .Where(r => r.Status == RefundStatus.Pending)
            .OrderBy(r => r.CreatedAtUtc);

        var total = await query.CountAsync();

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var dtos = items.Select(MapRefundToDto).ToList();
        foreach (var dto in dtos)
        {
            var proofKey = items.FirstOrDefault(r => r.Id == dto.Id)?.ProofFileKey;
            if (!string.IsNullOrEmpty(proofKey))
            {
                try
                {
                    // P8-03: refund proofs live in the private bucket — signed URL only.
                    dto.ProofDownloadUrl = (await _blob.GenerateSignedUrl(
                        proofKey, TimeSpan.FromMinutes(15), _credentialsContainer)).ToString();
                }
                catch { /* best-effort */ }
            }
        }

        return new PagedResult<RefundSummaryDto>
        {
            Items = dtos,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    /// <summary>
    /// P6-05: Process a pending refund — update amounts, record proof, mark Processed.
    /// Optionally uploads a proof file (bank transfer screenshot) to blob storage.
    /// Sends a push notification to the homeowner (P6-06).
    /// </summary>
    public async Task<ProcessRefundResult> ProcessRefundAsync(
        Guid refundId,
        ProcessRefundRequest request,
        Stream? proofFile,
        string? proofFileContentType,
        string adminUserId)
    {
        var refund = await _db.Refunds
            .Include(r => r.Job)
                .ThenInclude(j => j.Homeowner)
            .FirstOrDefaultAsync(r => r.Id == refundId);

        if (refund is null)
            return new ProcessRefundResult { NotFound = true };

        if (refund.Status == RefundStatus.Processed)
            return new ProcessRefundResult { Conflict = true, Error = "This refund has already been processed." };

        var refundBefore = new { refund.Id, Status = refund.Status.ToString(), refund.FinalAmount, refund.TransferReference };

        // Upload proof file if provided.
        if (proofFile != null && proofFile.Length > 0 && !string.IsNullOrEmpty(proofFileContentType))
        {
            try
            {
                var ext = proofFileContentType.Contains("pdf") ? ".pdf" : ".jpg";
                var key = $"refunds/{refund.Id}/{Guid.NewGuid()}{ext}";
                await _blob.UploadAsync(proofFile, key, proofFileContentType, _credentialsContainer);
                refund.ProofFileKey = key;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upload proof file for refund {RefundId}.", refundId);
                // Non-fatal — still allow processing.
            }
        }

        // Apply updated amounts.
        refund.FinalAmount = request.FinalAmount;
        refund.Penalty = request.Penalty;
        refund.HoursWorked = request.HoursWorked;
        refund.HoursWorkedAmount = Math.Round(request.HoursWorked * refund.Job.HourlyRate, 2);
        refund.TransferReference = request.TransferReference;
        refund.Status = RefundStatus.Processed;
        refund.ProcessedAtUtc = DateTime.UtcNow;

        if (Guid.TryParse(adminUserId, out var adminGuid))
            refund.ProcessedBy = adminGuid;

        await _db.SaveChangesAsync();

        // P6-06 / P8-06: refund_processed is a critical event (money moved) — the
        // push goes through the shared fan-out (stale-token cleanup, per-token
        // isolation) and the email ALWAYS sends, whether or not the push landed.
        // Previously a successful push suppressed the email, contradicting the
        // critical-types contract. The dedicated RefundProcessed template is kept
        // because it carries the amount and reference rows.
        var homeownerId = refund.Job.HomeownerId;
        var currency = _locale.Value.DefaultCurrency;

        await _notifications.SendPushToUserAsync(
            homeownerId,
            "Refund processed",
            $"${refund.FinalAmount:F2} {currency} has been transferred. Ref: {request.TransferReference}.",
            new Dictionary<string, string>
            {
                ["jobId"]    = refund.JobId.ToString(),
                ["refundId"] = refund.Id.ToString(),
                ["type"]     = NotificationEvents.RefundProcessed,
            });

        if (!string.IsNullOrWhiteSpace(refund.Job.Homeowner.Email))
        {
            try
            {
                await _emailSender.SendRefundProcessedAsync(
                    refund.Job.Homeowner.Email!, refund.Job.Title,
                    refund.FinalAmount, currency,
                    request.TransferReference, refund.JobId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Refund email to {Email} failed.", refund.Job.Homeowner.Email);
            }
        }

        _logger.LogInformation(
            "Refund {RefundId} processed by admin {AdminUserId}: final=${Amount}, ref={Ref}.",
            refundId, adminUserId, request.FinalAmount, request.TransferReference);

        await _audit.LogAsync(adminUserId, "refund.process", "Refund", refundId.ToString(),
            refundBefore, new { refund.Id, Status = refund.Status.ToString(), refund.FinalAmount, refund.TransferReference });

        var dto = MapRefundToDto(refund);
        if (!string.IsNullOrEmpty(refund.ProofFileKey))
        {
            try
            {
                dto.ProofDownloadUrl = (await _blob.GenerateSignedUrl(
                    refund.ProofFileKey, TimeSpan.FromMinutes(15), _credentialsContainer)).ToString();
            }
            catch { /* best-effort */ }
        }

        return new ProcessRefundResult { Succeeded = true, Refund = dto };
    }

    // ── Audit log (P8-04 / P8-07) ────────────────────────────────────────────

    public Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        DateTime? fromUtc, DateTime? toUtc, string? action, string? userId, int page, int pageSize) =>
        _audit.QueryAsync(fromUtc, toUtc, action, userId, page, pageSize);

    // ── Staff notifications (plan 09 N6) ─────────────────────────────────────

    public async Task<StaffNotificationListDto> GetStaffNotificationsAsync(
        string userId, bool unreadOnly = false, int limit = 20, CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 50);

        var unreadCount = await _db.StaffNotifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && n.ReadUtc == null, ct);

        var query = _db.StaffNotifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (unreadOnly)
            query = query.Where(n => n.ReadUtc == null);

        var items = await query
            .OrderByDescending(n => n.CreatedUtc)
            .ThenByDescending(n => n.Id)
            .Take(clampedLimit)
            .Select(n => new StaffNotificationDto(
                n.Id,
                n.Type,
                n.EntityType,
                n.EntityId,
                n.Title,
                n.Body,
                n.AdminPath,
                n.CreatedUtc,
                n.ReadUtc))
            .ToListAsync(ct);

        return new StaffNotificationListDto(items, unreadCount);
    }

    public async Task<bool> MarkStaffNotificationReadAsync(int id, string userId, CancellationToken ct = default)
    {
        var notification = await _db.StaffNotifications
            .FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct);
        if (notification is null) return false;

        if (notification.ReadUtc is null)
        {
            notification.ReadUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return true;
    }

    public async Task<int> MarkAllStaffNotificationsReadAsync(string userId, CancellationToken ct = default)
    {
        var unread = await _db.StaffNotifications
            .Where(n => n.UserId == userId && n.ReadUtc == null)
            .ToListAsync(ct);
        if (unread.Count == 0) return 0;

        var now = DateTime.UtcNow;
        foreach (var n in unread)
            n.ReadUtc = now;

        await _db.SaveChangesAsync(ct);
        return unread.Count;
    }

    private static RefundSummaryDto MapRefundToDto(Refund r) => new()    {
        Id               = r.Id,
        JobId            = r.JobId,
        JobTitle         = r.Job.Title,
        HomeownerName    = r.Job.Homeowner.FullName,
        HomeownerEmail   = r.Job.Homeowner.Email ?? string.Empty,
        PaymentId        = r.PaymentId,
        SuggestedAmount  = r.SuggestedAmount,
        FinalAmount      = r.FinalAmount,
        Penalty          = r.Penalty,
        HoursWorked      = r.HoursWorked,
        HoursWorkedAmount = r.HoursWorkedAmount,
        Status           = r.Status.ToString(),
        CancelReasonCode = r.Job.CancelReasonCode?.ToString(),
        CreatedAtUtc     = r.CreatedAtUtc,
        ProcessedAtUtc   = r.ProcessedAtUtc,
        TransferReference = r.TransferReference,
    };
}

using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace FixoApi.Services;

public class ProfileService : IProfileService
{
    private static readonly string[] AllowedCredentialTypes = ["image/jpeg", "image/png", "application/pdf"];
    private const long MaxCredentialBytes = 10 * 1024 * 1024;

    private readonly FixoDbContext _context;
    private readonly IBlobStorageService _blob;
    private readonly string _credentialsContainer;
    private readonly INotificationService? _notifications;
    private readonly IAddressResolver _addressResolver;
    private readonly ILogger<ProfileService>? _logger;
    private readonly ITradiePresenceService? _presence;

    public ProfileService(
        FixoDbContext context,
        IBlobStorageService blob,
        IConfiguration config,
        IAddressResolver addressResolver,
        INotificationService? notifications = null,
        ILogger<ProfileService>? logger = null,
        ITradiePresenceService? presence = null)
    {
        _context = context;
        _blob = blob;
        _credentialsContainer = config["AzureBlob:CredentialsContainer"] ?? "th-credentials";
        _addressResolver = addressResolver;
        _notifications = notifications;
        _logger = logger;
        _presence = presence;
    }

    public async Task<ProfileDto?> GetProfileAsync(string userId, bool isPublicView)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return null;
        if (isPublicView && (!user.IsActive || user.Role != Enums.UserRole.Tradie))
            return null;

        // ── Aggregated rating (M4-03) ──────────────────────────────────────────
        var now = DateTime.UtcNow;
        var reviews = await _context.Reviews
            .Include(r => r.Job)
            .VisibleAt(now)
            .Where(r => r.RevieweeId == userId)
            .ToListAsync();

        var avgRating = reviews.Count > 0
            ? Math.Round((decimal)reviews.Average(r => r.Rating), 1)
            : 0m;

        var lastName = isPublicView
            ? (string.IsNullOrWhiteSpace(user.LastName) ? string.Empty : $"{user.LastName.Trim()[0]}.")
            : user.LastName;

        var dto = new ProfileDto
        {
            Id            = user.Id,
            FirstName     = user.FirstName,
            LastName      = lastName,
            Role          = user.Role,
            AverageRating = avgRating,
            ReviewCount   = reviews.Count,
            MemberSinceUtc = user.CreatedAtUtc,
        };

        if (!isPublicView)
        {
            dto.Email       = user.Email;
            dto.PhoneNumber = user.PhoneNumber;
        }

        if (user.Role == Enums.UserRole.Tradie)
        {
            var tradie = await _context.TradieProfiles.FirstOrDefaultAsync(t => t.UserId == userId);
            if (tradie != null)
            {
                dto.TradeType       = tradie.TradeType;
                dto.BusinessName    = tradie.BusinessName;
                dto.IsVerified      = tradie.IsVerified;
                dto.HasInsurance    = tradie.HasInsurance;
                dto.NotYetChecked   = tradie.VerificationSource == Enums.VerificationSource.Auto;
                var insurance = await _context.TradieCredentials.AsNoTracking()
                    .Where(c => c.TradieProfileId == tradie.Id && c.Type == Enums.CredentialType.Insurance)
                    .Select(c => c.Status).ToListAsync();
                dto.InsuranceSelfDeclared = insurance.Contains(Enums.CredentialStatus.Declared) &&
                    !insurance.Contains(Enums.CredentialStatus.Approved);
                dto.IsAvailable     = tradie.IsAvailable;
                dto.LastSeenAtUtc   = tradie.LastSeenAtUtc;
                dto.Online          = _presence != null
                    ? await _presence.IsOnlineAsync(userId)
                    : tradie.IsAvailable;
                dto.ServiceRadiusKm = tradie.ServiceRadiusKm;
                dto.Bio              = tradie.Bio;
                dto.RegistrationNumber = tradie.RegistrationNumber;
                
                if (!isPublicView)
                {
                    dto.Address   = tradie.Address;
                    dto.Latitude  = tradie.Location?.Y;
                    dto.Longitude = tradie.Location?.X;

                    // Payout details are owner-only — never on the public view.
                    dto.BankAccountName     = tradie.BankAccountName;
                    dto.BankAccountNumber   = tradie.BankAccountNumber;
                    dto.BankAccountVerified = tradie.BankAccountVerified;
                    dto.IsGstRegistered     = tradie.IsGstRegistered;
                }
            }
        }

        return dto;
    }

    public async Task<bool> UpdateProfileAsync(string userId, ProfileUpdateDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return false;

        user.FirstName   = dto.FirstName;
        user.LastName    = dto.LastName;
        user.PhoneNumber = dto.PhoneNumber;

        if (user.Role == Enums.UserRole.Tradie)
        {
            var tradie = await _context.TradieProfiles.FirstOrDefaultAsync(t => t.UserId == userId);
            if (tradie == null)
            {
                tradie = await DeclaredVerification.NewProfileAsync(_context, userId);
                _context.TradieProfiles.Add(tradie);
            }

            var customCodes = await _context.ServiceCategories
                .Where(c => c.ParentId == null && c.Code != null).Select(c => c.Code!).ToListAsync();
            if (TradeCodes.TryNormalize(dto.TradeType, out var tradeType, customCodes)) tradie.TradeType = tradeType;
            if (dto.BusinessName    != null) tradie.BusinessName    = dto.BusinessName;
            if (dto.Bio             != null) tradie.Bio             = dto.Bio;
            if (dto.RegistrationNumber != null) tradie.RegistrationNumber = dto.RegistrationNumber;
            if (dto.IsAvailable.HasValue)    tradie.IsAvailable     = dto.IsAvailable.Value;
            if (dto.IsGstRegistered.HasValue) tradie.IsGstRegistered = dto.IsGstRegistered.Value;
            if (dto.ServiceRadiusKm.HasValue) tradie.ServiceRadiusKm = dto.ServiceRadiusKm.Value;
            if (dto.Address != null)
            {
                var address = dto.Address.Trim();
                var addressChanged = !string.Equals(address, tradie.Address, StringComparison.Ordinal);
                tradie.Address = address;
                if (address.Length == 0)
                {
                    tradie.Location = null;
                }
                else if (addressChanged || tradie.Location == null)
                {
                    var outcome = await TryGeocodeAsync(tradie, userId, address);
                    // 13b S7: a changed address that cannot be placed must not save silently,
                    // or the tradie becomes unmatchable without knowing. An unchanged address
                    // that fails its retry stays best-effort so other edits are not blocked.
                    if (addressChanged && outcome != GeocodeOutcome.Resolved)
                    {
                        tradie.Location = null;
                        throw outcome == GeocodeOutcome.Unavailable
                            ? new BusinessRuleException("address_lookup_unavailable",
                                "We couldn't check that address right now. Please try again in a moment.")
                            : new BusinessRuleException("address_not_found",
                                "We couldn't find that address. Check it and pick a suggestion.");
                    }
                }
            }
            else if (dto.Latitude.HasValue && dto.Longitude.HasValue)
            {
                tradie.Location = new Point(dto.Longitude.Value, dto.Latitude.Value) { SRID = 4326 };
            }

            var bankChanged = false;
            if (dto.BankAccountName != null &&
                dto.BankAccountName != tradie.BankAccountName)
            {
                tradie.BankAccountName = dto.BankAccountName;
                bankChanged = true;
            }
            if (dto.BankAccountNumber != null &&
                dto.BankAccountNumber != tradie.BankAccountNumber)
            {
                tradie.BankAccountNumber = dto.BankAccountNumber;
                bankChanged = true;
            }
            if (bankChanged)
            {
                // A changed name or number needs re-verification before payouts (BE-22).
                tradie.BankAccountVerified = false;
                tradie.BankVerifiedById    = null;
                tradie.BankVerifiedAtUtc   = null;
            }
        }

        await _context.SaveChangesAsync();
        return true;
    }

    // ── Tradie onboarding (P1-06) ────────────────────────────────────────────

    private Task<TradieProfile?> GetTradieAsync(string userId) =>
        _context.TradieProfiles.FirstOrDefaultAsync(t => t.UserId == userId);

    public async Task<List<TradieScheduleDto>?> GetScheduleAsync(string userId)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return null;

        return await _context.TradieSchedules
            .Where(s => s.TradieProfileId == tradie.Id)
            .OrderBy(s => s.Weekday)
            .Select(s => new TradieScheduleDto
            {
                Weekday = s.Weekday,
                StartTime = s.StartTime,
                EndTime = s.EndTime,
            })
            .ToListAsync();
    }

    public async Task<bool> UpdateScheduleAsync(string userId, UpdateScheduleRequest request)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return false;

        var existing = await _context.TradieSchedules
            .Where(s => s.TradieProfileId == tradie.Id)
            .ToListAsync();
        _context.TradieSchedules.RemoveRange(existing);

        foreach (var slot in request.Schedule)
        {
            _context.TradieSchedules.Add(new TradieSchedule
            {
                TradieProfileId = tradie.Id,
                Weekday = slot.Weekday,
                StartTime = slot.StartTime,
                EndTime = slot.EndTime,
            });
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<TradieRateDto>?> GetRatesAsync(string userId)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return null;

        return await _context.TradieRates
            .Where(r => r.TradieProfileId == tradie.Id)
            .Select(r => new TradieRateDto
            {
                ServiceId = r.ServiceId,
                ServiceName = r.Service.Name,
                HourlyRate = r.HourlyRate,
            })
            .ToListAsync();
    }

    public async Task<bool?> UpdateRatesAsync(string userId, UpdateRatesRequest request)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return null;

        var serviceIds = request.Rates.Select(r => r.ServiceId).Distinct().ToList();
        var validCount = await _context.Services.CountAsync(s => serviceIds.Contains(s.Id));
        if (validCount != serviceIds.Count) return false;

        var existing = await _context.TradieRates
            .Where(r => r.TradieProfileId == tradie.Id)
            .ToListAsync();
        _context.TradieRates.RemoveRange(existing);

        foreach (var rate in request.Rates)
        {
            _context.TradieRates.Add(new TradieRate
            {
                TradieProfileId = tradie.Id,
                ServiceId = rate.ServiceId,
                HourlyRate = rate.HourlyRate,
            });
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<TradieCredentialDto>?> GetCredentialsAsync(string userId)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return null;

        var creds = await _context.TradieCredentials
            .Include(c => c.Service)
            .Where(c => c.TradieProfileId == tradie.Id)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        var dtos = new List<TradieCredentialDto>();
        foreach (var c in creds)
        {
            dtos.Add(new TradieCredentialDto
            {
                Id = c.Id,
                Type = c.Type.ToString(),
                OriginalFileName = c.OriginalFileName,
                Status = c.Status.ToString(),
                RejectReason = c.RejectReason,
                ReviewedAtUtc = c.ReviewedAtUtc,
                LicenceBoard = c.LicenceBoard,
                LicenceNumber = c.LicenceNumber,
                LicenceExpiresUtc = c.LicenceExpiresUtc,
                ServiceId = c.ServiceId,
                ServiceName = c.Service?.Name,
                DownloadUrl = c.FileKey == null ? null : (await _blob.GetReadSasUriAsync(
                    c.FileKey, _credentialsContainer, TimeSpan.FromMinutes(15))).ToString(),
            });
        }
        return dtos;
    }

    public async Task<CredentialUploadResult> UploadCredentialAsync(
        string userId, Stream? content, string? fileName, string? contentType, string type, int? serviceId = null,
        CredentialDeclaration? declaration = null)
    {
        var tradie = await GetTradieAsync(userId);
        if (tradie is null) return new CredentialUploadResult { Error = "NotTradie" };

        if (!Enum.TryParse<CredentialType>(type, ignoreCase: true, out var credType))
            return new CredentialUploadResult { Error = "InvalidType" };

        // P14: with staff verification on, a file is required and the details are staff's to enter.
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_context);
        if (content is null && adminEnabled)
            return new CredentialUploadResult { Error = "FileRequired" };

        if (content is not null && !AllowedCredentialTypes.Contains((contentType ?? "").ToLowerInvariant()))
            return new CredentialUploadResult { Error = "InvalidFile" };

        // Only licences, insurance and certifications say anything about a trade; check before storing the file.
        string? linkedServiceName = null;
        if (serviceId is not null)
        {
            if (!CredentialServiceRules.CanLinkToService(credType))
                return new CredentialUploadResult { Error = "ServiceNotAllowed" };
            linkedServiceName = await _context.Services
                .Where(s => s.Id == serviceId.Value).Select(s => s.Name).FirstOrDefaultAsync();
            if (linkedServiceName is null)
                return new CredentialUploadResult { Error = "InvalidService" };
        }

        var key = content is null
            ? null
            : $"credentials/{tradie.Id}/{Guid.NewGuid()}{Path.GetExtension(fileName ?? "").ToLowerInvariant()}";

        var cred = new TradieCredential
        {
            TradieProfileId = tradie.Id,
            Type = credType,
            FileKey = key,
            OriginalFileName = content is null ? string.Empty : fileName ?? string.Empty,
            Status = CredentialStatus.Pending,
            ServiceId = serviceId,
        };

        if (!adminEnabled)
        {
            var now = DateTime.UtcNow;
            var error = DeclaredVerification.Apply(cred, declaration ?? new CredentialDeclaration(), now);
            if (error != null)
                return new CredentialUploadResult { Error = "InvalidDeclaration", Message = error };

            if (!await DeclaredVerification.NeedsStaffAsync(_context, cred) &&
                DeclaredVerification.IsComplete(cred, now))
                cred.Status = CredentialStatus.Declared;
        }

        if (content is not null)
            await _blob.UploadAsync(content, key!, contentType!, _credentialsContainer);

        // Declaring a licence or insurance completes an earlier upload that was waiting for details.
        if (cred.Status == CredentialStatus.Declared &&
            credType is CredentialType.License or CredentialType.Insurance)
        {
            var waiting = await _context.TradieCredentials
                .Where(c => c.TradieProfileId == tradie.Id && c.Type == credType &&
                            c.ServiceId == serviceId && c.Status == CredentialStatus.Pending)
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync();
            if (waiting != null)
            {
                waiting.Status = CredentialStatus.Declared;
                waiting.LicenceBoard = cred.LicenceBoard;
                waiting.LicenceClass = cred.LicenceClass;
                waiting.LicenceNumber = cred.LicenceNumber;
                waiting.LicenceExpiresUtc = cred.LicenceExpiresUtc;
                if (cred.FileKey != null)
                {
                    waiting.FileKey = cred.FileKey;
                    waiting.OriginalFileName = cred.OriginalFileName;
                }
                cred = waiting;
            }
        }

        if (cred.Id == 0) _context.TradieCredentials.Add(cred);
        if (cred.Type == CredentialType.Insurance && cred.Status == CredentialStatus.Declared)
            tradie.HasInsurance = true;
        await _context.SaveChangesAsync();

        // Nothing is waiting on staff for a declared item, so nobody is told it is.
        if (_notifications is not null && cred.Status == CredentialStatus.Pending)
        {
            var credTypeLabel = cred.Type.ToString();
            try
            {
                await _notifications.NotifyAsync(
                    NotificationEvents.CredentialSubmitted,
                    userId,
                    $"{credTypeLabel} credential received",
                    $"We received your {credTypeLabel} credential and our team will review it shortly.",
                    data: new Dictionary<string, string>
                    {
                        ["type"] = NotificationEvents.CredentialSubmitted,
                        ["credentialId"] = cred.Id.ToString(),
                    });
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "CredentialSubmitted notification for {UserId} failed.", userId);
            }

            var staffRows = new List<EmailSummaryRow>
            {
                new("Credential", $"#{cred.Id} ({credTypeLabel})"),
                new("File", cred.OriginalFileName),
            };
            if (linkedServiceName is not null)
                staffRows.Add(new("Service", linkedServiceName));

            try
            {
                await _notifications.SendToStaffAsync(new StaffAlert(
                    EventKey: NotificationEvents.CredentialStaffAlert,
                    EntityKey: $"credential:{cred.Id}",
                    Heading: "Credential awaiting review",
                    Body: $"A tradie uploaded a {credTypeLabel} credential ({cred.OriginalFileName}) for review.",
                    Rows: staffRows,
                    AdminPath: "/credentials"));
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "CredentialStaffAlert notification for credential {CredentialId} failed.", cred.Id);
            }
        }

        return new CredentialUploadResult
        {
            Credential = new TradieCredentialDto
            {
                Id = cred.Id,
                Type = cred.Type.ToString(),
                OriginalFileName = cred.OriginalFileName,
                Status = cred.Status.ToString(),
                ServiceId = cred.ServiceId,
                ServiceName = linkedServiceName,
                LicenceBoard = cred.LicenceBoard,
                LicenceNumber = cred.LicenceNumber,
                LicenceExpiresUtc = cred.LicenceExpiresUtc,
                DownloadUrl = cred.FileKey == null ? null : (await _blob.GetReadSasUriAsync(
                    cred.FileKey, _credentialsContainer, TimeSpan.FromMinutes(15))).ToString(),
            },
        };
    }

    /// <summary>
    /// The bookable services in category order. Each row carries its category path, so clients can
    /// group them; <c>Category</c> stays the top-level code that older builds read.
    /// </summary>
    public async Task<List<ServiceCatalogDto>> GetServicesAsync()
    {
        var tree = await CategoryTree.LoadAsync(_context);
        var order = tree.InTreeOrder().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var services = await _context.Services.AsNoTracking().ToListAsync();

        return services
            .Where(s => tree.IsActive(s.CategoryId))
            .OrderBy(s => order.GetValueOrDefault(s.CategoryId, int.MaxValue)).ThenBy(s => s.Name)
            .Select(s => new ServiceCatalogDto
            {
                Id = s.Id,
                Name = s.Name,
                Category = tree.RootCode(s.CategoryId),
                CategoryId = s.CategoryId,
                CategoryPath = tree.PathNames(s.CategoryId),
                CategoryPathIds = tree.PathTo(s.CategoryId).Select(c => c.Id).ToList(),
                RequiresLicence = s.RequiresLicence,
            })
            .ToList();
    }

    private enum GeocodeOutcome { Resolved, NotFound, Unavailable }

    private async Task<GeocodeOutcome> TryGeocodeAsync(TradieProfile tradie, string userId, string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return GeocodeOutcome.NotFound;

        try
        {
            var result = await _addressResolver.SearchAsync(address, CancellationToken.None);
            if (result.Items.Count > 0)
            {
                var candidate = result.Items[0];
                tradie.Location = new Point(candidate.Longitude, candidate.Latitude) { SRID = 4326 };
                return GeocodeOutcome.Resolved;
            }
            return GeocodeOutcome.NotFound;
        }
        catch (AddressResolutionUnavailableException)
        {
            _logger?.LogWarning("Address resolution unavailable while geocoding tradie {UserId}.", userId);
            return GeocodeOutcome.Unavailable;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Geocoding failed for tradie {UserId}.", userId);
            return GeocodeOutcome.Unavailable;
        }
    }
}

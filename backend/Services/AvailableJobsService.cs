using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;

namespace FixoApi.Services;

/// <summary>
/// Plan 10 (Q7.4): tradie "Available jobs" board.
///
/// A project job appears here when:
///   • JobType == Project
///   • Status == Requested
///   • OpenToBoard == true
///   • QuotesCloseAtUtc &gt; now (window still open)
///   • The tradie is verified and their account is active
///   • The tradie offers the job's service (has a TradieRate row)
///   • The tradie is within radius of the job
///   • The tradie's licence credential is approved when the service RequiresLicence
///   • The tradie has not been blocked by the homeowner (and vice versa)
///   • The tradie has not already submitted a quote for this job
///
/// Address is masked to suburb (P5-01) — the full address stays hidden until Booked.
/// </summary>
public class AvailableJobsService
{
    private readonly FixoDbContext _context;
    private readonly IConfiguration _config;
    private readonly IPhotoUrlSigner _photoSigner; // §4: signed photo URLs
    private readonly ILogger<AvailableJobsService> _logger;

    private const double MetresPerKm = 1000.0;

    public AvailableJobsService(
        FixoDbContext context,
        IConfiguration config,
        IPhotoUrlSigner photoSigner,
        ILogger<AvailableJobsService> logger)
    {
        _context = context;
        _config = config;
        _photoSigner = photoSigner;
        _logger = logger;
    }

    private double RadiusKm => _config.GetValue<double>("Matching:RadiusKm", 25.0);

    /// <summary>
    /// Returns the paged list of available project jobs for the requesting tradie.
    /// </summary>
    public async Task<AvailableJobsResponse> GetAvailableJobsAsync(
        string tradieId, int page, int pageSize, CancellationToken ct = default)
    {
        pageSize = Math.Clamp(pageSize, 1, 50);
        page = Math.Max(1, page);

        var now = DateTime.UtcNow;

        // --- Tradie profile: location + services + credential status ----
        var profile = await _context.TradieProfiles
            .AsNoTracking()
            .Where(p => p.UserId == tradieId)
            .Select(p => new { p.Location, p.ServiceRadiusKm, p.UserId, p.IsVerified, IsActive = p.User.IsActive })
            .FirstOrDefaultAsync(ct);

        // Only verified tradies on active accounts may browse the open board.
        if (profile is { IsVerified: false } or { IsActive: false })
        {
            _logger.LogInformation(
                "AvailableJobsService: tradie {TradieId} is unverified or deactivated — returning empty board.", tradieId);
            return new AvailableJobsResponse { Page = page, PageSize = pageSize };
        }

        if (profile?.Location == null)
        {
            _logger.LogInformation(
                "AvailableJobsService: tradie {TradieId} has no location — returning empty board.", tradieId);
            return new AvailableJobsResponse { Page = page, PageSize = pageSize };
        }

        var tradieLocation = profile.Location;
        var radiusMetres = RadiusKm * MetresPerKm;
        var searchArea = Geo.SearchArea(tradieLocation, radiusMetres);
        // 13b S8: the tradie's own service radius can only narrow the board, never widen it.
        var effectiveRadiusMetres = Geo.EffectiveRadiusMetres(radiusMetres, profile.ServiceRadiusKm);

        // P13 (Z6.2): the board is closed while fees are overdue, and says why.
        if (await TradieEligibility.HasOverdueFeesAsync(_context, tradieId))
            return new AvailableJobsResponse
            {
                Page = page, PageSize = pageSize, BlockedReason = EligibilityReasons.FeesOverdue,
            };

        // Service IDs this tradie has a rate for.
        var tradieServiceIds = await _context.TradieRates
            .AsNoTracking()
            .Where(r => r.TradieProfile.UserId == tradieId)
            .Select(r => r.ServiceId)
            .ToListAsync(ct);

        if (tradieServiceIds.Count == 0)
            return new AvailableJobsResponse { Page = page, PageSize = pageSize };

        // Jobs already quoted by this tradie — excluded from the board.
        var alreadyQuotedJobIds = await _context.Quotes
            .AsNoTracking()
            .Where(q => q.TradieId == tradieId)
            .Select(q => q.JobId)
            .ToListAsync(ct);

        // Homeowners who have blocked this tradie (or been blocked by them).
        var blockedUserIds = await _context.UserBlocks
            .AsNoTracking()
            .Where(b => b.BlockerId == tradieId || b.BlockedId == tradieId)
            .Select(b => b.BlockerId == tradieId ? b.BlockedId : b.BlockerId)
            .ToListAsync(ct);

        // Licence-gated services among the tradie's, with the board each one names (13b A2).
        var licencedServices = await _context.Services
            .AsNoTracking()
            .Where(s => tradieServiceIds.Contains(s.Id) && s.RequiresLicence)
            .Select(s => new { s.Id, s.LicenceBoard })
            .ToListAsync(ct);
        var licencedServiceIds = licencedServices.Select(s => s.Id).ToHashSet();

        // Boards of the tradie's approved, unexpired licences. A licenced service is quottable
        // when a licence from its board is held; a service with no board accepts any board.
        var heldLicences = new List<(int? ServiceId, string? Board)>();
        if (licencedServices.Count > 0)
        {
            var held = await _context.TradieCredentials
                .AsNoTracking()
                .Where(c =>
                    c.TradieProfile.UserId == tradieId &&
                    c.Status == CredentialStatus.Approved &&
                    c.Type == CredentialType.License &&
                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > now))
                .Select(c => new { c.ServiceId, c.LicenceBoard })
                .ToListAsync(ct);
            heldLicences = held.Select(h => (h.ServiceId, h.LicenceBoard)).ToList();
        }
        var legacyLicence = LicenceRules.LegacyFallbackEnabled;

        var quottableServiceIds = tradieServiceIds
            .Where(id => !licencedServiceIds.Contains(id))
            .ToHashSet();
        foreach (var svc in licencedServices)
        {
            var board = LicenceRules.NormaliseBoard(svc.LicenceBoard);
            // 13b: a licence counts for the service it is linked to; unlinked (legacy) ones count by board.
            if (heldLicences.Any(h =>
                    (h.ServiceId == svc.Id || (h.ServiceId == null && legacyLicence)) &&
                    (board == null || h.Board == board)))
                quottableServiceIds.Add(svc.Id);
        }

        // Extra credential types staff require for a service (Certification / Other).
        var requiredTypeServices = await _context.Services
            .AsNoTracking()
            .Where(s => tradieServiceIds.Contains(s.Id) && s.RequiredCredentialTypes != null && s.RequiredCredentialTypes != "")
            .Select(s => new { s.Id, s.RequiredCredentialTypes })
            .ToListAsync(ct);
        foreach (var rs in requiredTypeServices)
            if (!await TradieEligibility.HoldsRequiredCredentialsAsync(_context, tradieId, rs.Id, rs.RequiredCredentialTypes))
                quottableServiceIds.Remove(rs.Id);

        // 13b A10: services that require insurance are only quottable with a current certificate.
        var insuranceServiceIds = await _context.Services
            .AsNoTracking()
            .Where(s => tradieServiceIds.Contains(s.Id) && s.RequiresInsurance)
            .Select(s => s.Id)
            .ToListAsync(ct);
        if (insuranceServiceIds.Count > 0)
        {
            var insured = await _context.TradieProfiles
                .AsNoTracking()
                .AnyAsync(p => p.UserId == tradieId && p.HasInsurance, ct);
            var links = await InsuranceRules.LoadCurrentLinksAsync(_context, tradieId, ct);
            quottableServiceIds.ExceptWith(
                insuranceServiceIds.Where(id => !InsuranceRules.Covers(insured, links, id)));
        }

        if (quottableServiceIds.Count == 0)
            return new AvailableJobsResponse { Page = page, PageSize = pageSize };

        // --- Open project jobs in the bounding-box area ----------------
        // Bounding-box prefilter in SQL (EF spatial LINQ); exact Haversine
        // radius filter in memory before paging (corners of the box exceed radius).
        var inBox = await _context.Jobs
            .AsNoTracking()
            .Where(j =>
                j.JobType == JobType.Project &&
                j.Status == JobStatus.Requested &&
                j.OpenToBoard &&
                j.QuotesCloseAtUtc != null && j.QuotesCloseAtUtc > now &&
                quottableServiceIds.Contains(j.ServiceId) &&
                !alreadyQuotedJobIds.Contains(j.Id) &&
                !blockedUserIds.Contains(j.HomeownerId) &&
                j.Location != null &&
                j.Location.Intersects(searchArea))
            .OrderByDescending(j => j.CreatedAtUtc)
            .Select(j => new { j.Id, j.Location })
            .ToListAsync(ct);

        var matchingIds = inBox
            .Where(j => Geo.HaversineMetres(j.Location!, tradieLocation) <= effectiveRadiusMetres)
            .Select(j => j.Id)
            .ToList();

        var totalCount = matchingIds.Count;
        var pageIds = matchingIds
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var jobs = pageIds.Count > 0
            ? await _context.Jobs
                .AsNoTracking()
                .Include(j => j.Photos)
                .Where(j => pageIds.Contains(j.Id))
                .OrderByDescending(j => j.CreatedAtUtc)
                .ToListAsync(ct)
            : new List<Job>();

        // Quote counts for these jobs (how many quotes already received).
        var jobIds = jobs.Select(j => j.Id).ToList();
        var quoteCounts = jobIds.Count > 0
            ? await _context.Quotes
                .AsNoTracking()
                .Where(q => jobIds.Contains(q.JobId) && q.Status == QuoteStatus.Submitted && q.ValidUntilUtc > now)
                .GroupBy(q => q.JobId)
                .Select(g => new { JobId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.JobId, x => x.Count, ct)
            : new Dictionary<int, int>();

        // §4: pre-sign photo URLs for all jobs on this page before the sync Select.
        var signedUrls = new Dictionary<int, string>();
        foreach (var job in jobs)
        {
            foreach (var p in job.Photos)
            {
                if (!signedUrls.ContainsKey(p.Id))
                {
                    try { signedUrls[p.Id] = await _photoSigner.SignAsync(p.BlobKey); }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex,
                            "Could not sign photo URL for blob {BlobKey} — omitting.", p.BlobKey);
                    }
                }
            }
        }

        var tree = await CategoryTree.LoadAsync(_context);
        var items = jobs.Select(j =>
        {
            var suburb = j.Address?.Split(',').FirstOrDefault()?.Trim() ?? "";
            double? distKm = j.Location != null
                ? Math.Round(Geo.HaversineMetres(j.Location, tradieLocation) / MetresPerKm, 1)
                : null;

            quoteCounts.TryGetValue(j.Id, out var received);

            return new AvailableJobDto
            {
                Id = j.Id,
                Title = j.Title,
                Category = j.Category,
                CategoryId = tree.CategoryIdOfService(j.ServiceId),
                CategoryPath = tree.PathNames(tree.CategoryIdOfService(j.ServiceId)),
                Description = j.Description,
                Urgency = j.Urgency.ToString(),
                ServiceId = j.ServiceId,
                Suburb = suburb,
                DistanceKm = distKm,
                ScopeNotes = j.ScopeNotes,
                BudgetMin = j.BudgetMin,
                BudgetMax = j.BudgetMax,
                MaterialsBy = j.MaterialsBy.ToString(),
                SiteVisitWelcome = j.SiteVisitWelcome,
                TimingPreference = j.TimingPreference.ToString(),
                ScheduledStartUtc = j.ScheduledStartUtc,
                ScheduledEndUtc = j.ScheduledEndUtc,
                QuotesReceived = received,
                QuotesCloseAtUtc = j.QuotesCloseAtUtc!.Value,
                CreatedAtUtc = j.CreatedAtUtc,
                Photos = j.Photos
                    .Select(p => new JobPhotoDto
                    {
                        Id = p.Id,
                        Url = signedUrls.TryGetValue(p.Id, out var su) ? su : string.Empty,
                        OriginalFileName = p.OriginalFileName,
                    })
                    .Where(p => !string.IsNullOrEmpty(p.Url))
                    .ToList(),
            };
        }).ToList();

        return new AvailableJobsResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }
}

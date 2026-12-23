using FixoApi.Data;
using FixoApi.Email;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Hubs;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Services.Payout;
using Hangfire;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;

namespace FixoApi.Services;

/// <summary>
/// Rule-based tradie matching engine with sequential offer dispatch (P3-02 → P3-06).
///
/// Ranking algorithm (P3-02):
///   Score is the weighted sum in <see cref="MatchScoring"/> (13b R1): distance, rating, hours fit,
///   responsiveness, reliability, trust extras and current load.
///
/// Sequential offer flow (P3-03 → P3-06):
///   1. Rank candidates by score (Auto stage, strict radius).
///   2. Skip tradies who already have a non-Pending offer for this job.
///   3. Create a JobOffer, schedule Hangfire timeout (P3-04).
///   4. Emit SignalR + FCM (P3-03 / P3-10).
///   5. When Auto list exhausted → Broadened stage (P3-05).
///   6. When Broadened list also exhausted → hold the job open, tell the homeowner, alert staff;
///      cancel only if still unmatched after the hold (13b R3).
///
/// Uses EF Core spatial LINQ (NetTopologySuite) — never raw PostGIS SQL.
/// </summary>
public class MatchingService : IMatchingService
{
    private readonly FixoDbContext _context;
    private readonly IHubContext<JobHub> _jobHub;
    private readonly PushNotificationService _push;
    private readonly IBackgroundJobClient _hangfire;
    private readonly IJobStatusService _jobStatusService;
    private readonly ILogger<MatchingService> _logger;
    private readonly ITradiePresenceService? _presence;
    private readonly INotificationService? _notifications;

    private readonly double _radiusKm;
    private readonly double _broadenedRadiusKm;
    private readonly int _offerWindowMinutes;
    private readonly int _exhaustedHoldHours;

    private const double MetresPerKm = 1000.0;

    // Used for scoring only, so a tradie with no reviews is not ranked as a 0-star one.
    private const double NeutralRating = 3.5;

    public MatchingService(
        FixoDbContext context,
        IHubContext<JobHub> jobHub,
        PushNotificationService push,
        IBackgroundJobClient hangfire,
        IJobStatusService jobStatusService,
        IConfiguration config,
        ILogger<MatchingService> logger,
        ITradiePresenceService? presence = null,
        INotificationService? notifications = null)
    {
        _notifications    = notifications;
        _context          = context;
        _jobHub           = jobHub;
        _push             = push;
        _hangfire         = hangfire;
        _jobStatusService = jobStatusService;
        _logger           = logger;
        _presence         = presence;
        _radiusKm         = config.GetValue<double>("Matching:RadiusKm", 25.0);
        _broadenedRadiusKm = config.GetValue<double>("Matching:BroadenedRadiusKm", 50.0);
        _offerWindowMinutes = config.GetValue<int>("Matching:OfferWindowMinutes", 10);
        _exhaustedHoldHours = Math.Max(1, config.GetValue<int>("Matching:ExhaustedHoldHours", 24));
    }

    // ── FindMatchesAsync (legacy broadcast helper) ────────────────────────────

    /// <inheritdoc/>
    public async Task<List<TradieMatchDto>> FindMatchesAsync(Job job)
    {
        if (job.Location == null)
            return new List<TradieMatchDto>();

        var jobLocation  = job.Location;
        var radiusMetres = _radiusKm * MetresPerKm;
        var searchArea   = Geo.SearchArea(jobLocation, radiusMetres);

        var service = await _context.Services.FindAsync(job.ServiceId);
        
        // P8-02: never surface a tradie on either side of a block.
        var excluded = await GetBlockedTradieIdsAsync(job.HomeownerId);

        // Same box-prefilter + in-memory exact distance as RankTradiesAsync.
        var inBoxQuery = _context.TradieProfiles
            .Include(t => t.User)
            .Where(t =>
                t.IsAvailable &&
                t.IsVerified &&
                t.User.IsActive &&
                t.Location != null &&
                _context.TradieRates.Any(r => r.TradieProfileId == t.Id && r.ServiceId == job.ServiceId) &&
                !excluded.Contains(t.UserId) &&
                t.Location.Intersects(searchArea));
                
        // P10-08: Licence-Gated Matching
        if (service != null && service.RequiresLicence)
        {
            var licBoard = LicenceRules.NormaliseBoard(service.LicenceBoard);
            var licNow = DateTime.UtcNow;
            var licServiceId = job.ServiceId;
            var licLegacy = LicenceRules.LegacyFallbackEnabled;
            var countingCredentials = _context.TradieCredentials.WhereCounts();
            inBoxQuery = inBoxQuery.Where(t => 
                countingCredentials.Any(c =>
                    c.TradieProfileId == t.Id &&
                    c.Type == CredentialType.License &&
                    (c.ServiceId == licServiceId || (c.ServiceId == null && licLegacy)) &&
                    (licBoard == null || c.LicenceBoard == licBoard) &&
                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > licNow)
                ));
        }

        // 13b A10: services that require insurance only go to insured tradies.
        if (service != null && service.RequiresInsurance)
            inBoxQuery = inBoxQuery.Where(t => t.HasInsurance);

        var inBox = await inBoxQuery.ToListAsync();

        var tradies = inBox
            .Where(t => Geo.HaversineMetres(t.Location!, jobLocation) <= Geo.EffectiveRadiusMetres(radiusMetres, t.ServiceRadiusKm))
            .OrderBy(t => Geo.HaversineMetres(t.Location!, jobLocation))
            .ToList();

        if (_presence != null && tradies.Count > 0)
        {
            var onlineIds = await _presence.FilterOnlineAsync(tradies.Select(t => t.UserId));
            tradies = tradies.Where(t => onlineIds.Contains(t.UserId)).ToList();
        }

        tradies = await KeepEligibleAsync(job, tradies, t => t.UserId);

        if (tradies.Count == 0)
            return new List<TradieMatchDto>();

        var tradieIds    = tradies.Select(t => t.UserId).ToList();
        var ratingGroups = await GetRatingLookupAsync(tradieIds);

        var matches = tradies.Select(t =>
        {
            var distanceM  = Geo.HaversineMetres(t.Location!, jobLocation);
            var distanceKm = distanceM / MetresPerKm;
            var initials   = GetInitials(t.User.FirstName, t.User.LastName);

            ratingGroups.TryGetValue(t.UserId, out var stats);
            var hasStats = ratingGroups.ContainsKey(t.UserId);

            return new TradieMatchDto
            {
                TradieId    = t.UserId,
                Initials    = initials,
                Name        = $"{t.User.FirstName} {t.User.LastName}".Trim(),
                Trade       = t.TradeType,
                Verified    = t.IsVerified,
                HasInsurance = t.HasInsurance,
                DistanceKm  = Math.Round(distanceKm, 1),
                Distance    = $"{distanceKm:F1} km away",
                Rating      = hasStats ? Math.Round(stats.AvgRating, 1) : 0,
                ReviewCount = hasStats ? stats.ReviewCount : 0,
            };
        }).ToList();
        await TradieLabels.ApplyAsync(_context, matches);
        return matches;
    }

    // ── FindTradiesForServiceAsync ────────────────────────────────────────────

    /// <inheritdoc/>
    public async Task<List<ServiceSearchResultDto>> FindTradiesForServiceAsync(
        double latitude, double longitude, int serviceId)
    {
        var location     = new Point(longitude, latitude) { SRID = 4326 };
        var radiusMetres = _radiusKm * MetresPerKm;
        var searchArea   = Geo.SearchArea(location, radiusMetres);

        var licenceService = await _context.Services
            .Where(s => s.Id == serviceId && s.RequiresLicence)
            .Select(s => new { s.LicenceBoard })
            .FirstOrDefaultAsync();
        var requiresLicence = licenceService != null;
        var requiresInsurance = await _context.Services
            .AnyAsync(s => s.Id == serviceId && s.RequiresInsurance);
        var licBoard = LicenceRules.NormaliseBoard(licenceService?.LicenceBoard);
        var licNow = DateTime.UtcNow;
        var licLegacy = LicenceRules.LegacyFallbackEnabled;
        var countingCredentials = _context.TradieCredentials.WhereCounts();

        // Bounding-box prefilter in SQL (EF spatial LINQ); the exact radius and
        // ordering are applied in memory — see Geo for why ST_Distance can't
        // be compared against metres here. This search has no signed-in homeowner,
        // so blocks are enforced when the request is made.
        var candidates = await _context.TradieRates
            .Include(rate => rate.TradieProfile)
                .ThenInclude(profile => profile.User)
            .Where(rate => rate.ServiceId == serviceId
                && rate.TradieProfile.IsVerified
                && rate.TradieProfile.User.IsActive
                && rate.TradieProfile.IsAvailable
                && rate.TradieProfile.Location != null
                && rate.TradieProfile.Location.Intersects(searchArea)
                && (!requiresInsurance || rate.TradieProfile.HasInsurance)
                && (!requiresLicence || countingCredentials.Any(c =>
                    c.TradieProfileId == rate.TradieProfileId &&
                    c.Type == CredentialType.License &&
                    (c.ServiceId == serviceId || (c.ServiceId == null && licLegacy)) &&
                    (licBoard == null || c.LicenceBoard == licBoard) &&
                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > licNow))))
            .ToListAsync();

        var withinRadius = candidates
            .Where(rate => Geo.HaversineMetres(rate.TradieProfile.Location!, location) <= Geo.EffectiveRadiusMetres(radiusMetres, rate.TradieProfile.ServiceRadiusKm))
            .OrderBy(rate => Geo.HaversineMetres(rate.TradieProfile.Location!, location))
            .ToList();

        // P13 (Z6.2): tradies with overdue fees are not offered to homeowners.
        var frozenIds = (await _context.FeeStatements
                .Where(FeeStatementRules.PastDue(DateTime.UtcNow))
                .Select(s => s.TradieId).Distinct().ToListAsync())
            .ToHashSet();
        withinRadius = withinRadius.Where(r => !frozenIds.Contains(r.TradieProfile.UserId)).ToList();

        // Extra required credential types: same rule as quoting, so nobody is suggested then refused.
        var requiredTypes = await _context.Services
            .Where(s => s.Id == serviceId)
            .Select(s => s.RequiredCredentialTypes)
            .FirstOrDefaultAsync();
        if (CredentialServiceRules.ParseRequired(requiredTypes).Count > 0)
        {
            var qualified = new List<TradieRate>(withinRadius.Count);
            foreach (var rate in withinRadius)
                if (await TradieEligibility.HoldsRequiredCredentialsAsync(
                        _context, rate.TradieProfile.UserId, serviceId, requiredTypes))
                    qualified.Add(rate);
            withinRadius = qualified;
        }

        if (requiresInsurance)
        {
            var covered = new List<TradieRate>(withinRadius.Count);
            foreach (var rate in withinRadius)
                if (await InsuranceRules.CoversAsync(_context, rate.TradieProfile.UserId, serviceId))
                    covered.Add(rate);
            withinRadius = covered;
        }

        if (_presence != null && withinRadius.Count > 0)
        {
            var onlineIds = await _presence.FilterOnlineAsync(withinRadius.Select(r => r.TradieProfile.UserId));
            withinRadius = withinRadius.Where(r => onlineIds.Contains(r.TradieProfile.UserId)).ToList();
        }

        return withinRadius
            .Select(rate => new ServiceSearchResultDto
            {
                TradieId     = rate.TradieProfile.UserId,
                Name         = (rate.TradieProfile.User.FirstName + " " + rate.TradieProfile.User.LastName).Trim(),
                BusinessName = rate.TradieProfile.BusinessName,
                HourlyRate   = rate.HourlyRate,
                DistanceKm   = Math.Round(
                    Geo.HaversineMetres(rate.TradieProfile.Location!, location) / MetresPerKm, 1),
            })
            .ToList();
    }

    // ── P12-05: Choose-a-Tradie list ─────────────────────────────────────────

    /// <inheritdoc/>
    public async Task<List<TradieListDto>> GetTradieListForJobAsync(
        Job job, TradieListQuery query)
    {
        if (job.Location == null)
            return new List<TradieListDto>();

        var jobLocation  = job.Location;
        var radiusMetres = _radiusKm * MetresPerKm;
        var searchArea   = Geo.SearchArea(jobLocation, radiusMetres);

        var service = await _context.Services.FindAsync(job.ServiceId);

        // P8-02: never surface a tradie on either side of a block.
        var excluded = await GetBlockedTradieIdsAsync(job.HomeownerId);

        // P10-08 licence gating still applies to the browse list.
        var inBoxQuery = _context.TradieRates
            .Include(rate => rate.TradieProfile).ThenInclude(profile => profile.User)
            .Where(rate => rate.ServiceId == job.ServiceId
                && rate.TradieProfile.IsAvailable
                && rate.TradieProfile.IsVerified
                && rate.TradieProfile.User.IsActive
                && rate.TradieProfile.Location != null
                && !excluded.Contains(rate.TradieProfile.UserId)
                && rate.TradieProfile.Location.Intersects(searchArea));

        if (service != null && service.RequiresLicence)
        {
            var licBoard = LicenceRules.NormaliseBoard(service.LicenceBoard);
            var licNow = DateTime.UtcNow;
            var licServiceId = job.ServiceId;
            var licLegacy = LicenceRules.LegacyFallbackEnabled;
            var countingCredentials = _context.TradieCredentials.WhereCounts();
            inBoxQuery = inBoxQuery.Where(rate =>
                countingCredentials.Any(c =>
                    c.TradieProfileId == rate.TradieProfileId &&
                    c.Type == CredentialType.License &&
                    (c.ServiceId == licServiceId || (c.ServiceId == null && licLegacy)) &&
                    (licBoard == null || c.LicenceBoard == licBoard) &&
                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > licNow)));
        }

        // 13b A10: services that require insurance only go to insured tradies.
        if (service != null && service.RequiresInsurance)
            inBoxQuery = inBoxQuery.Where(r => r.TradieProfile.HasInsurance);

        // Optional client-side filters (P12-05).
        if (query.Verified == true)  inBoxQuery = inBoxQuery.Where(r => r.TradieProfile.IsVerified);
        if (query.Insured == true)   inBoxQuery = inBoxQuery.Where(r => r.TradieProfile.HasInsurance);
        if (query.AvailableNow == true) inBoxQuery = inBoxQuery.Where(r => r.TradieProfile.IsAvailable);

        var inBox = await inBoxQuery.ToListAsync();

        var candidates = inBox
            .Where(r => Geo.HaversineMetres(r.TradieProfile.Location!, jobLocation) <= Geo.EffectiveRadiusMetres(radiusMetres, r.TradieProfile.ServiceRadiusKm))
            .ToList();

        Dictionary<string, TradiePresenceStatus>? presenceMap = null;
        if (_presence != null && candidates.Count > 0)
        {
            presenceMap = await _presence.GetPresenceAsync(
                candidates.Select(r => r.TradieProfile.UserId));
            candidates = candidates
                .Where(r => presenceMap.TryGetValue(r.TradieProfile.UserId, out var p) && p.Online)
                .ToList();
        }

        candidates = await KeepEligibleAsync(job, candidates, r => r.TradieProfile.UserId);

        if (candidates.Count == 0)
            return new List<TradieListDto>();

        var tradieIds   = candidates.Select(r => r.TradieProfile.UserId).ToList();
        var ratingLookup = await GetRatingLookupAsync(tradieIds);

        // Completed-jobs count per tradie (P12-05 row data).
        var completedCounts = await _context.Jobs
            .Where(j => j.Status == JobStatus.Completed && j.MatchedTradieId != null
                        && tradieIds.Contains(j.MatchedTradieId))
            .GroupBy(j => j.MatchedTradieId!)
            .Select(g => new { TradieId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TradieId, x => x.Count);

        // v1.7 (P12-03): reuse the null-safe scoring — flexible jobs redistribute
        // the schedule weight to distance/rating instead of scoring 0.
        var ranked = await RankTradiesAsync(job, broadened: false);
        var scoreById = ranked.ToDictionary(r => r.TradieId, r => r.Score);
        var reasonsById = ranked.ToDictionary(r => r.TradieId, r => r.Reasons);

        var rows = candidates.Select(rate =>
        {
            var t        = rate.TradieProfile;
            var distanceM  = Geo.HaversineMetres(t.Location!, jobLocation);
            var distanceKm = distanceM / MetresPerKm;

            ratingLookup.TryGetValue(t.UserId, out var stats);
            var hasStats = ratingLookup.ContainsKey(t.UserId);

            scoreById.TryGetValue(t.UserId, out var score);
            if (score == 0) score = rate.HourlyRate == 0 ? 0 : 0.5; // sane fallback for unrated tradies

            TradiePresenceStatus pStatus = default;
            var hasPresence = presenceMap != null && presenceMap.TryGetValue(t.UserId, out pStatus);

            return new TradieListDto
            {
                TradieId       = t.UserId,
                Name           = $"{t.User.FirstName} {t.User.LastName}".Trim(),
                BusinessName   = t.BusinessName,
                Initials       = GetInitials(t.User.FirstName, t.User.LastName),
                Verified       = t.IsVerified,
                Insured        = t.HasInsurance,
                Available      = t.IsAvailable,
                Online         = hasPresence ? pStatus.Online : t.IsAvailable,
                LastSeenAtUtc  = hasPresence ? pStatus.LastSeenAtUtc : t.LastSeenAtUtc,
                Rating         = hasStats ? Math.Round(stats.AvgRating, 1) : 0,
                ReviewCount    = hasStats ? stats.ReviewCount : 0,
                CompletedJobs  = completedCounts.TryGetValue(t.UserId, out var c) ? c : 0,
                DistanceKm     = Math.Round(distanceKm, 1),
                Distance       = $"{distanceKm:F1} km away",
                HourlyRate     = rate.HourlyRate,
                // D8: the listed rate is the final consumer price; the flag
                // drives "Incl. GST" vs "No GST charged" on the client.
                IsGstRegistered = t.IsGstRegistered,
                Score          = score,
                Reasons        = reasonsById.GetValueOrDefault(t.UserId) ?? new List<MatchReasonDto>(),
                Bio            = t.Bio,
            };
        });

        // Server owns ranking (P12-05): "best" = the existing composite score.
        rows = (query.Sort?.Trim().ToLowerInvariant()) switch
        {
            "rating"   => rows.OrderByDescending(r => r.Rating).ThenByDescending(r => r.ReviewCount),
            "distance" => rows.OrderBy(r => r.DistanceKm),
            "rate"     => rows.OrderBy(r => r.HourlyRate),
            _          => rows.OrderByDescending(r => r.Score),
        };

        var list = rows.ToList();
        await TradieLabels.ApplyAsync(_context, list);
        return list;
    }

    // ── P3-02: Ranking algorithm ──────────────────────────────────────────────

    /// <inheritdoc/>
    public async Task<List<RankedTradieDto>> RankTradiesAsync(Job job, bool broadened = false)
    {
        if (job.Location == null)
            return new List<RankedTradieDto>();

        var jobLocation  = job.Location;
        var radiusMetres = (broadened ? _broadenedRadiusKm : _radiusKm) * MetresPerKm;
        var searchArea   = Geo.SearchArea(jobLocation, radiusMetres);

        var service = await _context.Services.FindAsync(job.ServiceId);
        
        // P8-02: blocks apply in both directions (homeowner↔tradie).
        var excluded = await GetBlockedTradieIdsAsync(job.HomeownerId);

        // SQL does the cheap box test via EF Core spatial LINQ; the exact
        // great-circle radius filter and the score are computed in memory
        // (see Geo — ST_Distance on geometry(4326) returns degrees).
        var inBoxQuery = _context.TradieProfiles
            .Include(t => t.User)
            .Where(t =>
                t.IsAvailable &&
                t.IsVerified &&
                t.User.IsActive &&
                t.Location != null &&
                _context.TradieRates.Any(r => r.TradieProfileId == t.Id && r.ServiceId == job.ServiceId) &&
                !excluded.Contains(t.UserId) &&
                t.Location.Intersects(searchArea));
                
        // P10-08: Licence-Gated Matching
        if (service != null && service.RequiresLicence)
        {
            var licBoard = LicenceRules.NormaliseBoard(service.LicenceBoard);
            var licNow = DateTime.UtcNow;
            var licServiceId = job.ServiceId;
            var licLegacy = LicenceRules.LegacyFallbackEnabled;
            var countingCredentials = _context.TradieCredentials.WhereCounts();
            inBoxQuery = inBoxQuery.Where(t => 
                countingCredentials.Any(c =>
                    c.TradieProfileId == t.Id &&
                    c.Type == CredentialType.License &&
                    (c.ServiceId == licServiceId || (c.ServiceId == null && licLegacy)) &&
                    (licBoard == null || c.LicenceBoard == licBoard) &&
                    (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > licNow)
                ));
        }

        // 13b A10: services that require insurance only go to insured tradies.
        if (service != null && service.RequiresInsurance)
            inBoxQuery = inBoxQuery.Where(t => t.HasInsurance);

        var inBox = await inBoxQuery.ToListAsync();

        var tradies = inBox
            .Where(t => Geo.HaversineMetres(t.Location!, jobLocation) <= Geo.EffectiveRadiusMetres(radiusMetres, t.ServiceRadiusKm))
            .ToList();

        if (_presence != null && tradies.Count > 0)
        {
            var onlineIds = await _presence.FilterOnlineAsync(tradies.Select(t => t.UserId));
            tradies = tradies.Where(t => onlineIds.Contains(t.UserId)).ToList();
        }

        tradies = await KeepEligibleAsync(job, tradies, t => t.UserId);

        if (tradies.Count == 0)
            return new List<RankedTradieDto>();

        var tradieIds    = tradies.Select(t => t.UserId).ToList();
        var ratingLookup = await GetRatingLookupAsync(tradieIds);

        var scheduled = job.ScheduledStartUtc.HasValue;
        var factorData = await LoadFactorDataAsync(job, tradies);

        var ranked = tradies.Select(t =>
        {
            var distM  = Geo.HaversineMetres(t.Location!, jobLocation);
            var distKm = distM / MetresPerKm;

            var hasRating = ratingLookup.TryGetValue(t.UserId, out var stats);
            var rating = hasRating ? stats.AvgRating : NeutralRating;

            // Distance is measured against the tradie's own radius, which can only narrow the platform one.
            var ownRadiusM = Geo.EffectiveRadiusMetres(radiusMetres, t.ServiceRadiusKm);
            var normDist = ownRadiusM > 0 ? Math.Min(1.0, distM / ownRadiusM) : 0;

            var data = factorData.For(t);
            var hoursFit = scheduled
                ? MatchScoring.HoursFit(data.Windows, job.ScheduledStartUtc!.Value, job.ScheduledEndUtc)
                : 0.0;

            var factors = new MatchFactors(
                Distance: 1.0 - normDist,
                Rating: rating / 5.0,
                Hours: hoursFit,
                Responsiveness: MatchScoring.Responsiveness(
                    data.OffersAnswered, data.OffersClosed, data.SpeedTotal, data.SpeedSamples),
                Reliability: MatchScoring.Reliability(data.JobsCompleted, data.JobsCancelledByTradie),
                Trust: MatchScoring.Trust(t.HasInsurance, data.ApprovedCertifications),
                Load: MatchScoring.Load(data.BookedThatDay));

            var newBoost = MatchScoring.NewTradieBoost(
                (DateTime.UtcNow - t.User.CreatedAtUtc).TotalDays, data.JobsCompleted);

            var reasons = MatchExplanation.Reasons(
                factors, scheduled, distKm, hasRating ? stats.AvgRating : null, newBoost);

            return new RankedTradieDto
            {
                TradieId      = t.UserId,
                Name          = $"{t.User.FirstName} {t.User.LastName}".Trim(),
                Score         = Math.Round(MatchScoring.Score(factors, scheduled) + newBoost, 4),
                DistanceKm    = Math.Round(distKm, 1),
                Rating        = Math.Round(stats.AvgRating, 1), // 0 when unrated
                ScheduleMatch = hoursFit > 0,
                HoursFit      = hoursFit,
                Factors       = new MatchFactorsDto
                {
                    Distance       = Math.Round(factors.Distance, 3),
                    Rating         = Math.Round(factors.Rating, 3),
                    Hours          = scheduled ? Math.Round(factors.Hours, 3) : null,
                    Responsiveness = Math.Round(factors.Responsiveness, 3),
                    Reliability    = Math.Round(factors.Reliability, 3),
                    Trust          = Math.Round(factors.Trust, 3),
                    Load           = scheduled ? Math.Round(factors.Load, 3) : null,
                    NewTradieBoost = Math.Round(newBoost, 4),
                },
                Reasons       = reasons.Select(r => new MatchReasonDto { Code = r.Code, Text = r.Text }).ToList(),
            };
        })
        .OrderByDescending(r => r.Score)
        .ThenBy(r => r.DistanceKm)
        .ToList();

        return ranked;
    }


    /// <summary>History behind one tradie's ranking factors (13b R1).</summary>
    private sealed record FactorData(
        List<(int Weekday, TimeSpan Start, TimeSpan End)> Windows,
        int OffersAnswered, int OffersClosed, double SpeedTotal, int SpeedSamples,
        int JobsCompleted, int JobsCancelledByTradie,
        int ApprovedCertifications, int BookedThatDay);

    private sealed class FactorDataSet
    {
        public Dictionary<int, FactorData> ByProfileId { get; } = new();
        private static readonly FactorData Empty = new([], 0, 0, 0, 0, 0, 0, 0, 0);
        public FactorData For(TradieProfile t) => ByProfileId.GetValueOrDefault(t.Id, Empty);
    }

    /// <summary>
    /// Loads everything the new factors need for all candidates in a handful of queries
    /// (not one per tradie): working windows, answered offers, completed and cancelled jobs,
    /// approved certifications, and booked work on the job's day.
    /// </summary>
    private async Task<FactorDataSet> LoadFactorDataAsync(Job job, List<TradieProfile> tradies)
    {
        var set = new FactorDataSet();
        if (tradies.Count == 0) return set;

        var userIds = tradies.Select(t => t.UserId).ToList();
        var profileIds = tradies.Select(t => t.Id).ToList();

        var windows = (await _context.TradieSchedules
                .AsNoTracking()
                .Where(s => profileIds.Contains(s.TradieProfileId))
                .Select(s => new { s.TradieProfileId, s.Weekday, s.StartTime, s.EndTime })
                .ToListAsync())
            .ToLookup(s => s.TradieProfileId, s => (s.Weekday, Start: s.StartTime, End: s.EndTime));

        // Only outcomes that were the tradie's call: answered, or let run out. Withdrawn,
        // superseded and closed offers say nothing about them.
        // History older than MatchScoring.HistoryWindowDays no longer counts (13b R1).
        var since = DateTime.UtcNow.AddDays(-MatchScoring.HistoryWindowDays);
        var offers = (await _context.JobOffers
                .AsNoTracking()
                .Where(o => userIds.Contains(o.TradieId) && o.OfferedAtUtc >= since &&
                            (o.Response == OfferResponse.Accepted || o.Response == OfferResponse.Declined ||
                             o.Response == OfferResponse.TimedOut))
                .Select(o => new { o.TradieId, o.Response, o.OfferedAtUtc, o.ExpiresAtUtc, o.RespondedAtUtc })
                .ToListAsync())
            .GroupBy(o => o.TradieId)
            .ToDictionary(g => g.Key, g => (
                Answered: g.Count(o => o.Response != OfferResponse.TimedOut),
                Closed: g.Count(),
                // Speed only from replies the tradie made themselves and that were timed.
                SpeedTotal: g.Where(o => o.Response != OfferResponse.TimedOut && o.RespondedAtUtc != null)
                             .Sum(o => MatchScoring.Speed(o.OfferedAtUtc, o.ExpiresAtUtc, o.RespondedAtUtc!.Value)),
                SpeedSamples: g.Count(o => o.Response != OfferResponse.TimedOut && o.RespondedAtUtc != null)));

        var outcomes = (await _context.Jobs
                .AsNoTracking()
                .Where(j => j.MatchedTradieId != null && userIds.Contains(j.MatchedTradieId) &&
                            j.CreatedAtUtc >= since &&
                            (j.Status == JobStatus.Completed ||
                             (j.Status == JobStatus.Cancelled && j.CancelledByUserId == j.MatchedTradieId)))
                .Select(j => new { Tradie = j.MatchedTradieId!, j.Status })
                .ToListAsync())
            .GroupBy(j => j.Tradie)
            .ToDictionary(g => g.Key, g => (Completed: g.Count(j => j.Status == JobStatus.Completed),
                                            Cancelled: g.Count(j => j.Status == JobStatus.Cancelled)));

        var certifications = (await _context.TradieCredentials
                .AsNoTracking()
                .WhereCounts()
                .Where(c => profileIds.Contains(c.TradieProfileId) &&
                            c.Type == CredentialType.Certification)
                .Select(c => c.TradieProfileId)
                .ToListAsync())
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());

        // Booked work on the same New Zealand day as the job. Only meaningful for a scheduled job.
        var bookedByTradie = new Dictionary<string, int>();
        if (job.ScheduledStartUtc.HasValue)
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(EarningsWeek.TimeZoneId);
            var day = TimeZoneInfo.ConvertTime(job.ScheduledStartUtc.Value, zone).Date;
            var windowStart = job.ScheduledStartUtc.Value.AddDays(-1);
            var windowEnd = job.ScheduledStartUtc.Value.AddDays(1);
            var booked = await _context.Jobs
                .AsNoTracking()
                .Where(j => j.Id != job.Id && j.MatchedTradieId != null && userIds.Contains(j.MatchedTradieId) &&
                            (j.Status == JobStatus.Booked || j.Status == JobStatus.InProgress ||
                             j.Status == JobStatus.AwaitingConfirmation) &&
                            j.ScheduledStartUtc != null && j.ScheduledStartUtc >= windowStart && j.ScheduledStartUtc <= windowEnd)
                .Select(j => new { Tradie = j.MatchedTradieId!, Start = j.ScheduledStartUtc!.Value })
                .ToListAsync();
            bookedByTradie = booked
                .Where(b => TimeZoneInfo.ConvertTime(b.Start, zone).Date == day)
                .GroupBy(b => b.Tradie)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        foreach (var t in tradies)
        {
            offers.TryGetValue(t.UserId, out var o);
            outcomes.TryGetValue(t.UserId, out var j);
            set.ByProfileId[t.Id] = new FactorData(
                windows[t.Id].ToList(),
                o.Answered, o.Closed, o.SpeedTotal, o.SpeedSamples,
                j.Completed, j.Cancelled,
                certifications.GetValueOrDefault(t.Id),
                bookedByTradie.GetValueOrDefault(t.UserId));
        }

        return set;
    }

    // ── P3-03 / P3-04 / P3-05 / P3-06: Sequential offer dispatch ─────────────

    /// <inheritdoc/>
    public async Task SendNextOfferAsync(int jobId, string actorUserId)
    {
        var job = await _context.Jobs
            .Include(j => j.Offers)
            .FirstOrDefaultAsync(j => j.Id == jobId);

        if (job == null)
        {
            _logger.LogWarning("SendNextOfferAsync: job {JobId} not found.", jobId);
            return;
        }

        if (job.Status != JobStatus.Requested)
        {
            _logger.LogInformation(
                "SendNextOfferAsync: job {JobId} is {Status} — no offer sent.", jobId, job.Status);
            return;
        }

        // IDs of tradies who already have an offer for this job (any terminal state or pending).
        var alreadyOfferedIds = job.Offers.Select(o => o.TradieId).ToHashSet();

        // --- Auto stage first ---
        var autoRanked = await RankTradiesAsync(job, broadened: false);
        var rateLookup = await GetRateLookupAsync(job.ServiceId, autoRanked.Select(r => r.TradieId));
        var autoNext   = autoRanked.FirstOrDefault(r =>
            !alreadyOfferedIds.Contains(r.TradieId) && rateLookup.ContainsKey(r.TradieId));

        if (autoNext != null)
        {
            await CreateAndDispatchOfferAsync(job, autoNext, OfferStage.Auto, alreadyOfferedIds.Count + 1,
                rateLookup[autoNext.TradieId]);
            return;
        }

        // --- Auto list exhausted → Broadened stage (P3-05) ---
        var broadRanked = await RankTradiesAsync(job, broadened: true);
        var broadRateLookup = await GetRateLookupAsync(job.ServiceId,
            broadRanked.Where(r => !rateLookup.ContainsKey(r.TradieId)).Select(r => r.TradieId));
        foreach (var kv in broadRateLookup) rateLookup[kv.Key] = kv.Value;
        var broadNext   = broadRanked.FirstOrDefault(r =>
            !alreadyOfferedIds.Contains(r.TradieId) && rateLookup.ContainsKey(r.TradieId));

        if (broadNext != null)
        {
            _logger.LogInformation(
                "SendNextOfferAsync: job {JobId} Auto list exhausted → Broadened stage.", jobId);
            await CreateAndDispatchOfferAsync(job, broadNext, OfferStage.Broadened, alreadyOfferedIds.Count + 1,
                rateLookup[broadNext.TradieId]);
            return;
        }

        // --- Terminal path: nobody eligible (13b R3) ---
        // The job stays open instead of being cancelled: the homeowner is told, staff are alerted and
        // the job is closed only if it is still unmatched after the hold (MatchingHoldExpiryJob).
        await HoldJobOpenAsync(job, alreadyOfferedIds.Count);
    }

    /// <summary>
    /// 13b R3: nobody eligible is left. Stamps the job, schedules the end of the hold, tells the
    /// homeowner and alerts staff, once. A repeat call (the homeowner retrying while the hold is
    /// still running) only refreshes the homeowner's open screens: the clock is not restarted and
    /// nobody is alerted twice.
    /// </summary>
    private async Task HoldJobOpenAsync(Job job, int offersMade)
    {
        var firstTime = job.MatchingExhaustedAtUtc == null;
        if (firstTime)
        {
            job.MatchingExhaustedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            _logger.LogWarning(
                "SendNextOfferAsync: job {JobId} — all candidates exhausted. Holding open for {Hours} h.",
                job.Id, _exhaustedHoldHours);

            try
            {
                _hangfire.Schedule<MatchingHoldExpiryJob>(
                    j => j.ExecuteAsync(job.Id), TimeSpan.FromHours(_exhaustedHoldHours));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not schedule the hold expiry for job {JobId}.", job.Id);
            }

            await NotifyExhaustedAsync(job, offersMade);
        }

        try
        {
            await _jobHub.Clients.Group(JobHub.GroupName(job.Id)).SendAsync("OfferLifecycleEvent",
                new OfferLifecyclePayload
                {
                    EventType = "MatchingExhausted",
                    JobId = job.Id,
                    JobTitle = job.Title,
                    OfferIndex = offersMade,
                });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not announce the exhausted match for job {JobId}.", job.Id);
        }
    }

    private async Task NotifyExhaustedAsync(Job job, int offersMade)
    {
        if (_notifications == null) return;

        var hold = _exhaustedHoldHours == 1 ? "1 hour" : $"{_exhaustedHoldHours} hours";
        try
        {
            await _notifications.NotifyAsync(
                NotificationEvents.NoTradieAvailable, job.HomeownerId,
                "No tradie is free yet",
                $"We couldn't find an available tradie for \"{job.Title}\" yet. We're keeping it open for {hold} " +
                "and our team has been told. You can also choose a tradie yourself from the list.",
                new Dictionary<string, string>
                {
                    ["jobId"] = job.Id.ToString(),
                    ["type"] = NotificationEvents.NoTradieAvailable,
                });

            var service = await _context.Services.FindAsync(job.ServiceId);
            await _notifications.SendToStaffAsync(new StaffAlert(
                EventKey: NotificationEvents.NoTradieAvailableStaffAlert,
                EntityKey: $"job:{job.Id}",
                Heading: $"No eligible tradie — {job.Title}",
                Body: $"Matching ran out of eligible tradies for job {job.Id}. It is held open for {hold} " +
                      "and will be cancelled if nobody is found. Consider finding a tradie by hand or widening what they can take.",
                Rows:
                [
                    new EmailSummaryRow("Job", job.Title),
                    new EmailSummaryRow("Service", service?.Name ?? $"#{job.ServiceId}"),
                    new EmailSummaryRow("Offers made", offersMade.ToString()),
                    new EmailSummaryRow("Held open for", hold, Emphasize: true),
                ],
                AdminPath: $"/jobs/{job.Id}",
                DedupWindow: TimeSpan.FromHours(_exhaustedHoldHours)));
        }
        catch (Exception ex)
        {
            // A failed alert must not undo the hold.
            _logger.LogError(ex, "Could not send the no-tradie notices for job {JobId}.", job.Id);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task CreateAndDispatchOfferAsync(
        Job job, RankedTradieDto tradie, OfferStage stage, int offerIndex,
        decimal hourlyRateSnapshot)
    {
        var now     = DateTime.UtcNow;
        var expires = now.AddMinutes(_offerWindowMinutes);

        var offer = new JobOffer
        {
            JobId        = job.Id,
            TradieId     = tradie.TradieId,
            OfferedAtUtc = now,
            ExpiresAtUtc = expires,
            Response     = OfferResponse.Pending,
            Stage        = stage,
            // v1.7 (P12-08): snapshot the tradie's rate for this service at
            // request time. On accept the value becomes the job's rate.
            HourlyRateSnapshot = hourlyRateSnapshot,
            Kind         = OfferKind.Instant,
            // 13b R2: keep why this tradie was next in line.
            MatchScore       = tradie.Score,
            MatchFactorsJson = MatchSnapshot.ToJson(tradie),
        };
        job.MatchingExhaustedAtUtc = null; // 13b R3: matching is running again
        _context.JobOffers.Add(offer);
        await _context.SaveChangesAsync(); // flush to get offer.Id

        // Schedule Hangfire timeout job (P3-04).
        var hangfireId = _hangfire.Schedule<OfferTimeoutJob>(
            j => j.ExecuteAsync(offer.Id),
            expires - now);

        offer.HangfireJobId = hangfireId;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "SendNextOfferAsync: offer {OfferId} sent to tradie {TradieId} for job {JobId} " +
            "(stage={Stage}, expires={Expires}, hangfire={HangfireId}).",
            offer.Id, tradie.TradieId, job.Id, stage, expires, hangfireId);

        // Build SignalR payload (P3-10).
        var payload = new OfferLifecyclePayload
        {
            EventType   = "OfferCreated",
            JobId       = job.Id,
            OfferId     = offer.Id,
            TradieId    = tradie.TradieId,
            ExpiresAtUtc = expires,
            JobTitle    = job.Title,
            OfferIndex  = offerIndex,
        };

        // Notify homeowner (job group) + targeted tradie (user group).
        await _jobHub.Clients.Group(JobHub.GroupName(job.Id))
            .SendAsync("OfferLifecycleEvent", payload);
        await _jobHub.Clients.User(tradie.TradieId)
            .SendAsync("OfferLifecycleEvent", payload);

        // FCM push to tradie (best effort — don't fail the offer if push fails).
        try
        {
            var deviceTokens = await _context.DeviceTokens
                .Where(dt => dt.UserId == tradie.TradieId)
                .Select(dt => dt.Token)
                .ToListAsync();

            foreach (var token in deviceTokens)
            {
                await _push.SendAsync(token,
                    title: "New job request",
                    body:  $"{job.Title} — respond in {_offerWindowMinutes} minutes.",
                    data:  new Dictionary<string, string>
                    {
                        ["jobId"]   = job.Id.ToString(),
                        ["offerId"] = offer.Id.ToString(),
                        [PushNotificationService.ChannelKey] = PushNotificationService.IncomingRequestsChannel,
                        ["expiresAtUtc"] = expires.ToString("O"),
                    });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "FCM push to tradie {TradieId} failed — offer {OfferId} still active.",
                tradie.TradieId, offer.Id);
        }
    }

    private async Task<Dictionary<string, (double AvgRating, int ReviewCount)>> GetRatingLookupAsync(
        List<string> tradieIds)
    {
        var groups = await _context.Reviews
            .VisibleAt(DateTime.UtcNow)
            .Where(r => tradieIds.Contains(r.RevieweeId))
            .GroupBy(r => r.RevieweeId)
            .Select(g => new
            {
                UserId      = g.Key,
                AvgRating   = g.Average(r => (double)r.Rating),
                ReviewCount = g.Count(),
            })
            .ToListAsync();

        return groups.ToDictionary(
            g => g.UserId,
            g => (g.AvgRating, g.ReviewCount));
    }

    /// <summary>
    /// v1.7 (P12-05): each tradie's hourly rate for the given service. Only
    /// tradies WITH a rate for the job's service can receive an offer — the
    /// homeowner must see a real price before asking someone to accept.
    /// </summary>
    private async Task<Dictionary<string, decimal>> GetRateLookupAsync(int serviceId, IEnumerable<string> tradieIds)
    {
        var ids = tradieIds.ToList();
        if (ids.Count == 0) return new Dictionary<string, decimal>();

        var rates = await _context.TradieRates
            .Where(r => r.ServiceId == serviceId && ids.Contains(r.TradieProfile.UserId))
            .Select(r => new { r.TradieProfile.UserId, r.HourlyRate })
            .ToListAsync();

        return rates.ToDictionary(r => r.UserId, r => r.HourlyRate);
    }

    private static string GetInitials(string first, string last)
    {
        var f = string.IsNullOrEmpty(first) ? "" : first[..1].ToUpper();
        var l = string.IsNullOrEmpty(last)  ? "" : last[..1].ToUpper();
        return $"{f}{l}";
    }

    /// <summary>
    /// P8-02: user ids that must never be matched with this homeowner —
    /// tradies they blocked plus tradies who blocked them.
    /// </summary>
    /// <summary>
    /// 13b G1: the SQL prefilters only narrow the pool; <see cref="TradieEligibility"/> is the one
    /// rule that decides who may be offered this job, so every path agrees with the quote and
    /// accept steps. Who can take a job comes from the services the tradie has priced (G3), never
    /// from their headline trade.
    /// </summary>
    private async Task<List<T>> KeepEligibleAsync<T>(
        Job job, List<T> candidates, Func<T, string> userId)
    {
        var kept = new List<T>(candidates.Count);
        foreach (var c in candidates)
        {
            var refusal = await TradieEligibility.CheckNewWorkAsync(
                _context, userId(c), job.HomeownerId, job.ServiceId, job.Location, _radiusKm,
                requirePaymentDetails: job.PaymentMode == PaymentMode.Direct);
            if (refusal == null)
                kept.Add(c);
        }
        return kept;
    }

    private async Task<HashSet<string>> GetBlockedTradieIdsAsync(string homeownerId)
    {
        if (string.IsNullOrEmpty(homeownerId)) return new HashSet<string>();
        try
        {
            var ids = await _context.UserBlocks
                .Where(b => b.BlockerId == homeownerId || b.BlockedId == homeownerId)
                .Select(b => b.BlockerId == homeownerId ? b.BlockedId : b.BlockerId)
                .ToListAsync();
            return ids.ToHashSet();
        }
        catch (Exception ex)
        {
            // Blocks must never take matching down — fail open and log.
            _logger.LogWarning(ex, "Could not load blocks for homeowner {HomeownerId}.", homeownerId);
            return new HashSet<string>();
        }
    }
}

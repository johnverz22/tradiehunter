using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// P14 (SPECS §16): the rules of the homeowner credential check. It applies to flow v2 jobs while
/// staff verification is off. The settings are read live, never stamped on the job (P14-D2).
/// </summary>
public static class CredentialChecks
{
    public const string RequiredCode = "credential_check_required";
    public const string UnavailableCode = "credential_check_unavailable";
    public const string LicenceUnavailableCode = "licence_unavailable";
    public const string InvalidCode = "invalid_credential_check";
    public const int MaxReasonLength = 1000;

    /// <summary>Public register for a licence board, or null for a board we have no link for.</summary>
    public static string? RegisterUrl(string? board) => LicenceRules.NormaliseBoard(board) switch
    {
        "PGDB" => "https://www.pgdb.co.nz",
        "EWRB" => "https://kete.mbie.govt.nz/EW/",
        "LBP" => "https://www.lbp.govt.nz",
        _ => null,
    };

    /// <summary>Whether the homeowner can be asked about this job now.</summary>
    public static async Task<bool> IsOfferedAsync(FixoDbContext db, Job job, CancellationToken ct = default) =>
        job.FlowVersion >= 2 && job.Status == JobStatus.Booked && job.MatchedTradieId != null &&
        !await VerificationSettings.IsAdminEnabledAsync(db, ct);

    public static Task<bool> RequiresLicenceAsync(FixoDbContext db, Job job, CancellationToken ct = default) =>
        db.Services.AnyAsync(s => s.Id == job.ServiceId && s.RequiresLicence, ct);

    /// <summary>The stored row, only if it is about the tradie who has the job now.</summary>
    public static Task<JobCredentialCheck?> CurrentAsync(FixoDbContext db, Job job, CancellationToken ct = default) =>
        db.JobCredentialChecks.FirstOrDefaultAsync(
            c => c.JobId == job.Id && c.TradieId == job.MatchedTradieId, ct);

    /// <summary>C3.3: licensed work cannot start until the homeowner confirms.</summary>
    public static async Task<bool> BlocksStartAsync(FixoDbContext db, Job job, CancellationToken ct = default)
    {
        if (!await IsOfferedAsync(db, job, ct) || !await RequiresLicenceAsync(db, job, ct)) return false;
        var row = await CurrentAsync(db, job, ct);
        return row?.Result != CredentialCheckResult.Confirmed;
    }

    /// <summary>Job detail: null when no check applies and none was answered.</summary>
    public static async Task<CredentialCheckSummaryDto?> SummaryAsync(
        FixoDbContext db, Job job, CancellationToken ct = default)
    {
        if (job.MatchedTradieId == null) return null;
        var offered = await IsOfferedAsync(db, job, ct);
        var row = await CurrentAsync(db, job, ct);
        if (!offered && row?.Result == null) return null;
        return new CredentialCheckSummaryDto
        {
            Required = offered && await RequiresLicenceAsync(db, job, ct),
            State = row?.Result?.ToString() ?? "Pending",
        };
    }

    /// <summary>The tradie's licence that counts for this job's service, or null when none does.</summary>
    public static async Task<TradieCredential?> LicenceForAsync(
        FixoDbContext db, Job job, CancellationToken ct = default)
    {
        var service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == job.ServiceId, ct);
        if (service is not { RequiresLicence: true }) return null;

        var licences = await db.TradieCredentials.AsNoTracking()
            .Where(c => c.TradieProfile.UserId == job.MatchedTradieId && c.Type == CredentialType.License)
            .ToListAsync(ct);
        var board = LicenceRules.NormaliseBoard(service.LicenceBoard);
        var now = DateTime.UtcNow;

        return licences
            .Where(c => LicenceRules.Satisfies(c, board, now, service.Id))
            .OrderByDescending(c => c.ServiceId == service.Id)
            .ThenByDescending(c => c.Status == CredentialStatus.Approved)
            .ThenByDescending(c => c.LicenceExpiresUtc ?? DateTime.MaxValue)
            .FirstOrDefault();
    }
}

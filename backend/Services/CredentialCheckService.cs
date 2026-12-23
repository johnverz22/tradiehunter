using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

public interface ICredentialCheckService
{
    /// <summary>Throws <see cref="KeyNotFoundException"/> unless the caller booked the job.</summary>
    Task<CredentialCheckDto> GetAsync(int jobId, string userId, CancellationToken ct = default);

    Task<CredentialCheckDto> RespondAsync(
        int jobId, string userId, CredentialCheckResponseRequest request, CancellationToken ct = default);
}

/// <summary>P14 (C3.2, C3.4): the homeowner's confirm or reject.</summary>
public class CredentialCheckService : ICredentialCheckService
{
    private readonly FixoDbContext _db;
    private readonly IJobStatusService _jobStatus;
    private readonly INotificationService _notifications;

    public CredentialCheckService(FixoDbContext db, IJobStatusService jobStatus, INotificationService notifications)
    {
        _db = db;
        _jobStatus = jobStatus;
        _notifications = notifications;
    }

    public async Task<CredentialCheckDto> GetAsync(int jobId, string userId, CancellationToken ct = default) =>
        await ViewAsync(await OwnJobAsync(jobId, userId, ct), ct);

    public async Task<CredentialCheckDto> RespondAsync(
        int jobId, string userId, CredentialCheckResponseRequest request, CancellationToken ct = default)
    {
        var job = await OwnJobAsync(jobId, userId, ct);

        CredentialCheckResult result;
        if (string.Equals(request.Result, nameof(CredentialCheckResult.Confirmed), StringComparison.OrdinalIgnoreCase))
            result = CredentialCheckResult.Confirmed;
        else if (string.Equals(request.Result, nameof(CredentialCheckResult.Rejected), StringComparison.OrdinalIgnoreCase))
            result = CredentialCheckResult.Rejected;
        else
            throw new BusinessRuleException(CredentialChecks.InvalidCode, "Result must be Confirmed or Rejected.");

        var reason = request.Reason?.Trim();
        if (result == CredentialCheckResult.Rejected &&
            (string.IsNullOrEmpty(reason) || reason.Length > CredentialChecks.MaxReasonLength))
            throw new BusinessRuleException(CredentialChecks.InvalidCode,
                $"Give a reason of up to {CredentialChecks.MaxReasonLength} characters.");

        if (!await CredentialChecks.IsOfferedAsync(_db, job, ct))
            throw new BusinessRuleException(CredentialChecks.UnavailableCode,
                "This job does not need a credential check right now.");

        var row = await _db.JobCredentialChecks.FirstOrDefaultAsync(c => c.JobId == job.Id, ct);
        if (result == CredentialCheckResult.Confirmed && row?.TradieId == job.MatchedTradieId &&
            row?.Result == CredentialCheckResult.Confirmed)
            return await ViewAsync(job, ct); // a repeat tap

        var requiresLicence = await CredentialChecks.RequiresLicenceAsync(_db, job, ct);
        var licence = await CredentialChecks.LicenceForAsync(_db, job, ct);
        if (result == CredentialCheckResult.Confirmed && requiresLicence && licence == null)
            throw new BusinessRuleException(CredentialChecks.LicenceUnavailableCode,
                "This tradie has no current licence on file for this work.");

        if (row == null)
        {
            row = new JobCredentialCheck { JobId = job.Id };
            _db.JobCredentialChecks.Add(row);
        }
        var tradie = await _db.Users.FirstOrDefaultAsync(u => u.Id == job.MatchedTradieId, ct);
        row.HomeownerId = userId;
        row.TradieId = job.MatchedTradieId!;
        row.Result = result;
        row.CheckedAtUtc = DateTime.UtcNow;
        row.TradieName = tradie?.FullName;
        row.LicenceBoard = licence?.LicenceBoard;
        row.LicenceClass = licence?.LicenceClass;
        row.LicenceNumber = licence?.LicenceNumber;
        row.LicenceExpiresUtc = licence?.LicenceExpiresUtc;
        row.LicenceSelfDeclared = licence?.Status == CredentialStatus.Declared;
        row.Reason = result == CredentialCheckResult.Rejected ? reason : null;

        var data = new Dictionary<string, string> { ["jobId"] = job.Id.ToString() };

        if (result == CredentialCheckResult.Confirmed)
        {
            await _db.SaveChangesAsync(ct);
            await _notifications.NotifyAsync(NotificationEvents.CredentialCheckConfirmed, row.TradieId,
                "Homeowner check done",
                $"The homeowner confirmed your details for \"{job.Title}\".", data, ct: ct);
            return await ViewAsync(job, ct);
        }

        var report = await _db.TradieReports.FirstOrDefaultAsync(r => r.JobId == job.Id, ct);
        if (report == null)
        {
            report = new TradieReport
            {
                JobId = job.Id,
                TradieId = row.TradieId,
                HomeownerId = userId,
                Type = TradieReportType.CredentialRejected,
                Text = reason!,
            };
            _db.TradieReports.Add(report);
        }

        // The status service saves once, so the answer, the report and the cancellation land together.
        // No note: the homeowner's words are for staff, and history notes reach the tradie.
        // This path assesses no fee and touches no counter or flag (P14-D5).
        await _jobStatus.TransitionAsync(job.Id, JobStatus.Cancelled, userId, UserRole.Homeowner,
            ReasonCode.credential_not_verified);

        var tradieName = row.TradieName ?? "a tradie";
        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.TradieReportStaffAlert,
            EntityKey: $"report:{report.Id}",
            Heading: $"Credential check rejected: {tradieName}",
            Body: $"A homeowner rejected {tradieName}'s details on \"{job.Title}\" and the job was cancelled. Reason: {reason}",
            Rows:
            [
                new EmailSummaryRow("Tradie", tradieName),
                new EmailSummaryRow("Job", $"#{job.Id} {job.Title}"),
                new EmailSummaryRow("Reason", reason!, Emphasize: true),
            ],
            AdminPath: $"/users/{row.TradieId}"), ct);

        return await ViewAsync(job, ct);
    }

    private async Task<Job> OwnJobAsync(int jobId, string userId, CancellationToken ct)
    {
        var job = await _db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job == null || job.HomeownerId != userId) throw new KeyNotFoundException($"Job {jobId} not found.");
        return job;
    }

    private async Task<CredentialCheckDto> ViewAsync(Job job, CancellationToken ct)
    {
        var offered = await CredentialChecks.IsOfferedAsync(_db, job, ct);
        var requiresLicence = await CredentialChecks.RequiresLicenceAsync(_db, job, ct);
        var row = job.MatchedTradieId == null ? null : await CredentialChecks.CurrentAsync(_db, job, ct);
        var answered = row?.Result != null;
        var dto = new CredentialCheckDto
        {
            JobId = job.Id,
            Required = offered && requiresLicence,
            State = row?.Result?.ToString() ?? "Pending",
            CanRespond = offered,
            RequiresLicence = requiresLicence,
            CheckedAtUtc = row?.CheckedAtUtc,
        };

        // Once answered, show what was shown then; before that, the live details while the check is offered.
        if (answered)
        {
            dto.TradieName = row!.TradieName;
            if (row.LicenceNumber != null)
                dto.Licence = Licence(row.LicenceBoard, row.LicenceClass, row.LicenceNumber,
                    row.LicenceExpiresUtc, row.LicenceSelfDeclared);
        }
        else if (offered)
        {
            dto.TradieName = (await _db.Users.FirstOrDefaultAsync(u => u.Id == job.MatchedTradieId, ct))?.FullName;
            var c = await CredentialChecks.LicenceForAsync(_db, job, ct);
            if (c != null)
                dto.Licence = Licence(c.LicenceBoard, c.LicenceClass, c.LicenceNumber,
                    c.LicenceExpiresUtc, c.Status == CredentialStatus.Declared);
        }
        return dto;
    }

    private static CredentialCheckLicenceDto Licence(
        string? board, string? licenceClass, string? number, DateTime? expiresUtc, bool selfDeclared) => new()
    {
        Board = board,
        LicenceClass = licenceClass,
        Number = number,
        ExpiresOn = expiresUtc is { } e ? DateOnly.FromDateTime(LicenceExpiry.LastValidDay(e)) : null,
        RegisterUrl = CredentialChecks.RegisterUrl(board),
        SelfDeclared = selfDeclared,
    };
}

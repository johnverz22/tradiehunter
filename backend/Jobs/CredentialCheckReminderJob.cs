using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Jobs;

/// <summary>
/// P14 (C3.5): reminds the homeowner every <c>Verification.CheckReminderHours</c> while a licensed
/// job waits for their check. Reminders only: nothing is confirmed or cancelled (P14-D9).
/// </summary>
public class CredentialCheckReminderJob
{
    private readonly FixoDbContext _db;
    private readonly IVerificationSettings _settings;
    private readonly INotificationService _notifications;
    private readonly ILogger<CredentialCheckReminderJob> _logger;

    public CredentialCheckReminderJob(FixoDbContext db, IVerificationSettings settings,
        INotificationService notifications, ILogger<CredentialCheckReminderJob> logger)
    {
        _db = db;
        _settings = settings;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        if (settings.AdminEnabled) return;

        var now = DateTime.UtcNow;
        var every = TimeSpan.FromHours(settings.CheckReminderHours);

        var waiting = await _db.Jobs
            .Where(j => j.Status == JobStatus.Booked && j.FlowVersion >= 2 && j.MatchedTradieId != null &&
                        _db.Services.Any(s => s.Id == j.ServiceId && s.RequiresLicence) &&
                        !_db.JobCredentialChecks.Any(c => c.JobId == j.Id && c.TradieId == j.MatchedTradieId &&
                                                          c.Result == CredentialCheckResult.Confirmed))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var job in waiting)
        {
            var row = await _db.JobCredentialChecks.FirstOrDefaultAsync(c => c.JobId == job.Id, ct);
            var last = row?.TradieId == job.MatchedTradieId ? row!.RemindedAtUtc : null;
            var bookedAt = await _db.JobStatusHistory
                .Where(h => h.JobId == job.Id && h.ToStatus == JobStatus.Booked)
                .OrderByDescending(h => h.ChangedAtUtc)
                .Select(h => (DateTime?)h.ChangedAtUtc)
                .FirstOrDefaultAsync(ct) ?? job.UpdatedAtUtc;
            // A reminder to an earlier booking of this job does not delay the new one.
            var since = last > bookedAt ? last.Value : bookedAt;
            if (now - since < every) continue;

            if (row == null)
            {
                row = new JobCredentialCheck { JobId = job.Id };
                _db.JobCredentialChecks.Add(row);
            }
            if (row.TradieId != job.MatchedTradieId)
            {
                // The job was re-matched: the earlier answer was about someone else.
                row.Result = null;
                row.CheckedAtUtc = null;
                row.Reason = null;
                row.TradieName = row.LicenceBoard = row.LicenceClass = row.LicenceNumber = null;
                row.LicenceExpiresUtc = null;
                row.LicenceSelfDeclared = false;
            }
            row.HomeownerId = job.HomeownerId;
            row.TradieId = job.MatchedTradieId!;
            row.RemindedAtUtc = now;
            await _db.SaveChangesAsync(ct);

            await _notifications.NotifyAsync(NotificationEvents.CredentialCheckReminder, job.HomeownerId,
                "Check your tradie's licence",
                $"\"{job.Title}\" cannot start until you check your tradie's licence and confirm.",
                new Dictionary<string, string> { ["jobId"] = job.Id.ToString() }, ct: ct);
            sent++;
        }

        if (sent > 0) _logger.LogInformation("Sent {Count} credential check reminder(s).", sent);
    }
}

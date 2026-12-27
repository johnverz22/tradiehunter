using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FixoApi.Jobs;

/// <summary>
/// P11: deletes old chat messages, job photos and stale push tokens, and tells staff which accounts
/// have gone quiet. Accounts are only reported, never changed. Financial records are not touched.
/// </summary>
public class DataRetentionJob
{
    private const int MaxListedAccounts = 20;

    private readonly FixoDbContext _db;
    private readonly IBlobStorageService _blob;
    private readonly IAuditLogService _audit;
    private readonly INotificationService _notifications;
    private readonly DataRetentionOptions _options;
    private readonly ILogger<DataRetentionJob> _logger;

    public DataRetentionJob(
        FixoDbContext db,
        IBlobStorageService blob,
        IAuditLogService audit,
        INotificationService notifications,
        IOptions<DataRetentionOptions> options,
        ILogger<DataRetentionJob> logger)
    {
        _db = db;
        _blob = blob;
        _audit = audit;
        _notifications = notifications;
        _options = options.Value;
        _logger = logger;
    }

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task PurgeAsync(CancellationToken ct = default)
    {
        // A zero or negative period would purge everything.
        if (_options.ChatAndPhotoMonths < 1 || _options.DeviceTokenStaleDays < 30 || _options.BatchSize < 1)
        {
            _logger.LogError("DataRetention: settings are out of range, nothing purged.");
            return;
        }

        var now = DateTime.UtcNow;
        var cutoff = now.AddMonths(-_options.ChatAndPhotoMonths);
        var tokenCutoff = now.AddDays(-_options.DeviceTokenStaleDays);

        // Only closed jobs, and never one with an open dispute, flag or report.
        var closedJobs = _db.Jobs.Where(j =>
            (j.Status == JobStatus.Completed || j.Status == JobStatus.Cancelled || j.Status == JobStatus.Expired)
            && j.UpdatedAtUtc < cutoff
            && (j.DisputeStatus == "None" || j.DisputeStatus == "Resolved")
            && (!j.IsFlagged || j.DisputeStatus == "Resolved")
            && !_db.Disputes.Any(d => d.JobId == j.Id && d.Status != DisputeStatus.Resolved)
            && !_db.TradieReports.Any(r => r.JobId == j.Id && r.ReviewedAtUtc == null));

        var messages = _db.ChatMessages
            .Where(m => m.SentAtUtc < cutoff && closedJobs.Any(j => j.Id == m.JobId));
        var photos = _db.JobPhotos
            .Where(p => p.UploadedAtUtc < cutoff && closedJobs.Any(j => j.Id == p.JobId));
        var tokens = _db.DeviceTokens.Where(t => t.LastUpdatedAtUtc < tokenCutoff);

        if (!_options.Enabled)
        {
            _logger.LogInformation(
                "DataRetention dry run: would purge {Messages} chat messages, {Photos} job photos and {Tokens} device tokens.",
                await messages.CountAsync(ct), await photos.CountAsync(ct), await tokens.CountAsync(ct));
            return;
        }

        var oldMessages = await messages.OrderBy(m => m.Id).Take(_options.BatchSize).ToListAsync(ct);
        var oldPhotos = await photos.OrderBy(p => p.Id).Take(_options.BatchSize).ToListAsync(ct);
        var oldTokens = await tokens.OrderBy(t => t.Id).Take(_options.BatchSize).ToListAsync(ct);

        // The row goes only after its file, so a failed delete is retried on the next run.
        var deletedPhotos = new List<JobPhoto>();
        foreach (var photo in oldPhotos)
        {
            try
            {
                await _blob.DeleteAsync(photo.BlobKey);
                deletedPhotos.Add(photo);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "DataRetention: could not delete the file for photo {PhotoId}.", photo.Id);
            }
        }

        if (oldMessages.Count + deletedPhotos.Count + oldTokens.Count == 0) return;

        _db.ChatMessages.RemoveRange(oldMessages);
        _db.JobPhotos.RemoveRange(deletedPhotos);
        _db.DeviceTokens.RemoveRange(oldTokens);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "DataRetention: purged {Messages} chat messages, {Photos} job photos and {Tokens} device tokens.",
            oldMessages.Count, deletedPhotos.Count, oldTokens.Count);

        await _audit.LogAsync(null, "retention.purge", "DataRetention", null, null, new
        {
            ChatMessages = oldMessages.Count,
            JobPhotos = deletedPhotos.Count,
            DeviceTokens = oldTokens.Count,
            JobIds = oldMessages.Select(m => m.JobId).Concat(deletedPhotos.Select(p => p.JobId)).Distinct().ToList(),
        }, ct: ct);
    }

    /// <summary>Monthly: report accounts with no activity so staff can decide about closing them.</summary>
    public async Task ReviewInactiveAccountsAsync(CancellationToken ct = default)
    {
        if (_options.InactiveAccountMonths < 1)
        {
            _logger.LogError("DataRetention: InactiveAccountMonths is out of range, no review made.");
            return;
        }

        var cutoff = DateTime.UtcNow.AddMonths(-_options.InactiveAccountMonths);

        var inactive = await _db.Users
            .Where(u => (u.Role == UserRole.Homeowner || u.Role == UserRole.Tradie)
                && u.IsActive
                && u.CreatedAtUtc < cutoff
                && !_db.RefreshTokens.Any(t => t.UserId == u.Id && t.CreatedAtUtc >= cutoff)
                && !_db.DeviceTokens.Any(t => t.UserId == u.Id && t.LastUpdatedAtUtc >= cutoff)
                && !_db.ChatMessages.Any(m => m.SenderId == u.Id && m.SentAtUtc >= cutoff)
                && !_db.Jobs.Any(j => (j.HomeownerId == u.Id || j.MatchedTradieId == u.Id) && j.UpdatedAtUtc >= cutoff))
            .OrderBy(u => u.CreatedAtUtc)
            .ToListAsync(ct);

        if (inactive.Count == 0) return;

        _logger.LogInformation("DataRetention: {Count} accounts are due for an inactivity review.", inactive.Count);
        await _audit.LogAsync(null, "retention.inactive_review", "DataRetention", null, null,
            new { inactive.Count, UserIds = inactive.Select(u => u.Id).ToList() }, ct: ct);

        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.InactiveAccountsStaff,
            EntityKey: "retention:inactive-accounts",
            Heading: $"{inactive.Count} inactive accounts to review",
            Body: $"These accounts show no activity for {_options.InactiveAccountMonths} months. Nothing has been changed. The full list is in the audit log.",
            Rows: inactive.Take(MaxListedAccounts)
                .Select(u => new EmailSummaryRow(u.FullName, u.Email ?? u.Id))
                .ToList(),
            AdminPath: "/users"), ct);
    }
}

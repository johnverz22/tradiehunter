using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Jobs;

/// <summary>
/// 13b A6 — daily: warns tradies 30 and 7 days before a licence runs out, and when it has. An
/// expired licence already stops counting for licensed services (<see cref="LicenceRules"/> is
/// checked at query time), so the pause is automatic; this job tells the tradie which services
/// are paused and tells staff. Reminder state lives on the credential so each message goes once.
/// </summary>
public class LicenceExpiryJob
{
    private readonly FixoDbContext _db;
    private readonly INotificationService _notifications;
    private readonly ILogger<LicenceExpiryJob> _logger;

    public LicenceExpiryJob(FixoDbContext db, INotificationService notifications, ILogger<LicenceExpiryJob> logger)
    {
        _db = db;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var horizon = now.AddDays(LicenceExpiry.FirstReminderDays);
        // Licences that lapsed long ago (before this job existed) are not announced now.
        var staleBefore = now.AddDays(-LicenceExpiry.ExpiredGraceDays);

        var due = await _db.TradieCredentials
            .Include(c => c.TradieProfile).ThenInclude(p => p.User)
            .Where(c => c.Type == CredentialType.License && c.Status == CredentialStatus.Approved &&
                        c.LicenceExpiresUtc != null && c.LicenceExpiresUtc <= horizon &&
                        c.LicenceExpiresUtc >= staleBefore &&
                        c.ExpiredNoticeSentUtc == null)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var c in due)
        {
            var stage = LicenceExpiry.StageFor(c.LicenceExpiresUtc!.Value, now);
            if (stage == LicenceExpiry.StageNone || stage <= c.ExpiryReminderStage) continue;

            var tradieId = c.TradieProfile.UserId;
            var board = string.IsNullOrWhiteSpace(c.LicenceBoard) ? "licence" : $"{c.LicenceBoard} licence";
            var lastDay = LicenceExpiry.LastValidDay(c.LicenceExpiresUtc.Value).ToString("d MMM yyyy");
            var data = new Dictionary<string, string> { ["credentialId"] = c.Id.ToString() };

            if (stage == LicenceExpiry.StageExpired)
            {
                var paused = await PausedServicesAsync(c, now, ct);
                var pausedText = paused.Count == 0
                    ? "No services were affected."
                    : $"These services are paused until a new licence is approved: {string.Join(", ", paused)}.";

                await _notifications.NotifyAsync(
                    NotificationEvents.LicenceExpired, tradieId,
                    $"Your {board} has expired",
                    $"Your {board} expired on {lastDay}. {pausedText} Upload your renewed licence to start receiving that work again.",
                    data, ct: ct);

                await _notifications.SendToStaffAsync(new StaffAlert(
                    EventKey: NotificationEvents.LicenceExpiredStaffAlert,
                    EntityKey: $"credential:{c.Id}",
                    Heading: $"Licence expired — {c.TradieProfile.User.FullName}",
                    Body: $"{c.TradieProfile.User.FullName}'s {board} expired on {lastDay}. {pausedText}",
                    Rows:
                    [
                        new EmailSummaryRow("Tradie", c.TradieProfile.User.FullName),
                        new EmailSummaryRow("Licence", $"{board} {c.LicenceNumber}".Trim()),
                        new EmailSummaryRow("Expired", lastDay, Emphasize: true),
                    ],
                    AdminPath: $"/users/{tradieId}",
                    DedupWindow: TimeSpan.FromDays(1)), ct);

                c.ExpiredNoticeSentUtc = now;
            }
            else
            {
                var days = Math.Max(1, (int)Math.Ceiling((c.LicenceExpiresUtc.Value - now).TotalDays));
                await _notifications.NotifyAsync(
                    NotificationEvents.LicenceExpiring, tradieId,
                    $"Your {board} expires soon",
                    $"Your {board} runs out on {lastDay} ({days} day{(days == 1 ? "" : "s")} left). Upload the renewal now so your licensed work is not paused.",
                    data, ct: ct);
            }

            c.ExpiryReminderStage = stage;
            sent++;
        }

        if (sent > 0)
        {
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Licence expiry job processed {Count} licence(s).", sent);
        }
    }

    /// <summary>Licensed services that stop being offered because this was the tradie's only valid licence for them.</summary>
    private async Task<List<string>> PausedServicesAsync(Models.TradieCredential expired, DateTime now, CancellationToken ct)
    {
        var rates = await _db.TradieRates.Include(r => r.Service)
            .Where(r => r.TradieProfileId == expired.TradieProfileId && r.Service.RequiresLicence)
            .ToListAsync(ct);
        var others = await _db.TradieCredentials
            .Where(c => c.TradieProfileId == expired.TradieProfileId && c.Id != expired.Id &&
                        c.Type == CredentialType.License && c.Status == CredentialStatus.Approved &&
                        (c.LicenceExpiresUtc == null || c.LicenceExpiresUtc > now))
            .ToListAsync(ct);

        return rates
            .Where(r =>
            {
                var board = LicenceRules.NormaliseBoard(r.Service.LicenceBoard);
                var usedExpired = board == null || expired.LicenceBoard == board;
                var covered = others.Any(o => board == null || o.LicenceBoard == board);
                return usedExpired && !covered;
            })
            .Select(r => r.Service.Name)
            .OrderBy(n => n)
            .ToList();
    }
}

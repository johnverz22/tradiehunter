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
            .Where(c => (c.Type == CredentialType.License || c.Type == CredentialType.Insurance) &&
                        (c.Status == CredentialStatus.Approved || c.Status == CredentialStatus.Declared) &&
                        c.LicenceExpiresUtc != null && c.LicenceExpiresUtc <= horizon &&
                        c.LicenceExpiresUtc >= staleBefore &&
                        c.ExpiredNoticeSentUtc == null)
            .ToListAsync(ct);

        // P14: the wording depends on whether a renewal waits for staff.
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_db, ct);
        var sent = 0;
        foreach (var c in due)
        {
            var stage = LicenceExpiry.StageFor(c.LicenceExpiresUtc!.Value, now);
            if (stage == LicenceExpiry.StageNone || stage <= c.ExpiryReminderStage) continue;

            var tradieId = c.TradieProfile.UserId;
            var isInsurance = c.Type == CredentialType.Insurance;
            var board = isInsurance
                ? "insurance"
                : string.IsNullOrWhiteSpace(c.LicenceBoard) ? "licence" : $"{c.LicenceBoard} licence";
            var lastDay = LicenceExpiry.LastValidDay(c.LicenceExpiresUtc.Value).ToString("d MMM yyyy");
            var data = new Dictionary<string, string> { ["credentialId"] = c.Id.ToString() };

            if (stage == LicenceExpiry.StageExpired)
            {
                string pausedText;
                if (isInsurance)
                {
                    // A9: expiry drops the badge, unless another current certificate remains.
                    c.TradieProfile.HasInsurance = await _db.TradieCredentials.WhereCounts().AnyAsync(o =>
                        o.TradieProfileId == c.TradieProfileId && o.Id != c.Id &&
                        o.Type == CredentialType.Insurance &&
                        (o.LicenceExpiresUtc == null || o.LicenceExpiresUtc > now), ct);
                    pausedText = c.TradieProfile.HasInsurance
                        ? "Another current certificate keeps your insurance badge."
                        : "Your insurance badge has been removed from your profile.";
                }
                else
                {
                    var paused = await PausedServicesAsync(c, now, ct);
                    pausedText = paused.Count == 0
                        ? "No services were affected."
                        : $"These services are paused until {(adminEnabled ? "a new licence is approved" : "you add your renewed licence")}: {string.Join(", ", paused)}.";
                }

                await _notifications.NotifyAsync(
                    NotificationEvents.LicenceExpired, tradieId,
                    $"Your {board} has expired",
                    $"Your {board} expired on {lastDay}. {pausedText} " +
                    (isInsurance
                        ? "Upload your renewed certificate of currency to get the badge back."
                        : "Upload your renewed licence to start receiving that work again."),
                    data, ct: ct);

                await _notifications.SendToStaffAsync(new StaffAlert(
                    EventKey: NotificationEvents.LicenceExpiredStaffAlert,
                    EntityKey: $"credential:{c.Id}",
                    Heading: $"{(isInsurance ? "Insurance" : "Licence")} expired — {c.TradieProfile.User.FullName}",
                    Body: $"{c.TradieProfile.User.FullName}'s {board} expired on {lastDay}. {pausedText}",
                    Rows:
                    [
                        new EmailSummaryRow("Tradie", c.TradieProfile.User.FullName),
                        new EmailSummaryRow(isInsurance ? "Insurance" : "Licence", $"{board} {c.LicenceNumber}".Trim()),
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
                    $"Your {board} runs out on {lastDay} ({days} day{(days == 1 ? "" : "s")} left). " +
                    (isInsurance
                        ? "Upload the renewal now so your insurance badge stays on your profile."
                        : "Upload the renewal now so your licensed work is not paused."),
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
        var others = await _db.TradieCredentials.WhereCounts()
            .Where(c => c.TradieProfileId == expired.TradieProfileId && c.Id != expired.Id &&
                        c.Type == CredentialType.License &&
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

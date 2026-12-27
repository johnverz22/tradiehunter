using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Jobs;

/// <summary>
/// Reminds a homeowner whose payment is overdue. Scheduled by <see cref="PaymentExpiryJob"/>
/// and does nothing if the job has since been paid, has a receipt under review, or has a new deadline.
/// </summary>
public class PaymentReminderJob
{
    private readonly FixoDbContext _context;
    private readonly INotificationService _notifications;
    private readonly INotificationDeduplicator _dedup;

    public PaymentReminderJob(
        FixoDbContext context,
        INotificationService notifications,
        INotificationDeduplicator dedup)
    {
        _context = context;
        _notifications = notifications;
        _dedup = dedup;
    }

    public async Task ExecuteAsync(int jobId, DateTime dueAtUtc, int hoursOverdue)
    {
        var job = await _context.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.AwaitingPayment || string.IsNullOrEmpty(job.HomeownerId))
            return;

        // A rejected receipt restarts the window; the new deadline gets its own reminders.
        if (job.PaymentDueAtUtc is not { } current || (current - dueAtUtc).Duration() > TimeSpan.FromSeconds(1))
            return;

        // The expiry job can be armed twice for one deadline; send each reminder once.
        if (!_dedup.TryAcquire($"payment-reminder:{jobId}:{dueAtUtc.Ticks}:{hoursOverdue}", TimeSpan.FromHours(1)))
            return;

        var action = job.PaymentMode == PaymentMode.Direct
            ? "Pay your tradie and upload the receipt."
            : "Make the transfer and upload the receipt.";

        await _notifications.NotifyAsync(
            NotificationEvents.PaymentOverdueReminder,
            job.HomeownerId,
            "Payment still overdue",
            $"\"{job.Title}\" is {hoursOverdue} hours overdue. {action} You can't post new jobs until it is paid.",
            new Dictionary<string, string> { ["jobId"] = job.Id.ToString() });
    }
}

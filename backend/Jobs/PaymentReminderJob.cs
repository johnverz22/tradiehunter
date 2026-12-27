using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Jobs;

/// <summary>
/// Reminds a homeowner that payment is due soon (scheduled by <c>JobStatusService</c>) or overdue
/// (scheduled by <see cref="PaymentExpiryJob"/>). It does nothing if the job has since been paid, has a receipt under review, or has a new deadline.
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

    /// <summary>Warns before the deadline, while the account can still avoid the flag.</summary>
    public async Task DueSoonAsync(int jobId, DateTime dueAtUtc, int hoursLeft)
    {
        var job = await FindUnpaidAsync(jobId, dueAtUtc);

        // v1 jobs expire at the deadline and are never flagged. A late run must not warn after it.
        if (job is null || job.FlowVersion < 2 || DateTime.UtcNow >= dueAtUtc) return;

        if (!_dedup.TryAcquire($"payment-due-soon:{jobId}:{dueAtUtc.Ticks}", TimeSpan.FromHours(1)))
            return;

        await _notifications.NotifyAsync(
            NotificationEvents.PaymentDueSoon,
            job.HomeownerId!,
            "Payment due soon",
            $"\"{job.Title}\" is due within {hoursLeft} hours. {Action(job)} Late payment stops you posting new jobs.",
            new Dictionary<string, string> { ["jobId"] = job.Id.ToString() });
    }

    public async Task ExecuteAsync(int jobId, DateTime dueAtUtc, int hoursOverdue)
    {
        var job = await FindUnpaidAsync(jobId, dueAtUtc);
        if (job is null) return;

        // The expiry job can be armed twice for one deadline; send each reminder once.
        if (!_dedup.TryAcquire($"payment-reminder:{jobId}:{dueAtUtc.Ticks}:{hoursOverdue}", TimeSpan.FromHours(1)))
            return;

        await _notifications.NotifyAsync(
            NotificationEvents.PaymentOverdueReminder,
            job.HomeownerId!,
            "Payment still overdue",
            $"\"{job.Title}\" is {hoursOverdue} hours overdue. {Action(job)} You can't post new jobs until it is paid.",
            new Dictionary<string, string> { ["jobId"] = job.Id.ToString() });
    }

    private async Task<Job?> FindUnpaidAsync(int jobId, DateTime dueAtUtc)
    {
        var job = await _context.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.AwaitingPayment || string.IsNullOrEmpty(job.HomeownerId))
            return null;

        // A rejected receipt restarts the window; the new deadline gets its own reminders.
        return job.PaymentDueAtUtc is { } current && (current - dueAtUtc).Duration() <= TimeSpan.FromSeconds(1)
            ? job
            : null;
    }

    private static string Action(Job job) => job.PaymentMode == PaymentMode.Direct
        ? "Pay your tradie and upload the receipt."
        : "Make the transfer and upload the receipt.";
}

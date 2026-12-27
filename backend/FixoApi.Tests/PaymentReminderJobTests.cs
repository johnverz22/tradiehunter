using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FixoApi.Tests;

public class PaymentReminderJobTests
{
    private static readonly DateTime DueAt = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<(FixoDbContext Db, Job Job)> Seed(JobStatus status)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var job = new Job
        {
            Title = "Fence repair",
            Description = "Back fence",
            Address = "2 King St",
            HomeownerId = "home-1",
            Status = status,
            PaymentDueAtUtc = DueAt,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return (db, job);
    }

    [Theory]
    [InlineData(JobStatus.AwaitingPayment, 0, 1)]
    [InlineData(JobStatus.PaymentReview, 0, 0)]
    [InlineData(JobStatus.Completed, 0, 0)]
    [InlineData(JobStatus.AwaitingPayment, -5, 0)] // reminder from an earlier deadline
    public async Task Sends_only_while_the_same_deadline_is_unpaid(JobStatus status, int offsetHours, int expected)
    {
        var (db, job) = await Seed(status);
        var notifications = new P1OfferLifecycleTests.RecordingNotificationService();
        var sut = new PaymentReminderJob(db, notifications, new InMemoryNotificationDeduplicator());

        // Run twice: a second arming of the same deadline must not send again.
        await sut.ExecuteAsync(job.Id, DueAt.AddHours(offsetHours), 24);
        await sut.ExecuteAsync(job.Id, DueAt.AddHours(offsetHours), 24);

        Assert.Equal(expected, notifications.Calls.Count);
    }

    [Theory]
    [InlineData(2, 6, 1)]
    [InlineData(2, -1, 0)] // ran after the deadline
    [InlineData(1, 6, 0)]  // v1 jobs are not flagged
    public async Task Warns_only_before_the_deadline_of_a_v2_job(int flow, int hoursToDeadline, int expected)
    {
        var (db, job) = await Seed(JobStatus.AwaitingPayment);
        var dueAt = DateTime.UtcNow.AddHours(hoursToDeadline);
        job.FlowVersion = flow;
        job.PaymentDueAtUtc = dueAt;
        await db.SaveChangesAsync();
        var notifications = new P1OfferLifecycleTests.RecordingNotificationService();
        var sut = new PaymentReminderJob(db, notifications, new InMemoryNotificationDeduplicator());

        await sut.DueSoonAsync(job.Id, dueAt, 12);
        await sut.DueSoonAsync(job.Id, dueAt, 12);

        Assert.Equal(expected, notifications.Calls.Count);
    }
}

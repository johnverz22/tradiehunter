using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Jobs;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P11: what the retention job deletes, what it holds back, and the inactivity review.</summary>
public class DataRetentionJobTests
{
    private readonly FixoDbContext _db = new(new DbContextOptionsBuilder<FixoDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly RecordingBlobStorageService _blob = new();
    private readonly RecordingAuditLogService _audit = new();
    private readonly RecordingNotificationService _notifications = new();

    private static readonly DateTime Old = DateTime.UtcNow.AddMonths(-30);

    private DataRetentionJob Sut(bool enabled = true) => new(
        _db, _blob, _audit, _notifications,
        Microsoft.Extensions.Options.Options.Create(new DataRetentionOptions { Enabled = enabled }),
        NullLogger<DataRetentionJob>.Instance);

    private async Task<Job> SeedJobAsync(
        JobStatus status = JobStatus.Completed, string disputeStatus = "None", DateTime? updated = null)
    {
        var job = new Job
        {
            Title = "Fix tap",
            Description = "Kitchen tap",
            Category = TradeCodes.Plumber,
            Address = "1 Queen St",
            HomeownerId = "homeowner-1",
            Status = status,
            DisputeStatus = disputeStatus,
            UpdatedAtUtc = updated ?? Old,
        };
        _db.Jobs.Add(job);
        await _db.SaveChangesAsync();
        _db.ChatMessages.Add(new ChatMessage { JobId = job.Id, SenderId = "homeowner-1", Content = "Hi", SentAtUtc = Old });
        _db.JobPhotos.Add(new JobPhoto { JobId = job.Id, BlobKey = $"jobs/{job.Id}/a.jpg", UploadedAtUtc = Old });
        await _db.SaveChangesAsync();
        return job;
    }

    [Fact]
    public async Task Purges_old_data_on_a_closed_job_and_stale_tokens()
    {
        var job = await SeedJobAsync();
        _db.DeviceTokens.AddRange(
            new DeviceTokenEntity { UserId = "homeowner-1", Token = "stale", LastUpdatedAtUtc = Old },
            new DeviceTokenEntity { UserId = "homeowner-1", Token = "fresh" });
        await _db.SaveChangesAsync();

        await Sut().PurgeAsync();

        Assert.Empty(_db.ChatMessages.ToList());
        Assert.Empty(_db.JobPhotos.ToList());
        Assert.Equal("fresh", Assert.Single(_db.DeviceTokens.ToList()).Token);
        Assert.Equal($"jobs/{job.Id}/a.jpg", Assert.Single(_blob.Deleted));
        Assert.Equal("retention.purge", Assert.Single(_audit.Actions));
    }

    [Theory]
    [InlineData(JobStatus.AwaitingPayment, "None")]
    [InlineData(JobStatus.Completed, "Open")]
    [InlineData(JobStatus.Cancelled, "Escalated")]
    public async Task Keeps_data_on_open_or_disputed_jobs(JobStatus status, string disputeStatus)
    {
        await SeedJobAsync(status, disputeStatus);

        await Sut().PurgeAsync();

        Assert.Single(_db.ChatMessages.ToList());
        Assert.Single(_db.JobPhotos.ToList());
        Assert.Empty(_blob.Deleted);
    }

    [Fact]
    public async Task Keeps_data_on_a_recently_closed_job()
    {
        await SeedJobAsync(updated: DateTime.UtcNow.AddMonths(-1));

        await Sut().PurgeAsync();

        Assert.Single(_db.ChatMessages.ToList());
        Assert.Single(_db.JobPhotos.ToList());
    }

    [Fact]
    public async Task Dry_run_deletes_nothing()
    {
        await SeedJobAsync();

        await Sut(enabled: false).PurgeAsync();

        Assert.Single(_db.ChatMessages.ToList());
        Assert.Single(_db.JobPhotos.ToList());
        Assert.Empty(_blob.Deleted);
        Assert.Empty(_audit.Actions);
    }

    [Fact]
    public async Task Keeps_the_photo_row_when_the_file_delete_fails()
    {
        await SeedJobAsync();
        _blob.Fail = true;

        await Sut().PurgeAsync();

        Assert.Single(_db.JobPhotos.ToList());
        Assert.Empty(_db.ChatMessages.ToList());
    }

    [Fact]
    public async Task Reports_inactive_accounts_without_changing_them()
    {
        _db.Users.AddRange(
            new ApplicationUser { Id = "quiet", Role = UserRole.Homeowner, CreatedAtUtc = Old },
            new ApplicationUser { Id = "signed-in", Role = UserRole.Tradie, CreatedAtUtc = Old },
            new ApplicationUser { Id = "staff", Role = UserRole.Staff, CreatedAtUtc = Old });
        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = "signed-in",
            TokenHash = "hash",
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
        });
        await _db.SaveChangesAsync();

        await Sut().ReviewInactiveAccountsAsync();

        var alert = Assert.Single(_notifications.StaffAlerts);
        Assert.Equal(NotificationEvents.InactiveAccountsStaff, alert.EventKey);
        Assert.Equal("quiet", Assert.Single(alert.Rows!).Value);
        Assert.All(_db.Users.ToList(), u => Assert.True(u.IsActive));
    }

    private sealed class RecordingBlobStorageService : IBlobStorageService
    {
        public List<string> Deleted { get; } = [];
        public bool Fail { get; set; }

        public Task<string> UploadAsync(Stream content, string key, string contentType, string? container = null)
            => Task.FromResult(key);

        public Task DeleteAsync(string key, string? container = null)
        {
            if (Fail) throw new IOException("blob unavailable");
            Deleted.Add(key);
            return Task.CompletedTask;
        }

        public Task<Uri> GetReadSasUriAsync(string key, string? container, TimeSpan validFor)
            => Task.FromResult(new Uri($"https://example.test/{key}"));

        public Task<Uri> GenerateSignedUrl(string fileKey, TimeSpan expiration, string? container = null)
            => Task.FromResult(new Uri($"https://example.test/{fileKey}"));
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<(string EventKey, string UserId, string Title, string Body)> UserEvents { get; } = [];
        public List<StaffAlert> StaffAlerts { get; } = [];

        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailModel = null,
            CancellationToken ct = default)
        {
            UserEvents.Add((eventKey, userId, title, body));
            return Task.CompletedTask;
        }

        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default)
        {
            StaffAlerts.Add(alert);
            return Task.CompletedTask;
        }

        public Task SendToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, bool critical = false,
            string? ctaLabel = null, string? ctaPath = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data, CriticalNoticeModel emailModel,
            bool critical = false, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<bool> SendPushToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, CancellationToken ct = default)
            => Task.FromResult(false);
    }

    private sealed class RecordingAuditLogService : IAuditLogService
    {
        public List<string> Actions { get; } = [];

        public Task LogAsync(string? actorId, string action, string? entityType = null, string? entityId = null,
            object? before = null, object? after = null, string? ipAddress = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc = null, DateTime? toUtc = null,
            string? actorId = null, string? action = null, int page = 1, int pageSize = 50,
            CancellationToken ct = default)
            => Task.FromResult(new PagedResult<AuditLogDto>());
    }
}

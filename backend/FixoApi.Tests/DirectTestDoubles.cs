using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Hubs;
using FixoApi.Models;
using FixoApi.Services;
using Hangfire;
using Hangfire.States;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>Shared fakes for the P13 Direct payment tests (T9.3 / T9.4). In-memory EF, no network.</summary>
internal static class DirectTestDoubles
{
    public static FixoDbContext NewDb() => new(new DbContextOptionsBuilder<FixoDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    /// <summary>A Direct job in PaymentReview-ready shape: homeowner "ho", tradie "tr", amount due 252.</summary>
    public static async Task<Job> SeedDirectJobAsync(
        FixoDbContext db, JobStatus status = JobStatus.AwaitingPayment, bool waived = false,
        PaymentMode mode = PaymentMode.Direct)
    {
        db.Users.Add(new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" });
        db.Users.Add(new ApplicationUser { Id = "tr", UserName = "tr", Email = "tr@test.nz", FirstName = "T", LastName = "R" });
        db.Users.Add(new ApplicationUser { Id = "other", UserName = "other", Email = "x@test.nz", FirstName = "X", LastName = "Y" });
        db.TradieProfiles.Add(new TradieProfile
        {
            Id = 1, UserId = "tr", TradeType = "Plumber", BankAccountName = "T Radie", BankAccountNumber = "12-3456-7890123-00",
        });
        var job = new Job
        {
            Id = 1, HomeownerId = "ho", MatchedTradieId = "tr", Title = "Leaking tap", Category = TradeCodes.Plumber,
            Status = status, FlowVersion = 2, PaymentMode = mode,
            LabourAmount = 200m, AdjustmentsTotal = 50m, FinalAmount = 250m,
            FeeHomeownerPercent = 1m, FeeTradiePercent = 2m, FeeWaived = waived,
            FeeHomeownerAmount = waived ? 0m : 2m, FeeTradieAmount = waived ? 0m : 4m,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job;
    }

    public static byte[] ReceiptBytes(string content)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(content);
        var bytes = new byte[8 + payload.Length];
        bytes[0] = 0x89; bytes[1] = 0x50; bytes[2] = 0x4E; bytes[3] = 0x47;
        bytes[4] = 0x0D; bytes[5] = 0x0A; bytes[6] = 0x1A; bytes[7] = 0x0A;
        Buffer.BlockCopy(payload, 0, bytes, 8, payload.Length);
        return bytes;
    }

    public static ReceiptUpload Receipt(string content, string name = "receipt.png")
    {
        var bytes = ReceiptBytes(content);
        return new ReceiptUpload
        {
            Content = new MemoryStream(bytes), FileName = name, ContentType = "image/png", Length = bytes.Length,
        };
    }

    /// <summary>Applies the status change to the database like the real service, and records it.</summary>
    public sealed class RecordingJobStatus(FixoDbContext db) : IJobStatusService
    {
        public List<(JobStatus To, string Actor, UserRole Role)> Transitions { get; } = [];

        public async Task<JobDto> TransitionAsync(int jobId, JobStatus newStatus, string userId, UserRole actorRole,
            ReasonCode? reasonCode = null, string? note = null)
        {
            Transitions.Add((newStatus, userId, actorRole));
            var job = await db.Jobs.FirstAsync(j => j.Id == jobId);
            job.Status = newStatus;
            await db.SaveChangesAsync();
            return new JobDto { Id = jobId, Status = newStatus.ToString() };
        }

        public Task<JobDto> CancelJobAsync(int jobId, string userId, UserRole actorRole, CancelJobRequest request)
            => Task.FromResult(new JobDto { Id = jobId });
        public Task RecordFlagAsync(int jobId, string userId, string reason, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<JobDto> ReportNoShowAsync(int jobId, string userId, UserRole actorRole, ReportNoShowRequest request)
            => Task.FromResult(new JobDto { Id = jobId });
    }

    public sealed class FakeBlob : IBlobStorageService
    {
        public List<string> Uploaded { get; } = [];
        public List<string> Deleted { get; } = [];

        public Task<string> UploadAsync(Stream content, string key, string contentType, string? container = null)
        {
            Uploaded.Add(key);
            return Task.FromResult(key);
        }

        public Task DeleteAsync(string key, string? container = null)
        {
            Deleted.Add(key);
            return Task.CompletedTask;
        }

        public Task<Uri> GetReadSasUriAsync(string key, string? container, TimeSpan validFor)
            => Task.FromResult(new Uri("https://blob.test/" + key));

        public Task<Uri> GenerateSignedUrl(string fileKey, TimeSpan expiration, string? container = null)
            => Task.FromResult(new Uri("https://blob.test/" + fileKey));
    }

    public sealed class FakeNotifications : INotificationService
    {
        public List<(string EventKey, string UserId)> Sent { get; } = [];
        public int StaffAlerts { get; private set; }

        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default)
        {
            Sent.Add((eventKey, userId));
            return Task.CompletedTask;
        }

        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default)
        {
            StaffAlerts++;
            return Task.CompletedTask;
        }

        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data = null,
            bool critical = false, string? emailSubject = null, string? emailBody = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendToUserAsync(string userId, string title, string body, Dictionary<string, string>? data,
            CriticalNoticeModel emailNotice, bool critical = false, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<bool> SendPushToUserAsync(string userId, string title, string body,
            Dictionary<string, string>? data = null, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    public sealed class FakeSettings(int autoConfirmHours = 72, PaymentSettingsSnapshot? snapshot = null) : IPaymentSettings
    {
        public Task<PaymentSettingsSnapshot> GetAsync(CancellationToken ct = default) =>
            Task.FromResult(snapshot ?? new PaymentSettingsSnapshot { Mode = PaymentMode.Direct, AutoConfirmHours = autoConfirmHours });

        public Task<PaymentSettingsResult> SetAsync(PaymentSettingsSnapshot settings, string? userId, CancellationToken ct = default)
            => throw new NotImplementedException();
    }

    /// <summary>Writes a real Dispute row, like the service, so "dispute already open" logic is exercised.</summary>
    public sealed class FakeDisputes(FixoDbContext db) : IDisputeService
    {
        public List<string> EvidenceTexts { get; } = [];

        public async Task<DisputeDto> OpenDisputeAsync(int jobId, string userId, CreateDisputeRequest request)
        {
            var d = new Dispute { JobId = jobId, OpenedBy = userId, Status = DisputeStatus.Open, OpenReason = request.Reason };
            db.Disputes.Add(d);
            await db.SaveChangesAsync();
            return new DisputeDto { Id = d.Id, JobId = jobId };
        }

        public Task<DisputeEvidenceDto> AddEvidenceTextAsync(int disputeId, string userId, AddEvidenceTextRequest request)
        {
            EvidenceTexts.Add(request.TextContent);
            return Task.FromResult(new DisputeEvidenceDto());
        }

        public Task<List<DisputeEvidenceDto>> AddEvidenceFilesAsync(int disputeId, string userId, List<IFormFile> files)
            => Task.FromResult(new List<DisputeEvidenceDto>());
        public Task<DisputeDto> GetDisputeAsync(int disputeId, string userId) => Task.FromResult(new DisputeDto { Id = disputeId });
    }

    public sealed class FakeAudit : IAuditLogService
    {
        public List<string> Actions { get; } = [];

        public Task LogAsync(string? userId, string action, string? entityType = null, string? entityId = null,
            object? oldValues = null, object? newValues = null, string? ipAddress = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc, DateTime? toUtc, string? action,
            string? userId, int page, int pageSize, CancellationToken ct = default)
            => throw new NotImplementedException();
    }

    public sealed class FakeFlags : IAccountFlagService
    {
        public List<string> Resolved { get; } = [];

        public Task LogFlagAsync(string userId, AccountFlagType flagType, string? note, string? createdBy = null)
            => Task.CompletedTask;

        public Task ResolveOverdueFlagAsync(string userId, string resolvedBy, string? note = null)
        {
            Resolved.Add(userId);
            return Task.CompletedTask;
        }
    }

    public sealed class NoOpHub : IHubContext<JobHub>
    {
        public IHubClients Clients { get; } = new NoOpClients();
        public IGroupManager Groups => throw new NotImplementedException();

        private sealed class NoOpClients : IHubClients
        {
            private static readonly IClientProxy Proxy = new NoOpProxy();
            public IClientProxy All => Proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> c) => Proxy;
            public IClientProxy Client(string c) => Proxy;
            public IClientProxy Clients(IReadOnlyList<string> c) => Proxy;
            public IClientProxy Group(string g) => Proxy;
            public IClientProxy GroupExcept(string g, IReadOnlyList<string> c) => Proxy;
            public IClientProxy Groups(IReadOnlyList<string> g) => Proxy;
            public IClientProxy User(string u) => Proxy;
            public IClientProxy Users(IReadOnlyList<string> u) => Proxy;
        }

        private sealed class NoOpProxy : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) => Task.CompletedTask;
        }
    }

    public sealed class NoOpHangfire : IBackgroundJobClient
    {
        public string Create(Hangfire.Common.Job job, IState state) => "hf-1";
        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }
}

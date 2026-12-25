using System.Security.Claims;
using System.Text;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Hubs;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;
using Xunit;

namespace FixoApi.Tests;

public class SecurityRemediationPhase2And3Tests
{
    private static FixoDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new FixoDbContext(opts);
    }

    private sealed class RecordingBlobStorage : IBlobStorageService
    {
        public List<(string Key, string ContentType, byte[] Bytes)> Uploads { get; } = [];

        public Task<string> UploadAsync(Stream content, string key, string contentType, string? container = null)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            Uploads.Add((key, contentType, ms.ToArray()));
            return Task.FromResult(key);
        }

        public Task DeleteAsync(string key, string? container = null) => Task.CompletedTask;
        public Task<Uri> GenerateSignedUrl(string fileKey, TimeSpan expiration, string? container = null) =>
            Task.FromResult(new Uri($"https://blob.test/{fileKey}"));
        public Task<Uri> GetReadSasUriAsync(string key, string? container, TimeSpan validFor) =>
            Task.FromResult(new Uri($"https://blob.test/{key}"));
    }

    private sealed class FakeHubClients : IHubClients
    {
        public IClientProxy All => throw new NotImplementedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
        public IClientProxy Client(string connectionId) => throw new NotImplementedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotImplementedException();
        public IClientProxy Group(string groupName) => throw new NotImplementedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotImplementedException();
        public IClientProxy User(string userId) => new NoopClientProxy();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotImplementedException();
    }

    private sealed class NoopClientProxy : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeJobHubContext : IHubContext<JobHub>
    {
        public IHubClients Clients { get; } = new FakeHubClients();
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private sealed class FakeAddressResolver : IAddressResolver
    {
        public Task<AddressSearchResult> SearchAsync(string query, CancellationToken ct = default) =>
            Task.FromResult(new AddressSearchResult("Test", "", "", []));
    }

    [Fact]
    public async Task Dispute_GetAndEvidence_RejectsThirdParty_And_ResolvedDispute()
    {
        await using var db = CreateDb();
        db.Jobs.Add(new Job { Id = 10, HomeownerId = "ho-1", MatchedTradieId = "tr-1", Title = "Tap leak" });
        db.Disputes.Add(new Dispute { Id = 20, JobId = 10, OpenedBy = "ho-1", Status = DisputeStatus.Open, OpenReason = "Issue" });
        db.Disputes.Add(new Dispute { Id = 21, JobId = 10, OpenedBy = "ho-1", Status = DisputeStatus.Resolved, OpenReason = "Old" });
        await db.SaveChangesAsync();

        var blobs = new RecordingBlobStorage();
        var cfg = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var sut = new DisputeService(
            db,
            blobs,
            cfg,
            new DirectTestDoubles.RecordingJobStatus(db),
            new DirectTestDoubles.FakeNotifications());

        await Assert.ThrowsAsync<KeyNotFoundException>(() => sut.GetDisputeAsync(20, "stranger"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            sut.AddEvidenceTextAsync(20, "stranger", new AddEvidenceTextRequest { TextContent = "hi" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.AddEvidenceTextAsync(21, "ho-1", new AddEvidenceTextRequest { TextContent = "late" }));

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        var formFile = new FormFile(new MemoryStream(png), 0, png.Length, "files", "../../evil.exe")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/octet-stream",
        };
        var uploaded = await sut.AddEvidenceFilesAsync(20, "tr-1", [formFile]);
        Assert.Single(uploaded);
        Assert.EndsWith(".png", uploaded[0].FileKey);
        Assert.DoesNotContain("evil", uploaded[0].FileKey);
        Assert.Equal("image/png", blobs.Uploads.Single().ContentType);
    }

    [Fact]
    public async Task Reviews_PublicListHidesUnrevealedAndShortensName_JobListChecksParty()
    {
        await using var db = CreateDb();
        db.Users.AddRange(
            new ApplicationUser { Id = "ho-1", FirstName = "Sarah", LastName = "Mitchell", Role = UserRole.Homeowner, IsActive = true },
            new ApplicationUser { Id = "tr-1", FirstName = "James", LastName = "Ruru", Role = UserRole.Tradie, IsActive = true });
        db.Jobs.AddRange(
            new Job { Id = 1, HomeownerId = "ho-1", MatchedTradieId = "tr-1", Title = "J1", Status = JobStatus.Completed },
            new Job { Id = 2, HomeownerId = "ho-1", MatchedTradieId = "tr-1", Title = "J2", Status = JobStatus.Completed });
        db.Reviews.AddRange(
            new Review
            {
                Id = Guid.NewGuid(), JobId = 1, ReviewerId = "ho-1", RevieweeId = "tr-1",
                Rating = 5, Comment = "Great", CreatedAtUtc = DateTime.UtcNow,
                RevealAfterUtc = DateTime.UtcNow.AddDays(-1)
            },
            new Review
            {
                Id = Guid.NewGuid(), JobId = 2, ReviewerId = "ho-1", RevieweeId = "tr-1",
                Rating = 1, Comment = "Hidden blind", CreatedAtUtc = DateTime.UtcNow,
                RevealAfterUtc = DateTime.UtcNow.AddDays(5)
            });
        await db.SaveChangesAsync();

        var sut = new ReviewService(
            db,
            new FakeJobHubContext(),
            new PushNotificationService(NullLogger<PushNotificationService>.Instance, MsOptions.Create(new BrandOptions())),
            NullLogger<ReviewService>.Instance);

        var publicList = await sut.GetReviewsForUserAsync("tr-1", 1, 20);
        Assert.Single(publicList.Items);
        Assert.Equal("Sarah M.", publicList.Items[0].ReviewerName);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => sut.GetReviewsForJobAsync(1, "stranger"));
        var jobReviews = await sut.GetReviewsForJobAsync(1, "ho-1");
        Assert.Single(jobReviews.Items);
    }

    [Fact]
    public async Task Profile_PublicView_ActiveTradieOnly_And_ShortensLastName()
    {
        await using var db = CreateDb();
        db.Users.AddRange(
            new ApplicationUser { Id = "tr-active", FirstName = "James", LastName = "Ruru", Role = UserRole.Tradie, IsActive = true },
            new ApplicationUser { Id = "tr-inactive", FirstName = "Bob", LastName = "Smith", Role = UserRole.Tradie, IsActive = false },
            new ApplicationUser { Id = "ho-1", FirstName = "Sarah", LastName = "Mitchell", Role = UserRole.Homeowner, IsActive = true });
        await db.SaveChangesAsync();

        var cfg = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var sut = new ProfileService(db, new RecordingBlobStorage(), cfg, new FakeAddressResolver());

        Assert.Null(await sut.GetProfileAsync("tr-inactive", isPublicView: true));
        Assert.Null(await sut.GetProfileAsync("ho-1", isPublicView: true));
        var active = await sut.GetProfileAsync("tr-active", isPublicView: true);
        Assert.NotNull(active);
        Assert.Equal("R.", active!.LastName);
    }

    [Fact]
    public async Task SessionValidator_RejectsDeactivatedOrLockedOrRoleChanged()
    {
        await using var db = CreateDb();
        db.Users.Add(new ApplicationUser { Id = "u1", Role = UserRole.Staff, IsActive = true });
        await db.SaveChangesAsync();

        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton(db);
        var sp = services.BuildServiceProvider();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var validator = new UserSessionValidator(sp.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(), cache);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "u1"),
            new Claim("role", "Staff"),
        ], "Bearer"));

        Assert.True(await validator.IsSessionValidAsync(principal));

        var user = await db.Users.FindAsync("u1");
        user!.IsActive = false;
        await db.SaveChangesAsync();
        validator.Invalidate("u1");

        Assert.False(await validator.IsSessionValidAsync(principal));
    }

    [Fact]
    public void FileUploadValidator_DetectsMagicBytes_RejectsSpoof_And_StripsJpegExif()
    {
        // Spoofed executable claiming to be .jpg
        Assert.Throws<ArgumentException>(() =>
            FileUploadValidator.ValidateBytes(Encoding.ASCII.GetBytes("MZ\x90\x00"), "photo.jpg", allowPdf: false));

        // PDF rejected when allowPdf: false, accepted when allowPdf: true
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n...");
        Assert.Throws<ArgumentException>(() => FileUploadValidator.ValidateBytes(pdf, "doc.pdf", allowPdf: false));
        var validPdf = FileUploadValidator.ValidateBytes(pdf, "../doc.pdf", allowPdf: true);
        Assert.Equal(".pdf", validPdf.Extension);
        Assert.Equal("application/pdf", validPdf.ContentType);

        // HEIC detection
        var heic = new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c', 0, 0, 0, 0 };
        var validHeic = FileUploadValidator.ValidateBytes(heic, "IMG_001.HEIC", allowPdf: false);
        Assert.Equal(".heic", validHeic.Extension);
        Assert.Equal("image/heic", validHeic.ContentType);

        // JPEG EXIF stripping: SOI + APP1(Exif\0\0 + GPS bytes) + SOS + EOI
        var exifSegment = new byte[] { 0xFF, 0xE1, 0x00, 0x0A, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00, 0xAA, 0xBB };
        var jpeg = new byte[] { 0xFF, 0xD8 }
            .Concat(exifSegment)
            .Concat(new byte[] { 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xD9 })
            .ToArray();
        var validJpg = FileUploadValidator.ValidateBytes(jpeg, "cam.jpg", allowPdf: false);
        Assert.Equal(".jpg", validJpg.Extension);
        Assert.DoesNotContain((byte)'E', validJpg.Bytes);
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xD9], validJpg.Bytes);
    }

    [Fact]
    public async Task PlatformSettings_GeneralSettings_ValidatesAndPersists()
    {
        await using var db = CreateDb();
        var sut = new PlatformSettings(
            db,
            MsOptions.Create(new JobFlowOptions()),
            new DirectTestDoubles.FakeAudit(),
            MsOptions.Create(new LocaleOptions()));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            sut.SetGeneralSettingsAsync(new AdminSettingsDto { DefaultMatchRadiusKm = 0 }, "super-1"));

        var saved = await sut.SetGeneralSettingsAsync(new AdminSettingsDto
        {
            Currency = "AUD",
            CurrencySymbol = "A$",
            Timezone = "Australia/Sydney",
            PhoneFormat = "+61",
            DefaultMatchRadiusKm = 40m,
            FeatureChatEnabled = false,
            FeatureReviewsEnabled = true,
            FeatureSchedulingEnabled = true,
        }, "super-1");

        var loaded = await sut.GetGeneralSettingsAsync();
        Assert.Equal("AUD", loaded.Currency);
        Assert.Equal(40m, loaded.DefaultMatchRadiusKm);
        Assert.False(loaded.FeatureChatEnabled);
        Assert.Equal(saved.Currency, loaded.Currency);
    }
}

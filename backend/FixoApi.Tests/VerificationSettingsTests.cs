using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P14 (S1.1-S1.2): verification settings with defaults, validation and audit.</summary>
public class VerificationSettingsTests
{
    private sealed class RecordingAudit : IAuditLogService
    {
        public List<string> Actions { get; } = [];

        public Task LogAsync(string? userId, string action, string? entityType = null,
            string? entityId = null, object? oldValues = null, object? newValues = null,
            string? ipAddress = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc, DateTime? toUtc,
            string? action, string? userId, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static (VerificationSettings Sut, FixoDbContext Db, RecordingAudit Audit) Make()
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var audit = new RecordingAudit();
        return (new VerificationSettings(db, audit), db, audit);
    }

    [Fact]
    public async Task NoRowsGivesDefaults()
    {
        var (sut, _, _) = Make();
        var s = await sut.GetAsync();
        Assert.False(s.AdminEnabled);
        Assert.Equal(7, s.DisputeWindowDays);
        Assert.Equal(24, s.CheckReminderHours);
    }

    [Fact]
    public async Task SavedValuesAreReadBackAndAudited()
    {
        var (sut, _, audit) = Make();
        var wanted = new VerificationSettingsSnapshot
        {
            AdminEnabled = true, DisputeWindowDays = 14, CheckReminderHours = 12,
        };

        var result = await sut.SetAsync(wanted, "staff-1");

        Assert.True(result.Succeeded);
        Assert.Equal(wanted, await sut.GetAsync());
        Assert.Equal(["settings.verification.update"], audit.Actions);
    }

    [Theory]
    [InlineData(0, 24)]
    [InlineData(91, 24)]
    [InlineData(7, 0)]
    [InlineData(7, 169)]
    public async Task OutOfRangeValuesAreRefused(int days, int hours)
    {
        var (sut, db, audit) = Make();

        var result = await sut.SetAsync(new VerificationSettingsSnapshot
        {
            DisputeWindowDays = days, CheckReminderHours = hours,
        }, "staff-1");

        Assert.False(result.Succeeded);
        Assert.Empty(db.PlatformSettings);
        Assert.Empty(audit.Actions);
    }

    [Fact]
    public async Task UnusableRowFallsBackToDefault()
    {
        var (sut, db, _) = Make();
        db.PlatformSettings.Add(new PlatformSetting
        {
            Key = VerificationSettingKeys.DisputeWindowDays, Value = "soon",
        });
        await db.SaveChangesAsync();

        Assert.Equal(7, (await sut.GetAsync()).DisputeWindowDays);
    }
}

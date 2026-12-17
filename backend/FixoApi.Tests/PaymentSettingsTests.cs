using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FixoApi.Tests;

/// <summary>P13 (S1.1-S1.3): payment mode and fee settings with defaults, validation and audit.</summary>
public class PaymentSettingsTests
{
    private sealed class RecordingAudit : IAuditLogService
    {
        public List<(string? UserId, string Action, object? Old, object? New)> Entries { get; } = [];

        public Task LogAsync(string? userId, string action, string? entityType = null,
            string? entityId = null, object? oldValues = null, object? newValues = null,
            string? ipAddress = null, CancellationToken ct = default)
        {
            Entries.Add((userId, action, oldValues, newValues));
            return Task.CompletedTask;
        }

        public Task<PagedResult<AuditLogDto>> QueryAsync(DateTime? fromUtc, DateTime? toUtc,
            string? action, string? userId, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static (PaymentSettings Sut, FixoDbContext Db, RecordingAudit Audit) Make(int flowVersion = 2)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var audit = new RecordingAudit();
        var sut = new PaymentSettings(db,
            Microsoft.Extensions.Options.Options.Create(new JobFlowOptions { Version = flowVersion }), audit);
        return (sut, db, audit);
    }

    [Fact]
    public async Task NoRowsGivesDocumentedDefaults()
    {
        var (sut, _, _) = Make();
        var s = await sut.GetAsync();
        Assert.Equal(PaymentMode.Platform, s.Mode);
        Assert.Equal(1m, s.HomeownerPercent);
        Assert.Equal(1m, s.TradiePercent);
        Assert.True(s.TrialActive);
        Assert.Equal(DayOfWeek.Monday, s.PeriodDay);
        Assert.Equal(3, s.DueDays);
        Assert.Equal(72, s.AutoConfirmHours);
        Assert.Null(s.AccountName);
        Assert.Null(s.AccountNumber);
        Assert.Null(s.ReferenceFormat);
    }

    [Fact]
    public async Task UnusableRowsFallBackToDefaults()
    {
        var (sut, db, _) = Make();
        db.PlatformSettings.AddRange(
            new PlatformSetting { Key = PaymentSettingKeys.Mode, Value = "1" },
            new PlatformSetting { Key = PaymentSettingKeys.HomeownerPercent, Value = "99" },
            new PlatformSetting { Key = PaymentSettingKeys.TradiePercent, Value = "abc" },
            new PlatformSetting { Key = PaymentSettingKeys.TrialActive, Value = "maybe" },
            new PlatformSetting { Key = PaymentSettingKeys.PeriodDay, Value = "3" },
            new PlatformSetting { Key = PaymentSettingKeys.DueDays, Value = "0" },
            new PlatformSetting { Key = PaymentSettingKeys.AutoConfirmHours, Value = "-5" });
        await db.SaveChangesAsync();

        var s = await sut.GetAsync();
        Assert.Equal(PaymentMode.Platform, s.Mode);
        Assert.Equal(1m, s.HomeownerPercent);
        Assert.Equal(1m, s.TradiePercent);
        Assert.True(s.TrialActive);
        Assert.Equal(DayOfWeek.Monday, s.PeriodDay);
        Assert.Equal(3, s.DueDays);
        Assert.Equal(72, s.AutoConfirmHours);
    }

    [Fact]
    public async Task SetPersistsAndAuditsOldAndNew()
    {
        var (sut, _, audit) = Make();
        var result = await sut.SetAsync(new PaymentSettingsSnapshot
        {
            Mode = PaymentMode.Direct,
            HomeownerPercent = 1.5m,
            TradiePercent = 2m,
            TrialActive = false,
            PeriodDay = DayOfWeek.Friday,
            DueDays = 5,
            AutoConfirmHours = 48,
            AccountName = " TradieHunter ",
            AccountNumber = "12-3456-7890123-00",
            ReferenceFormat = "{TradieCode}-{PeriodEnd}",
        }, "staff-1");

        Assert.True(result.Succeeded);
        var read = await sut.GetAsync();
        Assert.Equal(PaymentMode.Direct, read.Mode);
        Assert.Equal(1.5m, read.HomeownerPercent);
        Assert.False(read.TrialActive);
        Assert.Equal(DayOfWeek.Friday, read.PeriodDay);
        Assert.Equal("TradieHunter", read.AccountName);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal("settings.payments.update", entry.Action);
        Assert.Equal("staff-1", entry.UserId);
        Assert.Equal(PaymentMode.Platform, ((PaymentSettingsSnapshot)entry.Old!).Mode);
        Assert.Equal(PaymentMode.Direct, ((PaymentSettingsSnapshot)entry.New!).Mode);
    }

    [Fact]
    public async Task DirectWithoutFlowVersion2IsAConflictAndSavesNothing()
    {
        var (sut, db, audit) = Make(flowVersion: 1);
        var result = await sut.SetAsync(new PaymentSettingsSnapshot { Mode = PaymentMode.Direct }, "u");

        Assert.False(result.Succeeded);
        Assert.True(result.IsConflict);
        Assert.Equal("flow_version_required", result.ErrorCode);
        Assert.Empty(db.PlatformSettings);
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task PlatformModeIsAllowedOnFlowVersion1()
    {
        var (sut, _, _) = Make(flowVersion: 1);
        var result = await sut.SetAsync(new PaymentSettingsSnapshot { Mode = PaymentMode.Platform }, "u");
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("20", true)]
    [InlineData("1.25", true)]
    [InlineData("20.01", false)]
    [InlineData("-0.5", false)]
    [InlineData("1.005", false)]
    public void PercentRule(string value, bool valid)
        => Assert.Equal(valid, PaymentSettings.IsValidPercent(decimal.Parse(value)));

    [Fact]
    public async Task InvalidValuesAreRejectedAsBadRequest()
    {
        var (sut, db, _) = Make();
        var bad = new[]
        {
            new PaymentSettingsSnapshot { HomeownerPercent = 25m },
            new PaymentSettingsSnapshot { TradiePercent = 1.234m },
            new PaymentSettingsSnapshot { PeriodDay = (DayOfWeek)9 },
            new PaymentSettingsSnapshot { DueDays = 0 },
            new PaymentSettingsSnapshot { AutoConfirmHours = 0 },
            new PaymentSettingsSnapshot { AccountName = new string('x', 201) },
        };
        foreach (var s in bad)
        {
            var r = await sut.SetAsync(s, "u");
            Assert.False(r.Succeeded);
            Assert.False(r.IsConflict);
            Assert.Equal(PaymentSettings.Invalid, r.ErrorCode);
        }
        Assert.Empty(db.PlatformSettings);
    }
}

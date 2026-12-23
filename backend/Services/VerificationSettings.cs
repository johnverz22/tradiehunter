using System.Globalization;
using FixoApi.Data;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>P14: keys for the verification settings stored in <c>PlatformSettings</c>.</summary>
public static class VerificationSettingKeys
{
    public const string AdminEnabled = "Verification.AdminEnabled";
    public const string DisputeWindowDays = "Verification.DisputeWindowDays";
    public const string CheckReminderHours = "Verification.CheckReminderHours";

    public const int MinDisputeWindowDays = 1;
    public const int MaxDisputeWindowDays = 90;
    public const int MinCheckReminderHours = 1;
    public const int MaxCheckReminderHours = 168; // 7 days
}

/// <summary>P14 (SPECS §16): effective verification settings.</summary>
public sealed record VerificationSettingsSnapshot
{
    /// <summary>True when staff verify tradie credentials. Off for the initial stage.</summary>
    public bool AdminEnabled { get; init; }
    public int DisputeWindowDays { get; init; } = 7;
    public int CheckReminderHours { get; init; } = 24;
}

/// <summary>Outcome of <see cref="IVerificationSettings.SetAsync"/>.</summary>
public sealed record VerificationSettingsResult(VerificationSettingsSnapshot? Settings, string? Error)
{
    public bool Succeeded => Settings != null;
}

public interface IVerificationSettings
{
    /// <summary>Effective settings: stored values, defaults where a row is missing or unusable.</summary>
    Task<VerificationSettingsSnapshot> GetAsync(CancellationToken ct = default);

    /// <summary>Validate and persist every key, audited as <c>settings.verification.update</c>.</summary>
    Task<VerificationSettingsResult> SetAsync(
        VerificationSettingsSnapshot settings, string? userId, CancellationToken ct = default);
}

public class VerificationSettings : IVerificationSettings
{
    public const string Invalid = "invalid_verification_settings";

    private static readonly string[] AllKeys =
    [
        VerificationSettingKeys.AdminEnabled,
        VerificationSettingKeys.DisputeWindowDays,
        VerificationSettingKeys.CheckReminderHours,
    ];

    private readonly FixoDbContext _context;
    private readonly IAuditLogService _audit;

    public VerificationSettings(FixoDbContext context, IAuditLogService audit)
    {
        _context = context;
        _audit = audit;
    }

    /// <summary>The staff switch alone, for rules that only hold a context. Missing or unusable means off.</summary>
    public static async Task<bool> IsAdminEnabledAsync(FixoDbContext db, CancellationToken ct = default)
    {
        var stored = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == VerificationSettingKeys.AdminEnabled)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return bool.TryParse(stored, out var on) && on;
    }

    /// <summary>The dispute window alone, for callers that only hold a context.</summary>
    public static async Task<int> DisputeWindowDaysAsync(FixoDbContext db, CancellationToken ct = default)
    {
        var stored = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == VerificationSettingKeys.DisputeWindowDays)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return ParseInRange(stored, VerificationSettingKeys.MinDisputeWindowDays,
            VerificationSettingKeys.MaxDisputeWindowDays, new VerificationSettingsSnapshot().DisputeWindowDays);
    }

    /// <summary>Pure rule: stored text to a number inside the range, else the fallback.</summary>
    public static int ParseInRange(string? stored, int min, int max, int fallback) =>
        int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
        && v >= min && v <= max
            ? v : fallback;

    /// <summary>Pure validation: first problem found, or null when the values are acceptable.</summary>
    public static string? Validate(VerificationSettingsSnapshot s)
    {
        if (s.DisputeWindowDays < VerificationSettingKeys.MinDisputeWindowDays ||
            s.DisputeWindowDays > VerificationSettingKeys.MaxDisputeWindowDays)
            return "Verification.DisputeWindowDays must be between 1 and 90.";
        if (s.CheckReminderHours < VerificationSettingKeys.MinCheckReminderHours ||
            s.CheckReminderHours > VerificationSettingKeys.MaxCheckReminderHours)
            return "Verification.CheckReminderHours must be between 1 and 168.";
        return null;
    }

    public async Task<VerificationSettingsSnapshot> GetAsync(CancellationToken ct = default)
    {
        var rows = await _context.PlatformSettings
            .AsNoTracking()
            .Where(s => AllKeys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        string? V(string key) => rows.TryGetValue(key, out var v) ? v : null;
        var d = new VerificationSettingsSnapshot();

        return new VerificationSettingsSnapshot
        {
            AdminEnabled = bool.TryParse(V(VerificationSettingKeys.AdminEnabled), out var on) ? on : d.AdminEnabled,
            DisputeWindowDays = ParseInRange(V(VerificationSettingKeys.DisputeWindowDays),
                VerificationSettingKeys.MinDisputeWindowDays, VerificationSettingKeys.MaxDisputeWindowDays,
                d.DisputeWindowDays),
            CheckReminderHours = ParseInRange(V(VerificationSettingKeys.CheckReminderHours),
                VerificationSettingKeys.MinCheckReminderHours, VerificationSettingKeys.MaxCheckReminderHours,
                d.CheckReminderHours),
        };
    }

    public async Task<VerificationSettingsResult> SetAsync(
        VerificationSettingsSnapshot settings, string? userId, CancellationToken ct = default)
    {
        var error = Validate(settings);
        if (error != null) return new VerificationSettingsResult(null, error);

        var before = await GetAsync(ct);

        await UpsertAsync(VerificationSettingKeys.AdminEnabled, settings.AdminEnabled ? "true" : "false", userId, ct);
        await UpsertAsync(VerificationSettingKeys.DisputeWindowDays,
            settings.DisputeWindowDays.ToString(CultureInfo.InvariantCulture), userId, ct);
        await UpsertAsync(VerificationSettingKeys.CheckReminderHours,
            settings.CheckReminderHours.ToString(CultureInfo.InvariantCulture), userId, ct);
        await _context.SaveChangesAsync(ct);

        var after = await GetAsync(ct);
        await _audit.LogAsync(userId, "settings.verification.update", "PlatformSettings", null,
            before, after, ct: ct);
        // P14 E2.4: switching off approves whoever was waiting on staff.
        if (before.AdminEnabled && !after.AdminEnabled)
            await DeclaredVerification.BackfillAsync(_context, ct);
        return new VerificationSettingsResult(after, null);
    }

    private async Task UpsertAsync(string key, string value, string? userId, CancellationToken ct)
    {
        var row = await _context.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row == null)
        {
            row = new PlatformSetting { Key = key };
            _context.PlatformSettings.Add(row);
        }
        row.Value = value;
        row.UpdatedAtUtc = DateTime.UtcNow;
        row.UpdatedByUserId = userId;
    }
}

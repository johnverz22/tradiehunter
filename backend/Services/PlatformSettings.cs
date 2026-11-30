using FixoApi.Data;
using FixoApi.Models;
using FixoApi.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;

namespace FixoApi.Services;

/// <summary>Plan 10 (Q7): the two quote time windows, in hours.</summary>
/// <param name="BoardWindowHours">How long a posted open project accepts new quotes.</param>
/// <param name="ValidityHours">How long a submitted quote stays valid.</param>
public readonly record struct QuoteWindowSettings(int BoardWindowHours, int ValidityHours);

public static class PlatformSettingKeys
{
    public const string QuotesBoardWindowHours = "Quotes.BoardWindowHours";
    public const string QuotesValidityHours = "Quotes.ValidityHours";
    public const string PresenceGraceMinutes = "Presence.GraceMinutes";

    // ── P4: Cancellation policy ───────────────────────────────────────────────
    public const string CancellationGraceMinutes        = "Cancellation.GraceMinutes";
    public const string CancellationFreeBeforeStartHours = "Cancellation.FreeBeforeStartHours";
    public const string CancellationBookedFeePercent    = "Cancellation.BookedFeePercent";
    public const string CancellationBookedFeeMin        = "Cancellation.BookedFeeMin";
    public const string CancellationBookedFeeMax        = "Cancellation.BookedFeeMax";
    public const string CancellationMinBillableHours    = "Cancellation.MinBillableHours";
    public const string CancellationHoursRounding       = "Cancellation.HoursRounding";
    public const string CancellationCapPercentOfEstimate = "Cancellation.CapPercentOfEstimate";
    public const string CancellationTradieSharePercent  = "Cancellation.TradieSharePercent";
    public const string CancellationWaivedReasonCodes   = "Cancellation.WaivedReasonCodes";

    public const int MinHours = 1;
    public const int MaxHours = 720; // 30 days
    public const int DefaultPresenceGraceMinutes = 3;
    public const int MinPresenceGraceMinutes = 1;
    public const int MaxPresenceGraceMinutes = 60;
}

/// <summary>
/// DB-backed, admin-editable platform settings (plan 10 Q7.1). Reads fall back
/// to <see cref="JobFlowOptions"/> when no row exists or the stored value is
/// unusable, so a bad row can never break quoting.
/// </summary>
public interface IPlatformSettings
{
    Task<QuoteWindowSettings> GetQuoteWindowsAsync(CancellationToken ct = default);

    /// <exception cref="ArgumentOutOfRangeException">A value is outside 1-720 hours.</exception>
    Task<QuoteWindowSettings> SetQuoteWindowsAsync(
        int boardWindowHours, int validityHours, string? userId, CancellationToken ct = default);

    Task<int> GetPresenceGraceMinutesAsync(CancellationToken ct = default);

    // ── P4: Cancellation policy ───────────────────────────────────────────────

    /// <summary>Read the full cancellation policy, with defaults where no row exists.</summary>
    Task<CancellationPolicySettings> GetCancellationPolicyAsync(CancellationToken ct = default);

    /// <summary>Persist all cancellation settings in one audited call. SuperAdmin only.</summary>
    Task<CancellationPolicySettings> SetCancellationPolicyAsync(
        CancellationPolicySettings settings, string? userId, CancellationToken ct = default);
}

public class PlatformSettings : IPlatformSettings
{
    private readonly FixoDbContext _context;
    private readonly IOptions<JobFlowOptions> _flow;
    private readonly IAuditLogService _audit;

    public PlatformSettings(
        FixoDbContext context, IOptions<JobFlowOptions> flow, IAuditLogService audit)
    {
        _context = context;
        _flow = flow;
        _audit = audit;
    }

    /// <summary>Pure rule: stored text to a usable hour count, else the fallback.</summary>
    public static int ParseHours(string? stored, int fallback) =>
        int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
        && v >= PlatformSettingKeys.MinHours && v <= PlatformSettingKeys.MaxHours
            ? v
            : fallback;

    public async Task<QuoteWindowSettings> GetQuoteWindowsAsync(CancellationToken ct = default)
    {
        var keys = new[] { PlatformSettingKeys.QuotesBoardWindowHours, PlatformSettingKeys.QuotesValidityHours };
        var rows = await _context.PlatformSettings
            .AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        rows.TryGetValue(PlatformSettingKeys.QuotesBoardWindowHours, out var board);
        rows.TryGetValue(PlatformSettingKeys.QuotesValidityHours, out var validity);

        var o = _flow.Value;
        return new QuoteWindowSettings(
            ParseHours(board, Clamp(o.QuoteBoardWindowHours)),
            ParseHours(validity, Clamp(o.QuoteWindowHours)));
    }

    public async Task<QuoteWindowSettings> SetQuoteWindowsAsync(
        int boardWindowHours, int validityHours, string? userId, CancellationToken ct = default)
    {
        Validate(boardWindowHours, nameof(boardWindowHours));
        Validate(validityHours, nameof(validityHours));

        var before = await GetQuoteWindowsAsync(ct);
        await UpsertAsync(PlatformSettingKeys.QuotesBoardWindowHours, boardWindowHours, userId, ct);
        await UpsertAsync(PlatformSettingKeys.QuotesValidityHours, validityHours, userId, ct);
        await _context.SaveChangesAsync(ct);

        var after = new QuoteWindowSettings(boardWindowHours, validityHours);
        await _audit.LogAsync(userId, "settings.quotes.update", "PlatformSettings", null,
            before, after, ct: ct);
        return after;
    }

    public async Task<int> GetPresenceGraceMinutesAsync(CancellationToken ct = default)
    {
        var row = await _context.PlatformSettings
            .AsNoTracking()
            .Where(s => s.Key == PlatformSettingKeys.PresenceGraceMinutes)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        return int.TryParse(row, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            && v >= PlatformSettingKeys.MinPresenceGraceMinutes
            && v <= PlatformSettingKeys.MaxPresenceGraceMinutes
                ? v
                : PlatformSettingKeys.DefaultPresenceGraceMinutes;
    }

    private async Task UpsertAsync(string key, int hours, string? userId, CancellationToken ct)
    {
        var value = hours.ToString(CultureInfo.InvariantCulture);
        var row = await _context.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row == null)
        {
            _context.PlatformSettings.Add(new PlatformSetting
            {
                Key = key,
                Value = value,
                UpdatedAtUtc = DateTime.UtcNow,
                UpdatedByUserId = userId,
            });
            return;
        }
        row.Value = value;
        row.UpdatedAtUtc = DateTime.UtcNow;
        row.UpdatedByUserId = userId;
    }

    private static void Validate(int hours, string name)
    {
        if (hours < PlatformSettingKeys.MinHours || hours > PlatformSettingKeys.MaxHours)
            throw new ArgumentOutOfRangeException(name, hours,
                $"Must be between {PlatformSettingKeys.MinHours} and {PlatformSettingKeys.MaxHours} hours.");
    }

    private static int Clamp(int configured) =>
        Math.Clamp(configured, PlatformSettingKeys.MinHours, PlatformSettingKeys.MaxHours);

    // ── P4: Cancellation policy ───────────────────────────────────────────────

    private static readonly string[] CancellationKeys =
    [
        PlatformSettingKeys.CancellationGraceMinutes,
        PlatformSettingKeys.CancellationFreeBeforeStartHours,
        PlatformSettingKeys.CancellationBookedFeePercent,
        PlatformSettingKeys.CancellationBookedFeeMin,
        PlatformSettingKeys.CancellationBookedFeeMax,
        PlatformSettingKeys.CancellationMinBillableHours,
        PlatformSettingKeys.CancellationHoursRounding,
        PlatformSettingKeys.CancellationCapPercentOfEstimate,
        PlatformSettingKeys.CancellationTradieSharePercent,
        PlatformSettingKeys.CancellationWaivedReasonCodes,
    ];

    public async Task<CancellationPolicySettings> GetCancellationPolicyAsync(CancellationToken ct = default)
    {
        var rows = await _context.PlatformSettings
            .AsNoTracking()
            .Where(s => CancellationKeys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        static decimal Dec(Dictionary<string, string> d, string key, decimal def) =>
            d.TryGetValue(key, out var v) && decimal.TryParse(v, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : def;

        static int Int(Dictionary<string, string> d, string key, int def) =>
            d.TryGetValue(key, out var v) && int.TryParse(v, out var r) ? r : def;

        return new CancellationPolicySettings
        {
            GraceMinutes           = Int(rows, PlatformSettingKeys.CancellationGraceMinutes, 30),
            FreeBeforeStartHours   = Int(rows, PlatformSettingKeys.CancellationFreeBeforeStartHours, 24),
            BookedFeePercent       = Dec(rows, PlatformSettingKeys.CancellationBookedFeePercent, 10m),
            BookedFeeMin           = Dec(rows, PlatformSettingKeys.CancellationBookedFeeMin, 20m),
            BookedFeeMax           = Dec(rows, PlatformSettingKeys.CancellationBookedFeeMax, 100m),
            MinBillableHours       = Dec(rows, PlatformSettingKeys.CancellationMinBillableHours, 1m),
            HoursRounding          = Dec(rows, PlatformSettingKeys.CancellationHoursRounding, 0.25m),
            CapPercentOfEstimate   = Dec(rows, PlatformSettingKeys.CancellationCapPercentOfEstimate, 100m),
            TradieSharePercent     = Dec(rows, PlatformSettingKeys.CancellationTradieSharePercent, 80m),
            WaivedReasonCodes      = rows.TryGetValue(PlatformSettingKeys.CancellationWaivedReasonCodes, out var wrc) ? wrc : null,
        };
    }

    public async Task<CancellationPolicySettings> SetCancellationPolicyAsync(
        CancellationPolicySettings settings, string? userId, CancellationToken ct = default)
    {
        ValidateCancellationPolicy(settings);

        var before = await GetCancellationPolicyAsync(ct);

        await UpsertDecimalAsync(PlatformSettingKeys.CancellationGraceMinutes, settings.GraceMinutes, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationFreeBeforeStartHours, settings.FreeBeforeStartHours, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationBookedFeePercent, settings.BookedFeePercent, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationBookedFeeMin, settings.BookedFeeMin, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationBookedFeeMax, settings.BookedFeeMax, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationMinBillableHours, settings.MinBillableHours, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationHoursRounding, settings.HoursRounding, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationCapPercentOfEstimate, settings.CapPercentOfEstimate, userId, ct);
        await UpsertDecimalAsync(PlatformSettingKeys.CancellationTradieSharePercent, settings.TradieSharePercent, userId, ct);
        await UpsertStringAsync(PlatformSettingKeys.CancellationWaivedReasonCodes, settings.WaivedReasonCodes ?? string.Empty, userId, ct);

        await _context.SaveChangesAsync(ct);

        await _audit.LogAsync(userId, "settings.cancellation.update", "PlatformSettings", null,
            before, settings, ct: ct);

        return settings;
    }

    private static void ValidateCancellationPolicy(CancellationPolicySettings s)
    {
        if (s.GraceMinutes < 0 || s.GraceMinutes > 1440)
            throw new ArgumentOutOfRangeException(nameof(s.GraceMinutes), "Must be 0–1440 minutes.");
        if (s.FreeBeforeStartHours < 0 || s.FreeBeforeStartHours > 72)
            throw new ArgumentOutOfRangeException(nameof(s.FreeBeforeStartHours), "Must be 0–72 hours.");
        if (s.BookedFeePercent < 0 || s.BookedFeePercent > 100)
            throw new ArgumentOutOfRangeException(nameof(s.BookedFeePercent), "Must be 0–100.");
        if (s.BookedFeeMin < 0)
            throw new ArgumentOutOfRangeException(nameof(s.BookedFeeMin), "Must be ≥ 0.");
        if (s.BookedFeeMax < s.BookedFeeMin)
            throw new ArgumentOutOfRangeException(nameof(s.BookedFeeMax), "Must be ≥ BookedFeeMin.");
        if (s.MinBillableHours < 0 || s.MinBillableHours > 24)
            throw new ArgumentOutOfRangeException(nameof(s.MinBillableHours), "Must be 0–24 hours.");
        if (s.HoursRounding <= 0 || s.HoursRounding > 1)
            throw new ArgumentOutOfRangeException(nameof(s.HoursRounding), "Must be 0.01–1.");
        if (s.CapPercentOfEstimate < 1 || s.CapPercentOfEstimate > 200)
            throw new ArgumentOutOfRangeException(nameof(s.CapPercentOfEstimate), "Must be 1–200.");
        if (s.TradieSharePercent < 0 || s.TradieSharePercent > 100)
            throw new ArgumentOutOfRangeException(nameof(s.TradieSharePercent), "Must be 0–100.");
    }

    private async Task UpsertDecimalAsync(string key, decimal value, string? userId, CancellationToken ct)
    {
        await UpsertRawAsync(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture), userId, ct);
    }

    private async Task UpsertStringAsync(string key, string value, string? userId, CancellationToken ct)
    {
        await UpsertRawAsync(key, value, userId, ct);
    }

    private async Task UpsertRawAsync(string key, string value, string? userId, CancellationToken ct)
    {
        var row = await _context.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row == null)
        {
            _context.PlatformSettings.Add(new PlatformSetting
            {
                Key = key,
                Value = value,
                UpdatedAtUtc = DateTime.UtcNow,
                UpdatedByUserId = userId,
            });
            return;
        }
        row.Value = value;
        row.UpdatedAtUtc = DateTime.UtcNow;
        row.UpdatedByUserId = userId;
    }
}

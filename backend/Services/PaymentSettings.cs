using System.Globalization;
using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FixoApi.Services;

/// <summary>P13: keys for the direct-payment settings stored in <c>PlatformSettings</c>.</summary>
public static class PaymentSettingKeys
{
    public const string Mode = "Payments.Mode";
    public const string HomeownerPercent = "Fees.HomeownerPercent";
    public const string TradiePercent = "Fees.TradiePercent";
    public const string TrialActive = "Fees.TrialActive";
    public const string PeriodDay = "Fees.PeriodDay";
    public const string DueDays = "Fees.DueDays";
    public const string AutoConfirmHours = "Fees.AutoConfirmHours";
    public const string AccountName = "Fees.AccountName";
    public const string AccountNumber = "Fees.AccountNumber";
    public const string ReferenceFormat = "Fees.ReferenceFormat";

    public const decimal MaxPercent = 20m;
    public const int MaxTextLength = 200;
}

/// <summary>P13 (SPECS §15 Configuration): effective direct-payment settings.</summary>
public sealed record PaymentSettingsSnapshot
{
    public PaymentMode Mode { get; init; } = PaymentMode.Platform;
    public decimal HomeownerPercent { get; init; } = 1m;
    public decimal TradiePercent { get; init; } = 1m;
    public bool TrialActive { get; init; } = true;
    public DayOfWeek PeriodDay { get; init; } = DayOfWeek.Monday;
    public int DueDays { get; init; } = 3;
    public int AutoConfirmHours { get; init; } = 72;
    public string? AccountName { get; init; }
    public string? AccountNumber { get; init; }
    public string? ReferenceFormat { get; init; }
}

/// <summary>Outcome of <see cref="IPaymentSettings.SetAsync"/>.</summary>
public sealed record PaymentSettingsResult(
    PaymentSettingsSnapshot? Settings, string? ErrorCode, string? Error)
{
    public bool Succeeded => Settings != null;
    /// <summary>True for <c>flow_version_required</c> (maps to 409); other errors are 400.</summary>
    public bool IsConflict => ErrorCode == PaymentSettings.FlowVersionRequired;
}

public interface IPaymentSettings
{
    /// <summary>Effective settings: stored values, documented defaults where a row is missing or unusable.</summary>
    Task<PaymentSettingsSnapshot> GetAsync(CancellationToken ct = default);

    /// <summary>Validate and persist every key, audited as <c>settings.payments.update</c>.</summary>
    Task<PaymentSettingsResult> SetAsync(
        PaymentSettingsSnapshot settings, string? userId, CancellationToken ct = default);
}

public class PaymentSettings : IPaymentSettings
{
    public const string FlowVersionRequired = "flow_version_required";
    public const string Invalid = "invalid_payment_settings";

    private static readonly string[] AllKeys =
    [
        PaymentSettingKeys.Mode, PaymentSettingKeys.HomeownerPercent, PaymentSettingKeys.TradiePercent,
        PaymentSettingKeys.TrialActive, PaymentSettingKeys.PeriodDay, PaymentSettingKeys.DueDays,
        PaymentSettingKeys.AutoConfirmHours, PaymentSettingKeys.AccountName,
        PaymentSettingKeys.AccountNumber, PaymentSettingKeys.ReferenceFormat,
    ];

    private readonly FixoDbContext _context;
    private readonly IOptions<JobFlowOptions> _flow;
    private readonly IAuditLogService _audit;

    public PaymentSettings(FixoDbContext context, IOptions<JobFlowOptions> flow, IAuditLogService audit)
    {
        _context = context;
        _flow = flow;
        _audit = audit;
    }

    // ── Pure parsers (safe fallback for a missing or unusable row) ────────────

    public static PaymentMode ParseMode(string? stored) =>
        Enum.TryParse<PaymentMode>(stored, ignoreCase: true, out var m)
        && Enum.IsDefined(m) && !int.TryParse(stored, out _)
            ? m : PaymentMode.Platform;

    public static decimal ParsePercent(string? stored, decimal fallback) =>
        decimal.TryParse(stored, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
        && IsValidPercent(v) ? v : fallback;

    public static bool ParseBool(string? stored, bool fallback) =>
        bool.TryParse(stored, out var b) ? b : fallback;

    public static DayOfWeek ParseWeekday(string? stored, DayOfWeek fallback) =>
        Enum.TryParse<DayOfWeek>(stored, ignoreCase: true, out var d)
        && Enum.IsDefined(d) && !int.TryParse(stored, out _)
            ? d : fallback;

    public static int ParsePositiveInt(string? stored, int fallback) =>
        int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0
            ? v : fallback;

    public static bool IsValidPercent(decimal v) =>
        v >= 0m && v <= PaymentSettingKeys.MaxPercent && decimal.Round(v, 2) == v;

    /// <summary>Pure validation: first problem found, or null when the values are acceptable.</summary>
    public static string? Validate(PaymentSettingsSnapshot s)
    {
        if (!Enum.IsDefined(s.Mode)) return "Payments.Mode must be Platform or Direct.";
        if (!IsValidPercent(s.HomeownerPercent))
            return "Fees.HomeownerPercent must be between 0 and 20 with at most two decimals.";
        if (!IsValidPercent(s.TradiePercent))
            return "Fees.TradiePercent must be between 0 and 20 with at most two decimals.";
        if (!Enum.IsDefined(s.PeriodDay)) return "Fees.PeriodDay must be a weekday.";
        if (s.DueDays < 1) return "Fees.DueDays must be a positive whole number.";
        if (s.AutoConfirmHours < 1) return "Fees.AutoConfirmHours must be a positive whole number.";
        if (Over(s.AccountName) || Over(s.AccountNumber) || Over(s.ReferenceFormat))
            return $"Fee account fields must be at most {PaymentSettingKeys.MaxTextLength} characters.";
        return null;

        static bool Over(string? t) => t != null && t.Length > PaymentSettingKeys.MaxTextLength;
    }

    // ── Read ──────────────────────────────────────────────────────────────────

    public async Task<PaymentSettingsSnapshot> GetAsync(CancellationToken ct = default)
    {
        var rows = await _context.PlatformSettings
            .AsNoTracking()
            .Where(s => AllKeys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        string? V(string key) => rows.TryGetValue(key, out var v) ? v : null;
        string? Text(string key) => string.IsNullOrWhiteSpace(V(key)) ? null : V(key);
        var d = new PaymentSettingsSnapshot();

        return d with
        {
            Mode = ParseMode(V(PaymentSettingKeys.Mode)),
            HomeownerPercent = ParsePercent(V(PaymentSettingKeys.HomeownerPercent), d.HomeownerPercent),
            TradiePercent = ParsePercent(V(PaymentSettingKeys.TradiePercent), d.TradiePercent),
            TrialActive = ParseBool(V(PaymentSettingKeys.TrialActive), d.TrialActive),
            PeriodDay = ParseWeekday(V(PaymentSettingKeys.PeriodDay), d.PeriodDay),
            DueDays = ParsePositiveInt(V(PaymentSettingKeys.DueDays), d.DueDays),
            AutoConfirmHours = ParsePositiveInt(V(PaymentSettingKeys.AutoConfirmHours), d.AutoConfirmHours),
            AccountName = Text(PaymentSettingKeys.AccountName),
            AccountNumber = Text(PaymentSettingKeys.AccountNumber),
            ReferenceFormat = Text(PaymentSettingKeys.ReferenceFormat),
        };
    }

    // ── Write ─────────────────────────────────────────────────────────────────

    public async Task<PaymentSettingsResult> SetAsync(
        PaymentSettingsSnapshot settings, string? userId, CancellationToken ct = default)
    {
        var error = Validate(settings);
        if (error != null) return new PaymentSettingsResult(null, Invalid, error);

        if (settings.Mode == PaymentMode.Direct && _flow.Value.Version != 2)
            return new PaymentSettingsResult(null, FlowVersionRequired,
                "Direct payment mode needs JobFlow:Version = 2.");

        var before = await GetAsync(ct);

        await UpsertAsync(PaymentSettingKeys.Mode, settings.Mode.ToString(), userId, ct);
        await UpsertAsync(PaymentSettingKeys.HomeownerPercent, Num(settings.HomeownerPercent), userId, ct);
        await UpsertAsync(PaymentSettingKeys.TradiePercent, Num(settings.TradiePercent), userId, ct);
        await UpsertAsync(PaymentSettingKeys.TrialActive, settings.TrialActive ? "true" : "false", userId, ct);
        await UpsertAsync(PaymentSettingKeys.PeriodDay, settings.PeriodDay.ToString(), userId, ct);
        await UpsertAsync(PaymentSettingKeys.DueDays, settings.DueDays.ToString(CultureInfo.InvariantCulture), userId, ct);
        await UpsertAsync(PaymentSettingKeys.AutoConfirmHours, settings.AutoConfirmHours.ToString(CultureInfo.InvariantCulture), userId, ct);
        await UpsertAsync(PaymentSettingKeys.AccountName, settings.AccountName?.Trim() ?? string.Empty, userId, ct);
        await UpsertAsync(PaymentSettingKeys.AccountNumber, settings.AccountNumber?.Trim() ?? string.Empty, userId, ct);
        await UpsertAsync(PaymentSettingKeys.ReferenceFormat, settings.ReferenceFormat?.Trim() ?? string.Empty, userId, ct);
        await _context.SaveChangesAsync(ct);

        var after = await GetAsync(ct);
        await _audit.LogAsync(userId, "settings.payments.update", "PlatformSettings", null,
            before, after, ct: ct);
        return new PaymentSettingsResult(after, null, null);
    }

    private static string Num(decimal v) => v.ToString(CultureInfo.InvariantCulture);

    private async Task UpsertAsync(string key, string value, string? userId, CancellationToken ct)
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

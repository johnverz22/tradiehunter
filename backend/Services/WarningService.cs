using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

public interface IWarningService
{
    Task<List<WarningDto>> ListForUserAsync(string userId, CancellationToken ct = default);

    /// <summary>Throws <see cref="KeyNotFoundException"/> unless the warning is the caller's.</summary>
    Task<WarningDto> DisputeAsync(int warningId, string userId, string? text,
        IReadOnlyList<IFormFile> files, CancellationToken ct = default);

    Task<WarningDto> DecideAsync(int warningId, string staffId, DecideWarningRequest request,
        CancellationToken ct = default);
}

/// <summary>P14 (W5.3, W5.4): the tradie's dispute and the staff decision.</summary>
public class WarningService : IWarningService
{
    public const string AlreadyDisputedCode = "warning_already_disputed";
    public const string ClosedCode = "warning_closed";
    public const string WindowClosedCode = "dispute_window_closed";
    public const string InvalidCode = "invalid_warning_request";

    public const int MaxTextLength = 4000;
    public const int MaxNoteLength = 2000;

    // The evidence limits the app already applies to job disputes.
    public const int MaxFiles = 5;
    public const long MaxFileBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/heic"] = "heic",
        ["application/pdf"] = "pdf",
    };

    private static readonly TimeSpan UrlLifetime = TimeSpan.FromMinutes(15);

    private readonly FixoDbContext _db;
    private readonly IBlobStorageService _blob;
    private readonly INotificationService _notifications;
    private readonly IAuditLogService _audit;
    private readonly string _container;

    public WarningService(FixoDbContext db, IBlobStorageService blob, INotificationService notifications,
        IAuditLogService audit, IConfiguration config)
    {
        _db = db;
        _blob = blob;
        _notifications = notifications;
        _audit = audit;
        _container = config["AzureBlob:DisputesContainer"] ?? "th-disputes";
    }

    public async Task<List<WarningDto>> ListForUserAsync(string userId, CancellationToken ct = default)
    {
        var rows = await _db.UserWarnings.AsNoTracking()
            .Where(w => w.UserId == userId)
            .OrderByDescending(w => w.IssuedAtUtc)
            .ToListAsync(ct);
        var result = new List<WarningDto>(rows.Count);
        foreach (var row in rows) result.Add(await ViewAsync(row, ct));
        return result;
    }

    public async Task<WarningDto> DisputeAsync(int warningId, string userId, string? text,
        IReadOnlyList<IFormFile> files, CancellationToken ct = default)
    {
        var row = await _db.UserWarnings.FirstOrDefaultAsync(w => w.Id == warningId && w.UserId == userId, ct)
            ?? throw new KeyNotFoundException($"Warning {warningId} not found.");

        var body = text?.Trim();
        if (string.IsNullOrEmpty(body) || body.Length > MaxTextLength)
            throw new BusinessRuleException(InvalidCode, $"Explain your dispute in up to {MaxTextLength} characters.");
        if (files.Count > MaxFiles)
            throw new BusinessRuleException(InvalidCode, $"Attach up to {MaxFiles} files.");
        if (files.Any(f => f.Length == 0 || f.Length > MaxFileBytes || !Extensions.ContainsKey(f.ContentType ?? "")))
            throw new BusinessRuleException(InvalidCode, "Each file must be a JPEG, PNG, HEIC or PDF up to 10 MB.");

        if (row.Outcome != null)
            throw new BusinessRuleException(ClosedCode, "Our team has already decided this warning.");
        if (row.DisputedAtUtc != null)
            throw new BusinessRuleException(AlreadyDisputedCode, "You have already disputed this warning.");
        if (DateTime.UtcNow > row.DisputeDeadlineUtc)
            throw new BusinessRuleException(WindowClosedCode, "The time to dispute this warning has passed.");

        var keys = new List<string>();
        foreach (var file in files)
        {
            // The client's file name is not used, so a key can never hold a path or a line break.
            var key = $"warnings/{row.Id}/{Guid.NewGuid():N}.{Extensions[file.ContentType]}";
            await using var stream = file.OpenReadStream();
            await _blob.UploadAsync(stream, key, file.ContentType, _container);
            keys.Add(key);
        }

        row.DisputeText = body;
        row.DisputeFileKeys = keys.Count == 0 ? null : string.Join('\n', keys);
        row.DisputedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var name = (await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct))?.FullName ?? "A tradie";
        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.WarningDisputedStaffAlert,
            EntityKey: $"warning-dispute:{row.Id}",
            Heading: $"Warning disputed: {name}",
            Body: $"{name} disputed a warning: {body}",
            Rows:
            [
                new EmailSummaryRow("Tradie", name),
                new EmailSummaryRow("Warning", row.Reason),
                new EmailSummaryRow("Dispute", body, Emphasize: true),
            ],
            AdminPath: $"/users/{userId}"), ct);

        return await ViewAsync(row, ct);
    }

    public async Task<WarningDto> DecideAsync(int warningId, string staffId, DecideWarningRequest request,
        CancellationToken ct = default)
    {
        var row = await _db.UserWarnings.FirstOrDefaultAsync(w => w.Id == warningId, ct)
            ?? throw new KeyNotFoundException($"Warning {warningId} not found.");

        WarningOutcome outcome;
        if (string.Equals(request.Outcome, nameof(WarningOutcome.Upheld), StringComparison.OrdinalIgnoreCase))
            outcome = WarningOutcome.Upheld;
        else if (string.Equals(request.Outcome, nameof(WarningOutcome.Withdrawn), StringComparison.OrdinalIgnoreCase))
            outcome = WarningOutcome.Withdrawn;
        else
            throw new BusinessRuleException(InvalidCode, "Outcome must be Upheld or Withdrawn.");

        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note) || note.Length > MaxNoteLength)
            throw new BusinessRuleException(InvalidCode, $"Add a note of up to {MaxNoteLength} characters.");
        if (row.Outcome != null)
            throw new BusinessRuleException(ClosedCode, "This warning has already been decided.");

        row.Outcome = outcome;
        row.DecisionNote = note;
        row.DecidedById = staffId;
        row.DecidedAtUtc = DateTime.UtcNow;

        if (outcome == WarningOutcome.Withdrawn && row.FlagId is { } flagId)
        {
            var flag = await _db.AccountFlags.FirstOrDefaultAsync(f => f.Id == flagId && !f.Resolved, ct);
            if (flag != null)
            {
                flag.Counter = Math.Max(0, flag.Counter - 1);
                if (flag.Counter < 3) flag.ThresholdHit = false;
                if (flag.Counter == 0)
                {
                    flag.Resolved = true;
                    flag.ResolvedAtUtc = DateTime.UtcNow;
                }
            }
        }

        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(staffId, "warning.decide", "UserWarning", null, null,
            new { warningId, row.UserId, Outcome = outcome.ToString(), Note = note }, ct: ct);

        var withdrawn = outcome == WarningOutcome.Withdrawn;
        await _notifications.NotifyAsync(NotificationEvents.WarningDecided, row.UserId,
            withdrawn ? "Warning withdrawn" : "Warning upheld",
            $"{(withdrawn ? "Our team withdrew your warning." : "Our team upheld your warning.")} {note}",
            new Dictionary<string, string> { ["warningId"] = row.Id.ToString() }, ct: ct);

        return await ViewAsync(row, ct);
    }

    private async Task<WarningDto> ViewAsync(UserWarning row, CancellationToken ct)
    {
        var report = row.ReportId is { } reportId
            ? await _db.TradieReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reportId, ct)
            : null;
        var jobTitle = report == null
            ? null
            : (await _db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == report.JobId, ct))?.Title;

        var urls = new List<string>();
        foreach (var key in (row.DisputeFileKeys ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            urls.Add((await _blob.GenerateSignedUrl(key, UrlLifetime, _container)).ToString());

        return new WarningDto
        {
            Id = row.Id,
            Reason = row.Reason,
            IssuedAtUtc = row.IssuedAtUtc,
            DisputeDeadlineUtc = row.DisputeDeadlineUtc,
            CanDispute = row.Outcome == null && row.DisputedAtUtc == null && DateTime.UtcNow <= row.DisputeDeadlineUtc,
            ReportId = row.ReportId,
            JobId = report?.JobId,
            JobTitle = jobTitle,
            ReportText = report?.Text,
            DisputeText = row.DisputeText,
            DisputedAtUtc = row.DisputedAtUtc,
            AttachmentUrls = urls,
            Outcome = row.Outcome?.ToString(),
            DecisionNote = row.DecisionNote,
            DecidedAtUtc = row.DecidedAtUtc,
        };
    }
}

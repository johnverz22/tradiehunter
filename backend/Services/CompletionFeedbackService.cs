using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

public interface ICompletionFeedbackService
{
    /// <summary>Throws <see cref="KeyNotFoundException"/> unless the caller booked the job.</summary>
    Task<CompletionFeedbackDto> GetAsync(int jobId, string userId, CancellationToken ct = default);

    Task<CompletionFeedbackDto> SubmitAsync(
        int jobId, string userId, CompletionFeedbackRequest request, CancellationToken ct = default);
}

/// <summary>P14 (R4.2): the homeowner's insurance answer and concern, once per completed job.</summary>
public class CompletionFeedbackService : ICompletionFeedbackService
{
    public const string UnavailableCode = "completion_feedback_unavailable";
    public const string AlreadySentCode = "completion_feedback_already_sent";
    public const string InvalidCode = "invalid_completion_feedback";

    private static readonly string[] Answers = ["Yes", "No", "DidNotAsk"];

    private readonly FixoDbContext _db;
    private readonly INotificationService _notifications;

    public CompletionFeedbackService(FixoDbContext db, INotificationService notifications)
    {
        _db = db;
        _notifications = notifications;
    }

    public async Task<CompletionFeedbackDto> GetAsync(int jobId, string userId, CancellationToken ct = default)
    {
        var job = await OwnJobAsync(jobId, userId, ct);
        var row = await CredentialChecks.CurrentAsync(_db, job, ct);
        return View(job, row, await IsOfferedAsync(job, ct));
    }

    public async Task<CompletionFeedbackDto> SubmitAsync(
        int jobId, string userId, CompletionFeedbackRequest request, CancellationToken ct = default)
    {
        var job = await OwnJobAsync(jobId, userId, ct);

        var sent = request.InsuranceAnswer?.Trim();
        var answer = Answers.FirstOrDefault(a => string.Equals(a, sent, StringComparison.OrdinalIgnoreCase));
        var concern = string.IsNullOrWhiteSpace(request.Concern) ? null : request.Concern.Trim();
        if (!string.IsNullOrEmpty(sent) && answer == null)
            throw new BusinessRuleException(InvalidCode, "Insurance answer must be Yes, No or DidNotAsk.");
        if (answer == null && concern == null)
            throw new BusinessRuleException(InvalidCode, "Answer the insurance question or add a concern.");
        if (concern?.Length > CredentialChecks.MaxReasonLength)
            throw new BusinessRuleException(InvalidCode,
                $"Keep the concern to {CredentialChecks.MaxReasonLength} characters.");

        if (!await IsOfferedAsync(job, ct))
            throw new BusinessRuleException(UnavailableCode, "Feedback is not available for this job.");

        var row = await _db.JobCredentialChecks.FirstOrDefaultAsync(c => c.JobId == job.Id, ct);
        if (row == null)
        {
            row = new JobCredentialCheck { JobId = job.Id, TradieId = job.MatchedTradieId! };
            _db.JobCredentialChecks.Add(row);
        }
        else if (row.TradieId != job.MatchedTradieId)
        {
            // The job was re-matched: the earlier tradie's check says nothing about this one.
            row.TradieId = job.MatchedTradieId!;
            row.Result = null;
            row.CheckedAtUtc = row.RemindedAtUtc = row.AnsweredAtUtc = row.LicenceExpiresUtc = null;
            row.TradieName = row.LicenceBoard = row.LicenceClass = row.LicenceNumber = row.Reason = null;
            row.LicenceSelfDeclared = false;
        }
        if (row.AnsweredAtUtc != null)
            throw new BusinessRuleException(AlreadySentCode, "You have already sent feedback for this job.");

        row.HomeownerId = userId;
        row.InsuranceAnswer = answer;
        row.AnsweredAtUtc = DateTime.UtcNow;

        // P14-D10: "No" only counts against a tradie who declared insurance.
        var notShown = answer == "No" &&
            await _db.TradieProfiles.AnyAsync(p => p.UserId == job.MatchedTradieId && p.HasInsurance, ct);

        TradieReport? report = null;
        if ((notShown || concern != null) && !await _db.TradieReports.AnyAsync(r => r.JobId == job.Id, ct))
        {
            report = new TradieReport
            {
                JobId = job.Id,
                TradieId = job.MatchedTradieId!,
                HomeownerId = userId,
                Type = notShown ? TradieReportType.InsuranceNotShown : TradieReportType.CredentialConcern,
                Text = concern ?? "The homeowner did not see proof of insurance.",
            };
            _db.TradieReports.Add(report);
        }

        await _db.SaveChangesAsync(ct);

        if (report != null)
        {
            var tradie = await _db.Users.FirstOrDefaultAsync(u => u.Id == report.TradieId, ct);
            var name = tradie?.FullName ?? "a tradie";
            await _notifications.SendToStaffAsync(new StaffAlert(
                EventKey: NotificationEvents.TradieReportStaffAlert,
                EntityKey: $"report:{report.Id}",
                Heading: $"Homeowner report: {name}",
                Body: $"A homeowner reported {name} after \"{job.Title}\": {report.Text}",
                Rows:
                [
                    new EmailSummaryRow("Tradie", name),
                    new EmailSummaryRow("Job", $"#{job.Id} {job.Title}"),
                    new EmailSummaryRow("Report", report.Text, Emphasize: true),
                ],
                AdminPath: $"/users/{report.TradieId}"), ct);
        }

        return View(job, row, offered: true);
    }

    private async Task<bool> IsOfferedAsync(Job job, CancellationToken ct) =>
        job.FlowVersion >= 2 && job.Status == JobStatus.Completed && job.MatchedTradieId != null &&
        !await VerificationSettings.IsAdminEnabledAsync(_db, ct);

    private async Task<Job> OwnJobAsync(int jobId, string userId, CancellationToken ct)
    {
        var job = await _db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job == null || job.HomeownerId != userId) throw new KeyNotFoundException($"Job {jobId} not found.");
        return job;
    }

    private static CompletionFeedbackDto View(Job job, JobCredentialCheck? row, bool offered) => new()
    {
        JobId = job.Id,
        CanSubmit = offered && row?.AnsweredAtUtc == null,
        InsuranceAnswer = row?.InsuranceAnswer,
        AnsweredAtUtc = row?.AnsweredAtUtc,
    };
}

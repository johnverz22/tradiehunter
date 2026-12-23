namespace FixoApi.DTOs;

/// <summary>P14: admin-editable verification settings.</summary>
public class VerificationSettingsDto
{
    public bool AdminEnabled { get; set; }
    public int DisputeWindowDays { get; set; } = 7;
    public int CheckReminderHours { get; set; } = 24;
}

/// <summary>P14: the licence as the homeowner is shown it.</summary>
public class CredentialCheckLicenceDto
{
    public string? Board { get; set; }
    public string? LicenceClass { get; set; }
    public string? Number { get; set; }
    /// <summary>Last day the licence is valid.</summary>
    public DateOnly? ExpiresOn { get; set; }
    public string? RegisterUrl { get; set; }
    public bool SelfDeclared { get; set; }
}

/// <summary>P14: GET/POST /api/jobs/{id}/credential-check.</summary>
public class CredentialCheckDto
{
    public int JobId { get; set; }
    /// <summary>True when the tradie cannot start until the homeowner confirms.</summary>
    public bool Required { get; set; }
    /// <summary>"Pending" | "Confirmed" | "Rejected".</summary>
    public string State { get; set; } = "Pending";
    public bool CanRespond { get; set; }
    public bool RequiresLicence { get; set; }
    public string? TradieName { get; set; }
    public CredentialCheckLicenceDto? Licence { get; set; }
    public DateTime? CheckedAtUtc { get; set; }
}

/// <summary>P14: <c>credentialCheck</c> on job detail, for both sides of the job.</summary>
public class CredentialCheckSummaryDto
{
    public bool Required { get; set; }
    public string State { get; set; } = "Pending";
}

public class CredentialCheckResponseRequest
{
    /// <summary>"Confirmed" or "Rejected". A string so a missing value is never read as an answer.</summary>
    public string? Result { get; set; }
    /// <summary>Required when rejecting.</summary>
    public string? Reason { get; set; }
}

/// <summary>P14: the part of the verification settings that signed-in clients may read.</summary>
public class VerificationConfigDto
{
    public bool AdminEnabled { get; set; }
}

/// <summary>P14: GET/POST /api/jobs/{id}/completion-feedback.</summary>
public class CompletionFeedbackDto
{
    public int JobId { get; set; }
    public bool CanSubmit { get; set; }
    public string? InsuranceAnswer { get; set; }
    public DateTime? AnsweredAtUtc { get; set; }
}

public class CompletionFeedbackRequest
{
    /// <summary>"Yes", "No" or "DidNotAsk". Optional if a concern is given.</summary>
    public string? InsuranceAnswer { get; set; }
    public string? Concern { get; set; }
}

/// <summary>P14: a report as staff see it.</summary>
public class TradieReportDto
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string? JobTitle { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReviewedById { get; set; }

    /// <summary>The warning issued from this report, if any.</summary>
    public int? WarningId { get; set; }
}

/// <summary>P14: list rows that carry trust badges.</summary>
public interface ITradieLabels
{
    string TradieId { get; }
    bool NotYetChecked { set; }
    bool InsuranceSelfDeclared { set; }
}

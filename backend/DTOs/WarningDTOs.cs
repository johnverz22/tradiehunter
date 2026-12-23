namespace FixoApi.DTOs;

/// <summary>A warning as the warned tradie or staff see it. Carries nothing about the homeowner.</summary>
public class WarningDto
{
    public int Id { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime IssuedAtUtc { get; set; }
    public DateTime DisputeDeadlineUtc { get; set; }
    public bool CanDispute { get; set; }
    public int? ReportId { get; set; }
    public int? JobId { get; set; }
    public string? JobTitle { get; set; }
    public string? ReportText { get; set; }
    public string? DisputeText { get; set; }
    public DateTime? DisputedAtUtc { get; set; }

    /// <summary>Short-lived signed URLs for the dispute attachments.</summary>
    public List<string> AttachmentUrls { get; set; } = [];

    public string? Outcome { get; set; }
    public string? DecisionNote { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
}

public class DecideWarningRequest
{
    /// <summary>Upheld or Withdrawn.</summary>
    public string Outcome { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;
}

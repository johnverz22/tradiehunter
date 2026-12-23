using System.ComponentModel.DataAnnotations;
using FixoApi.Enums;

namespace FixoApi.Models;

/// <summary>P14 (SPECS §16): a staff warning the tradie can dispute once, before its deadline.</summary>
public class UserWarning
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public int? ReportId { get; set; }

    /// <summary>The Manual account flag this warning counted on, so a withdrawal lowers that one.</summary>
    public int? FlagId { get; set; }

    [MaxLength(2000)]
    public string Reason { get; set; } = string.Empty;

    public string? IssuedById { get; set; }
    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Fixed when issued; a later settings change does not move it.</summary>
    public DateTime DisputeDeadlineUtc { get; set; }

    [MaxLength(4000)]
    public string? DisputeText { get; set; }

    /// <summary>Private blob keys, one per line.</summary>
    public string? DisputeFileKeys { get; set; }

    public DateTime? DisputedAtUtc { get; set; }
    public WarningOutcome? Outcome { get; set; }
    public string? DecidedById { get; set; }
    public DateTime? DecidedAtUtc { get; set; }

    [MaxLength(2000)]
    public string? DecisionNote { get; set; }
}

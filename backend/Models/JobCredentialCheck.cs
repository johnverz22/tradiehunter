using System.ComponentModel.DataAnnotations;
using FixoApi.Enums;

namespace FixoApi.Models;

/// <summary>
/// P14 (SPECS §16): one per job. It belongs to <see cref="TradieId"/>: if the job is re-matched,
/// an answer about the earlier tradie does not count. <see cref="Result"/> is null while the row
/// only records that the homeowner was reminded.
/// </summary>
public class JobCredentialCheck
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string HomeownerId { get; set; } = string.Empty;
    public string TradieId { get; set; } = string.Empty;
    public CredentialCheckResult? Result { get; set; }
    public DateTime? CheckedAtUtc { get; set; }

    // What the homeowner was shown when they answered.
    public string? TradieName { get; set; }
    public string? LicenceBoard { get; set; }
    public string? LicenceClass { get; set; }
    public string? LicenceNumber { get; set; }
    public DateTime? LicenceExpiresUtc { get; set; }
    public bool LicenceSelfDeclared { get; set; }

    /// <summary>Why the homeowner rejected. Staff only; never sent to the tradie from here.</summary>
    [MaxLength(1000)]
    public string? Reason { get; set; }

    public DateTime? RemindedAtUtc { get; set; }

    // Completion feedback (Phase 4).
    public string? InsuranceAnswer { get; set; }
    public DateTime? AnsweredAtUtc { get; set; }
}

using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FixoApi.Models;

/// <summary>
/// P13 (SPECS §15, L4.1): what one completed Direct-mode job owes TradieHunter. Exactly one row per
/// job, written in the same transaction as the move to <c>Completed</c>. Waived (trial) jobs get a
/// zero entry so the ledger still counts every completed Direct job.
/// </summary>
public class FeeLedgerEntry
{
    [Key]
    public int Id { get; set; }

    public int JobId { get; set; }

    [ForeignKey(nameof(JobId))]
    public Job Job { get; set; } = null!;

    /// <summary>The tradie the fee is collected from.</summary>
    [Required]
    public string TradieId { get; set; } = string.Empty;

    /// <summary>Labour-only base the percentages were applied to.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal LabourBase { get; set; }

    /// <summary>The fee charged to the homeowner on top of the job price.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal HomeownerFee { get; set; }

    /// <summary>The fee the tradie owes.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TradieFee { get; set; }

    /// <summary>True when the trial switch waived the fee when the job was created.</summary>
    public bool Waived { get; set; }

    public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Set by the weekly statement job. Null while unassigned.</summary>
    public int? StatementId { get; set; }

    [ForeignKey(nameof(StatementId))]
    public FeeStatement? Statement { get; set; }
}

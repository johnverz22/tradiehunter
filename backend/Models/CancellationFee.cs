using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using FixoApi.Enums;

namespace FixoApi.Models;

/// <summary>
/// P4 (§5): A cancellation fee record created when a homeowner cancels a v2
/// job that is Booked or InProgress. Status tracks the homeowner's payment
/// of the fee; payouts to the tradie wait until payment is verified.
/// </summary>
public class CancellationFee
{
    [Key]
    public int Id { get; set; }

    public int JobId { get; set; }

    [ForeignKey(nameof(JobId))]
    public Job Job { get; set; } = null!;

    /// <summary>Amount owed by the homeowner. decimal(18,2).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Fee { get; set; }

    /// <summary>Tradie's share of the fee (TradieSharePercent × Fee). decimal(18,2).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TradieShare { get; set; }

    /// <summary>Platform's share (Fee – TradieShare). decimal(18,2).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal PlatformShare { get; set; }

    /// <summary>JSON-serialised IReadOnlyList of FeeBreakdownLine for the admin UI.</summary>
    [MaxLength(4000)]
    public string? BreakdownJson { get; set; }

    /// <summary>Snapshot of the CancellationPolicySettings at booking time (JSON).</summary>
    [MaxLength(4000)]
    public string PolicySnapshotJson { get; set; } = "{}";

    /// <summary>
    /// "Pending" = fee assessed, awaiting homeowner payment.
    /// "Paid"    = staff verified receipt.
    /// "Waived"  = staff explicitly waived after the fact.
    /// </summary>
    [MaxLength(20)]
    public string Status { get; set; } = CancellationFeeStatus.Pending;

    /// <summary>Reason if status = Waived. Required for the audit trail.</summary>
    [MaxLength(500)]
    public string? WaivedReason { get; set; }

    /// <summary>Who waived or marked paid, for the audit trail.</summary>
    [MaxLength(100)]
    public string? ActionedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>When the homeowner must have paid by (set to CreatedAtUtc + 7 days).</summary>
    public DateTime? DueAtUtc { get; set; }
}

/// <summary>Allowed values for CancellationFee.Status.</summary>
public static class CancellationFeeStatus
{
    public const string Pending = "Pending";
    public const string Paid    = "Paid";
    public const string Waived  = "Waived";
}

using FixoApi.Enums;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FixoApi.Models;

/// <summary>
/// P13 (SPECS §15, F5.1): one receipt a tradie uploads as proof of paying a fee statement. A
/// statement can have several (part payments). Staff verify the amount that actually arrived.
/// </summary>
public class FeeStatementReceipt
{
    [Key]
    public int Id { get; set; }

    public int StatementId { get; set; }

    [ForeignKey(nameof(StatementId))]
    public FeeStatement Statement { get; set; } = null!;

    /// <summary>The tradie who uploaded it.</summary>
    [Required]
    public string TradieId { get; set; } = string.Empty;

    /// <summary>What the tradie says they sent.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal DeclaredAmount { get; set; }

    /// <summary>Blob key in the private payments container.</summary>
    [MaxLength(300)]
    public string ReceiptFileKey { get; set; } = string.Empty;

    /// <summary>SHA-256 of the receipt bytes; unique across every receipt table that stores one.</summary>
    [MaxLength(64)]
    public string ReceiptHash { get; set; } = string.Empty;

    public FeeReceiptStatus Status { get; set; } = FeeReceiptStatus.Submitted;

    /// <summary>What staff confirmed arrived. Null until verified.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? VerifiedAmount { get; set; }

    [MaxLength(500)]
    public string? RejectReason { get; set; }

    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ReviewedAtUtc { get; set; }

    /// <summary>The staff member who verified or rejected it.</summary>
    public string? ReviewedByUserId { get; set; }
}

using FixoApi.Enums;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FixoApi.Models;

/// <summary>
/// P13 (SPECS §15, R3.1): one receipt a homeowner uploads for a Direct-mode job. Unlike
/// <see cref="Payment"/> there can be several per job (part payments) and the assigned
/// tradie, not staff, confirms or rejects each one.
/// </summary>
public class DirectPaymentReceipt
{
    [Key]
    public int Id { get; set; }

    public int JobId { get; set; }

    [ForeignKey(nameof(JobId))]
    public Job Job { get; set; } = null!;

    /// <summary>The homeowner who submitted it.</summary>
    [Required]
    public string HomeownerId { get; set; } = string.Empty;

    /// <summary>The amount the homeowner says they sent with this receipt.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    /// <summary>Blob key in the private payments container.</summary>
    [MaxLength(300)]
    public string ReceiptFileKey { get; set; } = string.Empty;

    /// <summary>SHA-256 of the receipt bytes; unique across every receipt table that stores one.</summary>
    [MaxLength(64)]
    public string ReceiptHash { get; set; } = string.Empty;

    public DirectReceiptStatus Status { get; set; } = DirectReceiptStatus.Submitted;

    [MaxLength(500)]
    public string? RejectReason { get; set; }

    /// <summary>True when <c>DirectReceiptAutoConfirmJob</c> confirmed it after the tradie stayed silent.</summary>
    public bool AutoConfirmed { get; set; }

    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ReviewedAtUtc { get; set; }

    /// <summary>The tradie who confirmed or rejected. Null while Submitted and for auto-confirmed receipts.</summary>
    public string? ReviewedByTradieId { get; set; }
}

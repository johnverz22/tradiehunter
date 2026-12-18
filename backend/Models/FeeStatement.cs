using FixoApi.Enums;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FixoApi.Models;

/// <summary>
/// P13 (SPECS §15, F5.1): one weekly bill to a tradie for the platform fees on the Direct-mode jobs
/// they completed in the period. Created by <c>FeeStatementJob</c>; at most one per tradie per
/// period end. What is owed is <c>TotalDue − CreditApplied</c>.
/// </summary>
public class FeeStatement
{
    [Key]
    public int Id { get; set; }

    [Required]
    public string TradieId { get; set; } = string.Empty;

    public DateTime PeriodStartUtc { get; set; }

    /// <summary>Exclusive: ledger entries completed before this moment are on the statement.</summary>
    public DateTime PeriodEndUtc { get; set; }

    /// <summary>Sum of homeowner and tradie fees on the assigned ledger entries.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalDue { get; set; }

    /// <summary>Credit from earlier over-payments used against this statement.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal CreditApplied { get; set; }

    /// <summary>Sum of the amounts staff verified as received, over every verified receipt.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal AmountVerified { get; set; }

    public DateTime DueAtUtc { get; set; }

    public FeeStatementStatus Status { get; set; } = FeeStatementStatus.Issued;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? SettledAtUtc { get; set; }

    /// <summary>When the "due in 24 hours" reminder went out.</summary>
    public DateTime? DueSoonRemindedAtUtc { get; set; }

    /// <summary>The latest overdue reminder. Null until the first one, which announces the freeze.</summary>
    public DateTime? OverdueRemindedAtUtc { get; set; }

    public ICollection<FeeLedgerEntry> Entries { get; set; } = new List<FeeLedgerEntry>();

    public ICollection<FeeStatementReceipt> Receipts { get; set; } = new List<FeeStatementReceipt>();
}

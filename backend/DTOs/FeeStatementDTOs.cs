using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace FixoApi.DTOs;

/// <summary>P13 (F5.3/F5.4): one weekly fee statement in a list. Tradie fields are set for staff only.</summary>
public class FeeStatementSummaryDto
{
    public int Id { get; set; }
    public string Currency { get; set; } = "NZD";
    public DateTime PeriodStartUtc { get; set; }
    public DateTime PeriodEndUtc { get; set; }
    public DateTime DueAtUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public int JobCount { get; set; }
    public decimal TotalDue { get; set; }
    public decimal CreditApplied { get; set; }
    /// <summary>TotalDue less CreditApplied: what has to be paid.</summary>
    public decimal NetDue { get; set; }
    public decimal AmountVerified { get; set; }
    /// <summary>NetDue less AmountVerified, never negative.</summary>
    public decimal Balance { get; set; }
    /// <summary>Receipts uploaded and still waiting for staff.</summary>
    public int PendingReceiptCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SettledAtUtc { get; set; }

    // Staff list only.
    public string? TradieId { get; set; }
    public string? TradieName { get; set; }
}

/// <summary>Where a tradie sends their fees. Shown only when staff have filled the details in.</summary>
public class FeeAccountDto
{
    public string AccountName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
}

/// <summary>GET /api/tradie/fees: what has accrued, the statements, and the freeze state.</summary>
public class TradieFeesDto
{
    public string Currency { get; set; } = "NZD";
    /// <summary>Fees on completed Direct jobs that are not on a statement yet (the next one).</summary>
    public decimal AccruedAmount { get; set; }
    public int AccruedJobCount { get; set; }
    /// <summary>Over-payment credit that will be taken off the next statement.</summary>
    public decimal CreditAvailable { get; set; }
    /// <summary>True while any statement is Overdue (SPECS P13-D7).</summary>
    public bool Frozen { get; set; }
    public int OverdueStatementCount { get; set; }
    /// <summary>True when no fee account is configured: show a "contact support" state, never a placeholder.</summary>
    public bool ContactSupport { get; set; }
    public FeeAccountDto? FeeAccount { get; set; }
    public List<FeeStatementSummaryDto> Statements { get; set; } = new();
}

public class FeeStatementEntryDto
{
    public int JobId { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public DateTime CompletedAtUtc { get; set; }
    public decimal LabourBase { get; set; }
    public decimal HomeownerFee { get; set; }
    public decimal TradieFee { get; set; }
    public decimal PlatformOwed { get; set; }
}

/// <summary>One fee receipt. The image is a short-lived SAS URL.</summary>
public class FeeStatementReceiptDto
{
    public int Id { get; set; }
    public decimal DeclaredAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    /// <summary>What staff confirmed arrived. Null until verified.</summary>
    public decimal? VerifiedAmount { get; set; }
    public string? RejectReason { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReceiptUrl { get; set; }
}

/// <summary>How to pay one statement: the account plus the reference to quote.</summary>
public class FeePayToDto
{
    public string AccountName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
}

/// <summary>GET /api/tradie/fees/statements/{id} and the staff detail.</summary>
public class FeeStatementDetailDto : FeeStatementSummaryDto
{
    public bool CanSubmitReceipt { get; set; }
    /// <summary>Null when no fee account is configured; see <see cref="ContactSupport"/>.</summary>
    public FeePayToDto? PayTo { get; set; }
    public bool ContactSupport { get; set; }
    public List<FeeStatementEntryDto> Entries { get; set; } = new();
    public List<FeeStatementReceiptDto> Receipts { get; set; } = new();
}

public class VerifyFeeReceiptRequest
{
    /// <summary>The amount that actually arrived in the account, which may differ from what the tradie declared.</summary>
    [Range(0.01, 1_000_000)]
    public decimal AmountReceived { get; set; }
}

public class RejectFeeReceiptRequest
{
    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>W7.2: one fee ledger row for staff.</summary>
public class FeeLedgerRowDto
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public string TradieId { get; set; } = string.Empty;
    public string? TradieName { get; set; }
    public DateTime CompletedAtUtc { get; set; }
    public decimal LabourBase { get; set; }
    public decimal HomeownerFee { get; set; }
    public decimal TradieFee { get; set; }
    /// <summary>What the entry adds to a statement: zero when waived.</summary>
    public decimal PlatformOwed { get; set; }
    public bool Waived { get; set; }
    public int? StatementId { get; set; }
}

/// <summary>Totals over every row the filter matches, not only the page.</summary>
public class FeeLedgerTotalsDto
{
    public int EntryCount { get; set; }
    public int WaivedCount { get; set; }
    public decimal LabourBase { get; set; }
    public decimal PlatformOwed { get; set; }
}

/// <summary>GET /api/admin/fee-ledger.</summary>
public class FeeLedgerPageDto
{
    public string Currency { get; set; } = "NZD";
    public List<FeeLedgerRowDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public FeeLedgerTotalsDto Totals { get; set; } = new();
}

/// <summary>Counts that decide which admin menu entries to show for the active payment mode.</summary>
public class AdminOpenItemsDto
{
    public int PendingPayments { get; set; }
    public int PendingRefunds { get; set; }
    public int PendingPayouts { get; set; }
    public int PendingFeeReceipts { get; set; }
    public int OverdueFeeStatements { get; set; }

    /// <summary>P14: credentials waiting for staff. Keeps the review queues visible while the check is off.</summary>
    public int PendingCredentials { get; set; }
}

using System;
using System.Collections.Generic;

namespace FixoApi.DTOs;

/// <summary>P13 (R3.5): one receipt as either party sees it. The image is a short-lived SAS URL.</summary>
public class DirectReceiptDto
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? RejectReason { get; set; }
    public bool AutoConfirmed { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    /// <summary>
    /// When a Submitted receipt will be auto-confirmed. Null once reviewed, and when it is over the
    /// auto-confirm cap.
    /// </summary>
    public DateTime? AutoConfirmAtUtc { get; set; }
    public string? ReceiptUrl { get; set; }
}

/// <summary>The tradie's pay-to details. Returned to the job's homeowner only, and only while money is owed.</summary>
public class DirectPayToDto
{
    public string AccountName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    /// <summary>What the homeowner should quote on the transfer, so the tradie can match the bank line.</summary>
    public string Reference { get; set; } = string.Empty;
}

/// <summary>P13 (R3.5): GET /api/jobs/{id}/direct-payment.</summary>
public class DirectPaymentSummaryDto
{
    public int JobId { get; set; }
    public string JobStatus { get; set; } = string.Empty;
    public string Currency { get; set; } = "NZD";
    public decimal AmountDue { get; set; }
    public decimal FinalAmount { get; set; }
    public decimal HomeownerFee { get; set; }
    public bool FeeWaived { get; set; }
    public decimal ConfirmedTotal { get; set; }
    public decimal SubmittedTotal { get; set; }
    /// <summary>AmountDue minus Confirmed and Submitted receipts: the most a new receipt may declare.</summary>
    public decimal RemainingToSubmit { get; set; }
    public int RejectionCount { get; set; }
    public bool CanSubmitReceipt { get; set; }
    public bool CanEscalate { get; set; }
    /// <summary>True after two rejections: the app should put "Escalate to staff" up front.</summary>
    public bool SuggestEscalation { get; set; }
    public bool DisputeOpen { get; set; }
    /// <summary>The transfer reference for this job, for both parties to match against the bank line.</summary>
    public string Reference { get; set; } = string.Empty;
    public DirectPayToDto? PayTo { get; set; }
    public List<DirectReceiptDto> Receipts { get; set; } = new();
}

public class RejectDirectReceiptRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

public class EscalateDirectPaymentRequest
{
    [System.ComponentModel.DataAnnotations.MaxLength(1500)]
    public string? Note { get; set; }
}

namespace FixoApi.Enums;

/// <summary>P13 (SPECS §15): lifecycle of one Direct-mode payment receipt. Stored as a string.</summary>
public enum DirectReceiptStatus
{
    /// <summary>Uploaded by the homeowner, waiting for the tradie (or auto-confirm).</summary>
    Submitted,

    /// <summary>The tradie (or the system, see <see cref="Models.DirectPaymentReceipt.AutoConfirmed"/>) confirmed the money arrived.</summary>
    Confirmed,

    /// <summary>The tradie refused the receipt; the homeowner may resubmit.</summary>
    Rejected,
}

namespace FixoApi.Enums;

/// <summary>P13 (SPECS §15, F5.5): where a weekly fee statement stands. Stored as a string.</summary>
public enum FeeStatementStatus
{
    /// <summary>Sent to the tradie; nothing waiting for staff and not yet past due.</summary>
    Issued,

    /// <summary>The tradie uploaded at least one receipt that staff have not looked at yet.</summary>
    Submitted,

    /// <summary>Verified payments cover what was owed. Terminal.</summary>
    Settled,

    /// <summary>Past <c>DueAtUtc</c> with a balance left. The tradie is frozen (Phase 6) until it clears.</summary>
    Overdue,
}

/// <summary>P13 (SPECS §15): staff's decision on one fee-statement receipt. Stored as a string.</summary>
public enum FeeReceiptStatus
{
    /// <summary>Uploaded by the tradie, waiting for staff.</summary>
    Submitted,

    /// <summary>Staff confirmed the money arrived and recorded the amount actually received.</summary>
    Verified,

    /// <summary>Staff refused the receipt with a reason; the tradie may upload another.</summary>
    Rejected,
}

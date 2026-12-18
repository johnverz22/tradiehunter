namespace FixoApi.Enums;

/// <summary>P13: what staff decided about the money when resolving a dispute on a Direct job that is waiting for payment.</summary>
public enum DirectDisputeDecision
{
    /// <summary>The tradie was paid: the job completes and the platform fee is charged.</summary>
    Paid,

    /// <summary>Not paid, or not proven: pending receipts are rejected and payment is due again.</summary>
    NotPaid,

    /// <summary>The job is closed unpaid: cancelled, with no fee.</summary>
    CloseUnpaid,
}

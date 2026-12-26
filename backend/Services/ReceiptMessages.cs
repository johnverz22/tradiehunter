namespace FixoApi.Services;

public static class ReceiptMessages
{
    /// <summary>
    /// BE-21: one answer for every duplicate, so an upload does not reveal whether the image was
    /// seen before on this job, another job or a fee statement.
    /// </summary>
    public const string Duplicate =
        "This receipt can't be accepted. Upload the original bank receipt for this payment.";
}

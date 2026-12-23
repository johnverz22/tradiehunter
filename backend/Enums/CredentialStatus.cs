namespace FixoApi.Enums;

public enum CredentialStatus
{
    Pending,
    Approved,
    Rejected,
    /// <summary>P14: stated by the tradie and not yet checked by staff. Counts like Approved.</summary>
    Declared
}

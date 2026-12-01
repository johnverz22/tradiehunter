namespace FixoApi.Enums;

public enum CredentialType
{
    License,
    /// <summary>Photo ID plus proof of address; decides whether a tradie is verified (13b D3).</summary>
    Identity,
    Insurance,
    Certification,
    Other
}

namespace FixoApi.Enums;

/// <summary>P14: who decided a tradie's identity verification.</summary>
public enum VerificationSource
{
    /// <summary>Staff decided, either way. The automatic approval never overrides this.</summary>
    Staff,
    /// <summary>Approved automatically while staff verification was off.</summary>
    Auto
}

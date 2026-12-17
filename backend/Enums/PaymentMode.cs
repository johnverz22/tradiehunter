namespace FixoApi.Enums;

/// <summary>
/// P13: how a job's money moves. <c>Platform</c> = receipt + staff verify (SPECS §4-§6),
/// <c>Direct</c> = homeowner pays the tradie, platform collects a fee (SPECS §15).
/// Stored as a string.
/// </summary>
public enum PaymentMode
{
    Platform = 0,
    Direct = 1,
}

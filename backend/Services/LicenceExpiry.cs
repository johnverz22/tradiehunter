namespace FixoApi.Services;

/// <summary>
/// 13b A6 — when a licence reminder is due. Stages only move forward, so a job that missed a few
/// days sends the one message that is now right instead of replaying the earlier ones.
/// </summary>
public static class LicenceExpiry
{
    public const int FirstReminderDays = 30;
    public const int SecondReminderDays = 7;

    /// <summary>An expiry notice is only sent if the licence lapsed within this many days.</summary>
    public const int ExpiredGraceDays = 7;

    public const int StageNone = 0;
    public const int StageThirtyDay = 1;
    public const int StageSevenDay = 2;
    public const int StageExpired = 3;

    public static int StageFor(DateTime expiresUtc, DateTime nowUtc)
    {
        if (expiresUtc <= nowUtc) return StageExpired;
        var left = expiresUtc - nowUtc;
        if (left <= TimeSpan.FromDays(SecondReminderDays)) return StageSevenDay;
        if (left <= TimeSpan.FromDays(FirstReminderDays)) return StageThirtyDay;
        return StageNone;
    }

    /// <summary>The licence is valid through its expiry day, so the last valid day is one second before the stored instant.</summary>
    public static DateTime LastValidDay(DateTime expiresUtc) => expiresUtc.AddSeconds(-1).Date;
}

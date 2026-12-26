using System.Threading.RateLimiting;

namespace FixoApi.Services;

/// <summary>
/// BE-17: per-user limit on chat messages. The HTTP rate limiter does not see hub invocations.
/// Counts are in memory, per instance.
/// </summary>
public sealed class ChatRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public ChatRateLimiter(IConfiguration config)
    {
        var permits = Math.Max(1, config.GetValue("RateLimits:ChatMessagesPerMinute", 30));
        _limiter = PartitionedRateLimiter.Create<string, string>(userId =>
            RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
    }

    public bool TryAcquire(string userId)
    {
        using var lease = _limiter.AttemptAcquire(userId);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

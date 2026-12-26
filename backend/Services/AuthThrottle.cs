using System.Threading.RateLimiting;

namespace FixoApi.Services;

/// <summary>
/// Per-email limit on the anonymous auth endpoints (BE-07), on top of the per-IP policy.
/// It counts unknown addresses too, so a 429 says nothing about whether an account exists.
/// In memory: each API instance counts on its own.
/// </summary>
public sealed class AuthThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public AuthThrottle(IConfiguration config)
    {
        var permits = Math.Max(1, config.GetValue("RateLimits:PerEmailPer15Minutes", 10));
        _limiter = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
            }));
    }

    public bool TryAcquire(string action, string email)
    {
        using var lease = _limiter.AttemptAcquire($"{action}:{email.Trim().ToUpperInvariant()}");
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

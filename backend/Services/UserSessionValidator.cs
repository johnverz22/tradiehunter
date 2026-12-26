using System.Collections.Concurrent;
using System.Security.Claims;
using FixoApi.Data;
using FixoApi.Enums;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FixoApi.Services;

/// <summary>
/// Tracks active SignalR connections per user so deactivation can abort
/// already-open hub connections immediately (BE-04).
/// </summary>
public sealed class HubConnectionRegistry
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, HubCallerContext>> _byUser = new();

    public void Register(string? userId, HubCallerContext context)
    {
        if (string.IsNullOrEmpty(userId)) return;
        var conns = _byUser.GetOrAdd(userId, _ => new ConcurrentDictionary<string, HubCallerContext>());
        conns[context.ConnectionId] = context;
    }

    public void Unregister(string? userId, string connectionId)
    {
        if (string.IsNullOrEmpty(userId)) return;
        if (_byUser.TryGetValue(userId, out var conns))
        {
            conns.TryRemove(connectionId, out _);
            if (conns.IsEmpty)
                _byUser.TryRemove(userId, out _);
        }
    }

    public IReadOnlyCollection<string> ConnectionIds(string userId) =>
        _byUser.TryGetValue(userId, out var conns) ? conns.Keys.ToArray() : [];

    public void AbortUser(string userId)
    {
        if (!_byUser.TryRemove(userId, out var conns)) return;
        foreach (var ctx in conns.Values)
        {
            try { ctx.Abort(); }
            catch { /* best-effort */ }
        }
    }
}

/// <summary>
/// Re-validates IsActive, lockout, and role on authenticated requests (BE-04)
/// with a short in-memory cache that is invalidated on user status changes.
/// </summary>
public sealed class UserSessionValidator
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _cache;

    public UserSessionValidator(IServiceScopeFactory scopeFactory, IMemoryCache cache)
    {
        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    public async Task<bool> IsSessionValidAsync(ClaimsPrincipal? principal, CancellationToken ct = default)
    {
        var userId = principal?.FindFirstValue("sub")
                  ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var claimRole = principal?.FindFirstValue("role")
                     ?? principal?.FindFirstValue(ClaimTypes.Role);

        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(claimRole))
            return false;

        var cacheKey = CacheKey(userId);
        if (!_cache.TryGetValue<UserSessionState>(cacheKey, out var state))
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FixoDbContext>();
            state = await db.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new UserSessionState(u.IsActive, u.LockoutEnd, u.Role))
                .FirstOrDefaultAsync(ct);

            if (state is not null)
                _cache.Set(cacheKey, state, CacheTtl);
        }

        if (state is null || !state.IsActive)
            return false;

        if (state.LockoutEnd is { } lockoutEnd && lockoutEnd > DateTimeOffset.UtcNow)
            return false;

        return string.Equals(claimRole, state.Role.ToString(), StringComparison.Ordinal);
    }

    public void Invalidate(string userId) => _cache.Remove(CacheKey(userId));

    private static string CacheKey(string userId) => $"session-state:{userId}";

    private sealed record UserSessionState(bool IsActive, DateTimeOffset? LockoutEnd, UserRole Role);
}

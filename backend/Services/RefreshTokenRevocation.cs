using FixoApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>Ends every live refresh token of a user (BE-13).</summary>
public static class RefreshTokenRevocation
{
    private const int MaxAttempts = 3;

    /// <summary>
    /// Saves the context, so call it only when no other change is pending. A token rotated while
    /// this runs raises a concurrency conflict; the list is then read again.
    /// </summary>
    public static async Task RevokeAllAsync(FixoDbContext db, string userId, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var live = await db.RefreshTokens
                .Where(t => t.UserId == userId && t.ConsumedAtUtc == null)
                .ToListAsync(ct);
            if (live.Count == 0) return;

            var now = DateTime.UtcNow;
            foreach (var token in live) token.ConsumedAtUtc = now;

            try
            {
                await db.SaveChangesAsync(ct);
                // Loop once more: a concurrent rotation may have added a new token.
                if (attempt >= MaxAttempts) return;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < MaxAttempts)
            {
                foreach (var entry in ex.Entries) entry.State = EntityState.Detached;
            }
        }
    }
}

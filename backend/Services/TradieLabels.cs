using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>P14 (M7.2): how a badge was checked. It follows the item, not the current setting.</summary>
public static class TradieLabels
{
    public static async Task ApplyAsync<T>(FixoDbContext db, IReadOnlyCollection<T> rows, CancellationToken ct = default)
        where T : ITradieLabels
    {
        if (rows.Count == 0) return;
        var ids = rows.Select(r => r.TradieId).Distinct().ToList();
        var profiles = await db.TradieProfiles.AsNoTracking()
            .Where(p => ids.Contains(p.UserId))
            .Select(p => new
            {
                p.UserId,
                Auto = p.VerificationSource == VerificationSource.Auto,
                Declared = db.TradieCredentials.Any(c => c.TradieProfileId == p.Id && c.Type == CredentialType.Insurance && c.Status == CredentialStatus.Declared),
                Approved = db.TradieCredentials.Any(c => c.TradieProfileId == p.Id && c.Type == CredentialType.Insurance && c.Status == CredentialStatus.Approved),
            })
            .ToDictionaryAsync(p => p.UserId, ct);
        foreach (var row in rows)
        {
            if (!profiles.TryGetValue(row.TradieId, out var p)) continue;
            row.NotYetChecked = p.Auto;
            row.InsuranceSelfDeclared = p.Declared && !p.Approved;
        }
    }
}

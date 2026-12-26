using FixoApi.Data;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// BE-18: encrypts the bank account numbers stored before encryption existed. Runs once; a failure
/// is logged, does not stop the API and is retried on the next start.
/// </summary>
public class BankAccountEncryptionStartup : IHostedService
{
    public const string DoneKey = "Security.BankAccountsEncrypted";

    private readonly IServiceProvider _services;
    private readonly ILogger<BankAccountEncryptionStartup> _logger;

    public BankAccountEncryptionStartup(IServiceProvider services, ILogger<BankAccountEncryptionStartup> logger)
    {
        _services = services;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FixoDbContext>();
            var rows = await BackfillAsync(db, cancellationToken);
            if (rows > 0)
                _logger.LogInformation("Encrypted the bank account number on {Rows} row(s).", rows);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bank account encryption backfill failed. Check that migrations are applied.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static async Task<int> BackfillAsync(FixoDbContext db, CancellationToken ct = default)
    {
        if (await db.PlatformSettings.AnyAsync(s => s.Key == DoneKey, ct)) return 0;

        var rows = 0;
        // Marking the property modified rewrites it through the converter. Empty values are skipped,
        // which also leaves alone anything that could not be decrypted.
        foreach (var p in await db.TradieProfiles.Where(p => p.BankAccountNumber != null).ToListAsync(ct))
        {
            if (string.IsNullOrWhiteSpace(p.BankAccountNumber)) continue;
            db.Entry(p).Property(x => x.BankAccountNumber).IsModified = true;
            rows++;
        }
        foreach (var p in await db.TradiePayouts.Where(p => p.BankAccountNumber != null).ToListAsync(ct))
        {
            if (string.IsNullOrWhiteSpace(p.BankAccountNumber)) continue;
            db.Entry(p).Property(x => x.BankAccountNumber).IsModified = true;
            rows++;
        }

        db.PlatformSettings.Add(new PlatformSetting { Key = DoneKey, Value = "true", UpdatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        return rows;
    }
}

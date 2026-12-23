using FixoApi.Data;

namespace FixoApi.Services;

/// <summary>
/// P14 (E2.4): the setting starts off and is never "switched" on first deploy, so the backfill
/// also runs at startup. A failure is logged and does not stop the API.
/// </summary>
public class DeclaredVerificationStartup : IHostedService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<DeclaredVerificationStartup> _logger;

    public DeclaredVerificationStartup(IServiceProvider services, ILogger<DeclaredVerificationStartup> logger)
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
            var (profiles, credentials) = await DeclaredVerification.BackfillAsync(db, cancellationToken);
            if (profiles + credentials > 0)
                _logger.LogInformation(
                    "Verification backfill approved {Profiles} tradie(s) and declared {Credentials} credential(s).",
                    profiles, credentials);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Verification backfill failed. Check that migrations are applied.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

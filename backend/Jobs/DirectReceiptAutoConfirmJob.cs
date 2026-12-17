using FixoApi.Services;
using Hangfire;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Jobs;

/// <summary>
/// P13 (R3.7): confirms Direct-mode receipts the tradie has not acted on within
/// <c>Fees.AutoConfirmHours</c>. A homeowner who paid should not be stuck because a tradie went quiet.
/// Receipts on a job with an open dispute are left alone. The work (and each receipt's own error
/// handling) lives in <see cref="IDirectPaymentService.AutoConfirmDueAsync"/>.
/// </summary>
public class DirectReceiptAutoConfirmJob
{
    private readonly IDirectPaymentService _direct;
    private readonly ILogger<DirectReceiptAutoConfirmJob> _logger;

    public DirectReceiptAutoConfirmJob(IDirectPaymentService direct, ILogger<DirectReceiptAutoConfirmJob> logger)
    {
        _direct = direct;
        _logger = logger;
    }

    // A re-run is safe (a confirmed receipt is skipped), but side effects should fire once, so no retries.
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync()
    {
        var confirmed = await _direct.AutoConfirmDueAsync(CancellationToken.None);
        if (confirmed > 0)
            _logger.LogInformation("DirectReceiptAutoConfirmJob: auto-confirmed {Count} receipt(s).", confirmed);
    }
}

using FixoApi.Services;
using Hangfire;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Jobs;

/// <summary>
/// P13 (F5.2): runs daily at 02:00 UTC. On the configured <c>Fees.PeriodDay</c> it issues one statement
/// per tradie with unassigned fees; every day it moves unpaid statements past their due date to
/// <c>Overdue</c>. Running daily rather than weekly means a change to <c>Fees.PeriodDay</c> takes effect
/// without touching the schedule, and the work is idempotent, so a rerun or a missed day does no harm.
/// The work lives in <see cref="IFeeStatementService"/>.
/// </summary>
public class FeeStatementJob
{
    private readonly IFeeStatementService _statements;
    private readonly ILogger<FeeStatementJob> _logger;

    public FeeStatementJob(IFeeStatementService statements, ILogger<FeeStatementJob> logger)
    {
        _statements = statements;
        _logger = logger;
    }

    // A rerun is safe, but notifications should fire once, so no automatic retries.
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync()
    {
        var now = DateTime.UtcNow;
        var issued = await _statements.CloseDuePeriodAsync(now, CancellationToken.None);
        var overdue = await _statements.MarkOverdueAsync(now, CancellationToken.None);
        if (issued > 0 || overdue > 0)
            _logger.LogInformation("FeeStatementJob: issued {Issued} statement(s), {Overdue} became overdue.", issued, overdue);
    }
}

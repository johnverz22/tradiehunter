using FixoApi.Services;
using Hangfire;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Jobs;

/// <summary>
/// P13 (Z6.1): runs hourly. Moves statements past their due date to <c>Overdue</c>, then sends the
/// reminders and freeze notices that are due. The freeze itself does not depend on this job:
/// <see cref="TradieEligibility"/> works it out from the due date and balance.
/// </summary>
public class FeeReminderJob
{
    private readonly IFeeStatementService _statements;

    public FeeReminderJob(IFeeStatementService statements) => _statements = statements;

    // The next hourly run retries; an automatic retry could repeat notices.
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync()
    {
        var now = DateTime.UtcNow;
        await _statements.MarkOverdueAsync(now, CancellationToken.None);
        await _statements.SendRemindersAsync(now, CancellationToken.None);
    }
}

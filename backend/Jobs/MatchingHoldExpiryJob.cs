using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FixoApi.Jobs;

/// <summary>
/// 13b R3: ends the hold on a job that quick match could not fill. Scheduled when matching runs out of
/// eligible tradies; if the job is still unmatched when the hold has run, it is cancelled with
/// <c>no_tradie_found</c>, exactly as it used to be straight away. Safe to run more than once, and a
/// no-op for a job that was matched, cancelled, got a new offer or whose hold was cleared.
/// </summary>
public class MatchingHoldExpiryJob
{
    internal const string SystemUserId = "system";

    private readonly FixoDbContext _context;
    private readonly IJobStatusService _jobStatusService;
    private readonly ILogger<MatchingHoldExpiryJob> _logger;
    private readonly int _holdHours;

    public MatchingHoldExpiryJob(
        FixoDbContext context,
        IJobStatusService jobStatusService,
        IConfiguration config,
        ILogger<MatchingHoldExpiryJob> logger)
    {
        _context = context;
        _jobStatusService = jobStatusService;
        _logger = logger;
        _holdHours = Math.Max(1, config.GetValue<int>("Matching:ExhaustedHoldHours", 24));
    }

    [AutomaticRetry(Attempts = 3, OnlyOn = new[] { typeof(DbUpdateConcurrencyException) })]
    public async Task ExecuteAsync(int jobId)
    {
        var job = await _context.Jobs.Include(j => j.Offers).FirstOrDefaultAsync(j => j.Id == jobId);
        if (job == null || job.Status != JobStatus.Requested || job.MatchingExhaustedAtUtc == null)
            return;

        // An earlier schedule can fire after a retry restarted the hold; wait for the newer one.
        if (DateTime.UtcNow < job.MatchingExhaustedAtUtc.Value.AddHours(_holdHours).AddMinutes(-1))
            return;

        if (job.Offers.Any(o => o.Response == OfferResponse.Pending))
            return;

        _logger.LogInformation("MatchingHoldExpiryJob: job {JobId} still unmatched after the hold — cancelling.", jobId);
        await _jobStatusService.TransitionAsync(
            jobId, JobStatus.Cancelled, SystemUserId, UserRole.Staff,
            ReasonCode.no_tradie_found,
            "No tradie became available while the job was held open.");
    }
}

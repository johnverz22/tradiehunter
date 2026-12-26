using FixoApi.Data;
using FixoApi.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// WEB-10: takes a tradie's open connections out of a job's SignalR group once they no longer
/// have a claim on the job. Call it after the closing events have been sent.
/// </summary>
public sealed class JobGroupPruner(
    FixoDbContext context,
    IHubContext<JobHub> jobHub,
    HubConnectionRegistry registry,
    ILogger<JobGroupPruner> logger)
{
    /// <param name="alsoCheck">Former matched tradies, who may have neither an offer nor a quote.</param>
    public async Task PruneAsync(int jobId, params string?[] alsoCheck)
    {
        try
        {
            var candidates = await context.JobOffers.AsNoTracking()
                .Where(o => o.JobId == jobId)
                .Select(o => o.TradieId)
                .ToListAsync();
            candidates.AddRange(await context.Quotes.AsNoTracking()
                .Where(q => q.JobId == jobId)
                .Select(q => q.TradieId)
                .ToListAsync());
            candidates.AddRange(alsoCheck.OfType<string>());

            foreach (var tradieId in candidates.Distinct())
            {
                var connections = registry.ConnectionIds(tradieId);
                if (connections.Count == 0) continue;
                if (await JobHub.CanJoinAsync(context, jobId, tradieId, isStaff: false)) continue;

                foreach (var connectionId in connections)
                    await jobHub.Groups.RemoveFromGroupAsync(connectionId, JobHub.GroupName(jobId));
            }
        }
        catch (Exception ex)
        {
            // Never fail the offer or status change that triggered this.
            logger.LogWarning(ex, "Could not prune the SignalR group for job {JobId}.", jobId);
        }
    }
}

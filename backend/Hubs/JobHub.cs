using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Hubs;

/// <summary>
/// SignalR hub for real-time job events (M2-05).
/// Registered at /hubs/jobs.
///
/// Server → Client methods:
///   • NewJobMatch(NewJobMatchPayload)       — pushed to matched tradies
///   • JobStatusChanged(JobStatusChangedPayload) — every status transition
///   • OfferLifecycleEvent(OfferLifecyclePayload) — sequential offer events
///     (OfferCreated | OfferExpired | OfferAccepted | OfferDeclined)
///   • UserProfileChanged(string userId) — a tradie's profile/presence changed;
///     pushed to the staff group so admin views can refresh
///
/// Client → Server methods:
///   • JoinJobGroup(jobId) — client subscribes to a specific job's updates
///     (authorised: homeowner, matched tradie, tradie with a live offer, staff)
///   • LeaveJobGroup(jobId)
///
/// Staff connections are added to <see cref="StaffGroup"/> automatically.
/// Both schemes are accepted: mobile sends the JWT as `access_token`, the
/// admin web app authenticates with the AdminCookie session cookie.
/// </summary>
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme + ",AdminCookie")]
public class JobHub : Hub
{
    /// <summary>SignalR group all staff connections join on connect.</summary>
    public const string StaffGroup = "staff";

    /// <summary>Name of the server → staff client method for profile/presence changes.</summary>
    public const string UserProfileChangedEvent = "UserProfileChanged";

    private readonly FixoDbContext _context;
    private readonly ILogger<JobHub> _logger;
    private readonly ITradiePresenceService? _presence;
    private readonly HubConnectionRegistry? _hubRegistry;

    public JobHub(
        FixoDbContext context,
        ILogger<JobHub> logger,
        ITradiePresenceService? presence = null,
        HubConnectionRegistry? hubRegistry = null)
    {
        _context = context;
        _logger = logger;
        _presence = presence;
        _hubRegistry = hubRegistry;
    }

    /// <summary>
    /// Called by clients to subscribe to updates for a specific job.
    /// Group name: "job-{jobId}". Only the job's homeowner, its matched
    /// tradie, a tradie holding a live offer on it, or staff may join; anyone else
    /// gets a <see cref="HubException"/> (same rule shape as ChatHub.JoinJob).
    /// </summary>
    public async Task JoinJobGroup(string jobId)
    {
        var userId = Context.UserIdentifier;
        var isStaff = Context.User?.IsInRole(nameof(UserRole.Staff)) == true
            || Context.User?.IsInRole(nameof(UserRole.Superadmin)) == true;

        if (userId == null
            || !int.TryParse(jobId, out var id)
            || !await CanJoinAsync(_context, id, userId, isStaff))
        {
            _logger.LogWarning("Unauthorised JoinJobGroup attempt: user={User} job={Job}",
                userId, jobId);
            throw new HubException("Not authorized to join this job.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(jobId));
        _logger.LogInformation("User {User} joined job group {Group}",
            userId, GroupName(jobId));
    }

    /// <summary>
    /// Group-membership rule for <see cref="JoinJobGroup"/>: homeowner, matched
    /// tradie, a tradie whose offer is pending or whose quote is awaiting an answer, or staff.
    /// </summary>
    public static async Task<bool> CanJoinAsync(
        FixoDbContext context, int jobId, string userId, bool isStaff)
    {
        var job = await context.Jobs
            .AsNoTracking()
            .Where(j => j.Id == jobId)
            .Select(j => new { j.HomeownerId, j.MatchedTradieId })
            .FirstOrDefaultAsync();

        if (job == null) return false;
        if (isStaff) return true;
        if (job.HomeownerId == userId || job.MatchedTradieId == userId) return true;

        // A declined, expired or withdrawn offer gives no claim. An accepted one counts only
        // while the quote it produced is open; after that the matched tradie rule applies.
        var offers = context.JobOffers.AsNoTracking()
            .Where(o => o.JobId == jobId && o.TradieId == userId);
        if (await offers.AnyAsync(o => o.Response == OfferResponse.Pending)) return true;

        return await offers.AnyAsync(o => o.Response == OfferResponse.Accepted)
            && await context.Quotes.AsNoTracking().AnyAsync(q =>
                q.JobId == jobId && q.TradieId == userId && q.Status == QuoteStatus.Submitted);
    }

    /// <summary>Called by clients to unsubscribe from a job's updates.</summary>
    public async Task LeaveJobGroup(string jobId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(jobId));
    }

    /// <summary>
    /// Refreshes the tradie's live presence TTL in Redis (~30 s client cadence).
    /// </summary>
    public async Task Heartbeat()
    {
        var userId = Context.UserIdentifier;
        if (userId != null && _presence != null && Context.User?.IsInRole(nameof(UserRole.Tradie)) == true)
        {
            await _presence.RecordHeartbeatAsync(userId, Context.ConnectionId);
        }
    }

    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        _hubRegistry?.Register(userId, Context);
        _logger.LogInformation("SignalR connected: {ConnectionId} user={User}",
            Context.ConnectionId, userId);

        if (userId != null && _presence != null && Context.User?.IsInRole(nameof(UserRole.Tradie)) == true)
        {
            await _presence.RecordConnectAsync(userId, Context.ConnectionId);
        }

        if (Context.User?.IsInRole(nameof(UserRole.Staff)) == true
            || Context.User?.IsInRole(nameof(UserRole.Superadmin)) == true)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.UserIdentifier;
        _hubRegistry?.Unregister(userId, Context.ConnectionId);
        _logger.LogInformation("SignalR disconnected: {ConnectionId}", Context.ConnectionId);

        if (userId != null && _presence != null && Context.User?.IsInRole(nameof(UserRole.Tradie)) == true)
        {
            await _presence.RecordDisconnectAsync(userId, Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public static string GroupName(int jobId) => $"job-{jobId}";
    public static string GroupName(string jobId) => $"job-{jobId}";
}

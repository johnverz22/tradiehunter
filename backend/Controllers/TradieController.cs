using FixoApi.DTOs;
using FixoApi.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace FixoApi.Controllers;

/// <summary>
/// Tradie onboarding & profile resources (P1-06): weekly schedule,
/// per-service rates, and verification credential uploads.
/// All endpoints require a tradie account.
/// </summary>
[ApiController]
[Route("api/tradie")]
[Authorize]
public class TradieController : ControllerBase
{
    private const long MaxCredentialBytes = 10 * 1024 * 1024;

    private readonly IProfileService _profiles;
    private readonly IValidator<UpdateScheduleRequest> _scheduleValidator;
    private readonly IValidator<UpdateRatesRequest> _ratesValidator;

    public TradieController(
        IProfileService profiles,
        IValidator<UpdateScheduleRequest> scheduleValidator,
        IValidator<UpdateRatesRequest> ratesValidator)
    {
        _profiles = profiles;
        _scheduleValidator = scheduleValidator;
        _ratesValidator = ratesValidator;
    }

    private string? CurrentUserId => User.FindFirstValue("sub");

    [HttpGet("earnings")]
    [Authorize(Roles = "Tradie")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetEarnings(
        [FromServices] FixoApi.Services.Payout.TradieEarningsService earnings)
    {
        var userId = CurrentUserId ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();
        return Ok(await earnings.GetAsync(userId, DateTime.UtcNow));
    }

    /// <summary>
    /// GET /api/tradie/readiness — account state (incomplete, waiting_for_review,
    /// action_needed, live) and the setup items still missing. Shared with admin
    /// so both read the same answer (13b S1).
    /// </summary>
    [HttpGet("readiness")]
    [Authorize(Roles = "Tradie")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetReadiness(
        [FromServices] FixoApi.Data.FixoDbContext db)
    {
        var userId = CurrentUserId ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();
        var readiness = await TradieReadiness.LoadAsync(db, userId);
        return Ok(readiness);
    }

    // ── Available jobs board (plan 10 Q7.4) ──────────────────────────────────

    /// <summary>
    /// GET /api/tradie/available-jobs — paged list of open project jobs the
    /// tradie can quote on without an invite. Filtered by service, radius,
    /// licence, blocks, and "not already quoted". Address masked to suburb
    /// (P5-01) until the job is Booked.
    /// </summary>
    [HttpGet("available-jobs")]
    [Authorize(Roles = "Tradie")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetAvailableJobs(
        [FromServices] AvailableJobsService svc,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var userId = CurrentUserId ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();

        var result = await svc.GetAvailableJobsAsync(userId, page, pageSize, ct);
        return Ok(result);
    }

    // ── Schedule ─────────────────────────────────────────────────────────────

    [HttpGet("schedule")]
    public async Task<IActionResult> GetSchedule()
    {
        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        var schedule = await _profiles.GetScheduleAsync(userId);
        if (schedule is null) return Forbid();
        return Ok(schedule);
    }

    [HttpPost("schedule")]
    public async Task<IActionResult> UpdateSchedule([FromBody] UpdateScheduleRequest request)
    {
        var validation = await _scheduleValidator.ValidateAsync(request);
        if (!validation.IsValid) return BadRequest(validation.Errors);

        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        if (!await _profiles.UpdateScheduleAsync(userId, request)) return Forbid();
        return Ok(await _profiles.GetScheduleAsync(userId));
    }

    // ── Rates ────────────────────────────────────────────────────────────────

    [HttpGet("services")]
    public async Task<IActionResult> GetServices() =>
        Ok(await _profiles.GetServicesAsync());

    [HttpGet("rates")]
    public async Task<IActionResult> GetRates()
    {
        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        var rates = await _profiles.GetRatesAsync(userId);
        if (rates is null) return Forbid();
        return Ok(rates);
    }

    [HttpPost("rates")]
    public async Task<IActionResult> UpdateRates([FromBody] UpdateRatesRequest request)
    {
        var validation = await _ratesValidator.ValidateAsync(request);
        if (!validation.IsValid) return BadRequest(validation.Errors);

        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        var result = await _profiles.UpdateRatesAsync(userId, request);
        if (result is null) return Forbid();
        if (result == false) return BadRequest(new { message = "One or more service ids are unknown." });
        return Ok(await _profiles.GetRatesAsync(userId));
    }

    // ── Credentials ──────────────────────────────────────────────────────────

    [HttpGet("credentials")]
    public async Task<IActionResult> GetCredentials()
    {
        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        var creds = await _profiles.GetCredentialsAsync(userId);
        if (creds is null) return Forbid();
        return Ok(creds);
    }

    [HttpPost("credentials")]
    [EnableRateLimiting("uploads")]
    [RequestSizeLimit(MaxCredentialBytes + 4096)]
    public async Task<IActionResult> UploadCredential(
        [FromForm] IFormFile? file, [FromForm] string type, [FromForm] int? serviceId = null,
        [FromForm] string? licenceBoard = null, [FromForm] string? licenceClass = null,
        [FromForm] string? licenceNumber = null, [FromForm] DateTime? expiresOn = null)
    {
        var userId = CurrentUserId;
        if (userId is null) return Unauthorized();

        // P14: the file may be left out while staff verification is off; an empty one is still refused.
        if (file is { Length: 0 })
            return BadRequest(new { message = "No file provided." });
        if (file?.Length > MaxCredentialBytes)
            return BadRequest(new { message = "File exceeds the 10 MB limit." });
        if (string.IsNullOrWhiteSpace(type))
            return BadRequest(new { message = "Credential type is required (License, Insurance, Certification, Other)." });

        var result = await _profiles.UploadCredentialAsync(
            userId, file?.OpenReadStream(), file?.FileName, file?.ContentType, type, serviceId,
            new CredentialDeclaration(licenceBoard, licenceClass, licenceNumber, expiresOn));

        if (!result.Succeeded)
            return result.Error switch
            {
                "NotTradie" => Forbid(),
                "FileRequired" => BadRequest(new { message = "No file provided." }),
                "InvalidDeclaration" => BadRequest(new { code = "invalid_declaration", message = result.Message }),
                "InvalidType" => BadRequest(new { message = "Unknown credential type." }),
                "InvalidService" => BadRequest(new { message = "That service does not exist." }),
                "ServiceNotAllowed" => BadRequest(new { message = "Only a licence, insurance or certification can be linked to a service." }),
                _ => BadRequest(new { message = "File type is not allowed. Use JPEG, PNG, or PDF." }),
            };

        return Ok(result.Credential);
    }
}

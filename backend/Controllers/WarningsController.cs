using System.Security.Claims;
using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FixoApi.Controllers;

/// <summary>P14 (W5.3, W5.4): warnings for the warned tradie, and the staff decision.</summary>
[ApiController]
[Route("api")]
public class WarningsController : ControllerBase
{
    private readonly IWarningService _warnings;

    public WarningsController(IWarningService warnings) => _warnings = warnings;

    private string? CurrentUserId =>
        User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);

    [HttpGet("tradie/warnings")]
    [Authorize]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var userId = CurrentUserId;
        return userId == null ? Unauthorized() : Ok(await _warnings.ListForUserAsync(userId, ct));
    }

    [HttpPost("tradie/warnings/{id:int}/dispute")]
    [EnableRateLimiting("uploads")]
    [Authorize]
    [RequestSizeLimit(WarningService.MaxFileBytes * WarningService.MaxFiles + 65536)]
    public async Task<IActionResult> Dispute(
        int id, [FromForm] string? text, [FromForm] List<IFormFile>? files, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == null) return Unauthorized();
        try
        {
            return Ok(await _warnings.DisputeAsync(id, userId, text, files ?? [], ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (BusinessRuleException ex) when (ex.Code == WarningService.InvalidCode)
        {
            return BadRequest(ApiError.From(ex.Code, ex.Message));
        }
        catch (BusinessRuleException ex) { return Conflict(ApiError.From(ex.Code, ex.Message)); }
    }

    [HttpGet("admin/users/{userId}/warnings")]
    [Authorize(Policy = "RequireStaffRole")]
    public async Task<IActionResult> ForUser(string userId, CancellationToken ct) =>
        Ok(await _warnings.ListForUserAsync(userId, ct));

    [HttpPost("admin/warnings/{id:int}/decide")]
    [Authorize(Policy = "RequireStaffRole")]
    public async Task<IActionResult> Decide(int id, [FromBody] DecideWarningRequest request, CancellationToken ct)
    {
        var staffId = CurrentUserId;
        if (staffId == null) return Unauthorized();
        try
        {
            return Ok(await _warnings.DecideAsync(id, staffId, request, ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (BusinessRuleException ex) when (ex.Code == WarningService.InvalidCode)
        {
            return BadRequest(ApiError.From(ex.Code, ex.Message));
        }
        catch (BusinessRuleException ex) { return Conflict(ApiError.From(ex.Code, ex.Message)); }
    }
}

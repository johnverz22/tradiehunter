using System.Security.Claims;
using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixoApi.Controllers;

/// <summary>
/// 13b A3/A4/A7 — staff review of tradie applications: queue with SLA colour, claim, the audited
/// verification override and the payout account check. Staff only; logic lives in the service.
/// </summary>
[ApiController]
[Route("api/admin/applications")]
[Authorize(Policy = "RequireStaffRole")]
public class AdminApplicationsController : ControllerBase
{
    private readonly IApplicationReviewService _applications;

    public AdminApplicationsController(IApplicationReviewService applications) => _applications = applications;

    private string CurrentUserId =>
        User.FindFirstValue("sub")
        ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("User ID claim missing");

    private IActionResult Fail(ApplicationActionResult r) =>
        r.NotFound ? NotFound(new { message = "Tradie not found." })
        : r.Conflict ? Conflict(new { message = r.Error })
        : BadRequest(new { message = r.Error });

    /// <summary>Applications with documents waiting, oldest first, with SLA colour and claim.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ApplicationListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;
        return Ok(await _applications.ListAsync(CurrentUserId, page, pageSize));
    }

    /// <summary>The standard rejection reasons staff can pick from.</summary>
    [HttpGet("reject-codes")]
    [ProducesResponseType<List<RejectReasonCodeDto>>(StatusCodes.Status200OK)]
    public IActionResult RejectCodes() =>
        Ok(ApplicationReview.RejectCodes.Select(c => new RejectReasonCodeDto { Code = c.Code, Label = c.Label }));

    [HttpGet("{userId}")]
    [ProducesResponseType<ApplicationDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(string userId)
    {
        var detail = await _applications.GetDetailAsync(userId, CurrentUserId);
        return detail is null ? NotFound(new { message = "Tradie not found." }) : Ok(detail);
    }

    /// <summary>Claim the application. 409 if someone else holds a live claim, unless takeOver=true.</summary>
    [HttpPost("{userId}/claim")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Claim(string userId, [FromQuery] bool takeOver = false)
    {
        var r = await _applications.ClaimAsync(userId, CurrentUserId, takeOver);
        return r.Succeeded ? NoContent() : Fail(r);
    }

    [HttpDelete("{userId}/claim")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Release(string userId)
    {
        var r = await _applications.ReleaseAsync(userId, CurrentUserId);
        return r.Succeeded ? NoContent() : Fail(r);
    }

    /// <summary>Verify a tradie by hand. A reason is required and is audited.</summary>
    [HttpPost("{userId}/verify-override")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> OverrideVerify(string userId, [FromBody] OverrideVerifyRequest request)
    {
        var r = await _applications.OverrideVerifyAsync(userId, request.Reason, CurrentUserId);
        return r.Succeeded ? NoContent() : Fail(r);
    }

    /// <summary>Remove a manual verification. Verification then follows the Identity document alone.</summary>
    [HttpPost("{userId}/verify-override/revoke")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RevokeOverride(string userId, [FromBody] RevokeOverrideRequest request)
    {
        var r = await _applications.RevokeOverrideAsync(userId, request.Reason, CurrentUserId);
        return r.Succeeded ? NoContent() : Fail(r);
    }

    /// <summary>Confirm that the payout account name matches the tradie, or withdraw that.</summary>
    [HttpPost("{userId}/bank-verification")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyBank(string userId, [FromBody] BankVerifyRequest request)
    {
        var r = await _applications.VerifyBankAsync(userId, request.Verified, request.Note, CurrentUserId);
        return r.Succeeded ? NoContent() : Fail(r);
    }
}

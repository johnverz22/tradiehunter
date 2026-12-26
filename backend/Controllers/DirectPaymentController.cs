using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Controllers;

/// <summary>
/// P13 (SPECS §15, R3.5): Direct payment mode, where the homeowner pays the tradie and the tradie
/// confirms the receipt.
/// <list type="bullet">
///   <item><c>GET  /api/jobs/{id}/direct-payment</c> — amounts, receipts, and the pay-to details (homeowner only)</item>
///   <item><c>POST /api/jobs/{id}/direct-receipts</c> — homeowner uploads a receipt and the amount it covers</item>
///   <item><c>POST /api/jobs/{id}/direct-receipts/{rid}/confirm</c> and <c>/reject</c> — the assigned tradie</item>
///   <item><c>POST /api/jobs/{id}/direct-payment/escalate</c> — either party, opens a dispute</item>
/// </list>
/// Controller purity: no EF here. Ownership, hashing, guards and transitions live in
/// <see cref="IDirectPaymentService"/>; this class maps outcomes to status codes.
/// </summary>
[ApiController]
[Route("api/jobs")]
[Authorize]
public class DirectPaymentController : ControllerBase
{
    private const long MaxReceiptBytes = 10 * 1024 * 1024; // 10 MB, as for job payments
    private static readonly string[] AllowedContentTypes =
        ["image/jpeg", "image/png", "image/heic", "image/heif", "application/pdf"];

    /// <summary>Codes that mean "the request was malformed", not "the job is in the wrong state".</summary>
    private static readonly HashSet<string> BadRequestCodes = new(StringComparer.Ordinal)
        { "invalid_amount", "reason_required" };

    private readonly IDirectPaymentService _direct;

    public DirectPaymentController(IDirectPaymentService direct) => _direct = direct;

    [HttpGet("{jobId:int}/direct-payment")]
    [ProducesResponseType<DirectPaymentSummaryDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetSummary(int jobId, CancellationToken ct) =>
        Run(userId => _direct.GetSummaryAsync(jobId, userId, ct), jobId);

    [HttpPost("{jobId:int}/direct-receipts")]
    [EnableRateLimiting("uploads")]
    [RequestSizeLimit(MaxReceiptBytes + 4096)]
    [ProducesResponseType<DirectPaymentSummaryDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> SubmitReceipt(
        int jobId, [FromForm] decimal amount, [FromForm] IFormFile receipt, CancellationToken ct)
    {
        if (receipt is null || receipt.Length == 0)
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_required", "A receipt file is required.")));
        if (receipt.Length > MaxReceiptBytes)
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_too_large", "Receipt exceeds the 10 MB limit.")));
        if (!AllowedContentTypes.Contains(receipt.ContentType?.ToLowerInvariant() ?? string.Empty))
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_type", "Receipt must be a JPEG, PNG, HEIC or PDF file.")));

        return Run(userId => _direct.SubmitReceiptAsync(jobId, userId, amount, new ReceiptUpload
        {
            Content = receipt.OpenReadStream(),
            FileName = receipt.FileName,
            ContentType = receipt.ContentType ?? "application/octet-stream",
            Length = receipt.Length,
        }, ct), jobId);
    }

    [HttpPost("{jobId:int}/direct-receipts/{receiptId:int}/confirm")]
    [Authorize(Roles = "Tradie")]
    [ProducesResponseType<DirectPaymentSummaryDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Confirm(int jobId, int receiptId, CancellationToken ct) =>
        Run(userId => _direct.ConfirmReceiptAsync(jobId, receiptId, userId, ct), jobId);

    [HttpPost("{jobId:int}/direct-receipts/{receiptId:int}/reject")]
    [Authorize(Roles = "Tradie")]
    [ProducesResponseType<DirectPaymentSummaryDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reject(
        int jobId, int receiptId, [FromBody] RejectDirectReceiptRequest request, CancellationToken ct) =>
        Run(userId => _direct.RejectReceiptAsync(jobId, receiptId, userId, request.Reason, ct), jobId);

    [HttpPost("{jobId:int}/direct-payment/escalate")]
    [ProducesResponseType<DirectPaymentSummaryDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Escalate(
        int jobId, [FromBody] EscalateDirectPaymentRequest? request, CancellationToken ct) =>
        Run(userId => _direct.EscalateAsync(jobId, userId, request?.Note, ct), jobId);

    private async Task<IActionResult> Run(Func<string, Task<DirectPaymentSummaryDto>> action, int jobId)
    {
        var userId = User.FindFirstValue("sub");
        if (userId == null) return Unauthorized();

        try
        {
            return Ok(await action(userId));
        }
        catch (KeyNotFoundException)
        {
            // Also covers "not a party to this job": same answer, so job existence is not leaked.
            return NotFound(ApiError.From("not_found", $"Job {jobId} not found."));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (BusinessRuleException ex)
        {
            var error = ApiError.From(ex.Code, ex.Message);
            return BadRequestCodes.Contains(ex.Code) ? BadRequest(error) : Conflict(error);
        }
    }
}

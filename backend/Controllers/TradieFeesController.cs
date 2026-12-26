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
/// P13 (SPECS §15, F5.3): a tradie's platform fees in Direct payment mode.
/// <list type="bullet">
///   <item><c>GET  /api/tradie/fees</c> — accrued fees, credit, freeze state, pay-to account, statements</item>
///   <item><c>GET  /api/tradie/fees/statements/{id}</c> — one statement with its jobs and receipts</item>
///   <item><c>POST /api/tradie/fees/statements/{id}/receipts</c> — multipart: amount and receipt image</item>
/// </list>
/// Controller purity: no EF here. Ownership, hashing and status rules live in
/// <see cref="IFeeStatementService"/>; this class maps outcomes to status codes.
/// </summary>
[ApiController]
[Route("api/tradie/fees")]
[Authorize(Roles = "Tradie")]
public class TradieFeesController : ControllerBase
{
    private const long MaxReceiptBytes = 10 * 1024 * 1024; // 10 MB, as for job payments
    private static readonly string[] AllowedContentTypes =
        ["image/jpeg", "image/png", "image/heic", "image/heif", "application/pdf"];

    /// <summary>Codes that mean "the request was malformed", not "the statement is in the wrong state".</summary>
    private static readonly HashSet<string> BadRequestCodes = new(StringComparer.Ordinal) { "invalid_amount" };

    private readonly IFeeStatementService _statements;

    public TradieFeesController(IFeeStatementService statements) => _statements = statements;

    [HttpGet]
    [ProducesResponseType<TradieFeesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFees(CancellationToken ct)
    {
        var userId = User.FindFirstValue("sub");
        if (userId == null) return Unauthorized();
        return Ok(await _statements.GetTradieFeesAsync(userId, ct));
    }

    [HttpGet("statements/{statementId:int}")]
    [ProducesResponseType<FeeStatementDetailDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetStatement(int statementId, CancellationToken ct) =>
        Run(userId => _statements.GetTradieStatementAsync(userId, statementId, ct), statementId);

    [HttpPost("statements/{statementId:int}/receipts")]
    [EnableRateLimiting("uploads")]
    [RequestSizeLimit(MaxReceiptBytes + 4096)]
    [ProducesResponseType<FeeStatementDetailDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> SubmitReceipt(
        int statementId, [FromForm] decimal amount, [FromForm] IFormFile receipt, CancellationToken ct)
    {
        if (receipt is null || receipt.Length == 0)
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_required", "A receipt file is required.")));
        if (receipt.Length > MaxReceiptBytes)
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_too_large", "Receipt exceeds the 10 MB limit.")));
        if (!AllowedContentTypes.Contains(receipt.ContentType?.ToLowerInvariant() ?? string.Empty))
            return Task.FromResult<IActionResult>(BadRequest(ApiError.From("receipt_type", "Receipt must be a JPEG, PNG, HEIC or PDF file.")));

        return Run(userId => _statements.SubmitReceiptAsync(userId, statementId, amount, new ReceiptUpload
        {
            Content = receipt.OpenReadStream(),
            FileName = receipt.FileName,
            ContentType = receipt.ContentType ?? "application/octet-stream",
            Length = receipt.Length,
        }, ct), statementId);
    }

    private async Task<IActionResult> Run(Func<string, Task<FeeStatementDetailDto>> action, int statementId)
    {
        var userId = User.FindFirstValue("sub");
        if (userId == null) return Unauthorized();

        try
        {
            return Ok(await action(userId));
        }
        catch (KeyNotFoundException)
        {
            // Also covers "not your statement": same answer, so statement existence is not leaked.
            return NotFound(ApiError.From("not_found", $"Statement {statementId} not found."));
        }
        catch (BusinessRuleException ex)
        {
            var error = ApiError.From(ex.Code, ex.Message);
            return BadRequestCodes.Contains(ex.Code) ? BadRequest(error) : Conflict(error);
        }
    }
}

using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Controllers;

/// <summary>
/// P13 (SPECS §15, F5.4): staff settle tradie fee statements.
/// <list type="bullet">
///   <item><c>GET  /api/admin/fee-statements?status=</c> and <c>/{id}</c></item>
///   <item><c>POST /api/admin/fee-statements/{id}/receipts/{rid}/verify</c> — body <c>{ amountReceived }</c>, audited <c>fee_statement.verify</c></item>
///   <item><c>POST /api/admin/fee-statements/{id}/receipts/{rid}/reject</c> — body <c>{ reason }</c>, audited <c>fee_statement.reject</c></item>
///   <item><c>GET  /api/admin/fee-ledger</c> — ledger rows with totals</item>
/// </list>
/// Controller purity: no EF here; <see cref="IFeeStatementService"/> owns the rules.
/// </summary>
[ApiController]
[Route("api/admin/fee-statements")]
[Authorize(Policy = "RequireStaffRole")]
public class AdminFeeStatementsController : ControllerBase
{
    private static readonly HashSet<string> BadRequestCodes = new(StringComparer.Ordinal)
        { "invalid_amount", "reason_required" };

    private readonly IFeeStatementService _statements;

    public AdminFeeStatementsController(IFeeStatementService statements) => _statements = statements;

    [HttpGet]
    [ProducesResponseType<List<FeeStatementSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] string? status, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        FeeStatementStatus? parsed = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<FeeStatementStatus>(status, ignoreCase: true, out var s)
                || !Enum.IsDefined(s) || int.TryParse(status, out _))
                return BadRequest(ApiError.From("invalid_status",
                    "status must be Issued, Submitted, Settled or Overdue."));
            parsed = s;
        }
        return Ok(await _statements.ListAsync(parsed, take, ct));
    }

    /// <summary>W7.2: the fee ledger, filterable by tradie, completion period and waived state.</summary>
    [HttpGet("~/api/admin/fee-ledger")]
    [ProducesResponseType<FeeLedgerPageDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Ledger(
        [FromQuery] string? tradieId, [FromQuery] DateTime? fromUtc, [FromQuery] DateTime? toUtc,
        [FromQuery] bool? waived, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _statements.GetLedgerAsync(tradieId, fromUtc, toUtc, waived, page, pageSize, ct));

    [HttpGet("{statementId:int}")]
    [ProducesResponseType<FeeStatementDetailDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(int statementId, CancellationToken ct) =>
        Run(_ => _statements.GetAsync(statementId, ct), statementId);

    [HttpPost("{statementId:int}/receipts/{receiptId:int}/verify")]
    [ProducesResponseType<FeeStatementDetailDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Verify(
        int statementId, int receiptId, [FromBody] VerifyFeeReceiptRequest request, CancellationToken ct) =>
        Run(userId => _statements.VerifyReceiptAsync(statementId, receiptId, userId, request.AmountReceived, ct), statementId);

    [HttpPost("{statementId:int}/receipts/{receiptId:int}/reject")]
    [ProducesResponseType<FeeStatementDetailDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reject(
        int statementId, int receiptId, [FromBody] RejectFeeReceiptRequest request, CancellationToken ct) =>
        Run(userId => _statements.RejectReceiptAsync(statementId, receiptId, userId, request.Reason, ct), statementId);

    private async Task<IActionResult> Run(Func<string, Task<FeeStatementDetailDto>> action, int statementId)
    {
        var userId = User.FindFirstValue("sub")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId == null) return Unauthorized();

        try
        {
            return Ok(await action(userId));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiError.From("not_found", $"Statement {statementId} or its receipt was not found."));
        }
        catch (BusinessRuleException ex)
        {
            var error = ApiError.From(ex.Code, ex.Message);
            return BadRequestCodes.Contains(ex.Code) ? BadRequest(error) : Conflict(error);
        }
    }
}

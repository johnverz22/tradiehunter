using FixoApi.DTOs;
using FixoApi.Enums;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Services;

/// <summary>
/// P13 (SPECS §15 Fee statements, Phase 5): the weekly bill a tradie pays for the platform fees on
/// their completed Direct jobs. <see cref="CloseDuePeriodAsync"/> and <see cref="MarkOverdueAsync"/>
/// are the scheduled halves; the rest serves the tradie (pay by receipt) and staff (verify it).
/// Errors are <see cref="BusinessRuleException"/>s with stable codes (<c>duplicate_receipt</c>,
/// <c>statement_settled</c>, <c>receipt_not_submitted</c>, ...); an unknown statement, or one that is
/// not the tradie's, is a <see cref="KeyNotFoundException"/>.
/// </summary>
public interface IFeeStatementService
{
    /// <summary>
    /// On the configured <c>Fees.PeriodDay</c> (UTC), gives every tradie with unassigned non-waived ledger
    /// entries one statement, applies carried credit, and notifies them. Idempotent per period: entries
    /// already on a statement are skipped and a tradie gets at most one statement per period end. Returns
    /// how many statements were created. Does nothing on other days.
    /// </summary>
    Task<int> CloseDuePeriodAsync(DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Moves statements past their due moment, with a balance left, to <c>Overdue</c>. Returns how many.</summary>
    Task<int> MarkOverdueAsync(DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Accrued fees, credit, freeze state, pay-to details and the statement list.</summary>
    Task<TradieFeesDto> GetTradieFeesAsync(string tradieId, CancellationToken ct = default);

    /// <summary>One of the tradie's own statements with its jobs and receipts.</summary>
    Task<FeeStatementDetailDto> GetTradieStatementAsync(string tradieId, int statementId, CancellationToken ct = default);

    /// <summary>The tradie declares an amount and uploads proof of payment. Several are allowed.</summary>
    Task<FeeStatementDetailDto> SubmitReceiptAsync(
        string tradieId, int statementId, decimal amount, ReceiptUpload receipt, CancellationToken ct = default);

    /// <summary>Staff list, newest period first, optionally for one status.</summary>
    Task<List<FeeStatementSummaryDto>> ListAsync(FeeStatementStatus? status, int take, CancellationToken ct = default);

    Task<FeeStatementDetailDto> GetAsync(int statementId, CancellationToken ct = default);

    /// <summary>Staff confirm the amount that actually arrived. Audited <c>fee_statement.verify</c>.</summary>
    Task<FeeStatementDetailDto> VerifyReceiptAsync(
        int statementId, int receiptId, string staffUserId, decimal amountReceived, CancellationToken ct = default);

    /// <summary>Staff refuse a receipt with a reason; the tradie uploads another. Audited <c>fee_statement.reject</c>.</summary>
    Task<FeeStatementDetailDto> RejectReceiptAsync(
        int statementId, int receiptId, string staffUserId, string reason, CancellationToken ct = default);

    /// <summary>
    /// W7.2: the fee ledger, newest first. <paramref name="toUtc"/> is exclusive. Totals cover every row
    /// that matches, so they stay put while paging.
    /// </summary>
    Task<FeeLedgerPageDto> GetLedgerAsync(
        string? tradieId, DateTime? fromUtc, DateTime? toUtc, bool? waived, int page, int pageSize,
        CancellationToken ct = default);

    /// <summary>
    /// Z6.1 / Z6.3: the reminder due 24 hours before the due date, then the overdue notice at the due
    /// moment and daily after it, and one staff alert when a tradie becomes frozen. Safe to run often.
    /// </summary>
    Task<int> SendRemindersAsync(DateTime nowUtc, CancellationToken ct = default);
}

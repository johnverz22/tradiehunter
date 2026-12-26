using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Services;

/// <inheritdoc cref="IFeeStatementService"/>
public class FeeStatementService : IFeeStatementService
{
    private static readonly TimeSpan ReceiptSasLifetime = TimeSpan.FromMinutes(15);

    private readonly FixoDbContext _db;
    private readonly IBlobStorageService _blob;
    private readonly INotificationService _notifications;
    private readonly IPaymentSettings _settings;
    private readonly IAuditLogService _audit;
    private readonly IOptions<PaymentOptions> _paymentOptions;
    private readonly IOptions<LocaleOptions> _locale;
    private readonly ILogger<FeeStatementService> _logger;

    public FeeStatementService(
        FixoDbContext db,
        IBlobStorageService blob,
        INotificationService notifications,
        IPaymentSettings settings,
        IAuditLogService audit,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<LocaleOptions> locale,
        ILogger<FeeStatementService> logger)
    {
        _db = db;
        _blob = blob;
        _notifications = notifications;
        _settings = settings;
        _audit = audit;
        _paymentOptions = paymentOptions;
        _locale = locale;
        _logger = logger;
    }

    private string ReceiptsContainer => _paymentOptions.Value.PaymentsContainer;

    private string Currency => _locale.Value.DefaultCurrency;

    private string Format(decimal amount) => Money.Format(amount, Currency);

    // ── Scheduled: close the period (F5.2) ───────────────────────────────────

    public async Task<int> CloseDuePeriodAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        if (!FeeStatementRules.IsPeriodDay(nowUtc, settings.PeriodDay)) return 0;

        var periodEnd = FeeStatementRules.PeriodEnd(nowUtc);
        var tradieIds = await _db.FeeLedgerEntries
            .Where(e => e.StatementId == null && !e.Waived && e.CompletedAtUtc < periodEnd
                        && (e.HomeownerFee + e.TradieFee) > 0m)
            .Select(e => e.TradieId)
            .Distinct()
            .ToListAsync(ct);

        var issued = 0;
        foreach (var tradieId in tradieIds)
        {
            try
            {
                if (await CloseForTradieAsync(tradieId, periodEnd, nowUtc, settings, ct)) issued++;
            }
            catch (Exception ex)
            {
                // One tradie's failure must not stop the rest; the next run picks the entries up again.
                _logger.LogError(ex, "Fee statement could not be created for tradie {TradieId}.", tradieId);
                _db.ChangeTracker.Clear();
            }
        }
        return issued;
    }

    private async Task<bool> CloseForTradieAsync(
        string tradieId, DateTime periodEnd, DateTime nowUtc, PaymentSettingsSnapshot settings, CancellationToken ct)
    {
        // Idempotent per period: a rerun on the same day finds the statement and leaves it alone.
        if (await _db.FeeStatements.AnyAsync(s => s.TradieId == tradieId && s.PeriodEndUtc == periodEnd, ct))
            return false;

        var entries = await _db.FeeLedgerEntries
            .Where(e => e.TradieId == tradieId && e.StatementId == null && !e.Waived && e.CompletedAtUtc < periodEnd)
            .ToListAsync(ct);
        var total = entries.Sum(e => FeeStatementRules.PlatformOwed(e));
        if (total <= 0m) return false; // nothing owed, no statement

        var earlier = await _db.FeeStatements.AsNoTracking().Where(s => s.TradieId == tradieId).ToListAsync(ct);
        var credit = FeeStatementRules.CreditToApply(total, FeeStatementRules.AvailableCredit(earlier));
        var netDue = FeeStatementRules.NetDue(total, credit);

        var firstCompleted = entries.Min(e => e.CompletedAtUtc);
        var start = earlier.Count > 0 ? earlier.Max(s => s.PeriodEndUtc) : firstCompleted;
        if (start > firstCompleted) start = firstCompleted;

        var covered = netDue <= 0m; // carried credit paid for all of it
        var statement = new FeeStatement
        {
            TradieId = tradieId,
            PeriodStartUtc = start,
            PeriodEndUtc = periodEnd,
            TotalDue = total,
            CreditApplied = credit,
            AmountVerified = 0m,
            DueAtUtc = FeeStatementRules.DueAt(nowUtc, settings.DueDays),
            Status = covered ? FeeStatementStatus.Settled : FeeStatementStatus.Issued,
            CreatedAtUtc = nowUtc,
            SettledAtUtc = covered ? nowUtc : null,
        };
        _db.FeeStatements.Add(statement);
        foreach (var entry in entries) entry.Statement = statement;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException dbEx) when (dbEx is not DbUpdateConcurrencyException)
        {
            // Lost a race on the unique (tradie, period end) index: another run already issued it.
            _db.ChangeTracker.Clear();
            return false;
        }

        _logger.LogInformation(
            "Fee statement {StatementId} issued to tradie {TradieId}: total {Total}, credit {Credit}, due {DueAt:u}.",
            statement.Id, tradieId, total, credit, statement.DueAtUtc);

        var body = covered
            ? $"Your platform fees of {Format(total)} for the week were covered by your credit. Nothing to pay."
            : $"Your platform fees for {entries.Count} completed job(s) come to {Format(netDue)}"
              + (credit > 0m ? $" after {Format(credit)} credit" : string.Empty)
              + $". Please pay by {statement.DueAtUtc:d MMM yyyy} and upload the receipt in the app.";
        await NotifyTradieAsync(NotificationEvents.FeeStatementIssued, tradieId, "Your fee statement is ready", body, statement.Id, ct);
        return true;
    }

    // ── Scheduled: overdue sweep (F5.5) ──────────────────────────────────────

    public async Task<int> MarkOverdueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var due = await _db.FeeStatements
            .Include(s => s.Receipts)
            .Where(s => (s.Status == FeeStatementStatus.Issued || s.Status == FeeStatementStatus.Submitted)
                        && s.DueAtUtc < nowUtc)
            .ToListAsync(ct);

        var changed = 0;
        foreach (var statement in due)
        {
            var next = FeeStatementRules.StatusFor(statement, statement.Receipts, nowUtc);
            if (next == statement.Status) continue;
            statement.Status = next;
            if (next == FeeStatementStatus.Overdue) changed++;
        }
        if (due.Count > 0) await _db.SaveChangesAsync(ct);
        return changed;
    }

    // ── Staff: fee ledger (W7.2) ─────────────────────────────────────────────

    public async Task<FeeLedgerPageDto> GetLedgerAsync(
        string? tradieId, DateTime? fromUtc, DateTime? toUtc, bool? waived, int page, int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.FeeLedgerEntries.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(tradieId)) query = query.Where(e => e.TradieId == tradieId);
        if (fromUtc.HasValue) query = query.Where(e => e.CompletedAtUtc >= fromUtc.Value);
        if (toUtc.HasValue) query = query.Where(e => e.CompletedAtUtc < toUtc.Value);
        if (waived.HasValue) query = query.Where(e => e.Waived == waived.Value);

        var all = await query.Select(e => new { e.LabourBase, e.HomeownerFee, e.TradieFee, e.Waived }).ToListAsync(ct);
        var totals = new FeeLedgerTotalsDto
        {
            EntryCount = all.Count,
            WaivedCount = all.Count(e => e.Waived),
            LabourBase = all.Sum(e => e.LabourBase),
            PlatformOwed = all.Where(e => !e.Waived).Sum(e => e.HomeownerFee + e.TradieFee),
        };

        var rows = await query
            .OrderByDescending(e => e.CompletedAtUtc).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new FeeLedgerRowDto
            {
                Id = e.Id, JobId = e.JobId, JobTitle = e.Job.Title, TradieId = e.TradieId,
                CompletedAtUtc = e.CompletedAtUtc, LabourBase = e.LabourBase,
                HomeownerFee = e.HomeownerFee, TradieFee = e.TradieFee, Waived = e.Waived,
                PlatformOwed = e.Waived ? 0m : e.HomeownerFee + e.TradieFee, StatementId = e.StatementId,
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.TradieId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName }).ToListAsync(ct);
        var names = users.ToDictionary(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim());
        foreach (var r in rows) r.TradieName = names.GetValueOrDefault(r.TradieId);

        return new FeeLedgerPageDto
        {
            Currency = Currency, Items = rows, TotalCount = totals.EntryCount,
            Page = page, PageSize = pageSize, Totals = totals,
        };
    }

    // ── Scheduled: reminders and freeze notices (Z6.1, Z6.3) ─────────────────

    // A little under a day, so an hourly run does not slip an hour later each day.
    private static readonly TimeSpan OverdueRepeat = TimeSpan.FromHours(23.5);

    public async Task<int> SendRemindersAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var soon = nowUtc.AddHours(24);
        var owing = await _db.FeeStatements
            .Where(s => s.DueAtUtc <= soon && s.TotalDue - s.CreditApplied > s.AmountVerified)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var group in owing.GroupBy(s => s.TradieId))
        {
            // One overdue notice per tradie, however many statements are behind.
            var pastDue = group.Where(s => FeeStatementRules.IsPastDue(s, nowUtc))
                .OrderBy(s => s.DueAtUtc).ToList();
            if (pastDue.Count > 0)
            {
                var last = pastDue.Max(s => s.OverdueRemindedAtUtc);
                if (last == null || nowUtc - last.Value >= OverdueRepeat)
                {
                    var balance = pastDue.Sum(s => FeeStatementRules.Balance(s));
                    var oldest = pastDue[0];
                    await NotifyTradieAsync(NotificationEvents.FeeOverdue, group.Key, "Platform fees overdue",
                        $"{Format(balance)} in platform fees is overdue, so new work is paused. "
                        + "Pay and upload the receipt. Work resumes once we have checked it.", oldest.Id, ct);
                    sent++;

                    if (last == null)
                        await _notifications.SendToStaffAsync(new StaffAlert(
                            EventKey: NotificationEvents.FeeTradieFrozenStaff,
                            EntityKey: $"fee-freeze:{oldest.Id}",
                            Heading: $"Tradie frozen for overdue fees — statement #{oldest.Id}",
                            Body: $"{Format(balance)} is past due. New offers and quotes are paused until it is paid.",
                            AdminPath: $"/users/{group.Key}"), ct);

                    foreach (var s in pastDue) s.OverdueRemindedAtUtc = nowUtc;
                }
            }

            foreach (var s in group.Where(s => !FeeStatementRules.IsPastDue(s, nowUtc) && s.DueSoonRemindedAtUtc == null))
            {
                await NotifyTradieAsync(NotificationEvents.FeeDueSoon, group.Key, "Platform fees due soon",
                    $"{Format(FeeStatementRules.Balance(s))} is due on {s.DueAtUtc:d MMM yyyy}. "
                    + "Pay and upload the receipt to keep getting new work.", s.Id, ct);
                s.DueSoonRemindedAtUtc = nowUtc;
                sent++;
            }

            // Saved per tradie, so a failure later in the run does not resend these.
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                // Staff changed a statement meanwhile; drop it so the other tradies still save.
                _logger.LogWarning(ex, "Fee reminder for tradie {TradieId} raced another change.", group.Key);
                foreach (var entry in ex.Entries) entry.State = EntityState.Detached;
            }
        }
        return sent;
    }

    // ── Tradie ───────────────────────────────────────────────────────────────

    public async Task<TradieFeesDto> GetTradieFeesAsync(string tradieId, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var statements = await _db.FeeStatements.AsNoTracking()
            .Where(s => s.TradieId == tradieId)
            .OrderByDescending(s => s.PeriodEndUtc)
            .ToListAsync(ct);

        var accrued = await _db.FeeLedgerEntries.AsNoTracking()
            .Where(e => e.TradieId == tradieId && e.StatementId == null && !e.Waived)
            .Select(e => new { e.HomeownerFee, e.TradieFee })
            .ToListAsync(ct);

        var dto = new TradieFeesDto
        {
            Currency = Currency,
            AccruedAmount = accrued.Sum(e => e.HomeownerFee + e.TradieFee),
            AccruedJobCount = accrued.Count,
            CreditAvailable = FeeStatementRules.AvailableCredit(statements),
            Frozen = FeeStatementRules.IsFrozen(statements, DateTime.UtcNow),
            OverdueStatementCount = statements.Count(s => FeeStatementRules.IsPastDue(s, DateTime.UtcNow)),
            Statements = await SummariesAsync(statements, withTradie: false, ct),
        };

        if (HasAccount(settings))
            dto.FeeAccount = new FeeAccountDto { AccountName = settings.AccountName!, AccountNumber = settings.AccountNumber! };
        else
            dto.ContactSupport = true;
        return dto;
    }

    public async Task<FeeStatementDetailDto> GetTradieStatementAsync(
        string tradieId, int statementId, CancellationToken ct = default)
    {
        var statement = await _db.FeeStatements.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == statementId && s.TradieId == tradieId, ct)
            ?? throw new KeyNotFoundException($"Statement {statementId} not found.");
        return await BuildDetailAsync(statement, tradieView: true, ct);
    }

    public async Task<FeeStatementDetailDto> SubmitReceiptAsync(
        string tradieId, int statementId, decimal amount, ReceiptUpload receipt, CancellationToken ct = default)
    {
        var statement = await _db.FeeStatements.Include(s => s.Receipts)
            .FirstOrDefaultAsync(s => s.Id == statementId && s.TradieId == tradieId, ct)
            ?? throw new KeyNotFoundException($"Statement {statementId} not found.");

        if (statement.Status == FeeStatementStatus.Settled)
            throw new BusinessRuleException("statement_settled", "This statement is already paid in full.");
        if (amount <= 0m || amount != Math.Round(amount, 2))
            throw new BusinessRuleException("invalid_amount", "Enter the amount you sent, in dollars and cents.");

        // Buffer once: the same bytes feed the duplicate check and the upload.
        byte[] bytes;
        await using (var buffer = new MemoryStream())
        {
            await receipt.Content.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var hash = Convert.ToHexString(SHA256.HashData(bytes));

        // One bank screenshot backs exactly one receipt, across every receipt table.
        var duplicate = await _db.FeeStatementReceipts.AnyAsync(r => r.ReceiptHash == hash, ct)
                        || await _db.DirectPaymentReceipts.AnyAsync(r => r.ReceiptHash == hash, ct)
                        || await _db.Payments.AnyAsync(p => p.ReceiptHash == hash, ct);
        if (duplicate) throw DuplicateReceipt();

        ValidatedUpload validated;
        try
        {
            validated = FileUploadValidator.ValidateBytes(bytes, receipt.FileName, allowPdf: true);
        }
        catch (ArgumentException ex)
        {
            throw new BusinessRuleException("invalid_file", ex.Message);
        }

        var key = $"fee-statements/{statementId}/{Guid.NewGuid()}{validated.Extension}";
        using (var content = new MemoryStream(validated.Bytes, writable: false))
        {
            await _blob.UploadAsync(content, key, validated.ContentType, ReceiptsContainer);
        }

        var now = DateTime.UtcNow;
        var row = new FeeStatementReceipt
        {
            StatementId = statementId,
            TradieId = tradieId,
            DeclaredAmount = amount,
            ReceiptFileKey = key,
            ReceiptHash = hash,
            Status = FeeReceiptStatus.Submitted,
            SubmittedAtUtc = now,
        };
        statement.Receipts.Add(row);
        statement.Status = FeeStatementRules.StatusFor(statement, statement.Receipts, now);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException dbEx) when (dbEx is not DbUpdateConcurrencyException)
        {
            // Lost a race on the unique hash index. Drop the orphaned blob and report it as a duplicate.
            _db.ChangeTracker.Clear();
            try { await _blob.DeleteAsync(key, ReceiptsContainer); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not delete orphaned fee receipt blob {Key}", key); }
            throw DuplicateReceipt();
        }

        _logger.LogInformation(
            "Fee receipt {ReceiptId} ({Amount}) submitted for statement {StatementId} by {TradieId}.",
            row.Id, amount, statementId, tradieId);

        await _notifications.SendToStaffAsync(new StaffAlert(
            EventKey: NotificationEvents.FeeReceiptAwaitingVerification,
            EntityKey: $"fee-receipt:{row.Id}",
            Heading: $"Fee receipt awaiting verification — statement #{statementId}",
            Body: $"A tradie uploaded a receipt for {Format(amount)} against fee statement #{statementId}. Check the bank account and verify the amount received.",
            Rows:
            [
                new EmailSummaryRow("Statement", $"#{statementId}"),
                new EmailSummaryRow("Declared amount", Format(amount), Emphasize: true),
            ],
            AdminPath: "/fee-statements"), ct);

        _db.ChangeTracker.Clear();
        var fresh = await _db.FeeStatements.AsNoTracking().FirstAsync(s => s.Id == statementId, ct);
        return await BuildDetailAsync(fresh, tradieView: true, ct);
    }

    // ── Staff ────────────────────────────────────────────────────────────────

    public async Task<List<FeeStatementSummaryDto>> ListAsync(
        FeeStatementStatus? status, int take, CancellationToken ct = default)
    {
        var query = _db.FeeStatements.AsNoTracking().AsQueryable();
        if (status.HasValue)
        {
            var wanted = status.Value;
            query = query.Where(s => s.Status == wanted);
        }

        var rows = await query
            .OrderByDescending(s => s.PeriodEndUtc)
            .ThenBy(s => s.Id)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);
        return await SummariesAsync(rows, withTradie: true, ct);
    }

    public async Task<FeeStatementDetailDto> GetAsync(int statementId, CancellationToken ct = default)
    {
        var statement = await _db.FeeStatements.AsNoTracking().FirstOrDefaultAsync(s => s.Id == statementId, ct)
            ?? throw new KeyNotFoundException($"Statement {statementId} not found.");
        return await BuildDetailAsync(statement, tradieView: false, ct);
    }

    public async Task<FeeStatementDetailDto> VerifyReceiptAsync(
        int statementId, int receiptId, string staffUserId, decimal amountReceived, CancellationToken ct = default)
    {
        if (amountReceived <= 0m || amountReceived != Math.Round(amountReceived, 2))
            throw new BusinessRuleException("invalid_amount", "Enter the amount received, in dollars and cents.");

        var (statement, row) = await LoadSubmittedReceiptAsync(statementId, receiptId, ct);
        var oldStatus = statement.Status;
        var oldVerified = statement.AmountVerified;
        var now = DateTime.UtcNow;

        row.Status = FeeReceiptStatus.Verified;
        row.VerifiedAmount = amountReceived;
        row.RejectReason = null;
        row.ReviewedAtUtc = now;
        row.ReviewedByUserId = staffUserId;
        ApplyTotals(statement, now);
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(staffUserId, "fee_statement.verify", "FeeStatement", statementId.ToString(),
            new { Status = oldStatus.ToString(), AmountVerified = oldVerified },
            new
            {
                Status = statement.Status.ToString(),
                statement.AmountVerified,
                ReceiptId = receiptId,
                DeclaredAmount = row.DeclaredAmount,
                AmountReceived = amountReceived,
            }, ct: ct);

        var balance = FeeStatementRules.Balance(statement);
        var surplus = FeeStatementRules.Surplus(statement);
        var body = statement.Status == FeeStatementStatus.Settled
            ? $"We received {Format(amountReceived)}. Your fee statement #{statementId} is paid in full."
              + (surplus > 0m ? $" The extra {Format(surplus)} is kept as credit for your next statement." : string.Empty)
            : $"We received {Format(amountReceived)} towards fee statement #{statementId}. {Format(balance)} is still to pay.";
        await NotifyTradieAsync(NotificationEvents.FeeReceiptVerified, statement.TradieId, "Fee payment received", body, statementId, ct);

        return await BuildDetailAsync(await FreshAsync(statementId, ct), tradieView: false, ct);
    }

    public async Task<FeeStatementDetailDto> RejectReceiptAsync(
        int statementId, int receiptId, string staffUserId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("reason_required", "A reason is required when rejecting a receipt.");

        var (statement, row) = await LoadSubmittedReceiptAsync(statementId, receiptId, ct);
        var oldStatus = statement.Status;
        var now = DateTime.UtcNow;

        row.Status = FeeReceiptStatus.Rejected;
        row.VerifiedAmount = null;
        row.RejectReason = reason.Trim();
        row.ReviewedAtUtc = now;
        row.ReviewedByUserId = staffUserId;
        ApplyTotals(statement, now);
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(staffUserId, "fee_statement.reject", "FeeStatement", statementId.ToString(),
            new { Status = oldStatus.ToString() },
            new { Status = statement.Status.ToString(), ReceiptId = receiptId, Reason = row.RejectReason }, ct: ct);

        await NotifyTradieAsync(NotificationEvents.FeeReceiptRejected, statement.TradieId, "Fee receipt rejected",
            $"Your receipt for fee statement #{statementId} was rejected: {row.RejectReason}. Please upload a new one.",
            statementId, ct);

        return await BuildDetailAsync(await FreshAsync(statementId, ct), tradieView: false, ct);
    }

    // ── Shared pieces ────────────────────────────────────────────────────────

    /// <summary>Recomputes the verified total and status from the receipts as they now stand.</summary>
    private static void ApplyTotals(FeeStatement statement, DateTime now)
    {
        statement.AmountVerified = FeeStatementRules.VerifiedTotal(statement.Receipts);
        statement.Status = FeeStatementRules.StatusFor(statement, statement.Receipts, now);
        if (statement.Status == FeeStatementStatus.Settled && statement.SettledAtUtc == null)
            statement.SettledAtUtc = now;
    }

    private async Task<(FeeStatement Statement, FeeStatementReceipt Row)> LoadSubmittedReceiptAsync(
        int statementId, int receiptId, CancellationToken ct)
    {
        var statement = await _db.FeeStatements.Include(s => s.Receipts)
            .FirstOrDefaultAsync(s => s.Id == statementId, ct)
            ?? throw new KeyNotFoundException($"Statement {statementId} not found.");
        var row = statement.Receipts.FirstOrDefault(r => r.Id == receiptId)
            ?? throw new KeyNotFoundException($"Receipt {receiptId} not found.");
        if (row.Status != FeeReceiptStatus.Submitted)
            throw new BusinessRuleException("receipt_not_submitted",
                $"Receipt {receiptId} is '{row.Status}' — only a submitted receipt can be reviewed.");
        return (statement, row);
    }

    private async Task<FeeStatement> FreshAsync(int statementId, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        return await _db.FeeStatements.AsNoTracking().FirstAsync(s => s.Id == statementId, ct);
    }

    private static BusinessRuleException DuplicateReceipt() =>
        new("duplicate_receipt", "This receipt has already been uploaded. Upload the original bank receipt for this payment.");

    private static bool HasAccount(PaymentSettingsSnapshot s) =>
        !string.IsNullOrWhiteSpace(s.AccountName) && !string.IsNullOrWhiteSpace(s.AccountNumber);

    private Task NotifyTradieAsync(
        string eventKey, string tradieId, string title, string body, int statementId, CancellationToken ct) =>
        _notifications.NotifyAsync(eventKey, tradieId, title, body,
            new Dictionary<string, string> { ["statementId"] = statementId.ToString() }, ct: ct);

    /// <summary>List rows with job and pending-receipt counts and, for staff, the tradie's name.</summary>
    private async Task<List<FeeStatementSummaryDto>> SummariesAsync(
        IReadOnlyList<FeeStatement> statements, bool withTradie, CancellationToken ct)
    {
        if (statements.Count == 0) return new List<FeeStatementSummaryDto>();
        var ids = statements.Select(s => s.Id).ToList();

        var jobCounts = await _db.FeeLedgerEntries.AsNoTracking()
            .Where(e => e.StatementId != null && ids.Contains(e.StatementId.Value))
            .GroupBy(e => e.StatementId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var pending = await _db.FeeStatementReceipts.AsNoTracking()
            .Where(r => ids.Contains(r.StatementId) && r.Status == FeeReceiptStatus.Submitted)
            .GroupBy(r => r.StatementId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        Dictionary<string, string> names = new();
        if (withTradie)
        {
            var tradieIds = statements.Select(s => s.TradieId).Distinct().ToList();
            var users = await _db.Users.AsNoTracking()
                .Where(u => tradieIds.Contains(u.Id))
                .Select(u => new { u.Id, u.FirstName, u.LastName })
                .ToListAsync(ct);
            names = users.ToDictionary(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim());
        }

        return statements.Select(s => ToSummary(
            new FeeStatementSummaryDto(), s,
            jobCounts.GetValueOrDefault(s.Id), pending.GetValueOrDefault(s.Id),
            withTradie, names)).ToList();
    }

    private T ToSummary<T>(
        T dto, FeeStatement s, int jobCount, int pendingReceipts, bool withTradie, IReadOnlyDictionary<string, string> names)
        where T : FeeStatementSummaryDto
    {
        dto.Id = s.Id;
        dto.Currency = Currency;
        dto.PeriodStartUtc = s.PeriodStartUtc;
        dto.PeriodEndUtc = s.PeriodEndUtc;
        dto.DueAtUtc = s.DueAtUtc;
        dto.Status = s.Status.ToString();
        dto.JobCount = jobCount;
        dto.TotalDue = s.TotalDue;
        dto.CreditApplied = s.CreditApplied;
        dto.NetDue = FeeStatementRules.NetDue(s);
        dto.AmountVerified = s.AmountVerified;
        dto.Balance = FeeStatementRules.Balance(s);
        dto.PendingReceiptCount = pendingReceipts;
        dto.CreatedAtUtc = s.CreatedAtUtc;
        dto.SettledAtUtc = s.SettledAtUtc;
        if (withTradie)
        {
            dto.TradieId = s.TradieId;
            dto.TradieName = names.GetValueOrDefault(s.TradieId);
        }
        return dto;
    }

    private async Task<FeeStatementDetailDto> BuildDetailAsync(FeeStatement s, bool tradieView, CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);

        var entries = await _db.FeeLedgerEntries.AsNoTracking()
            .Where(e => e.StatementId == s.Id)
            .OrderBy(e => e.CompletedAtUtc)
            .Select(e => new
            {
                e.JobId, Title = e.Job.Title, e.CompletedAtUtc, e.LabourBase, e.HomeownerFee, e.TradieFee, e.Waived,
            })
            .ToListAsync(ct);
        var receipts = await _db.FeeStatementReceipts.AsNoTracking()
            .Where(r => r.StatementId == s.Id)
            .OrderBy(r => r.SubmittedAtUtc)
            .ToListAsync(ct);

        var names = new Dictionary<string, string>();
        if (!tradieView)
        {
            var u = await _db.Users.AsNoTracking().Where(x => x.Id == s.TradieId)
                .Select(x => new { x.FirstName, x.LastName }).FirstOrDefaultAsync(ct);
            if (u != null) names[s.TradieId] = $"{u.FirstName} {u.LastName}".Trim();
        }

        var dto = ToSummary(new FeeStatementDetailDto(), s, entries.Count,
            receipts.Count(r => r.Status == FeeReceiptStatus.Submitted), withTradie: !tradieView, names);
        dto.CanSubmitReceipt = tradieView && s.Status != FeeStatementStatus.Settled;

        if (HasAccount(settings))
        {
            dto.PayTo = new FeePayToDto
            {
                AccountName = settings.AccountName!,
                AccountNumber = settings.AccountNumber!,
                Reference = FeeStatementRules.BuildReference(settings.ReferenceFormat, s.TradieId, s.PeriodEndUtc),
            };
        }
        else
        {
            dto.ContactSupport = true;
        }

        foreach (var e in entries)
        {
            dto.Entries.Add(new FeeStatementEntryDto
            {
                JobId = e.JobId,
                JobTitle = e.Title,
                CompletedAtUtc = e.CompletedAtUtc,
                LabourBase = e.LabourBase,
                HomeownerFee = e.HomeownerFee,
                TradieFee = e.TradieFee,
                PlatformOwed = e.Waived ? 0m : e.HomeownerFee + e.TradieFee,
            });
        }

        foreach (var r in receipts)
        {
            string? url = null;
            try
            {
                url = (await _blob.GetReadSasUriAsync(r.ReceiptFileKey, ReceiptsContainer, ReceiptSasLifetime)).ToString();
            }
            catch (Exception ex)
            {
                // A missing blob must not hide the rest of the statement.
                _logger.LogError(ex, "Could not issue SAS for fee receipt {ReceiptId}", r.Id);
            }

            dto.Receipts.Add(new FeeStatementReceiptDto
            {
                Id = r.Id,
                DeclaredAmount = r.DeclaredAmount,
                Status = r.Status.ToString(),
                VerifiedAmount = r.VerifiedAmount,
                RejectReason = r.RejectReason,
                SubmittedAtUtc = r.SubmittedAtUtc,
                ReviewedAtUtc = r.ReviewedAtUtc,
                ReceiptUrl = url,
            });
        }

        return dto;
    }
}

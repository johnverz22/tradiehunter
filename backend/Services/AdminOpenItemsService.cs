using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Services;

/// <summary>W7.3: how much is waiting in each money queue, so the admin menu can hide a queue the active mode no longer uses.</summary>
public interface IAdminOpenItemsService
{
    Task<AdminOpenItemsDto> GetAsync(CancellationToken ct = default);
}

public class AdminOpenItemsService : IAdminOpenItemsService
{
    private readonly FixoDbContext _db;

    public AdminOpenItemsService(FixoDbContext db) => _db = db;

    public async Task<AdminOpenItemsDto> GetAsync(CancellationToken ct = default)
    {
        var now = System.DateTime.UtcNow;
        var adminEnabled = await VerificationSettings.IsAdminEnabledAsync(_db, ct);
        // Same predicates as the queues themselves.
        return new AdminOpenItemsDto
        {
            PendingPayments = await _db.Payments.CountAsync(
                p => p.Status == PaymentStatus.Submitted && p.Job.PaymentMode != PaymentMode.Direct, ct),
            PendingRefunds = await _db.Refunds.CountAsync(r => r.Status == RefundStatus.Pending, ct),
            PendingPayouts = await _db.TradiePayouts.CountAsync(
                p => p.Status == PayoutStatus.Pending || p.Status == PayoutStatus.Scheduled, ct),
            PendingFeeReceipts = await _db.FeeStatementReceipts.CountAsync(
                r => r.Status == FeeReceiptStatus.Submitted, ct),
            OverdueFeeStatements = await _db.FeeStatements.Where(FeeStatementRules.PastDue(now)).CountAsync(ct),
            PendingCredentials = await _db.TradieCredentials.WhereAwaitingReview(adminEnabled).CountAsync(ct),
        };
    }
}

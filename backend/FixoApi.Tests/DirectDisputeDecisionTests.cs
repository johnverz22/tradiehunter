using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;

namespace FixoApi.Tests;

/// <summary>P13: how staff settle the money on a disputed Direct job (amount due 252).</summary>
public class DirectDisputeDecisionTests
{
    private static DirectPaymentService Make(FixoApi.Data.FixoDbContext db, RecordingJobStatus status) => new(
        db, status, new FakeBlob(), new FakeNotifications(), new FakeSettings(), new FakeDisputes(db), new FakeAudit(),
        new FakeFlags(), new NoOpHub(),
        Microsoft.Extensions.Options.Options.Create(new PaymentOptions()),
        Microsoft.Extensions.Options.Options.Create(new LocaleOptions()),
        NullLogger<DirectPaymentService>.Instance);

    private static async Task AddReceiptAsync(FixoApi.Data.FixoDbContext db, decimal amount)
    {
        db.DirectPaymentReceipts.Add(new DirectPaymentReceipt
        {
            JobId = 1, HomeownerId = "ho", Amount = amount, ReceiptFileKey = "k", ReceiptHash = Guid.NewGuid().ToString("N"),
            Status = DirectReceiptStatus.Submitted, SubmittedAtUtc = DateTime.UtcNow.AddDays(-5),
        });
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(DirectDisputeDecision.Paid, JobStatus.Completed, DirectReceiptStatus.Confirmed)]
    [InlineData(DirectDisputeDecision.NotPaid, JobStatus.AwaitingPayment, DirectReceiptStatus.Rejected)]
    [InlineData(DirectDisputeDecision.CloseUnpaid, JobStatus.Cancelled, DirectReceiptStatus.Rejected)]
    public async Task Decision_settles_receipts_and_moves_the_job(
        DirectDisputeDecision decision, JobStatus expected, DirectReceiptStatus receipt)
    {
        var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        await AddReceiptAsync(db, 252m);
        var status = new RecordingJobStatus(db);

        await Make(db, status).ApplyStaffDecisionAsync(1, decision, "staff", "checked the bank statement");

        Assert.Equal(expected, (await db.Jobs.SingleAsync()).Status);
        Assert.Equal(receipt, (await db.DirectPaymentReceipts.SingleAsync()).Status);
        Assert.Equal(UserRole.Staff, status.Transitions.Single().Role);
    }

    [Theory]
    [InlineData(DirectDisputeDecision.Paid)]
    [InlineData(DirectDisputeDecision.NotPaid)]
    public async Task A_note_is_required_and_nothing_changes_without_it(DirectDisputeDecision decision)
    {
        var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.PaymentReview);
        await AddReceiptAsync(db, 100m);
        var status = new RecordingJobStatus(db);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => Make(db, status).ApplyStaffDecisionAsync(1, decision, "staff", " "));

        Assert.Equal("reason_required", ex.Code);
        Assert.Empty(status.Transitions);
        Assert.Equal(DirectReceiptStatus.Submitted, (await db.DirectPaymentReceipts.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(PaymentMode.Direct, JobStatus.AwaitingPayment, JobStatus.Completed, true)]
    [InlineData(PaymentMode.Direct, JobStatus.AwaitingPayment, JobStatus.Cancelled, true)]
    [InlineData(PaymentMode.Direct, JobStatus.PaymentReview, JobStatus.Cancelled, true)]
    [InlineData(PaymentMode.Platform, JobStatus.AwaitingPayment, JobStatus.Completed, false)]
    [InlineData(PaymentMode.Platform, JobStatus.AwaitingPayment, JobStatus.Cancelled, false)]
    [InlineData(PaymentMode.Platform, JobStatus.PaymentReview, JobStatus.Cancelled, false)]
    public void New_staff_edges_are_direct_only(PaymentMode mode, JobStatus from, JobStatus to, bool valid)
    {
        Assert.Equal(valid, JobFlowTransitions.IsValid(from, to, UserRole.Staff, 2, mode));
        Assert.False(JobFlowTransitions.IsValid(from, to, UserRole.Homeowner, 2, mode));
    }
}

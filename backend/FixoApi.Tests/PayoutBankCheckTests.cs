using FixoApi.Data;
using FixoApi.Email;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Options;
using FixoApi.Services;
using FixoApi.Services.Payout;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>13b A11 — payouts only join a batch once staff have checked the bank account name.</summary>
public class PayoutBankCheckTests
{
    private sealed class Notes : INotificationService
    {
        public List<StaffAlert> Staff { get; } = [];
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null, bool c = false,
            string? s = null, string? e = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToUserAsync(string u, string t, string b, Dictionary<string, string>? d,
            CriticalNoticeModel n, bool c = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SendPushToUserAsync(string u, string t, string b, Dictionary<string, string>? d = null,
            CancellationToken ct = default) => Task.FromResult(false);
        public Task NotifyAsync(string eventKey, string userId, string title, string body,
            Dictionary<string, string>? data = null, CriticalNoticeModel? emailNotice = null, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task SendToStaffAsync(StaffAlert alert, CancellationToken ct = default)
        { Staff.Add(alert); return Task.CompletedTask; }
    }

    private static TradiePayout Payout(string tradieId, int jobId, decimal net = 100m) => new()
    {
        TradieId = tradieId, JobId = jobId, GrossAmount = net, NetAmount = net, Status = PayoutStatus.Pending,
        BankAccountName = tradieId, BankAccountNumber = "01-0001-0000001-00",
    };

    private static async Task<(PayoutService Sut, FixoDbContext Db, Notes Notes)> SetUpAsync(
        params (string TradieId, bool Verified)[] tradies)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var jobId = 1;
        foreach (var (id, verified) in tradies)
        {
            db.Users.Add(new ApplicationUser { Id = id, UserName = id, Email = $"{id}@test.nz", FirstName = id, LastName = "T" });
            db.TradieProfiles.Add(new TradieProfile { UserId = id, TradeType = "Plumber", BankAccountVerified = verified });
            db.TradiePayouts.Add(Payout(id, jobId++));
        }
        await db.SaveChangesAsync();
        var notes = new Notes();
        var sut = new PayoutService(db,
            Microsoft.Extensions.Options.Options.Create(new PayoutOptions()),
            Microsoft.Extensions.Options.Options.Create(new LocaleOptions { DefaultCurrency = "NZD" }),
            notes, NullLogger<PayoutService>.Instance);
        return (sut, db, notes);
    }

    [Fact]
    public async Task Only_checked_accounts_join_the_batch_and_the_rest_stay_pending()
    {
        var (sut, db, notes) = await SetUpAsync(("ok", true), ("held", false));
        using var _ = db;

        var batch = await sut.CreateBatchAsync();

        Assert.NotNull(batch);
        Assert.Equal(1, batch!.PayoutCount);
        Assert.Equal(PayoutStatus.Scheduled, db.TradiePayouts.Single(p => p.TradieId == "ok").Status);
        Assert.Equal(PayoutStatus.Pending, db.TradiePayouts.Single(p => p.TradieId == "held").Status);
        Assert.Equal(2, notes.Staff.Count);
        Assert.Contains(notes.Staff, a => a.Heading.StartsWith("Payouts held"));
    }

    [Fact]
    public async Task No_batch_is_made_when_every_account_is_unchecked_but_staff_are_told()
    {
        var (sut, db, notes) = await SetUpAsync(("a", false), ("b", false));
        using var _ = db;

        Assert.Null(await sut.CreateBatchAsync());

        Assert.All(db.TradiePayouts, p => Assert.Equal(PayoutStatus.Pending, p.Status));
        var alert = Assert.Single(notes.Staff);
        Assert.Contains("2 payout(s)", alert.Body);
    }

    [Fact]
    public async Task A_held_payout_joins_the_next_batch_once_the_account_is_checked()
    {
        var (sut, db, _) = await SetUpAsync(("held", false));
        using var _ = db;
        Assert.Null(await sut.CreateBatchAsync());

        db.TradieProfiles.Single().BankAccountVerified = true;
        await db.SaveChangesAsync();
        var batch = await sut.CreateBatchAsync();

        Assert.NotNull(batch);
        Assert.Equal(PayoutStatus.Scheduled, db.TradiePayouts.Single().Status);
    }

    [Fact]
    public async Task All_checked_means_no_held_alert()
    {
        var (sut, db, notes) = await SetUpAsync(("a", true));
        using var _ = db;
        await sut.CreateBatchAsync();
        Assert.DoesNotContain(notes.Staff, a => a.Heading.StartsWith("Payouts held"));
    }

    [Fact]
    public async Task The_queue_shows_whether_the_account_is_checked()
    {
        var (sut, db, _) = await SetUpAsync(("ok", true), ("held", false));
        using var _ = db;
        var page = await sut.GetPendingPayoutsAsync(1, 10);
        Assert.True(page.Items.Single(i => i.TradieId == "ok").BankAccountVerified);
        Assert.False(page.Items.Single(i => i.TradieId == "held").BankAccountVerified);
    }
}

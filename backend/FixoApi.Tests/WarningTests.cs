using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;

namespace FixoApi.Tests;

/// <summary>P14 Phase 5 (W5.5): dispute deadline, once only, ownership, and the counter after a withdrawal.</summary>
public class WarningTests
{
    private static async Task<(FixoDbContext Db, WarningService Svc, FakeNotifications Notes)> SetupAsync(
        DateTime? deadline = null, int counter = 3)
    {
        var db = NewDb();
        await SeedDirectJobAsync(db, JobStatus.Completed);
        db.AccountFlags.Add(new AccountFlag
        {
            Id = 7, UserId = "tr", Type = AccountFlagType.Manual, Counter = counter, ThresholdHit = counter >= 3,
        });
        db.UserWarnings.Add(new UserWarning
        {
            Id = 1, UserId = "tr", FlagId = 7, Reason = "No licence card on site",
            DisputeDeadlineUtc = deadline ?? DateTime.UtcNow.AddDays(1),
        });
        await db.SaveChangesAsync();
        var notes = new FakeNotifications();
        var svc = new WarningService(db, new FakeBlob(), notes, new FakeAudit(), new ConfigurationBuilder().Build());
        return (db, svc, notes);
    }

    private static Task<WarningDto> DisputeAsync(WarningService svc, string user = "tr", params IFormFile[] files) =>
        svc.DisputeAsync(1, user, "I showed it on arrival.", files);

    private static IFormFile File(string contentType, int bytes = 10) =>
        new FormFile(new MemoryStream(new byte[bytes]), 0, bytes, "files", "../a b.png")
        {
            Headers = new HeaderDictionary(), ContentType = contentType,
        };

    private static Task<WarningDto> DecideAsync(WarningService svc, string outcome) =>
        svc.DecideAsync(1, "staff", new DecideWarningRequest { Outcome = outcome, Note = "Checked." });

    [Fact]
    public async Task Dispute_before_the_deadline_stores_files_and_alerts_staff()
    {
        var (db, svc, notes) = await SetupAsync();

        var view = await DisputeAsync(svc, files: [File("image/png")]);

        Assert.False(view.CanDispute);
        Assert.Single(view.AttachmentUrls);
        Assert.StartsWith("warnings/1/", (await db.UserWarnings.SingleAsync()).DisputeFileKeys);
        Assert.Equal(1, notes.StaffAlerts);
    }

    [Fact]
    public async Task Dispute_after_the_deadline_or_twice_is_refused()
    {
        var (_, late, _) = await SetupAsync(deadline: DateTime.UtcNow.AddMinutes(-1));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => DisputeAsync(late));
        Assert.Equal(WarningService.WindowClosedCode, ex.Code);

        var (_, svc, _) = await SetupAsync();
        await DisputeAsync(svc);
        ex = await Assert.ThrowsAsync<BusinessRuleException>(() => DisputeAsync(svc));
        Assert.Equal(WarningService.AlreadyDisputedCode, ex.Code);
    }

    [Fact]
    public async Task Another_users_warning_and_bad_files_are_refused()
    {
        var (_, svc, _) = await SetupAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => DisputeAsync(svc, "ho"));
        var type = await Assert.ThrowsAsync<BusinessRuleException>(
            () => DisputeAsync(svc, files: [File("text/html")]));
        var many = await Assert.ThrowsAsync<BusinessRuleException>(() => DisputeAsync(svc,
            files: Enumerable.Range(0, WarningService.MaxFiles + 1).Select(_ => File("image/png")).ToArray()));

        Assert.Equal(WarningService.InvalidCode, type.Code);
        Assert.Equal(WarningService.InvalidCode, many.Code);
    }

    [Theory]
    [InlineData("Withdrawn", 3, 2, false, false)]
    [InlineData("Withdrawn", 1, 0, false, true)]
    [InlineData("Upheld", 3, 3, true, false)]
    public async Task Decision_moves_the_counter_only_on_withdrawal(
        string outcome, int before, int after, bool threshold, bool resolved)
    {
        var (db, svc, notes) = await SetupAsync(counter: before);

        var view = await DecideAsync(svc, outcome);

        var flag = await db.AccountFlags.SingleAsync();
        Assert.Equal(outcome, view.Outcome);
        Assert.Equal((after, threshold, resolved), (flag.Counter, flag.ThresholdHit, flag.Resolved));
        Assert.Single(notes.Sent);
        var again = await Assert.ThrowsAsync<BusinessRuleException>(() => DecideAsync(svc, "Withdrawn"));
        Assert.Equal(WarningService.ClosedCode, again.Code);
    }
}

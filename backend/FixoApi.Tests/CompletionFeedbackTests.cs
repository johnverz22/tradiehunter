using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;

namespace FixoApi.Tests;

/// <summary>P14 Phase 4 (R4.4): completion feedback and reports.</summary>
public class CompletionFeedbackTests
{
    private static async Task<(FixoDbContext Db, CompletionFeedbackService Svc, FakeNotifications Notes)> SetupAsync(
        bool insured = true, JobStatus status = JobStatus.Completed)
    {
        var db = NewDb();
        await SeedDirectJobAsync(db, status);
        (await db.TradieProfiles.SingleAsync()).HasInsurance = insured;
        await db.SaveChangesAsync();
        var notes = new FakeNotifications();
        return (db, new CompletionFeedbackService(db, notes), notes);
    }

    private static Task<CompletionFeedbackDto> SendAsync(
        CompletionFeedbackService svc, string? answer, string? concern = null, string user = "ho") =>
        svc.SubmitAsync(1, user, new CompletionFeedbackRequest { InsuranceAnswer = answer, Concern = concern });

    [Theory]
    [InlineData(true, "No", null, TradieReportType.InsuranceNotShown)]
    [InlineData(false, "No", null, null)]
    [InlineData(true, "Yes", null, null)]
    [InlineData(true, "DidNotAsk", null, null)]
    [InlineData(false, null, "No licence card", TradieReportType.CredentialConcern)]
    public async Task Report_is_made_only_when_it_should_be(
        bool insured, string? answer, string? concern, TradieReportType? expected)
    {
        var (db, svc, notes) = await SetupAsync(insured);

        var view = await SendAsync(svc, answer, concern);

        Assert.False(view.CanSubmit);
        Assert.Equal(expected, (await db.TradieReports.SingleOrDefaultAsync())?.Type);
        Assert.Equal(expected == null ? 0 : 1, notes.StaffAlerts);
    }

    [Fact]
    public async Task Only_once_per_job()
    {
        var (db, svc, _) = await SetupAsync();
        await SendAsync(svc, "Yes");

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => SendAsync(svc, "No"));

        Assert.Equal(CompletionFeedbackService.AlreadySentCode, ex.Code);
        Assert.Empty(await db.TradieReports.ToListAsync());
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("other")]
    public async Task Only_the_booking_homeowner(string user)
    {
        var (_, svc, _) = await SetupAsync();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => SendAsync(svc, "No", user: user));
    }

    [Fact]
    public async Task Unfinished_job_and_empty_answer_are_refused()
    {
        var (_, svc, _) = await SetupAsync(status: JobStatus.InProgress);

        var early = await Assert.ThrowsAsync<BusinessRuleException>(() => SendAsync(svc, "No"));
        var empty = await Assert.ThrowsAsync<BusinessRuleException>(() => SendAsync(svc, null, "  "));

        Assert.Equal(CompletionFeedbackService.UnavailableCode, early.Code);
        Assert.Equal(CompletionFeedbackService.InvalidCode, empty.Code);
    }
}

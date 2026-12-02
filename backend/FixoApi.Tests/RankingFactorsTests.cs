using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using Xunit;
using Job = FixoApi.Models.Job;

namespace FixoApi.Tests;

/// <summary>
/// 13b R1 — the new ranking factors: hours fit, responsiveness, reliability, trust extras and
/// current load. The first block tests the pure rule on plain numbers; the second runs two or
/// three otherwise identical tradies through the real ranking so only one factor differs.
/// </summary>
public class RankingFactorsTests
{
    // Monday 1 March 2027, 10:00 in New Zealand (NZDT, UTC+13) is Sunday 21:00 UTC.
    private static readonly DateTimeOffset MondayTenAmNz = new(2027, 2, 28, 21, 0, 0, TimeSpan.Zero);

    private static (int, TimeSpan, TimeSpan) Window(int weekday, int fromHour, int toHour) =>
        (weekday, TimeSpan.FromHours(fromHour), TimeSpan.FromHours(toHour));

    // ---- Pure rule ----

    [Fact]
    public void The_weights_add_up_to_one()
    {
        var total = MatchScoring.WeightDistance + MatchScoring.WeightRating + MatchScoring.WeightHours
                  + MatchScoring.WeightResponsiveness + MatchScoring.WeightReliability
                  + MatchScoring.WeightTrust + MatchScoring.WeightLoad;
        Assert.Equal(1.0, total, 10);
    }

    [Fact]
    public void A_perfect_tradie_scores_one_and_a_flexible_job_still_scores_one()
    {
        var perfect = new MatchFactors(1, 1, 1, 1, 1, 1, 1);
        Assert.Equal(1.0, MatchScoring.Score(perfect, jobIsScheduled: true), 10);
        Assert.Equal(1.0, MatchScoring.Score(perfect, jobIsScheduled: false), 10);
    }

    [Fact]
    public void A_flexible_job_ignores_hours_and_load()
    {
        var a = new MatchFactors(0.5, 0.5, Hours: 1, 0.5, 0.5, 0.5, Load: 1);
        var b = new MatchFactors(0.5, 0.5, Hours: 0, 0.5, 0.5, 0.5, Load: 0);
        Assert.Equal(MatchScoring.Score(a, false), MatchScoring.Score(b, false), 10);
        Assert.True(MatchScoring.Score(a, true) > MatchScoring.Score(b, true));
    }

    [Fact]
    public void A_tradie_with_no_history_gets_the_prior_not_zero()
    {
        Assert.Equal(MatchScoring.ResponsivenessPrior, MatchScoring.Responsiveness(0, 0), 10);
        Assert.Equal(MatchScoring.ReliabilityPrior, MatchScoring.Reliability(0, 0), 10);
    }

    [Fact]
    public void History_moves_the_score_the_right_way_and_never_leaves_zero_to_one()
    {
        Assert.True(MatchScoring.Responsiveness(20, 20) > MatchScoring.ResponsivenessPrior);
        Assert.True(MatchScoring.Responsiveness(0, 20) < MatchScoring.ResponsivenessPrior);
        Assert.True(MatchScoring.Reliability(20, 0) > MatchScoring.ReliabilityPrior);
        Assert.True(MatchScoring.Reliability(0, 20) < MatchScoring.ReliabilityPrior);
        Assert.InRange(MatchScoring.Responsiveness(0, 1000), 0, 1);
        Assert.InRange(MatchScoring.Reliability(1000, 0), 0, 1);
    }

    [Fact]
    public void One_cancellation_dents_a_short_record_more_than_a_long_one()
    {
        Assert.True(MatchScoring.Reliability(2, 1) < MatchScoring.Reliability(40, 1));
    }

    [Theory]
    [InlineData(false, 0, 0.0)]
    [InlineData(true, 0, 0.6)]
    [InlineData(false, 2, 0.4)]
    [InlineData(true, 2, 1.0)]
    [InlineData(true, 9, 1.0)]
    public void Trust_is_insurance_plus_up_to_two_certifications(bool insured, int certs, double expected) =>
        Assert.Equal(expected, MatchScoring.Trust(insured, certs), 10);

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(1, 0.5)]
    [InlineData(3, 0.25)]
    public void Load_falls_as_the_day_fills_up(int booked, double expected) =>
        Assert.Equal(expected, MatchScoring.Load(booked), 10);

    [Fact]
    public void Hours_fit_is_one_inside_the_window()
    {
        Assert.Equal(1.0, MatchScoring.HoursFit([Window(1, 8, 17)], MondayTenAmNz, MondayTenAmNz.AddHours(2)));
    }

    [Fact]
    public void Hours_fit_takes_the_day_in_New_Zealand_not_UTC()
    {
        // The same instant is Sunday in UTC. A Monday window must still match it.
        Assert.Equal(DayOfWeek.Sunday, MondayTenAmNz.UtcDateTime.DayOfWeek);
        Assert.Equal(1.0, MatchScoring.HoursFit([Window(1, 8, 17)], MondayTenAmNz, null));
        Assert.Equal(0.0, MatchScoring.HoursFit([Window(0, 8, 17)], MondayTenAmNz, null));
    }

    [Theory]
    [InlineData(18, 20)] // works Monday, but not at ten
    [InlineData(11, 17)]
    public void Hours_fit_is_half_on_a_working_day_outside_the_hours(int fromHour, int toHour) =>
        Assert.Equal(0.5, MatchScoring.HoursFit([Window(1, fromHour, toHour)], MondayTenAmNz, MondayTenAmNz.AddHours(1)));

    [Fact]
    public void Hours_fit_needs_the_whole_job_inside_the_window()
    {
        // 10:00 to 13:00 does not fit a window that closes at noon.
        Assert.Equal(0.5, MatchScoring.HoursFit([Window(1, 8, 12)], MondayTenAmNz, MondayTenAmNz.AddHours(3)));
    }

    [Fact]
    public void Hours_fit_uses_the_best_of_several_windows_on_the_day()
    {
        Assert.Equal(1.0, MatchScoring.HoursFit([Window(1, 6, 9), Window(1, 9, 12)], MondayTenAmNz, MondayTenAmNz.AddHours(1)));
    }

    [Fact]
    public void Hours_fit_is_half_when_the_job_runs_past_midnight()
    {
        var late = MondayTenAmNz.AddHours(13); // 23:00 NZ Monday
        Assert.Equal(0.5, MatchScoring.HoursFit([Window(1, 8, 23)], late, late.AddHours(3)));
    }

    // ---- Through the real ranking ----

    private static Point Akl() => new(174.7633, -36.8485) { SRID = 4326 };

    private static async Task<(FixoDbContext Db, MatchingService Sut, Job Job)> SetUpAsync(
        DateTimeOffset? start, params string[] tradies)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Services.Add(new Service { Id = 1, Name = "Plumbing", Category = TradeCategory.Plumber });
        db.Users.Add(new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" });

        var profileId = 1;
        foreach (var id in tradies)
        {
            db.Users.Add(new ApplicationUser
            {
                Id = id, UserName = id, Email = $"{id}@test.nz", FirstName = id, LastName = "T",
                CreatedAtUtc = DateTime.UtcNow.AddDays(-200), // established, so the new-tradie boost stays out of the way
            });
            db.TradieProfiles.Add(new TradieProfile
            {
                Id = profileId, UserId = id, TradeType = "Plumber", IsVerified = true, IsAvailable = true, Location = Akl(),
            });
            db.TradieRates.Add(new TradieRate { TradieProfileId = profileId, ServiceId = 1, HourlyRate = 90m });
            profileId++;
        }

        var job = new Job
        {
            Id = 1, HomeownerId = "ho", Title = "Tap", Category = TradeCategory.Plumber, ServiceId = 1,
            Status = JobStatus.Requested, Location = Akl(), OpenToBoard = true,
            ScheduledStartUtc = start, ScheduledEndUtc = start?.AddHours(2),
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var sut = new MatchingService(db, null!, null!, null!, null!,
            new ConfigurationBuilder().Build(), NullLogger<MatchingService>.Instance);
        return (db, sut, job);
    }

    private static int nextJobId = 100;

    private static Job PastJob(string tradie, JobStatus status, bool cancelledByTradie = false,
        DateTimeOffset? start = null, int ageDays = 0) => new()
    {
        CreatedAtUtc = DateTime.UtcNow.AddDays(-ageDays),
        Id = Interlocked.Increment(ref nextJobId), HomeownerId = "ho", Title = "Old", Category = TradeCategory.Plumber,
        ServiceId = 1, Status = status, Location = Akl(), MatchedTradieId = tradie,
        CancelledByUserId = cancelledByTradie ? tradie : null, ScheduledStartUtc = start,
    };

    private static JobOffer Offer(string tradie, OfferResponse response) => new()
    {
        JobId = 1, TradieId = tradie, Response = response, ExpiresAtUtc = DateTime.UtcNow,
    };

    /// <summary>An answered offer sent <paramref name="ageDays"/> ago with a 10 minute window, answered after <paramref name="repliedAfterMinutes"/>.</summary>
    private static JobOffer Reply(string tradie, double repliedAfterMinutes, int ageDays = 0, OfferResponse response = OfferResponse.Accepted)
    {
        var sent = DateTime.UtcNow.AddDays(-ageDays);
        return new JobOffer
        {
            JobId = 1, TradieId = tradie, Response = response, OfferedAtUtc = sent,
            ExpiresAtUtc = sent.AddMinutes(10), RespondedAtUtc = sent.AddMinutes(repliedAfterMinutes),
        };
    }

    private static List<string> Order(List<DTOs.RankedTradieDto> ranked) => ranked.Select(r => r.TradieId).ToList();

    [Fact]
    public async Task A_tradie_who_completes_jobs_outranks_one_who_cancels_them()
    {
        var (db, sut, job) = await SetUpAsync(null, "steady", "flaky");
        using var _ = db;
        for (var i = 0; i < 3; i++)
        {
            db.Jobs.Add(PastJob("steady", JobStatus.Completed));
            db.Jobs.Add(PastJob("flaky", JobStatus.Cancelled, cancelledByTradie: true));
        }
        await db.SaveChangesAsync();

        Assert.Equal(new[] { "steady", "flaky" }, Order(await sut.RankTradiesAsync(job)));
    }

    [Fact]
    public async Task A_homeowner_cancellation_does_not_count_against_the_tradie()
    {
        var (db, sut, job) = await SetUpAsync(null, "a", "b");
        using var _ = db;
        for (var i = 0; i < 4; i++)
            db.Jobs.Add(PastJob("a", JobStatus.Cancelled, cancelledByTradie: false));
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(ranked[0].Score, ranked[1].Score);
    }

    [Fact]
    public async Task A_tradie_who_answers_offers_outranks_one_who_lets_them_time_out()
    {
        var (db, sut, job) = await SetUpAsync(null, "quick", "silent");
        using var _ = db;
        for (var i = 0; i < 4; i++)
        {
            db.JobOffers.Add(Offer("quick", i % 2 == 0 ? OfferResponse.Accepted : OfferResponse.Declined));
            db.JobOffers.Add(Offer("silent", OfferResponse.TimedOut));
        }
        await db.SaveChangesAsync();

        Assert.Equal(new[] { "quick", "silent" }, Order(await sut.RankTradiesAsync(job)));
    }

    [Fact]
    public async Task Offers_the_tradie_did_not_control_are_ignored()
    {
        var (db, sut, job) = await SetUpAsync(null, "a", "b");
        using var _ = db;
        foreach (var r in new[] { OfferResponse.Withdrawn, OfferResponse.Superseded, OfferResponse.JobClosed, OfferResponse.Pending })
            db.JobOffers.Add(Offer("a", r));
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(ranked[0].Score, ranked[1].Score);
    }

    [Fact]
    public async Task An_insured_tradie_with_certifications_outranks_one_without()
    {
        var (db, sut, job) = await SetUpAsync(null, "plain", "trusted");
        using var _ = db;
        var trusted = await db.TradieProfiles.SingleAsync(p => p.UserId == "trusted");
        trusted.HasInsurance = true;
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = trusted.Id, Type = CredentialType.Certification, Status = CredentialStatus.Approved,
            FileKey = "k", OriginalFileName = "c.pdf",
        });
        // A pending certification must not count.
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = trusted.Id, Type = CredentialType.Certification, Status = CredentialStatus.Pending,
            FileKey = "k2", OriginalFileName = "c2.pdf",
        });
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(new[] { "trusted", "plain" }, Order(ranked));
        Assert.Equal(0.8, ranked[0].Factors.Trust, 3); // 0.6 insured + 0.4 x (1 of 2 certs)
    }

    [Fact]
    public async Task A_tradie_working_that_day_and_hour_outranks_one_who_is_off_that_day()
    {
        var (db, sut, job) = await SetUpAsync(MondayTenAmNz, "free", "off", "late");
        using var _ = db;
        db.TradieSchedules.AddRange(
            new TradieSchedule { TradieProfileId = 1, Weekday = 1, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(17) },
            new TradieSchedule { TradieProfileId = 2, Weekday = 3, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(17) },
            new TradieSchedule { TradieProfileId = 3, Weekday = 1, StartTime = TimeSpan.FromHours(18), EndTime = TimeSpan.FromHours(20) });
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(new[] { "free", "late", "off" }, Order(ranked));
        Assert.Equal(1.0, ranked[0].HoursFit);
        Assert.Equal(0.5, ranked[1].HoursFit);
        Assert.True(ranked[1].ScheduleMatch);   // a working day still counts as a day match
        Assert.Equal(0.0, ranked[2].HoursFit);
        Assert.False(ranked[2].ScheduleMatch);
    }

    [Fact]
    public async Task A_tradie_with_a_free_day_outranks_one_already_booked_that_day()
    {
        var (db, sut, job) = await SetUpAsync(MondayTenAmNz, "busy", "free");
        using var _ = db;
        db.Jobs.Add(PastJob("busy", JobStatus.Booked, start: MondayTenAmNz.AddHours(4)));
        // Booked on another day does not count.
        db.Jobs.Add(PastJob("free", JobStatus.Booked, start: MondayTenAmNz.AddDays(2)));
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(new[] { "free", "busy" }, Order(ranked));
        Assert.Equal(0.5, ranked[1].Factors.Load);
        Assert.Equal(1.0, ranked[0].Factors.Load);
    }

    [Fact]
    public async Task A_flexible_job_reports_no_hours_or_load_and_ignores_them()
    {
        var (db, sut, job) = await SetUpAsync(null, "a", "b");
        using var _ = db;
        db.TradieSchedules.Add(new TradieSchedule { TradieProfileId = 1, Weekday = 1, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(17) });
        db.Jobs.Add(PastJob("b", JobStatus.Booked, start: MondayTenAmNz));
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.All(ranked, r => { Assert.Null(r.Factors.Hours); Assert.Null(r.Factors.Load); });
        Assert.Equal(ranked[0].Score, ranked[1].Score);
    }

    [Fact]
    public async Task A_new_tradie_is_not_ranked_below_a_tradie_with_a_poor_record()
    {
        var (db, sut, job) = await SetUpAsync(null, "new", "poor");
        using var _ = db;
        for (var i = 0; i < 3; i++)
        {
            db.Jobs.Add(PastJob("poor", JobStatus.Cancelled, cancelledByTradie: true));
            db.JobOffers.Add(Offer("poor", OfferResponse.TimedOut));
        }
        await db.SaveChangesAsync();

        Assert.Equal(new[] { "new", "poor" }, Order(await sut.RankTradiesAsync(job)));
    }

    // ---- Response speed, history window, new-tradie boost ----

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(5, 0.5)]
    [InlineData(10, 0.0)]
    [InlineData(30, 0.0)]  // after the window: clamped
    [InlineData(-3, 1.0)]  // before the offer: clamped
    public void Speed_is_one_for_an_instant_reply_and_zero_at_the_end_of_the_window(double minutes, double expected)
    {
        var sent = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, MatchScoring.Speed(sent, sent.AddMinutes(10), sent.AddMinutes(minutes)), 10);
    }

    [Fact]
    public void Speed_of_an_empty_window_is_zero()
    {
        var t = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0.0, MatchScoring.Speed(t, t, t));
    }

    [Fact]
    public void A_faster_replier_scores_higher_with_the_same_answered_share()
    {
        Assert.True(MatchScoring.Responsiveness(5, 5, speedTotal: 4.5, speedSamples: 5)
                  > MatchScoring.Responsiveness(5, 5, speedTotal: 0.5, speedSamples: 5));
    }

    [Fact]
    public void No_timed_replies_leaves_the_prior_untouched()
    {
        Assert.Equal(MatchScoring.ResponsivenessPrior, MatchScoring.Responsiveness(0, 0, 0, 0), 10);
    }

    [Theory]
    [InlineData(0, 0, MatchScoring.NewTradieBoostMax)]
    [InlineData(30, 0, MatchScoring.NewTradieBoostMax / 2)]
    [InlineData(60, 0, 0.0)]
    [InlineData(400, 0, 0.0)]
    [InlineData(5, 3, 0.0)]   // three completed jobs ends it early
    public void The_new_tradie_boost_fades_with_age_and_stops_after_three_jobs(double ageDays, int completed, double expected) =>
        Assert.Equal(expected, MatchScoring.NewTradieBoost(ageDays, completed), 10);

    [Fact]
    public async Task A_tradie_who_replies_quickly_outranks_one_who_replies_at_the_last_minute()
    {
        var (db, sut, job) = await SetUpAsync(null, "fast", "slow");
        using var _ = db;
        for (var i = 0; i < 4; i++)
        {
            db.JobOffers.Add(Reply("fast", 1));
            db.JobOffers.Add(Reply("slow", 9));
        }
        await db.SaveChangesAsync();

        Assert.Equal(new[] { "fast", "slow" }, Order(await sut.RankTradiesAsync(job)));
    }

    [Fact]
    public async Task An_answer_with_no_recorded_time_counts_as_answered_but_not_as_fast_or_slow()
    {
        var (db, sut, job) = await SetUpAsync(null, "old", "none");
        using var _ = db;
        var legacy = Reply("old", 0);
        legacy.RespondedAtUtc = null; // answered before the column existed
        db.JobOffers.Add(legacy);
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        var old = ranked.Single(r => r.TradieId == "old").Factors.Responsiveness;
        var none = ranked.Single(r => r.TradieId == "none").Factors.Responsiveness;
        Assert.True(old > none); // answered one offer, speed stays at the prior
    }

    [Fact]
    public async Task History_older_than_a_year_no_longer_counts()
    {
        var (db, sut, job) = await SetUpAsync(null, "a", "b");
        using var _ = db;
        for (var i = 0; i < 4; i++)
        {
            db.Jobs.Add(PastJob("a", JobStatus.Cancelled, cancelledByTradie: true, ageDays: 400));
            db.JobOffers.Add(Reply("a", 0, ageDays: 400, response: OfferResponse.TimedOut));
        }
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(ranked[0].Score, ranked[1].Score);
    }

    [Fact]
    public async Task History_inside_the_year_still_counts()
    {
        var (db, sut, job) = await SetUpAsync(null, "a", "b");
        using var _ = db;
        for (var i = 0; i < 4; i++)
            db.Jobs.Add(PastJob("a", JobStatus.Cancelled, cancelledByTradie: true, ageDays: 300));
        await db.SaveChangesAsync();

        Assert.Equal(new[] { "b", "a" }, Order(await sut.RankTradiesAsync(job)));
    }

    [Fact]
    public async Task A_brand_new_account_gets_a_small_lift_that_an_established_one_does_not()
    {
        var (db, sut, job) = await SetUpAsync(null, "veteran", "newbie");
        using var _ = db;
        (await db.Users.SingleAsync(u => u.Id == "newbie")).CreatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Equal(new[] { "newbie", "veteran" }, Order(ranked));
        Assert.Equal(MatchScoring.NewTradieBoostMax, ranked[0].Factors.NewTradieBoost, 3);
        Assert.Equal(0.0, ranked[1].Factors.NewTradieBoost);
    }

    [Fact]
    public async Task The_new_tradie_lift_is_small_enough_that_a_much_closer_tradie_still_wins()
    {
        var (db, sut, job) = await SetUpAsync(null, "near", "newbie");
        using var _ = db;
        (await db.Users.SingleAsync(u => u.Id == "newbie")).CreatedAtUtc = DateTime.UtcNow;
        // About 20 km north of the job, inside the 25 km radius.
        (await db.TradieProfiles.SingleAsync(p => p.UserId == "newbie")).Location =
            new Point(174.7633, -36.8485 + 0.18) { SRID = 4326 };
        await db.SaveChangesAsync();

        Assert.Equal("near", Order(await sut.RankTradiesAsync(job))[0]);
    }
}

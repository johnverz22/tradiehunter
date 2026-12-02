using System.Text.Json;
using FixoApi.Data;
using FixoApi.DTOs;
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
/// 13b R2 — the "why this tradie" lines and the snapshot saved with an offer. The first block
/// runs the pure rule on plain numbers; the second runs the real ranking and list.
/// </summary>
public class WhyThisTradieTests
{
    private static MatchFactors Neutral() => new(
        Distance: 0.3, Rating: 0.6, Hours: 0.5, Responsiveness: 0.75, Reliability: 0.85, Trust: 0, Load: 0.5);

    private static List<string> Codes(List<MatchReason> reasons) => reasons.Select(r => r.Code).ToList();

    // ---- Pure rule ----

    [Fact]
    public void An_unremarkable_tradie_gets_no_reasons_rather_than_filler()
    {
        Assert.Empty(MatchExplanation.Reasons(Neutral(), jobIsScheduled: true, distanceKm: 15, averageRating: 4.0, newTradieBoost: 0));
    }

    [Fact]
    public void A_tradie_with_no_reviews_is_never_called_highly_rated()
    {
        var f = Neutral() with { Rating = 0.6 }; // the neutral rating an unrated tradie is scored with
        Assert.DoesNotContain("highly_rated", Codes(MatchExplanation.Reasons(f, false, 15, averageRating: null, 0)));
    }

    [Fact]
    public void Each_strength_is_named_once_it_clears_its_bar()
    {
        var f = new MatchFactors(Distance: 0.9, Rating: 0.96, Hours: 1, Responsiveness: 0.9, Reliability: 0.95, Trust: 0.6, Load: 1);
        // Everything qualifies, so only the top three by weight are kept.
        var reasons = MatchExplanation.Reasons(f, true, 2.4, 4.8, 0);
        Assert.Equal(new[] { "close", "highly_rated", "works_that_time" }, Codes(reasons));
    }

    [Fact]
    public void No_more_than_three_reasons_are_given()
    {
        var f = new MatchFactors(1, 1, 1, 1, 1, 1, 1);
        Assert.Equal(MatchExplanation.MaxReasons, MatchExplanation.Reasons(f, true, 0.5, 5.0, 0.05).Count);
    }

    [Fact]
    public void Hours_and_load_are_never_mentioned_for_a_flexible_job()
    {
        var f = Neutral() with { Hours = 1, Load = 1 };
        var codes = Codes(MatchExplanation.Reasons(f, jobIsScheduled: false, 15, 4.0, 0));
        Assert.DoesNotContain("works_that_time", codes);
        Assert.DoesNotContain("free_that_day", codes);
    }

    [Theory]
    [InlineData(0.4, "Less than 1 km from the job")]
    [InlineData(2.0, "2 km from the job")]
    [InlineData(3.6, "3.6 km from the job")]
    public void The_distance_line_reads_in_plain_kilometres(double km, string expected)
    {
        var f = Neutral() with { Distance = 0.9 };
        Assert.Equal(expected, MatchExplanation.Reasons(f, false, km, null, 0).Single(r => r.Code == "close").Text);
    }

    [Fact]
    public void A_new_tradie_is_told_apart_from_a_proven_one()
    {
        var codes = Codes(MatchExplanation.Reasons(Neutral(), false, 15, null, newTradieBoost: 0.04));
        Assert.Equal(new[] { "new_to_platform" }, codes);
    }

    [Fact]
    public void Bad_news_is_never_listed()
    {
        var poor = new MatchFactors(0.0, 0.2, 0.0, 0.1, 0.2, 0, 0.1);
        Assert.Empty(MatchExplanation.Reasons(poor, true, 24, 1.5, 0));
    }

    // ---- Snapshot saved with an offer ----

    [Fact]
    public void The_snapshot_keeps_the_score_the_factors_and_the_reason_codes()
    {
        var ranked = new RankedTradieDto
        {
            TradieId = "t", Score = 0.8123, DistanceKm = 2.4, Rating = 4.8, HoursFit = 1,
            Factors = new MatchFactorsDto { Distance = 0.9, Rating = 0.96, Hours = 1, Responsiveness = 0.8, Reliability = 0.9, Trust = 0.6, Load = null, NewTradieBoost = 0 },
            Reasons = [new MatchReasonDto { Code = "close", Text = "2.4 km from the job" }],
        };

        using var doc = JsonDocument.Parse(MatchSnapshot.ToJson(ranked));
        var root = doc.RootElement;
        Assert.Equal(MatchSnapshot.Version, root.GetProperty("version").GetInt32());
        Assert.Equal(0.8123, root.GetProperty("score").GetDouble(), 4);
        Assert.Equal(0.9, root.GetProperty("factors").GetProperty("distance").GetDouble(), 3);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("factors").GetProperty("load").ValueKind);
        Assert.Equal("close", root.GetProperty("reasons")[0].GetString());
    }

    // ---- Staff view of the snapshot ----

    [Fact]
    public void Staff_read_back_exactly_what_was_saved()
    {
        var ranked = new RankedTradieDto
        {
            TradieId = "t", Score = 0.8123, DistanceKm = 2.4, Rating = 4.8, HoursFit = 0.5,
            Factors = new MatchFactorsDto { Distance = 0.9, Rating = 0.96, Hours = 0.5, Responsiveness = 0.8, Reliability = 0.9, Trust = 0.6, Load = null, NewTradieBoost = 0.03 },
            Reasons = [new MatchReasonDto { Code = "close", Text = "2.4 km from the job" }, new MatchReasonDto { Code = "insured", Text = "Insured" }],
        };

        var read = MatchSnapshot.TryParse(MatchSnapshot.ToJson(ranked));

        Assert.NotNull(read);
        Assert.Equal(MatchSnapshot.Version, read.Version);
        Assert.Equal(0.8123, read.Score, 4);
        Assert.Equal(2.4, read.DistanceKm, 3);
        Assert.Equal(4.8, read.Rating, 3);
        Assert.Equal(0.5, read.HoursFit, 3);
        Assert.Equal(0.9, read.Factors.Distance, 3);
        Assert.Null(read.Factors.Load);
        Assert.Equal(0.03, read.Factors.NewTradieBoost, 3);
        Assert.Equal(new[] { "close", "insured" }, read.ReasonCodes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_offer_with_no_snapshot_reads_as_none(string? json)
    {
        Assert.Null(MatchSnapshot.TryParse(json));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"version\": \"one\"}")]
    [InlineData("[1,2,3]")]
    public void A_snapshot_that_cannot_be_read_never_breaks_the_page(string json)
    {
        Assert.Null(MatchSnapshot.TryParse(json));
    }

    // ---- Through the real ranking ----

    private static Point Akl() => new(174.7633, -36.8485) { SRID = 4326 };

    private static async Task<(FixoDbContext Db, MatchingService Sut, Job Job)> SetUpAsync(params (string Id, bool Insured, int AgeDays, double LatOffset)[] tradies)
    {
        var db = new FixoDbContext(new DbContextOptionsBuilder<FixoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Services.Add(new Service { Id = 1, Name = "Plumbing", Category = TradeCategory.Plumber });
        db.Users.Add(new ApplicationUser { Id = "ho", UserName = "ho", Email = "ho@test.nz", FirstName = "H", LastName = "O" });

        var profileId = 1;
        foreach (var (id, insured, ageDays, latOffset) in tradies)
        {
            db.Users.Add(new ApplicationUser
            {
                Id = id, UserName = id, Email = $"{id}@test.nz", FirstName = id, LastName = "T",
                CreatedAtUtc = DateTime.UtcNow.AddDays(-ageDays),
            });
            db.TradieProfiles.Add(new TradieProfile
            {
                Id = profileId, UserId = id, TradeType = "Plumber", IsVerified = true, IsAvailable = true,
                HasInsurance = insured, Location = new Point(174.7633, -36.8485 + latOffset) { SRID = 4326 },
            });
            db.TradieRates.Add(new TradieRate { TradieProfileId = profileId, ServiceId = 1, HourlyRate = 90m });
            profileId++;
        }

        var job = new Job
        {
            Id = 1, HomeownerId = "ho", Title = "Tap", Category = TradeCategory.Plumber, ServiceId = 1,
            Status = JobStatus.Requested, Location = Akl(), OpenToBoard = true,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var sut = new MatchingService(db, null!, null!, null!, null!,
            new ConfigurationBuilder().Build(), NullLogger<MatchingService>.Instance);
        return (db, sut, job);
    }

    [Fact]
    public async Task The_ranking_explains_a_close_insured_tradie_and_says_nothing_about_a_far_one()
    {
        var (db, sut, job) = await SetUpAsync(("near", true, 200, 0.0), ("far", false, 200, 0.2));
        using var _ = db;

        var ranked = await sut.RankTradiesAsync(job);
        var near = ranked.Single(r => r.TradieId == "near");
        var far = ranked.Single(r => r.TradieId == "far");

        Assert.Contains(near.Reasons, r => r.Code == "close");
        Assert.Contains(near.Reasons, r => r.Code == "insured");
        Assert.DoesNotContain(far.Reasons, r => r.Code == "close");
        Assert.DoesNotContain(far.Reasons, r => r.Code == "insured");
    }

    [Fact]
    public async Task A_brand_new_account_is_labelled_new_and_an_established_one_is_not()
    {
        var (db, sut, job) = await SetUpAsync(("veteran", false, 200, 0.0), ("newbie", false, 0, 0.0));
        using var _ = db;

        var ranked = await sut.RankTradiesAsync(job);
        Assert.Contains(ranked.Single(r => r.TradieId == "newbie").Reasons, r => r.Code == "new_to_platform");
        Assert.DoesNotContain(ranked.Single(r => r.TradieId == "veteran").Reasons, r => r.Code == "new_to_platform");
    }

    [Fact]
    public async Task The_same_reasons_reach_the_homeowners_list()
    {
        var (db, sut, job) = await SetUpAsync(("near", true, 200, 0.0));
        using var _ = db;

        var list = await sut.GetTradieListForJobAsync(job, new TradieListQuery());
        var row = Assert.Single(list);
        var ranked = Assert.Single(await sut.RankTradiesAsync(job));
        Assert.Equal(ranked.Reasons.Select(r => r.Code), row.Reasons.Select(r => r.Code));
        Assert.NotEmpty(row.Reasons);
    }
}

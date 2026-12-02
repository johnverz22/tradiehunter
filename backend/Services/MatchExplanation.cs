using System.Globalization;
using System.Text.Json;
using FixoApi.DTOs;

namespace FixoApi.Services;

/// <summary>13b R2: one plain-language reason a tradie ranks where they do. The code is stable; the text is for people.</summary>
public readonly record struct MatchReason(string Code, string Text);

/// <summary>
/// 13b R2: turns ranking factors into the short "why this tradie" lines a homeowner sees, with no
/// database access so it can be tested on plain numbers. Only good news is listed: a homeowner is
/// told what a tradie does well, never what they do badly. Strongest weighted factors come first,
/// at most <see cref="MaxReasons"/> of them, and a factor must clear a bar to be mentioned at all.
/// </summary>
public static class MatchExplanation
{
    public const int MaxReasons = 3;

    /// <summary>Distance factor from which "close" is said (about 30% of the tradie's own radius or less).</summary>
    public const double CloseAt = 0.7;
    public const double HighlyRatedAt = 4.5;
    public const double QuickReplyAt = 0.85;
    public const double ReliableAt = 0.9;

    /// <summary>Trust of 0.6 or more means insured (insurance is 60% of the trust factor).</summary>
    private const double InsuredTrustAt = 0.6;

    public static List<MatchReason> Reasons(
        MatchFactors f, bool jobIsScheduled, double distanceKm, double? averageRating, double newTradieBoost)
    {
        var found = new List<(double Weight, MatchReason Reason)>();

        if (f.Distance >= CloseAt)
        {
            var text = distanceKm < 1
                ? "Less than 1 km from the job"
                : $"{distanceKm.ToString("0.#", CultureInfo.InvariantCulture)} km from the job";
            found.Add((MatchScoring.WeightDistance * f.Distance, new MatchReason("close", text)));
        }

        if (averageRating is >= HighlyRatedAt)
            found.Add((MatchScoring.WeightRating * f.Rating,
                new MatchReason("highly_rated",
                    $"Rated {averageRating.Value.ToString("0.0", CultureInfo.InvariantCulture)} by past customers")));

        if (jobIsScheduled && f.Hours >= 1)
            found.Add((MatchScoring.WeightHours * f.Hours,
                new MatchReason("works_that_time", "Works at the time you asked for")));

        if (f.Responsiveness >= QuickReplyAt)
            found.Add((MatchScoring.WeightResponsiveness * f.Responsiveness,
                new MatchReason("quick_replies", "Replies quickly to requests")));

        if (f.Reliability >= ReliableAt)
            found.Add((MatchScoring.WeightReliability * f.Reliability,
                new MatchReason("reliable", "Finishes the jobs they take on")));

        if (f.Trust >= InsuredTrustAt)
            found.Add((MatchScoring.WeightTrust * f.Trust, new MatchReason("insured", "Insured")));

        if (jobIsScheduled && f.Load >= 1)
            found.Add((MatchScoring.WeightLoad * f.Load,
                new MatchReason("free_that_day", "No other jobs booked that day")));

        if (newTradieBoost > 0)
            found.Add((newTradieBoost, new MatchReason("new_to_platform", "New to the platform")));

        return found
            .OrderByDescending(x => x.Weight)
            .ThenBy(x => x.Reason.Code, StringComparer.Ordinal)
            .Take(MaxReasons)
            .Select(x => x.Reason)
            .ToList();
    }
}

/// <summary>
/// 13b R2: what is saved on a <see cref="Models.JobOffer"/> when the offer is made, so staff can later
/// see why that tradie was asked and tune the weights. It is a snapshot: it never changes after the
/// offer is created, even when the tradie's ratings or the weights do.
/// </summary>
public static class MatchSnapshot
{
    /// <summary>Bump when the factor set or weights change, so old snapshots are read against the right rule.</summary>
    public const int Version = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private sealed record Payload(
        int Version, double Score, double DistanceKm, double Rating, double HoursFit,
        MatchFactorsDto Factors, string[] Reasons);

    public static string ToJson(RankedTradieDto ranked) =>
        JsonSerializer.Serialize(new Payload(
            Version, ranked.Score, ranked.DistanceKm, ranked.Rating, ranked.HoursFit,
            ranked.Factors, ranked.Reasons.Select(r => r.Code).ToArray()), Options);

    /// <summary>
    /// 13b R2 follow-up: reads a stored snapshot for the staff view. Returns null when there is none
    /// (offers made before R2, or a request the ranking could not explain) or when the text cannot be
    /// read, so one bad row never breaks the job page.
    /// </summary>
    public static AdminMatchSnapshotDto? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var p = JsonSerializer.Deserialize<Payload>(json, Options);
            if (p is null) return null;
            return new AdminMatchSnapshotDto
            {
                Version = p.Version,
                Score = p.Score,
                DistanceKm = p.DistanceKm,
                Rating = p.Rating,
                HoursFit = p.HoursFit,
                Factors = p.Factors ?? new MatchFactorsDto(),
                ReasonCodes = (p.Reasons ?? Array.Empty<string>()).ToList(),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

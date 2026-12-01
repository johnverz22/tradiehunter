using FixoApi.Models;

namespace FixoApi.Services;

/// <summary>
/// Which reviews may count towards a rating: past the blind window, and not on a job
/// that is flagged and still unresolved.
/// </summary>
public static class ReviewVisibility
{
    public static IQueryable<Review> VisibleAt(this IQueryable<Review> reviews, DateTime nowUtc) =>
        reviews.Where(r =>
            (!r.RevealAfterUtc.HasValue || r.RevealAfterUtc.Value <= nowUtc) &&
            (!r.Job.IsFlagged || r.Job.DisputeStatus == "Resolved"));
}

namespace FixoApi.Services;

/// <summary>A standard rejection reason staff can pick (13b A3). The code is stored; the label is what the tradie reads.</summary>
public sealed record RejectReasonCode(string Code, string Label);

/// <summary>
/// 13b A3/A4 — the plain rules behind the application review view, kept free of the database
/// so they can be tested directly: how long is too long to wait, who holds a claim, which
/// rejection reasons exist and what keeps a tradie verified.
/// </summary>
public static class ApplicationReview
{
    public const string SlaGreen = "green";
    public const string SlaAmber = "amber";
    public const string SlaRed = "red";

    /// <summary>Waiting this long or more turns the application amber.</summary>
    public static readonly TimeSpan AmberAfter = TimeSpan.FromHours(24);

    /// <summary>Waiting this long or more turns the application red.</summary>
    public static readonly TimeSpan RedAfter = TimeSpan.FromHours(48);

    /// <summary>A claim is a soft lock: after this long without activity anyone may take over.</summary>
    public static readonly TimeSpan ClaimLifetime = TimeSpan.FromMinutes(60);

    public const int MaxNoteLength = 500;

    public static IReadOnlyList<RejectReasonCode> RejectCodes { get; } = new[]
    {
        new RejectReasonCode("unreadable", "The document is unreadable. Please upload a clearer photo or scan."),
        new RejectReasonCode("name_mismatch", "The name on the document does not match your TradieHunter profile."),
        new RejectReasonCode("wrong_document", "This is not the document we asked for."),
        new RejectReasonCode("wrong_board", "The licence is from a different board than the work needs."),
        new RejectReasonCode("expired", "The document has expired."),
        new RejectReasonCode("incomplete", "The document is incomplete (missing pages or details)."),
        new RejectReasonCode("other", "See the note from our team."),
    };

    public static RejectReasonCode? FindRejectCode(string? code) =>
        string.IsNullOrWhiteSpace(code)
            ? null
            : RejectCodes.FirstOrDefault(c => c.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 13b A13: what is wrong with a rejection, or null when it is acceptable. A rejection needs a
    /// known code or a note; the generic <c>other</c> code means "see the note", so it needs a note.
    /// </summary>
    public static string? RejectionError(string? code, string? note)
    {
        var hasNote = !string.IsNullOrWhiteSpace(note);
        var known = FindRejectCode(code);
        if (known is { Code: "other" } && !hasNote)
            return "A note is required when the reject code is 'other'.";
        if (known is null && !hasNote)
            return "RejectReason or a valid RejectReasonCode is required when rejecting.";
        return null;
    }

    /// <summary>
    /// 13b A12: the one text the tradie reads as the rejection reason. A code alone shows its
    /// standard wording; a note alone shows the note; a code with a note shows both (standard
    /// wording first), except <c>other</c>, whose wording only points at the note.
    /// </summary>
    public static string? RejectionText(string? code, string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var known = FindRejectCode(code);
        if (trimmed is null) return known?.Label;
        if (known is null || known.Code == "other") return trimmed;
        return $"{known.Label} {trimmed}";
    }

    /// <summary>Green under 24 hours, amber from 24, red from 48.</summary>
    public static string SlaColour(TimeSpan waiting) =>
        waiting >= RedAfter ? SlaRed : waiting >= AmberAfter ? SlaAmber : SlaGreen;

    public static TimeSpan Waiting(DateTime? oldestSubmittedUtc, DateTime nowUtc) =>
        oldestSubmittedUtc is null ? TimeSpan.Zero : nowUtc - oldestSubmittedUtc.Value;

    public static bool IsClaimLive(string? claimedById, DateTime? claimedAtUtc, DateTime nowUtc) =>
        !string.IsNullOrEmpty(claimedById) && claimedAtUtc.HasValue &&
        nowUtc - claimedAtUtc.Value < ClaimLifetime;

    /// <summary>True when someone other than <paramref name="staffId"/> holds a claim that has not lapsed.</summary>
    public static bool IsClaimedByOther(string? claimedById, DateTime? claimedAtUtc, string staffId, DateTime nowUtc) =>
        IsClaimLive(claimedById, claimedAtUtc, nowUtc) && claimedById != staffId;

    /// <summary>
    /// A4: whether the tradie is verified after an Identity review. An approved Identity document
    /// verifies; a staff override keeps them verified until it is revoked, however later reviews go.
    /// </summary>
    public static bool IsVerified(bool hasApprovedIdentity, bool hasOverride) =>
        hasApprovedIdentity || hasOverride;
}

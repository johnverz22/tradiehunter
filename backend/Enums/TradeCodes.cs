namespace FixoApi.Enums;

/// <summary>
/// Stable codes of the top-level service categories. <c>Job.Category</c> and
/// <c>TradieProfile.TradeType</c> store one of these codes, and API responses send it as
/// <c>category</c>, so renaming a category never changes stored data or what older app builds read.
/// The six built-in codes are the values of the former <c>TradeCategory</c> enum.
/// </summary>
public static class TradeCodes
{
    public const string Plumber = "Plumber";
    public const string Electrician = "Electrician";
    public const string Builder = "Builder";
    public const string Painter = "Painter";
    public const string Landscaper = "Landscaper";
    public const string General = "General";

    public static readonly IReadOnlyList<string> BuiltIn =
        [Plumber, Electrician, Builder, Painter, Landscaper, General];

    /// <summary>Labels that older app builds send, mapped to the code they meant.</summary>
    public static readonly IReadOnlyDictionary<string, string> LegacyLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Plumbing"] = Plumber,
            ["Electrical"] = Electrician,
            ["Carpentry"] = Builder,
            ["Painting"] = Painter,
            ["Landscaping"] = Landscaper,
            ["Handyman"] = General,
            ["Cleaning"] = General,
        };

    public static bool IsBuiltIn(string? code) => code is not null && BuiltIn.Contains(code);

    /// <summary>
    /// Maps a code or a legacy label to the canonical code. <paramref name="customCodes"/> are the
    /// codes of top-level categories staff have added. Numeric strings are never matched by position.
    /// </summary>
    public static bool TryNormalize(string? value, out string canonical, IEnumerable<string>? customCodes = null)
    {
        canonical = string.Empty;
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        var match = BuiltIn.Concat(customCodes ?? [])
            .FirstOrDefault(c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase));
        if (match is null && !LegacyLabels.TryGetValue(trimmed, out match)) return false;

        canonical = match;
        return true;
    }
}

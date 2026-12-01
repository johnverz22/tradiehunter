namespace FixoApi.Enums;

/// <summary>
/// The stored form of a tradie's primary trade is a <see cref="TradeCategory"/> name,
/// because matching compares it with the job's category.
/// </summary>
public static class TradeCategories
{
    // Labels that older app builds send, mapped to the category they meant.
    private static readonly Dictionary<string, TradeCategory> LegacyLabels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Plumbing"] = TradeCategory.Plumber,
            ["Electrical"] = TradeCategory.Electrician,
            ["Carpentry"] = TradeCategory.Builder,
            ["Painting"] = TradeCategory.Painter,
            ["Landscaping"] = TradeCategory.Landscaper,
            ["Handyman"] = TradeCategory.General,
            ["Cleaning"] = TradeCategory.General,
        };

    /// <summary>
    /// Maps a category name or a legacy label to the canonical category name.
    /// Numeric strings are rejected.
    /// </summary>
    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        foreach (var name in Enum.GetNames<TradeCategory>())
        {
            if (!string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase)) continue;
            canonical = name;
            return true;
        }

        if (!LegacyLabels.TryGetValue(trimmed, out var category)) return false;
        canonical = category.ToString();
        return true;
    }
}

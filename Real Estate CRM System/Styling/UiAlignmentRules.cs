using System.Globalization;

namespace RealEstate.desktop.Styling;

/// <summary>
/// Semantic classification of a displayed value for horizontal UI alignment.
/// Text and dates are always left-aligned; numeric, currency, percentage, and count values are right-aligned.
/// </summary>
internal enum UiValueKind
{
    Text = 0,
    Numeric = 1,
}

internal enum UiHorizontalAlignment
{
    Left = 0,
    Right = 1,
}

/// <summary>
/// Pure C# alignment rules shared between RealEstate.desktop controls/views and unit tests.
/// </summary>
internal static class UiAlignmentRules
{
    public static UiHorizontalAlignment GetHorizontalAlignment(UiValueKind kind) =>
        kind == UiValueKind.Numeric ? UiHorizontalAlignment.Right : UiHorizontalAlignment.Left;

    public static bool IsRightAligned(UiValueKind kind) => kind == UiValueKind.Numeric;

    public static UiValueKind FromIsNumeric(bool isNumeric) =>
        isNumeric ? UiValueKind.Numeric : UiValueKind.Text;

    /// <summary>
    /// Classifies formatted display strings such as currency ("₱1,500,000.00"), percentages ("5%"),
    /// counts ("12"), budget ranges ("₱1M – ₱5M"), or empty numeric placeholders ("—") as Numeric,
    /// while plain descriptive strings (e.g. "Not configured", "Unavailable") classify as Text.
    /// </summary>
    public static bool IsFormattedNumericOrPlaceholder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        string trimmed = text.Trim();
        if (trimmed is "—" or "-")
        {
            return true;
        }

        if (trimmed.StartsWith('\u20B1') || trimmed.EndsWith('%') || trimmed.EndsWith(" d", StringComparison.Ordinal))
        {
            return true;
        }

        string normalized = trimmed
            .Replace("\u20B1", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace("–", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("+", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        return normalized.Length > 0 && decimal.TryParse(
            normalized,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out _);
    }
}

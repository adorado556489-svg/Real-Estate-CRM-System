using RealEstate.desktop.Common;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Shared WinForms alignment helpers enforcing consistent left-alignment for text
/// and right-alignment for numeric, currency, percentage, and count values.
/// </summary>
internal static class UiAlignment
{
    public static void Apply(Label label, UiValueKind kind, bool middleVertical = false)
    {
        ArgumentNullException.ThrowIfNull(label);
        bool right = UiAlignmentRules.IsRightAligned(kind);
        label.TextAlign = middleVertical
            ? (right ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft)
            : (right ? ContentAlignment.TopRight : ContentAlignment.TopLeft);
    }

    public static void ApplyText(Label label, bool middleVertical = false) =>
        Apply(label, UiValueKind.Text, middleVertical);

    public static void ApplyNumeric(Label label, bool middleVertical = false) =>
        Apply(label, UiValueKind.Numeric, middleVertical);

    public static void ApplyText(TextBox textBox)
    {
        ArgumentNullException.ThrowIfNull(textBox);
        textBox.TextAlign = HorizontalAlignment.Left;
    }

    public static void ApplyNumeric(TextBox textBox)
    {
        ArgumentNullException.ThrowIfNull(textBox);
        textBox.TextAlign = HorizontalAlignment.Right;
    }

    public static void ApplyNumeric(NumericUpDown numeric)
    {
        ArgumentNullException.ThrowIfNull(numeric);
        numeric.TextAlign = HorizontalAlignment.Right;
    }

    public static TextFormatFlags GetTextDrawFlags(UiValueKind kind) =>
        UiAlignmentRules.IsRightAligned(kind) ? TextDraw.RightMiddle : TextDraw.LeftMiddle;
}

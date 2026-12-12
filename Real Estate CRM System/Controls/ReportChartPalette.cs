using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Maps semantic BI chart accents to corporate colors from <see cref="Theme"/>.
/// </summary>
internal static class ReportChartPalette
{
    public static readonly Color AmberAccent = Color.FromArgb(0xD9, 0x77, 0x06);

    public static Color ResolveColor(ReportChartAccent accent) => accent switch
    {
        ReportChartAccent.Positive => Theme.PositiveDelta,
        ReportChartAccent.Accent => Theme.BrandBlue,
        ReportChartAccent.Default => Theme.SidebarAccentBar,
        ReportChartAccent.Warning => AmberAccent,
        ReportChartAccent.Danger => Theme.NegativeDelta,
        ReportChartAccent.Muted => Theme.TextMuted,
        ReportChartAccent.Neutral => Theme.ChartBar,
        _ => Theme.BrandBlue,
    };
}

using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Maps semantic BI chart accents to official brand colors from <see cref="Theme"/>.
/// </summary>
internal static class ReportChartPalette
{
    public static Color ResolveColor(ReportChartAccent accent) => accent switch
    {
        ReportChartAccent.Positive => Theme.PositiveDelta,
        ReportChartAccent.Accent => Theme.RoyalGold,
        ReportChartAccent.Default => Theme.Midnight,
        ReportChartAccent.Warning => Theme.Bronze,
        ReportChartAccent.Danger => Theme.NegativeDelta,
        ReportChartAccent.Muted => Theme.TextMuted,
        ReportChartAccent.Neutral => Theme.ChartBar,
        _ => Theme.RoyalGold,
    };
}

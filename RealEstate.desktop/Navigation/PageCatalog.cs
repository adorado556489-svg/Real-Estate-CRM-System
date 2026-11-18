using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Navigation;

/// <summary>Pages reachable from the sidebar.</summary>
public enum AppPage
{
    Dashboard,
    Properties,
    Leads,
    Appointments,
    Agents,
    Sales,
    Commissions,
    Reports,
    Settings,
}

/// <summary>Display metadata for a page.</summary>
/// <param name="BadgeCount">Sample count shown as a pill in the sidebar (0 = none).</param>
/// <param name="PinnedToBottom">Rendered at the bottom of the sidebar instead of in a section.</param>
public sealed record PageInfo(
    AppPage Page,
    string Title,
    string Section,
    string Description,
    string Glyph,
    int BadgeCount = 0,
    bool PinnedToBottom = false);

/// <summary>Single source of truth for sidebar order, sections, titles, icons and badges.</summary>
public static class PageCatalog
{
    public const string WorkspaceSection = "Workspace";
    public const string ManagementSection = "Management";
    public const string InsightsSection = "Insights";
    public const string SystemSection = "System";

    public static IReadOnlyList<PageInfo> All { get; } =
    [
        new(AppPage.Dashboard, "Dashboard", WorkspaceSection,
            "Portfolio overview, recent activity and upcoming viewings.", Glyphs.Dashboard),
        new(AppPage.Properties, "Properties", WorkspaceSection,
            "Manage, review, view and search property records.", Glyphs.Properties),
        new(AppPage.Leads, "Leads", WorkspaceSection,
            "Track buyer and seller leads and nurture relationships.", Glyphs.Leads, BadgeCount: 12),
        new(AppPage.Appointments, "Viewing Appointments", WorkspaceSection,
            "Schedule and coordinate property viewings with clients.", Glyphs.Appointments, BadgeCount: 5),

        new(AppPage.Agents, "Agents & Users", ManagementSection,
            "Manage agents, staff accounts and access roles.", Glyphs.Agents),
        new(AppPage.Sales, "Sales & Transactions", ManagementSection,
            "Follow deals from offer through to closing.", Glyphs.Sales),
        new(AppPage.Commissions, "Commissions", ManagementSection,
            "Review agent commissions and payout status.", Glyphs.Commissions),

        new(AppPage.Reports, "Reports", InsightsSection,
            "Analyse listing, lead and sales performance.", Glyphs.Reports),

        new(AppPage.Settings, "Settings", SystemSection,
            "Configure company preferences and application options.", Glyphs.Settings, PinnedToBottom: true),
    ];

    public static PageInfo Get(AppPage page) => All.First(p => p.Page == page);
}

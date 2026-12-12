using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Navigation;

/// <summary>Pages reachable from the sidebar.</summary>
public enum AppPage
{
    Dashboard,
    Properties,
    Leads,
    Customers,
    FollowUps,
    Appointments,
    Sales,
    Payments,
    Commissions,
    Loyalty,
    Reports,
    ArchivedRecords,
    Agents,
    DocumentReview,
    AuditLogs,
    Settings,
}

/// <summary>Display metadata for a page.</summary>
/// <param name="BadgeCount">Optional count shown as a pill in the sidebar (0 = none).</param>
/// <param name="PinnedToBottom">Rendered at the bottom of the sidebar instead of in a section.</param>
/// <param name="AdminOnly">Restricts sidebar visibility and client navigation to Administrators.</param>
public sealed record PageInfo(
    AppPage Page,
    string Title,
    string Section,
    string Description,
    string Glyph,
    int BadgeCount = 0,
    bool PinnedToBottom = false,
    bool AdminOnly = false);

/// <summary>Single source of truth for sidebar order, sections, titles, icons and role visibility.</summary>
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
            "Track buyer and seller leads and nurture relationships.", Glyphs.Leads),
        new(AppPage.Customers, "Customers", WorkspaceSection,
            "View converted buyer and seller customers and their originating leads.", Glyphs.Customers),
        new(AppPage.FollowUps, "Follow-Ups", WorkspaceSection,
            "Review scheduled follow-up activities across active leads.", Glyphs.FollowUps),
        new(AppPage.Appointments, "Appointments", WorkspaceSection,
            "Schedule and coordinate property viewings with clients.", Glyphs.Appointments),

        new(AppPage.Sales, "Sales & Offers", ManagementSection,
            "Track sales opportunities and offers from qualification to close.", Glyphs.Sales),
        new(AppPage.Payments, "Payments", ManagementSection,
            "Record customer payments and review deal balances and payment history.", Glyphs.Payments),
        new(AppPage.Commissions, "Commissions", ManagementSection,
            "Manage commission rates and track earned agent commissions.", Glyphs.Commissions),
        new(AppPage.Loyalty, "Loyalty & Promotions", ManagementSection,
            "Tier benefits, promotions, and customer redemptions.", Glyphs.Loyalty),
        new(AppPage.Agents, "Agents & Users", ManagementSection,
            "Manage company agent accounts, roles and directory access.", Glyphs.Agents, AdminOnly: true),
        new(AppPage.DocumentReview, "Document Review", ManagementSection,
            "Review and verify submitted customer and property documents.", Glyphs.DocumentReview, AdminOnly: true),
        new(AppPage.ArchivedRecords, "Archived Records", ManagementSection,
            "Review archived records and restore eligible items.", Glyphs.ArchivedRecords),

        new(AppPage.Reports, "Reports & Analytics", InsightsSection,
            "Business intelligence across inventory, conversion, sales, agents and activity.", Glyphs.Reports),
        new(AppPage.AuditLogs, "Audit Logs", InsightsSection,
            "Inspect company-wide security and record change history.", Glyphs.AuditLogs, AdminOnly: true),

        new(AppPage.Settings, "Settings", SystemSection,
            "Configure company preferences and application options.", Glyphs.Settings, PinnedToBottom: true),
    ];

    public static PageInfo Get(AppPage page) => All.First(p => p.Page == page);

    public static IReadOnlyList<PageInfo> GetForRole(string? role)
    {
        if (IsSuperAdminRole(role))
        {
            return Array.Empty<PageInfo>();
        }

        bool isAdmin = IsAdminRole(role);
        return All
            .Where(page => !page.AdminOnly || isAdmin)
            .ToArray();
    }

    public static bool CanAccess(AppPage page, string? role)
    {
        if (IsSuperAdminRole(role))
        {
            return false;
        }

        var info = Get(page);
        return !info.AdminOnly || IsAdminRole(role);
    }

    private static bool IsAdminRole(string? role) =>
        string.Equals(role?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase);

    private static bool IsSuperAdminRole(string? role) =>
        string.Equals(role?.Trim(), "SuperAdmin", StringComparison.OrdinalIgnoreCase);
}

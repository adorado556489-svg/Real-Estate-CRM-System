using RealEstate.desktop.Navigation;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class SidebarNavigationTests
{
    [Fact]
    public void PageCatalog_ContainsAllDefinedAppPagesAcrossLogicalGroups()
    {
        var allEnumPages = Enum.GetValues<AppPage>();
        var catalogPages = PageCatalog.All.Select(p => p.Page).ToArray();

        Assert.Equal(allEnumPages.Length, catalogPages.Length);
        Assert.Equal(allEnumPages.Length, catalogPages.Distinct().Count());
        foreach (var page in allEnumPages)
        {
            Assert.Contains(page, catalogPages);
        }

        Assert.Equal(
            [AppPage.Dashboard, AppPage.Properties, AppPage.Leads, AppPage.Customers, AppPage.FollowUps, AppPage.Appointments],
            PageCatalog.All.Where(p => p.Section == PageCatalog.WorkspaceSection).Select(p => p.Page).ToArray());

        Assert.Equal(
            [AppPage.Sales, AppPage.Payments, AppPage.Commissions, AppPage.Loyalty, AppPage.Agents, AppPage.DocumentReview, AppPage.ArchivedRecords],
            PageCatalog.All.Where(p => p.Section == PageCatalog.ManagementSection).Select(p => p.Page).ToArray());

        Assert.Equal(
            [AppPage.Reports, AppPage.AuditLogs],
            PageCatalog.All.Where(p => p.Section == PageCatalog.InsightsSection).Select(p => p.Page).ToArray());

        var systemPages = PageCatalog.All.Where(p => p.Section == PageCatalog.SystemSection).ToArray();
        Assert.Single(systemPages);
        Assert.Equal(AppPage.Settings, systemPages[0].Page);
        Assert.True(systemPages[0].PinnedToBottom);
    }

    [Fact]
    public void RoleVisibility_EnforcesAdminOnlyExclusionsForAgents()
    {
        var adminPages = PageCatalog.GetForRole("Admin").Select(p => p.Page).ToArray();
        var agentPages = PageCatalog.GetForRole("Agent").Select(p => p.Page).ToArray();

        Assert.Equal(PageCatalog.All.Count, adminPages.Length);
        Assert.Contains(AppPage.Agents, adminPages);
        Assert.Contains(AppPage.DocumentReview, adminPages);
        Assert.Contains(AppPage.AuditLogs, adminPages);
        Assert.True(PageCatalog.CanAccess(AppPage.Agents, "Admin"));
        Assert.True(PageCatalog.CanAccess(AppPage.DocumentReview, "Admin"));
        Assert.True(PageCatalog.CanAccess(AppPage.AuditLogs, "Admin"));

        Assert.DoesNotContain(AppPage.Agents, agentPages);
        Assert.DoesNotContain(AppPage.DocumentReview, agentPages);
        Assert.DoesNotContain(AppPage.AuditLogs, agentPages);
        Assert.False(PageCatalog.CanAccess(AppPage.Agents, "Agent"));
        Assert.False(PageCatalog.CanAccess(AppPage.DocumentReview, "Agent"));
        Assert.False(PageCatalog.CanAccess(AppPage.AuditLogs, "Agent"));

        Assert.Contains(AppPage.Loyalty, agentPages);
        Assert.Contains(AppPage.Reports, agentPages);
        Assert.Contains(AppPage.Settings, agentPages);
        Assert.True(PageCatalog.CanAccess(AppPage.Loyalty, "Admin"));
        Assert.True(PageCatalog.CanAccess(AppPage.Loyalty, "Agent"));
        Assert.False(PageCatalog.CanAccess(AppPage.Loyalty, "SuperAdmin"));
        Assert.Empty(PageCatalog.GetForRole("SuperAdmin"));
        Assert.True(PageCatalog.CanAccess(AppPage.Reports, "Agent"));
        Assert.True(PageCatalog.CanAccess(AppPage.Settings, "Agent"));
    }
}

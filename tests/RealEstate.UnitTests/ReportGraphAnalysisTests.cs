using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public class ReportGraphAnalysisTests
{
    private static readonly ReportFilterContext AdminAllTimeContext = new(
        IsAdmin: true,
        ScopeLabel: "Company",
        DateRangeLabel: "All Time",
        AgentFilterLabel: null,
        SectionFilters: Array.Empty<string>(),
        GeneratedAtUtc: new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc));

    private static readonly ReportFilterContext AgentFilteredContext = new(
        IsAdmin: false,
        ScopeLabel: "Assigned Agent",
        DateRangeLabel: "Nov 1, 2026 – Nov 30, 2026",
        AgentFilterLabel: null,
        SectionFilters: new[] { "Stage: Won" },
        GeneratedAtUtc: new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void MonthlyWonRevenueTrend_ComputesTotalsPeakMoMAndSelectedHighlight()
    {
        var months = new[]
        {
            new GraphMonthlyWonPoint("2026-09-01", "Sep 2026", 2, 2_000_000m, false),
            new GraphMonthlyWonPoint("2026-10-01", "Oct 2026", 3, 4_000_000m, false),
            new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 1, 3_000_000m, true),
        };

        var result = ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(
            months,
            AdminAllTimeContext,
            isDataAvailable: true,
            selectedIndex: 1,
            completedPaymentsCollected: 4_500_000m);

        Assert.Equal(ReportGraphId.MonthlyWonRevenueTrend, result.GraphId);
        Assert.Equal(ReportChartKind.MonthlyWonBar, result.ChartKind);
        Assert.True(result.IsDataAvailable);
        Assert.True(result.HasData);
        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal(3, result.Rows.Count);
        Assert.NotNull(result.TotalsRow);
        Assert.Equal("Total", result.TotalsRow![0]);
        Assert.Equal("6", result.TotalsRow[1]);
        Assert.Equal("₱9,000,000.00", result.TotalsRow[2]);
        Assert.Equal("100.0%", result.TotalsRow[3]);
        Assert.Contains(result.Insights, i => i.StartsWith("Selected bar — Oct 2026", StringComparison.Ordinal));
        Assert.Contains(result.Insights, i => i.Contains("Peak revenue month: Oct 2026", StringComparison.Ordinal));
        Assert.Contains(result.Insights, i => i.Contains("down 25.0%", StringComparison.Ordinal));
        Assert.Contains(result.Insights, i => i.Contains("50.0% of Closed Won revenue", StringComparison.Ordinal));
    }

    [Fact]
    public void MonthlyWonRevenueTrend_WhenPriorMonthIsZero_DoesNotDivideByZeroOrEmitPercentage()
    {
        var months = new[]
        {
            new GraphMonthlyWonPoint("2026-10-01", "Oct 2026", 0, 0m, false),
            new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 1, 1_500_000m, true),
        };

        var result = ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(months, AdminAllTimeContext);

        Assert.True(result.HasData);
        Assert.Contains(result.Insights, i => i.Contains("prior-month baseline is zero", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Insights, i => i.Contains("∞", StringComparison.Ordinal) || i.Contains("NaN", StringComparison.Ordinal));
    }

    [Fact]
    public void UnavailableDataset_IsExplicitlyDistinguishedFromEmptyZeroDataset()
    {
        var unavailable = ReportGraphAnalytics.BuildSalesPipelineByStage(
            null,
            AdminAllTimeContext,
            isDataAvailable: false);

        var emptyZero = ReportGraphAnalytics.BuildSalesPipelineByStage(
            new[] { new GraphCategoryPoint("Prospecting", 0, 0m) },
            AdminAllTimeContext,
            isDataAvailable: true);

        Assert.False(unavailable.IsDataAvailable);
        Assert.False(unavailable.HasData);
        Assert.Null(unavailable.TotalsRow);
        Assert.Contains(unavailable.Insights, i => i.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

        Assert.True(emptyZero.IsDataAvailable);
        Assert.False(emptyZero.HasData);
        Assert.NotNull(emptyZero.TotalsRow);
        Assert.Contains(emptyZero.Insights, i => i.Contains("No sales opportunities", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WonRevenueByAgent_PreservesAgentPrivacyAndAvoidsCompanyRankingClaims()
    {
        var singleAgent = new[]
        {
            new GraphAgentPerformancePoint(
                "agent-1", "Maria Santos", "maria.santos@acme.ph", true, 12, 4, 33.33m, 3, 2, 1, 66.67m, 3_500_000m, 2_000_000m, 8, 1, 5),
        };

        var agentResult = ReportGraphAnalytics.BuildWonRevenueByAgent(singleAgent, AgentFilteredContext);

        Assert.Contains("Agent (Assigned Personal Records Only)", agentResult.ScopeSummary);
        Assert.Contains("Date Range: Nov 1, 2026 – Nov 30, 2026", agentResult.ActiveFiltersSummary);
        Assert.Contains("Stage: Won", agentResult.ActiveFiltersSummary);
        Assert.DoesNotContain("All Company Agents", agentResult.ActiveFiltersSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(agentResult.Insights, i => i.Contains("Personal scope", StringComparison.Ordinal));
        Assert.DoesNotContain(agentResult.Insights, i => i.Contains("Top revenue contributor", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AllTenGraphs_ReturnCompleteMetadataColumnsInsightsAndSupportingRows()
    {
        var categories = new[]
        {
            new GraphCategoryPoint("Published", 4, 10_000_000m),
            new GraphCategoryPoint("PendingReview", 2, 4_000_000m),
        };
        var leadSources = new[]
        {
            new GraphLeadSourcePoint("Website", 10, 4, 40m),
            new GraphLeadSourcePoint("Referral", 5, 3, 60m),
        };
        var months = new[]
        {
            new GraphMonthlyWonPoint("2026-10-01", "Oct 2026", 2, 2_000_000m, false),
            new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 3, 3_000_000m, true),
        };
        var agents = new[]
        {
            new GraphAgentPerformancePoint("a1", "Alex Cruz", "alex.cruz@acme.ph", true, 10, 4, 40m, 2, 3, 1, 75m, 3_000_000m, 2_500_000m, 6, 0, 4),
            new GraphAgentPerformancePoint("a2", "Bea Reyes", "bea.reyes@acme.ph", true, 8, 2, 25m, 1, 2, 0, 100m, 2_000_000m, 1_500_000m, 5, 1, 3),
        };

        var results = new[]
        {
            ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(months, AdminAllTimeContext),
            ReportGraphAnalytics.BuildSalesPipelineByStage(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildPropertyInventoryByType(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildLeadsByFunnelStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildConversionByLeadSource(leadSources, AdminAllTimeContext),
            ReportGraphAnalytics.BuildWonRevenueByAgent(agents, AdminAllTimeContext),
            ReportGraphAnalytics.BuildConvertedCustomersByAgent(agents, AdminAllTimeContext),
            ReportGraphAnalytics.BuildFollowUpActivitiesByStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildViewingAppointmentsByStatus(categories, AdminAllTimeContext),
        };

        Assert.Equal(10, results.Select(r => r.GraphId).Distinct().Count());
        foreach (var result in results)
        {
            Assert.False(string.IsNullOrWhiteSpace(result.Title));
            Assert.False(string.IsNullOrWhiteSpace(result.ShortDescription));
            Assert.False(string.IsNullOrWhiteSpace(result.BusinessQuestion));
            Assert.False(string.IsNullOrWhiteSpace(result.ValueRepresentation));
            Assert.False(string.IsNullOrWhiteSpace(result.CalculationSummary));
            Assert.True(result.IsDataAvailable);
            Assert.True(result.HasData);
            Assert.NotEmpty(result.Columns);
            Assert.NotEmpty(result.Rows);
            Assert.NotNull(result.TotalsRow);
            Assert.NotEmpty(result.Insights);
        }
    }

    [Fact]
    public void BuildCsv_AndEscapeCsv_HandlesCommasQuotesAndIncludesTotalsRow()
    {
        var sources = new[]
        {
            new GraphLeadSourcePoint("Open House, \"VIP\"", 5, 2, 40m),
        };

        var exportedAtUtc = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var analysis = ReportGraphAnalytics.BuildConversionByLeadSource(sources, AdminAllTimeContext);
        string csv = ReportGraphAnalytics.BuildCsv(analysis, exportedAtUtc);
        string[] lines = csv.TrimEnd('\r', '\n').Split("\r\n", StringSplitOptions.None);

        Assert.Equal(11, lines.Length); // 7 metadata rows + blank row + header + 1 data row + totals row
        Assert.Equal("Graph,Conversion by Lead Source", lines[0]);
        Assert.Equal("Date Range,All Time", lines[3]);
        Assert.Equal("Report Snapshot (UTC),2026-11-30 10:00:00 UTC", lines[5]);
        Assert.Equal("Exported At (UTC),2026-12-01 08:00:00 UTC", lines[6]);
        Assert.Equal(string.Empty, lines[7]);
        Assert.Contains("\"Open House, \"\"VIP\"\"\"", lines[9], StringComparison.Ordinal);
        Assert.StartsWith("Total,", lines[10], StringComparison.Ordinal);
    }

    [Fact]
    public void OutOfRangeSelectedIndex_IsSafelyNormalizedToNull()
    {
        var result = ReportGraphAnalytics.BuildViewingAppointmentsByStatus(
            new[] { new GraphCategoryPoint("Scheduled", 3) },
            AdminAllTimeContext,
            selectedIndex: 99);

        Assert.Null(result.SelectedIndex);
        Assert.DoesNotContain(result.Insights, i => i.StartsWith("Selected ", StringComparison.Ordinal));
    }

    [Fact]
    public void SalesPipelineByStage_SortsInCanonicalPipelineOrderAndCompletesAllStages()
    {
        var unordered = new[]
        {
            new GraphCategoryPoint("Won", 2, 6_000_000m),
            new GraphCategoryPoint("Prospecting", 5, 10_000_000m),
            new GraphCategoryPoint("Negotiation", 1, 3_200_000m),
        };

        var result = ReportGraphAnalytics.BuildSalesPipelineByStage(
            unordered,
            AdminAllTimeContext,
            includeAllCanonicalCategories: true);

        Assert.Equal(ReportChartKind.HorizontalBar, result.ChartKind);
        Assert.Equal(
            ["Prospecting", "Qualified", "Viewing", "Negotiation", "On Hold", "Won", "Lost", "Cancelled"],
            result.HorizontalBars.Select(b => b.Label).ToArray());

        Assert.Equal("5 deals", result.HorizontalBars[0].ValueText);
        Assert.Equal("₱10.0M", result.HorizontalBars[0].SecondaryText);
        Assert.Equal("0 deals", result.HorizontalBars[1].ValueText);
        Assert.Equal("₱0", result.HorizontalBars[1].SecondaryText);
        Assert.Equal("1 deal", result.HorizontalBars[3].ValueText);
        Assert.Equal(ReportChartAccent.Positive, result.HorizontalBars[5].Accent);
        Assert.Equal(ReportChartAccent.Danger, result.HorizontalBars[6].Accent);
    }

    [Fact]
    public void PropertyInventoryByListingStatus_OrdersCanonicalStatusesAndRespectsRoleVisibility()
    {
        var partial = new[]
        {
            new GraphCategoryPoint("Published", 8, 24_000_000m),
            new GraphCategoryPoint("PendingReview", 3, 9_000_000m),
        };

        var adminResult = ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(
            partial,
            AdminAllTimeContext,
            includeAllCanonicalCategories: true);

        Assert.Equal(
            ["Draft", "Pending Review", "Approved", "Rejected", "Published", "Unpublished"],
            adminResult.HorizontalBars.Select(b => b.Label).ToArray());
        Assert.Equal(
            [
                ReportChartAccent.Muted,
                ReportChartAccent.Warning,
                ReportChartAccent.Accent,
                ReportChartAccent.Danger,
                ReportChartAccent.Positive,
                ReportChartAccent.Neutral,
            ],
            adminResult.HorizontalBars.Select(b => b.Accent).ToArray());
        Assert.Equal("8 listings", adminResult.HorizontalBars[4].ValueText);
        Assert.Equal("₱24.0M", adminResult.HorizontalBars[4].SecondaryText);

        var agentPartial = new[]
        {
            new GraphCategoryPoint("Published", 8, 24_000_000m),
        };
        var agentResult = ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(
            agentPartial,
            AgentFilteredContext,
            includeAllCanonicalCategories: true);

        Assert.Equal(
            ["Approved", "Published"],
            agentResult.HorizontalBars.Select(b => b.Label).ToArray());
        Assert.Equal("0 listings", agentResult.HorizontalBars[0].ValueText);
        Assert.Equal("8 listings", agentResult.HorizontalBars[1].ValueText);
    }

    [Fact]
    public void LeadsByFunnelStatus_SeparatesActiveFunnelFromFinalOutcomes()
    {
        var input = new[]
        {
            new GraphCategoryPoint("Lost", 2),
            new GraphCategoryPoint("New", 10),
            new GraphCategoryPoint("Qualified", 4),
        };

        var result = ReportGraphAnalytics.BuildLeadsByFunnelStatus(
            input,
            AdminAllTimeContext,
            includeAllCanonicalCategories: true);

        Assert.Equal(
            ["New", "Contacted", "Qualified", "Closed", "Lost"],
            result.HorizontalBars.Select(b => b.Label).ToArray());
        Assert.Equal("Active Funnel", result.HorizontalBars[0].GroupLabel);
        Assert.Equal("Active Funnel", result.HorizontalBars[1].GroupLabel);
        Assert.Equal("Active Funnel", result.HorizontalBars[2].GroupLabel);
        Assert.Equal("Final Outcomes", result.HorizontalBars[3].GroupLabel);
        Assert.Equal("Final Outcomes", result.HorizontalBars[4].GroupLabel);
        Assert.Equal(ReportChartAccent.Positive, result.HorizontalBars[2].Accent);
        Assert.Equal(ReportChartAccent.Muted, result.HorizontalBars[3].Accent);
        Assert.Equal(ReportChartAccent.Danger, result.HorizontalBars[4].Accent);
    }

    [Fact]
    public void WonRevenueByAgent_SortsDescendingByRevenueWithAdminRanksOnly()
    {
        var agents = new[]
        {
            new GraphAgentPerformancePoint("a2", "Bea Reyes", "bea@acme.ph", true, 8, 2, 25m, 1, 2, 0, 100m, 2_000_000m, 1_500_000m, 5, 1, 3),
            new GraphAgentPerformancePoint("a3", "Carl Lim", "carl@acme.ph", true, 5, 0, 0m, 1, 0, 1, 0m, 0m, 0m, 2, 0, 1),
            new GraphAgentPerformancePoint("a1", "Alex Cruz", "alex@acme.ph", true, 10, 4, 40m, 2, 3, 1, 75m, 5_500_000m, 2_500_000m, 6, 0, 4),
        };

        var adminResult = ReportGraphAnalytics.BuildWonRevenueByAgent(agents, AdminAllTimeContext);
        Assert.Equal(["Alex Cruz", "Bea Reyes", "Carl Lim"], adminResult.HorizontalBars.Select(b => b.Label).ToArray());
        Assert.Equal([1, 2, 3], adminResult.HorizontalBars.Select(b => b.Rank!.Value).ToArray());
        Assert.Equal("₱5.5M", adminResult.HorizontalBars[0].ValueText);
        Assert.Equal("3 won", adminResult.HorizontalBars[0].SecondaryText);
        Assert.Equal(ReportChartAccent.Accent, adminResult.HorizontalBars[0].Accent);
        Assert.Equal(ReportChartAccent.Default, adminResult.HorizontalBars[1].Accent);
        Assert.Equal(ReportChartAccent.Neutral, adminResult.HorizontalBars[2].Accent);

        var agentSingle = ReportGraphAnalytics.BuildWonRevenueByAgent(new[] { agents[2] }, AgentFilteredContext);
        Assert.Single(agentSingle.HorizontalBars);
        Assert.Null(agentSingle.HorizontalBars[0].Rank);
    }

    [Fact]
    public void ViewingAppointmentsByStatus_ProducesDoughnutChartInCanonicalStatusOrder()
    {
        var input = new[]
        {
            new GraphCategoryPoint("NoShow", 1),
            new GraphCategoryPoint("Completed", 6),
            new GraphCategoryPoint("Scheduled", 4),
        };

        var result = ReportGraphAnalytics.BuildViewingAppointmentsByStatus(
            input,
            AdminAllTimeContext,
            includeAllCanonicalCategories: true);

        Assert.Equal(ReportChartKind.Doughnut, result.ChartKind);
        Assert.Equal(
            ["Scheduled", "Confirmed", "Completed", "Cancelled", "No-Show"],
            result.HorizontalBars.Select(b => b.Label).ToArray());
        Assert.Equal(
            [
                ReportChartAccent.Warning,
                ReportChartAccent.Accent,
                ReportChartAccent.Positive,
                ReportChartAccent.Muted,
                ReportChartAccent.Danger,
            ],
            result.HorizontalBars.Select(b => b.Accent).ToArray());
        Assert.Equal("6", result.HorizontalBars[2].ValueText);
        Assert.Equal(5, result.Rows.Count);
        Assert.Equal("11", result.TotalsRow![1]);
    }

    [Fact]
    public void MonthlyWonRevenueTrend_PreservesDealCountsAndMtdFlag()
    {
        var months = new[]
        {
            new GraphMonthlyWonPoint("2026-10-01", "Oct 2026", 4, 4_200_000m, false),
            new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 2, 1_800_000m, true),
        };

        var result = ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(months, AdminAllTimeContext);

        Assert.Equal(2, result.MonthlyBars.Count);
        Assert.Equal(4, result.MonthlyBars[0].DealCount);
        Assert.False(result.MonthlyBars[0].IsMonthToDate);
        Assert.Equal(2, result.MonthlyBars[1].DealCount);
        Assert.True(result.MonthlyBars[1].IsMonthToDate);
    }

    [Fact]
    public void AllTenGraphs_ExposeVerifiedCrmDataSourceHowCountedAndCompactMetadata()
    {
        var categories = new[]
        {
            new GraphCategoryPoint("Published", 4, 10_000_000m),
            new GraphCategoryPoint("PendingReview", 2, 4_000_000m),
        };
        var leadSources = new[]
        {
            new GraphLeadSourcePoint("Website", 10, 4, 40m),
        };
        var months = new[]
        {
            new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 3, 3_000_000m, true),
        };
        var agents = new[]
        {
            new GraphAgentPerformancePoint("a1", "Alex Cruz", "alex.cruz@acme.ph", true, 10, 4, 40m, 2, 3, 1, 75m, 3_000_000m, 2_500_000m, 6, 0, 4),
        };

        var results = new[]
        {
            ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(months, AdminAllTimeContext),
            ReportGraphAnalytics.BuildSalesPipelineByStage(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildPropertyInventoryByType(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildLeadsByFunnelStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildConversionByLeadSource(leadSources, AdminAllTimeContext),
            ReportGraphAnalytics.BuildWonRevenueByAgent(agents, AdminAllTimeContext),
            ReportGraphAnalytics.BuildConvertedCustomersByAgent(agents, AdminAllTimeContext),
            ReportGraphAnalytics.BuildFollowUpActivitiesByStatus(categories, AdminAllTimeContext),
            ReportGraphAnalytics.BuildViewingAppointmentsByStatus(categories, AdminAllTimeContext),
        };

        foreach (var result in results)
        {
            Assert.StartsWith("Source: ", result.DataSourceSummary, StringComparison.Ordinal);
            Assert.Contains("\u2192", result.DataSourceSummary, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(result.HowCountedSummary));
            Assert.Equal("All Time \u00B7 All Agents", result.CompactFiltersSummary);
            Assert.DoesNotContain("API Scope", result.CompactFiltersSummary, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Nov 30, 2026 at ", result.CompactTimestampSummary, StringComparison.Ordinal);
        }

        var agentFiltered = ReportGraphAnalytics.BuildSalesPipelineByStage(categories, AgentFilteredContext);
        Assert.Equal("Nov 1, 2026 – Nov 30, 2026 \u00B7 My Assigned Records \u00B7 Stage: Won", agentFiltered.CompactFiltersSummary);
        Assert.DoesNotContain("API Scope", agentFiltered.CompactFiltersSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PrimarySixGraphs_ExposeClearHumanReadableSupportingTableHeaders()
    {
        var monthly = ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(
            new[] { new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 2, 2_000_000m, true) },
            AdminAllTimeContext);
        Assert.Equal(
            ["Month", "Won Deals", "Won Revenue (₱)", "Share of Revenue", "Period Status"],
            monthly.Columns.Select(c => c.Header).ToArray());

        var pipeline = ReportGraphAnalytics.BuildSalesPipelineByStage(
            new[] { new GraphCategoryPoint("Won", 2, 5_000_000m) },
            AdminAllTimeContext);
        Assert.Equal(
            ["Pipeline Stage", "Number of Opportunities", "Total Deal Value (₱)", "Share of Deals", "Share of Value"],
            pipeline.Columns.Select(c => c.Header).ToArray());

        var inventory = ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(
            new[] { new GraphCategoryPoint("Published", 4, 12_000_000m) },
            AdminAllTimeContext);
        Assert.Equal(
            ["Property Listing Status", "Number of Properties", "Total Property Value (₱)", "Share of Properties", "Share of Value"],
            inventory.Columns.Select(c => c.Header).ToArray());

        var leads = ReportGraphAnalytics.BuildLeadsByFunnelStatus(
            new[] { new GraphCategoryPoint("Qualified", 5) },
            AdminAllTimeContext);
        Assert.Equal(
            ["Lead Status", "Number of Leads", "Share of Leads"],
            leads.Columns.Select(c => c.Header).ToArray());

        var revenueByAgent = ReportGraphAnalytics.BuildWonRevenueByAgent(
            new[] { new GraphAgentPerformancePoint("a1", "Alex Cruz", "alex@acme.ph", true, 5, 2, 40m, 1, 2, 0, 100m, 4_000_000m, 3_000_000m, 3, 0, 2) },
            AdminAllTimeContext);
        Assert.Contains("Won Revenue (₱)", revenueByAgent.Columns.Select(c => c.Header));
        Assert.Contains("Payments Collected (₱)", revenueByAgent.Columns.Select(c => c.Header));
        Assert.Contains("Revenue Share", revenueByAgent.Columns.Select(c => c.Header));

        var viewings = ReportGraphAnalytics.BuildViewingAppointmentsByStatus(
            new[] { new GraphCategoryPoint("Completed", 6) },
            AdminAllTimeContext);
        Assert.Equal(
            ["Appointment Status", "Number of Appointments", "Share of Appointments"],
            viewings.Columns.Select(c => c.Header).ToArray());
    }

    [Fact]
    public void UnavailableGraph_AndAgentPropertyScope_StillPreserveSourceAndCompactMetadata()
    {
        var unavailable = ReportGraphAnalytics.BuildViewingAppointmentsByStatus(
            null,
            AdminAllTimeContext,
            isDataAvailable: false);

        Assert.False(unavailable.IsDataAvailable);
        Assert.Equal("Source: Appointments \u2192 Viewing Appointments", unavailable.DataSourceSummary);
        Assert.False(string.IsNullOrWhiteSpace(unavailable.HowCountedSummary));
        Assert.Equal("All Time \u00B7 All Agents", unavailable.CompactFiltersSummary);

        var agentProperties = ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(
            new[] { new GraphCategoryPoint("Published", 3, 9_000_000m) },
            AgentFilteredContext);

        Assert.Equal("Source: Properties \u2192 Listing Workflow", agentProperties.DataSourceSummary);
        Assert.Contains("Approved and Published", agentProperties.HowCountedSummary, StringComparison.Ordinal);
    }
}

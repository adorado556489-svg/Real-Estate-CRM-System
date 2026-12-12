using System.Text;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public class CsvExportTests
{
    private static readonly DateTime FixedSnapshotUtc = new(2026, 11, 30, 10, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime FixedExportedUtc = new(2026, 12, 1, 9, 15, 45, DateTimeKind.Utc);

    private static readonly ReportFilterContext AdminContext = new(
        IsAdmin: true,
        ScopeLabel: "Company",
        DateRangeLabel: "Nov 1, 2026 – Nov 30, 2026",
        AgentFilterLabel: "Maria Clara Santos",
        SectionFilters: new[] { "Lead Type: Buyer", "Lead Status: Converted" },
        GeneratedAtUtc: FixedSnapshotUtc,
        CompanyLabel: "Sunrise Realty Corp");

    private static readonly ReportFilterContext AgentContext = new(
        IsAdmin: false,
        ScopeLabel: "Assigned Agent",
        DateRangeLabel: "Last 30 Days",
        AgentFilterLabel: null,
        SectionFilters: Array.Empty<string>(),
        GeneratedAtUtc: FixedSnapshotUtc,
        CompanyLabel: "Sunrise Realty Corp");

    [Fact]
    public void EscapeCell_HandlesRfc4180CommasQuotesNewlinesAndWhitespace()
    {
        Assert.Equal(string.Empty, CsvExportWriter.EscapeCell(null));
        Assert.Equal(string.Empty, CsvExportWriter.EscapeCell(string.Empty));
        Assert.Equal("Published", CsvExportWriter.EscapeCell("Published"));
        Assert.Equal("\"Open House, \"\"VIP\"\"\"", CsvExportWriter.EscapeCell("Open House, \"VIP\""));
        Assert.Equal("\"Line 1\nLine 2\"", CsvExportWriter.EscapeCell("Line 1\nLine 2"));
        Assert.Equal("\"  leading space\"", CsvExportWriter.EscapeCell("  leading space"));
        Assert.Equal("\"trailing space \"", CsvExportWriter.EscapeCell("trailing space "));
    }

    [Fact]
    public void EscapeCell_NeutralizesFormulaPayloadsWhilePreservingSignedNumbersAndCurrency()
    {
        Assert.Equal("'=SUM(A1:A5)", CsvExportWriter.EscapeCell("=SUM(A1:A5)"));
        Assert.Equal("'@SUM(1+1)", CsvExportWriter.EscapeCell("@SUM(1+1)"));
        Assert.Equal("'+cmd|' /C calc'!A0", CsvExportWriter.EscapeCell("+cmd|' /C calc'!A0"));
        Assert.Equal("'-2+3", CsvExportWriter.EscapeCell("-2+3"));
        Assert.Equal("'\t=1+1", CsvExportWriter.EscapeCell("\t=1+1"));
        Assert.Equal("\"' =HYPERLINK(\"\"http://x\"\")\"", CsvExportWriter.EscapeCell(" =HYPERLINK(\"http://x\")"));
        Assert.Equal("' \t=SUM(A1)", CsvExportWriter.EscapeCell(" \t=SUM(A1)"));
        Assert.Equal("\"' \n=1+1\"", CsvExportWriter.EscapeCell(" \n=1+1"));
        Assert.Equal("'\u00A0=1+1", CsvExportWriter.EscapeCell("\u00A0=1+1"));
        Assert.Equal("' -2+3", CsvExportWriter.EscapeCell(" -2+3"));
        Assert.Equal("'\u00A0-2+3", CsvExportWriter.EscapeCell("\u00A0-2+3"));

        // Legitimate numeric/display signs must NOT be corrupted with a leading apostrophe.
        Assert.Equal("-123.45", CsvExportWriter.EscapeCell("-123.45"));
        Assert.Equal("\"-1,500.00\"", CsvExportWriter.EscapeCell("-1,500.00"));
        Assert.Equal("-15.0%", CsvExportWriter.EscapeCell("-15.0%"));
        Assert.Equal("\"-₱2,500.00\"", CsvExportWriter.EscapeCell("-₱2,500.00"));
        Assert.Equal("-", CsvExportWriter.EscapeCell("-"));
        Assert.Equal("—", CsvExportWriter.EscapeCell("—"));
    }

    [Fact]
    public void Utf8BomEncoding_PreservesPesoSignAndUnicodeRoundTrip()
    {
        var csv = new CsvDocumentBuilder();
        csv.AppendRow("Agent Name", "Won Revenue (₱)");
        csv.AppendRow("José María Peña", CsvExportWriter.FormatCurrency(1_234_567.89m));

        using var ms = new MemoryStream();
        using (var writer = new StreamWriter(ms, CsvExportWriter.Utf8BomEncoding, leaveOpen: true))
        {
            writer.Write(csv.ToString());
        }

        byte[] bytes = ms.ToArray();
        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        string decoded = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("\r\n", decoded, StringComparison.Ordinal);
        Assert.Contains("José María Peña,\"₱1,234,567.89\"\r\n", decoded, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildOverviewCsv_IncludesMetadataExecutiveKpisMiddleNamesAndAgentTotals()
    {
        var input = BuildSampleOverviewInput(includeAdminOnlyFields: true);
        CsvExportResult result = ReportCsvExporter.BuildOverviewCsv(
            input,
            AdminContext,
            "Sunrise Realty Corp (Main Tenant)",
            FixedExportedUtc);

        Assert.Equal(2, result.DataRowCount);
        string csv = result.Content;
        Assert.Contains("\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Report,Business Intelligence Overview Report\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Company,Sunrise Realty Corp (Main Tenant)\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Report Snapshot (UTC),2026-11-30 10:30:00 UTC\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Exported At (UTC),2026-12-01 09:15:45 UTC\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Pending Approval Properties,3\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Archived Properties,2\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Average Days to Convert,14.25\r\n", csv, StringComparison.Ordinal);
        Assert.Contains(
            "Agent Name,Agent Email,Account Status,Active Leads,Converted Customers,Lead Conversion Rate (%),Open Deals,Won Deals,Lost Deals,Win Rate (%),Won Revenue (₱),Payments Collected (₱),Completed Follow-Ups,Overdue Follow-Ups,Completed Viewings\r\n",
            csv,
            StringComparison.Ordinal);
        // Middle name preserved and inactive status kept in dedicated Account Status column.
        Assert.Contains(
            "Maria Clara Santos,maria.santos@sunrise.ph,Active,10,4,40.00%,3,2,1,66.67%,\"₱3,500,000.00\",\"₱2,000,000.00\",8,1,5\r\n",
            csv,
            StringComparison.Ordinal);
        Assert.Contains(
            "Juan Carlos dela Cruz,—,Inactive,5,1,20.00%,1,1,0,100.00%,\"₱1,500,000.00\",\"₱1,500,000.00\",4,2,3\r\n",
            csv,
            StringComparison.Ordinal);
        // Weighted overall rates: 5/15 = 33.33% lead conv, 3/4 = 75.00% win rate.
        Assert.Contains(
            "Total,,2 agent(s),15,5,33.33%,4,3,1,75.00%,\"₱5,000,000.00\",\"₱3,500,000.00\",12,3,8\r\n",
            csv,
            StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPropertiesCsv_RespectsAdminVsAgentFieldIsolationAndComputesShares()
    {
        var adminProps = BuildSampleOverviewInput(includeAdminOnlyFields: true).PropertyInventory;
        var agentProps = BuildSampleOverviewInput(includeAdminOnlyFields: false).PropertyInventory;

        string adminCsv = ReportCsvExporter.BuildPropertiesCsv(adminProps, AdminContext, "Sunrise Realty", FixedExportedUtc).Content;
        string agentCsv = ReportCsvExporter.BuildPropertiesCsv(agentProps, AgentContext, "Sunrise Realty", FixedExportedUtc).Content;

        Assert.Contains("Pending Approval Properties,3\r\n", adminCsv, StringComparison.Ordinal);
        Assert.Contains("Archived Properties,2\r\n", adminCsv, StringComparison.Ordinal);
        Assert.Contains("Listing Status,Properties Count,Share of Count (%),Total Inventory Value (₱),Share of Value (%)\r\n", adminCsv, StringComparison.Ordinal);
        Assert.Contains("Pending Review,3,30.00%,\"₱6,000,000.00\",25.00%\r\n", adminCsv, StringComparison.Ordinal);

        Assert.DoesNotContain("Pending Approval Properties", agentCsv, StringComparison.Ordinal);
        Assert.DoesNotContain("Archived Properties", agentCsv, StringComparison.Ordinal);
        Assert.Contains("Scope,Agent (Assigned Personal Records Only)  •  API Scope: Assigned Agent\r\n", agentCsv, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildLeadsSalesAgentAndActivityCsv_IncludeAllBreakdownsAndTotalsWithoutPrecisionLoss()
    {
        var overview = BuildSampleOverviewInput(includeAdminOnlyFields: true);

        CsvExportResult leadsCsv = ReportCsvExporter.BuildLeadsCustomersCsv(
            overview.LeadsAndCustomers, AdminContext, "Sunrise Realty", FixedExportedUtc);
        Assert.Contains("Leads by Funnel Status\r\n", leadsCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Leads by Lead Type\r\n", leadsCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Conversion by Lead Source\r\n", leadsCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Monthly Lead and Conversion Trend\r\n", leadsCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Total,15,5,33.33%,100.00%\r\n", leadsCsv.Content, StringComparison.Ordinal);

        CsvExportResult salesCsv = ReportCsvExporter.BuildSalesPerformanceCsv(
            overview.SalesPerformance, AdminContext, "Sunrise Realty", FixedExportedUtc);
        Assert.Contains("Payment Collection Rate (%),70.00%\r\n", salesCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Sales Pipeline by Stage\r\n", salesCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Monthly Closed Won Revenue\r\n", salesCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Nov 2026 (MTD),Month-to-date,2,\"₱3,500,000.00\",70.00%\r\n", salesCsv.Content, StringComparison.Ordinal);

        CsvExportResult agentCsv = ReportCsvExporter.BuildAgentPerformanceCsv(
            overview.AgentPerformance, AgentContext, "Sunrise Realty", FixedExportedUtc);
        Assert.Equal(2, agentCsv.DataRowCount);
        Assert.Contains("Overall Win Rate (%),75.00%\r\n", agentCsv.Content, StringComparison.Ordinal);

        CsvExportResult activityCsv = ReportCsvExporter.BuildActivityCsv(
            overview.ActivitySummary, AdminContext, "Sunrise Realty", FixedExportedUtc);
        Assert.Contains("Viewing No-Show Rate (%),12.50%\r\n", activityCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Follow-Up Activities by Status\r\n", activityCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Viewing Appointments by Status\r\n", activityCsv.Content, StringComparison.Ordinal);
        Assert.Contains("Customer Interactions by Type\r\n", activityCsv.Content, StringComparison.Ordinal);
        Assert.Contains("No-Show,1,12.50%\r\n", activityCsv.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildCsv_AllTenBiGraphs_IncludeMetadataHeadersAndAccurateTotals()
    {
        var overview = BuildSampleOverviewInput(includeAdminOnlyFields: true);
        var agents = overview.AgentPerformance.Agents;
        var categories = overview.PropertyInventory.ByListingStatus;
        var leadSources = overview.LeadsAndCustomers.ByLeadSource;
        var months = overview.SalesPerformance.MonthlyWonSales;

        var analyses = new[]
        {
            ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(months, AdminContext),
            ReportGraphAnalytics.BuildSalesPipelineByStage(overview.SalesPerformance.ByStage, AdminContext),
            ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(categories, AdminContext),
            ReportGraphAnalytics.BuildPropertyInventoryByType(overview.PropertyInventory.ByPropertyType, AdminContext),
            ReportGraphAnalytics.BuildLeadsByFunnelStatus(overview.LeadsAndCustomers.ByLeadStatus, AdminContext),
            ReportGraphAnalytics.BuildConversionByLeadSource(leadSources, AdminContext),
            ReportGraphAnalytics.BuildWonRevenueByAgent(agents, AdminContext),
            ReportGraphAnalytics.BuildConvertedCustomersByAgent(agents, AdminContext),
            ReportGraphAnalytics.BuildFollowUpActivitiesByStatus(overview.ActivitySummary.ByFollowUpStatus, AdminContext),
            ReportGraphAnalytics.BuildViewingAppointmentsByStatus(overview.ActivitySummary.ByAppointmentStatus, AdminContext),
        };

        Assert.Equal(10, analyses.Length);
        foreach (var analysis in analyses)
        {
            string csv = ReportGraphAnalytics.BuildCsv(analysis, FixedExportedUtc);
            Assert.Contains($"Graph,{analysis.Title}\r\n", csv, StringComparison.Ordinal);
            Assert.Contains("Exported At (UTC),2026-12-01 09:15:45 UTC\r\n", csv, StringComparison.Ordinal);
            Assert.Contains("\r\nTotal,", csv, StringComparison.Ordinal);
        }

        string wonRevenueCsv = ReportGraphAnalytics.BuildCsv(analyses[6], FixedExportedUtc);
        Assert.Contains("Agent Name,Agent Email,Account Status,Won Deals,Lost Deals,Open Deals,Win Rate,Won Revenue (₱),Payments Collected (₱),Revenue Share\r\n", wonRevenueCsv, StringComparison.Ordinal);
        Assert.Contains("Total,,,3,1,4,75%,\"₱5,000,000.00\",\"₱3,500,000.00\",100.0%\r\n", wonRevenueCsv, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAgentPerformanceCsv_ExportsLargeDatasetsWithoutSilentTruncation()
    {
        const int rowCount = 1_500;
        var manyAgents = Enumerable.Range(1, rowCount)
            .Select(i => new GraphAgentPerformancePoint(
                $"agent-{i}",
                $"Agent {i} Santos",
                $"agent{i}@sunrise.ph",
                i % 2 == 0,
                10,
                5,
                50m,
                2,
                3,
                1,
                75m,
                100_000m,
                80_000m,
                4,
                0,
                2))
            .ToList();

        var input = new AgentPerformanceCsvInput(rowCount, rowCount * 100_000m, rowCount * 80_000m, rowCount * 5, manyAgents);
        CsvExportResult result = ReportCsvExporter.BuildAgentPerformanceCsv(input, AdminContext, "Sunrise Realty", FixedExportedUtc);

        Assert.Equal(rowCount, result.DataRowCount);
        Assert.Contains("Agent 1500 Santos,agent1500@sunrise.ph,Active,", result.Content, StringComparison.Ordinal);
        Assert.Contains("Total,,\"1,500 agent(s)\",", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyReportCollections_DoNotDivideByZeroAndExportCleanly()
    {
        var emptyLeads = new LeadsCustomersCsvInput(
            0, 0, 0, 0m, 0, 0, 0, 0, 0, 0, 0, 0m,
            Array.Empty<GraphCategoryPoint>(),
            Array.Empty<GraphCategoryPoint>(),
            Array.Empty<GraphLeadSourcePoint>(),
            Array.Empty<MonthlyLeadTrendPoint>());

        CsvExportResult result = ReportCsvExporter.BuildLeadsCustomersCsv(
            emptyLeads,
            new ReportFilterContext(false, "Assigned Agent", "Today", null, Array.Empty<string>(), null),
            null,
            FixedExportedUtc);

        Assert.Equal(0, result.DataRowCount);
        Assert.Contains("Company,—\r\n", result.Content, StringComparison.Ordinal);
        Assert.Contains("Report Snapshot (UTC),Unavailable\r\n", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("NaN", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("∞", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildCsv_AllTenBiGraphs_IncludeCompanyAndConsistentUtcSnapshotMetadata()
    {
        var overview = BuildSampleOverviewInput(includeAdminOnlyFields: true);
        var analyses = new[]
        {
            ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(overview.SalesPerformance.MonthlyWonSales, AdminContext),
            ReportGraphAnalytics.BuildSalesPipelineByStage(overview.SalesPerformance.ByStage, AdminContext),
            ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(overview.PropertyInventory.ByListingStatus, AdminContext),
            ReportGraphAnalytics.BuildPropertyInventoryByType(overview.PropertyInventory.ByPropertyType, AdminContext),
            ReportGraphAnalytics.BuildLeadsByFunnelStatus(overview.LeadsAndCustomers.ByLeadStatus, AdminContext),
            ReportGraphAnalytics.BuildConversionByLeadSource(overview.LeadsAndCustomers.ByLeadSource, AdminContext),
            ReportGraphAnalytics.BuildWonRevenueByAgent(overview.AgentPerformance.Agents, AdminContext),
            ReportGraphAnalytics.BuildConvertedCustomersByAgent(overview.AgentPerformance.Agents, AdminContext),
            ReportGraphAnalytics.BuildFollowUpActivitiesByStatus(overview.ActivitySummary.ByFollowUpStatus, AdminContext),
            ReportGraphAnalytics.BuildViewingAppointmentsByStatus(overview.ActivitySummary.ByAppointmentStatus, AdminContext),
        };

        foreach (var analysis in analyses)
        {
            string csv = ReportGraphAnalytics.BuildCsv(analysis, FixedExportedUtc);
            string[] lines = csv.Split("\r\n", StringSplitOptions.None);
            Assert.StartsWith("Graph,", lines[0], StringComparison.Ordinal);
            Assert.StartsWith("Description,", lines[1], StringComparison.Ordinal);
            Assert.Equal("Company,Sunrise Realty Corp", lines[2]);
            Assert.StartsWith("Scope,", lines[3], StringComparison.Ordinal);
            Assert.Equal("Date Range,\"Nov 1, 2026 – Nov 30, 2026\"", lines[4]);
            Assert.StartsWith("Active Filters,", lines[5], StringComparison.Ordinal);
            Assert.Equal("Report Snapshot (UTC),2026-11-30 10:30:00 UTC", lines[6]);
            Assert.Equal("Exported At (UTC),2026-12-01 09:15:45 UTC", lines[7]);
            Assert.Equal(string.Empty, lines[8]);
        }

        var noCompanyCtx = AdminContext with { CompanyLabel = "   " };
        string withoutCompanyCsv = ReportGraphAnalytics.BuildCsv(
            ReportGraphAnalytics.BuildSalesPipelineByStage(overview.SalesPerformance.ByStage, noCompanyCtx),
            FixedExportedUtc);
        Assert.DoesNotContain("\r\nCompany,", withoutCompanyCsv, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPropertyInventoryByType_And_BuildConversionByLeadSource_PreserveFreeTextAndNormalizeBlanks()
    {
        var types = new[]
        {
            new GraphCategoryPoint("TownHouse", 4, 12_000_000m),
            new GraphCategoryPoint("House and Lot", 3, 9_000_000m),
            new GraphCategoryPoint("   ", 2, 2_000_000m),
            new GraphCategoryPoint(string.Empty, 1, 1_000_000m),
        };

        var typeAnalysis = ReportGraphAnalytics.BuildPropertyInventoryByType(types, AdminContext);
        Assert.Equal("TownHouse", typeAnalysis.Rows[0][0]);
        Assert.Equal("House and Lot", typeAnalysis.Rows[1][0]);
        Assert.Equal("Unspecified", typeAnalysis.Rows[2][0]);
        Assert.Equal("Unspecified", typeAnalysis.Rows[3][0]);

        string typeCsv = ReportGraphAnalytics.BuildCsv(typeAnalysis, FixedExportedUtc);
        Assert.Contains("TownHouse,4,", typeCsv, StringComparison.Ordinal);
        Assert.DoesNotContain("Town House", typeCsv, StringComparison.Ordinal);
        Assert.Contains("House and Lot,3,", typeCsv, StringComparison.Ordinal);
        Assert.Contains("Unspecified,2,", typeCsv, StringComparison.Ordinal);

        var sources = new[]
        {
            new GraphLeadSourcePoint("Open House, \"VIP\"", 5, 2, 40m),
            new GraphLeadSourcePoint("   ", 3, 1, 33.33m),
            new GraphLeadSourcePoint(string.Empty, 2, 0, 0m),
        };

        var sourceAnalysis = ReportGraphAnalytics.BuildConversionByLeadSource(sources, AdminContext);
        Assert.Equal("Open House, \"VIP\"", sourceAnalysis.Rows[0][0]);
        Assert.Equal("Unspecified", sourceAnalysis.Rows[1][0]);
        Assert.Equal("Unspecified", sourceAnalysis.Rows[2][0]);

        string sourceCsv = ReportGraphAnalytics.BuildCsv(sourceAnalysis, FixedExportedUtc);
        Assert.Contains("Unspecified,3,1,33.33%,", sourceCsv, StringComparison.Ordinal);
        Assert.Contains("Unspecified,2,0,0%,", sourceCsv, StringComparison.Ordinal);
    }

    [Fact]
    public void AppliedReportFilterTracker_KeepsCommittedSnapshotUntilNewLoadCommits()
    {
        var tracker = new AppliedReportFilterTracker();
        const string section = "Sales";

        var appliedJan = new AppliedReportFilterSnapshot(
            "Jan 1, 2026 – Jan 31, 2026",
            "Maria Clara Santos",
            new[] { "Pipeline Stage: Won" },
            "Sunrise Realty Corp");

        long req1 = tracker.BeginLoad(section);
        Assert.True(tracker.CommitLoad(section, req1, appliedJan));

        // User edits date pickers without clicking Apply Filters.
        var unappliedFeb = new AppliedReportFilterSnapshot(
            "Feb 1, 2026 – Feb 28, 2026",
            "All Agents",
            new[] { "Pipeline Stage: Lost" },
            "Sunrise Realty Corp");

        ReportFilterContext beforeApplyCtx = tracker.BuildFilterContext(
            section, isAdmin: true, "Company", FixedSnapshotUtc, unappliedFeb);
        Assert.Equal("Jan 1, 2026 – Jan 31, 2026", beforeApplyCtx.DateRangeLabel);
        Assert.Equal("Maria Clara Santos", beforeApplyCtx.AgentFilterLabel);
        Assert.Equal(new[] { "Pipeline Stage: Won" }, beforeApplyCtx.SectionFilters);

        // Cancelled refresh preserves the committed Jan snapshot; stale req2 cannot commit after req3 starts.
        long req2 = tracker.BeginLoad(section);
        long req3 = tracker.BeginLoad(section);
        Assert.False(tracker.CommitLoad(section, req2, unappliedFeb));
        tracker.CancelLoad(section, req3);

        ReportFilterContext afterCancelCtx = tracker.BuildFilterContext(
            section, isAdmin: true, "Company", FixedSnapshotUtc, unappliedFeb);
        Assert.Equal("Jan 1, 2026 – Jan 31, 2026", afterCancelCtx.DateRangeLabel);

        // Failed latest refresh clears committed snapshot.
        tracker.FailLoad(section, req3);
        Assert.Null(tracker.GetCommittedSnapshot(section));

        // Applying and committing a new range updates metadata.
        var appliedMar = new AppliedReportFilterSnapshot(
            "Mar 1, 2026 – Mar 31, 2026",
            null,
            Array.Empty<string>(),
            "Sunrise Realty Corp");
        long req4 = tracker.BeginLoad(section);
        Assert.True(tracker.CommitLoad(section, req4, appliedMar));

        ReportFilterContext committedMarCtx = tracker.BuildFilterContext(
            section, isAdmin: true, "Company", FixedSnapshotUtc, unappliedFeb);
        Assert.Equal("Mar 1, 2026 – Mar 31, 2026", committedMarCtx.DateRangeLabel);
    }

    private static OverviewCsvInput BuildSampleOverviewInput(bool includeAdminOnlyFields)
    {
        var props = new PropertyInventoryCsvInput(
            TotalActiveProperties: 10,
            ArchivedPropertiesCount: includeAdminOnlyFields ? 2 : null,
            PendingReviewCount: includeAdminOnlyFields ? 3 : null,
            PublishedCount: 7,
            TotalInventoryValue: 24_000_000m,
            PublishedInventoryValue: 18_000_000m,
            AveragePropertyPrice: 2_400_000m,
            ByListingStatus: new[]
            {
                new GraphCategoryPoint("Published", 7, 18_000_000m),
                new GraphCategoryPoint("PendingReview", 3, 6_000_000m),
            },
            ByPropertyType: new[]
            {
                new GraphCategoryPoint("Condominium", 6, 14_000_000m),
                new GraphCategoryPoint("House and Lot", 4, 10_000_000m),
            });

        var leads = new LeadsCustomersCsvInput(
            TotalActiveLeads: 15,
            ConvertedLeadsCount: 5,
            UnconvertedLeadsCount: 10,
            ConversionRatePercent: 33.33m,
            BuyerLeadsCount: 11,
            SellerLeadsCount: 4,
            TotalCustomersCount: 5,
            ActiveCustomersCount: 4,
            InactiveCustomersCount: 1,
            BuyerCustomersCount: 4,
            SellerCustomersCount: 1,
            AverageDaysToConvert: 14.25m,
            ByLeadStatus: new[]
            {
                new GraphCategoryPoint("Qualified", 10),
                new GraphCategoryPoint("Converted", 5),
            },
            ByLeadType: new[]
            {
                new GraphCategoryPoint("Buyer", 11),
                new GraphCategoryPoint("Seller", 4),
            },
            ByLeadSource: new[]
            {
                new GraphLeadSourcePoint("Website", 10, 4, 40m),
                new GraphLeadSourcePoint("Referral", 5, 1, 20m),
            },
            MonthlyTrend: new[]
            {
                new MonthlyLeadTrendPoint("2026-11", "Nov 2026", 15, 5),
            });

        var sales = new SalesPerformanceCsvInput(
            TotalActiveOpportunities: 8,
            OpenOpportunitiesCount: 4,
            WonOpportunitiesCount: 3,
            LostOpportunitiesCount: 1,
            CancelledOpportunitiesCount: 0,
            WinRatePercent: 75m,
            TotalOpenPipelineValue: 9_000_000m,
            TotalWonValue: 5_000_000m,
            AverageWonDealValue: 1_666_666.67m,
            AcceptedOffersCount: 3,
            AverageAcceptedOfferAmount: 1_666_666.67m,
            TotalCompletedPaymentsCollected: 3_500_000m,
            CollectionRatePercent: 70m,
            ByStage: new[]
            {
                new GraphCategoryPoint("Negotiation", 4, 9_000_000m),
                new GraphCategoryPoint("Won", 3, 5_000_000m),
                new GraphCategoryPoint("Lost", 1, 1_000_000m),
            },
            MonthlyWonSales: new[]
            {
                new GraphMonthlyWonPoint("2026-10-01", "Oct 2026", 1, 1_500_000m, false),
                new GraphMonthlyWonPoint("2026-11-01", "Nov 2026", 2, 3_500_000m, true),
            });

        var agents = new[]
        {
            new GraphAgentPerformancePoint("a1", "Maria Clara Santos", "maria.santos@sunrise.ph", true, 10, 4, 40m, 3, 2, 1, 66.67m, 3_500_000m, 2_000_000m, 8, 1, 5),
            new GraphAgentPerformancePoint("a2", "Juan Carlos dela Cruz", string.Empty, false, 5, 1, 20m, 1, 1, 0, 100m, 1_500_000m, 1_500_000m, 4, 2, 3),
        };

        var agentPerf = new AgentPerformanceCsvInput(agents.Length, 5_000_000m, 3_500_000m, 5, agents);

        var activity = new ActivityCsvInput(
            TotalFollowUps: 15,
            PendingFollowUpsCount: 3,
            CompletedFollowUpsCount: 12,
            CancelledFollowUpsCount: 0,
            OverdueFollowUpsCount: 2,
            FollowUpCompletionRatePercent: 80m,
            TotalViewingAppointments: 8,
            ScheduledViewingsCount: 2,
            ConfirmedViewingsCount: 1,
            CompletedViewingsCount: 4,
            CancelledViewingsCount: 0,
            NoShowViewingsCount: 1,
            ViewingCompletionRatePercent: 50m,
            ViewingNoShowRatePercent: 12.5m,
            TotalInteractionsCount: 12,
            ByFollowUpStatus: new[]
            {
                new GraphCategoryPoint("Completed", 12),
                new GraphCategoryPoint("Pending", 3),
            },
            ByAppointmentStatus: new[]
            {
                new GraphCategoryPoint("Completed", 4),
                new GraphCategoryPoint("Scheduled", 2),
                new GraphCategoryPoint("Confirmed", 1),
                new GraphCategoryPoint("NoShow", 1),
            },
            ByInteractionType: new[]
            {
                new GraphCategoryPoint("Call", 8),
                new GraphCategoryPoint("SiteVisit", 4),
            });

        return new OverviewCsvInput(props, leads, sales, agentPerf, activity);
    }
}

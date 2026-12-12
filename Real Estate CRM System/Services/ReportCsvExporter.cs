namespace RealEstate.desktop.Services;

internal sealed record CsvExportResult(string Content, int DataRowCount);

internal sealed record AppliedReportFilterSnapshot(
    string DateRangeLabel,
    string? AgentFilterLabel,
    IReadOnlyList<string> SectionFilters,
    string? CompanyLabel);

/// <summary>
/// Tracks the filter snapshot that produced each section's currently displayed data
/// so CSV/graph metadata reflects committed filters rather than unapplied UI edits.
/// </summary>
internal sealed class AppliedReportFilterTracker
{
    private readonly Dictionary<string, AppliedReportFilterSnapshot> _committed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _activeRequestIds = new(StringComparer.Ordinal);
    private long _nextRequestId;

    public long BeginLoad(string sectionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        long id = ++_nextRequestId;
        _activeRequestIds[sectionKey] = id;
        return id;
    }

    public bool CommitLoad(string sectionKey, long requestId, AppliedReportFilterSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!_activeRequestIds.TryGetValue(sectionKey, out long activeId) || activeId != requestId)
        {
            return false;
        }

        _committed[sectionKey] = snapshot;
        return true;
    }

    public void CancelLoad(string sectionKey, long requestId)
    {
        // Intentionally preserve any previously committed snapshot so a cancelled
        // refresh continues to describe the data already displayed to the user.
        _ = sectionKey;
        _ = requestId;
    }

    public void FailLoad(string sectionKey, long requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        if (_activeRequestIds.TryGetValue(sectionKey, out long activeId) && activeId == requestId)
        {
            _committed.Remove(sectionKey);
        }
    }

    public void ClearSection(string sectionKey)
    {
        if (!string.IsNullOrWhiteSpace(sectionKey))
        {
            _committed.Remove(sectionKey);
        }
    }

    public AppliedReportFilterSnapshot? GetCommittedSnapshot(string sectionKey) =>
        !string.IsNullOrWhiteSpace(sectionKey) && _committed.TryGetValue(sectionKey, out var snapshot)
            ? snapshot
            : null;

    public ReportFilterContext BuildFilterContext(
        string sectionKey,
        bool isAdmin,
        string? scopeLabel,
        DateTime? generatedAtUtc,
        AppliedReportFilterSnapshot fallbackSnapshot)
    {
        ArgumentNullException.ThrowIfNull(fallbackSnapshot);
        AppliedReportFilterSnapshot effective = GetCommittedSnapshot(sectionKey) ?? fallbackSnapshot;

        return new ReportFilterContext(
            isAdmin,
            scopeLabel ?? (isAdmin ? "Company CRM" : "My Records Only"),
            effective.DateRangeLabel,
            isAdmin ? effective.AgentFilterLabel : null,
            effective.SectionFilters,
            generatedAtUtc,
            effective.CompanyLabel);
    }
}

internal sealed record MonthlyLeadTrendPoint(
    string MonthKey,
    string Label,
    int NewLeadsCount,
    int ConvertedCount);

internal sealed record PropertyInventoryCsvInput(
    int TotalActiveProperties,
    int? ArchivedPropertiesCount,
    int? PendingReviewCount,
    int PublishedCount,
    decimal TotalInventoryValue,
    decimal PublishedInventoryValue,
    decimal AveragePropertyPrice,
    IReadOnlyList<GraphCategoryPoint> ByListingStatus,
    IReadOnlyList<GraphCategoryPoint> ByPropertyType);

internal sealed record CustomerRetentionCsvInput(
    string MetricLabel,
    string FormulaDescription,
    string PeriodStart,
    string PeriodEnd,
    bool IsDefaultPeriod,
    int CustomersAtPeriodStart,
    int NewCustomersInPeriod,
    int RetainedCustomersCount,
    decimal RetentionRatePercent,
    bool HasSufficientBaseline,
    int CustomersWithCompletedBusinessCount,
    int RepeatCustomersCount,
    decimal RepeatCustomerRatePercent);

internal sealed record LeadsCustomersCsvInput(
    int TotalActiveLeads,
    int ConvertedLeadsCount,
    int UnconvertedLeadsCount,
    decimal ConversionRatePercent,
    int BuyerLeadsCount,
    int SellerLeadsCount,
    int TotalCustomersCount,
    int ActiveCustomersCount,
    int InactiveCustomersCount,
    int BuyerCustomersCount,
    int SellerCustomersCount,
    decimal AverageDaysToConvert,
    IReadOnlyList<GraphCategoryPoint> ByLeadStatus,
    IReadOnlyList<GraphCategoryPoint> ByLeadType,
    IReadOnlyList<GraphLeadSourcePoint> ByLeadSource,
    IReadOnlyList<MonthlyLeadTrendPoint> MonthlyTrend,
    CustomerRetentionCsvInput? CustomerRetention = null);

internal sealed record SalesPerformanceCsvInput(
    int TotalActiveOpportunities,
    int OpenOpportunitiesCount,
    int WonOpportunitiesCount,
    int LostOpportunitiesCount,
    int CancelledOpportunitiesCount,
    decimal WinRatePercent,
    decimal TotalOpenPipelineValue,
    decimal TotalWonValue,
    decimal AverageWonDealValue,
    int AcceptedOffersCount,
    decimal AverageAcceptedOfferAmount,
    decimal TotalCompletedPaymentsCollected,
    decimal CollectionRatePercent,
    IReadOnlyList<GraphCategoryPoint> ByStage,
    IReadOnlyList<GraphMonthlyWonPoint> MonthlyWonSales);

internal sealed record AgentPerformanceCsvInput(
    int AgentCount,
    decimal TotalWonValue,
    decimal TotalPaymentsCollected,
    int TotalConvertedCustomers,
    IReadOnlyList<GraphAgentPerformancePoint> Agents);

internal sealed record ActivityCsvInput(
    int TotalFollowUps,
    int PendingFollowUpsCount,
    int CompletedFollowUpsCount,
    int CancelledFollowUpsCount,
    int OverdueFollowUpsCount,
    decimal FollowUpCompletionRatePercent,
    int TotalViewingAppointments,
    int ScheduledViewingsCount,
    int ConfirmedViewingsCount,
    int CompletedViewingsCount,
    int CancelledViewingsCount,
    int NoShowViewingsCount,
    decimal ViewingCompletionRatePercent,
    decimal ViewingNoShowRatePercent,
    int TotalInteractionsCount,
    IReadOnlyList<GraphCategoryPoint> ByFollowUpStatus,
    IReadOnlyList<GraphCategoryPoint> ByAppointmentStatus,
    IReadOnlyList<GraphCategoryPoint> ByInteractionType);

internal sealed record OverviewCsvInput(
    PropertyInventoryCsvInput PropertyInventory,
    LeadsCustomersCsvInput LeadsAndCustomers,
    SalesPerformanceCsvInput SalesPerformance,
    AgentPerformanceCsvInput AgentPerformance,
    ActivityCsvInput ActivitySummary);

/// <summary>
/// Builds complete, spreadsheet-friendly CSV exports for every report section
/// using pure C# inputs so the logic is directly unit-testable.
/// </summary>
internal static class ReportCsvExporter
{
    public static CsvExportResult BuildOverviewCsv(
        OverviewCsvInput overview,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(overview);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Business Intelligence Overview Report", companyLabel, context, exportedAtUtc);

        csv.AppendSectionHeader("Executive KPI Summary");
        csv.AppendRow("Metric", "Value");

        AppendPropertyKpiRows(csv, overview.PropertyInventory, context.IsAdmin);
        csv.AppendKeyValue("Total Active Leads", CsvExportWriter.FormatInt(overview.LeadsAndCustomers.TotalActiveLeads));
        csv.AppendKeyValue("Converted Leads", CsvExportWriter.FormatInt(overview.LeadsAndCustomers.ConvertedLeadsCount));
        csv.AppendKeyValue("Lead Conversion Rate (%)", CsvExportWriter.FormatPercent(overview.LeadsAndCustomers.ConversionRatePercent));
        csv.AppendKeyValue("Total Customers", CsvExportWriter.FormatInt(overview.LeadsAndCustomers.TotalCustomersCount));
        csv.AppendKeyValue("Average Days to Convert", CsvExportWriter.FormatDecimal(overview.LeadsAndCustomers.AverageDaysToConvert));
        AppendRetentionKpiRows(csv, overview.LeadsAndCustomers.CustomerRetention);
        csv.AppendKeyValue("Total Active Opportunities", CsvExportWriter.FormatInt(overview.SalesPerformance.TotalActiveOpportunities));
        csv.AppendKeyValue("Open Opportunities", CsvExportWriter.FormatInt(overview.SalesPerformance.OpenOpportunitiesCount));
        csv.AppendKeyValue("Won Opportunities", CsvExportWriter.FormatInt(overview.SalesPerformance.WonOpportunitiesCount));
        csv.AppendKeyValue("Lost Opportunities", CsvExportWriter.FormatInt(overview.SalesPerformance.LostOpportunitiesCount));
        csv.AppendKeyValue("Win Rate (%)", CsvExportWriter.FormatPercent(overview.SalesPerformance.WinRatePercent));
        csv.AppendKeyValue("Open Pipeline Value (₱)", CsvExportWriter.FormatCurrency(overview.SalesPerformance.TotalOpenPipelineValue));
        csv.AppendKeyValue("Closed Won Revenue (₱)", CsvExportWriter.FormatCurrency(overview.SalesPerformance.TotalWonValue));
        csv.AppendKeyValue("Completed Payments Collected (₱)", CsvExportWriter.FormatCurrency(overview.SalesPerformance.TotalCompletedPaymentsCollected));
        csv.AppendKeyValue("Payment Collection Rate (%)", CsvExportWriter.FormatPercent(overview.SalesPerformance.CollectionRatePercent));
        csv.AppendKeyValue("Follow-Up Completion Rate (%)", CsvExportWriter.FormatPercent(overview.ActivitySummary.FollowUpCompletionRatePercent));
        csv.AppendKeyValue("Viewing Completion Rate (%)", CsvExportWriter.FormatPercent(overview.ActivitySummary.ViewingCompletionRatePercent));
        csv.AppendKeyValue("Total Logged Interactions", CsvExportWriter.FormatInt(overview.ActivitySummary.TotalInteractionsCount));
        csv.AppendBlankLine();

        int agentRows = AppendAgentScorecardSection(
            csv,
            "Agent Performance Scorecard",
            overview.AgentPerformance.Agents);

        return new CsvExportResult(csv.ToString(), agentRows);
    }

    public static CsvExportResult BuildPropertiesCsv(
        PropertyInventoryCsvInput report,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Property Inventory Report", companyLabel, context, exportedAtUtc);

        csv.AppendSectionHeader("Property Inventory Summary");
        csv.AppendRow("Metric", "Value");
        AppendPropertyKpiRows(csv, report, context.IsAdmin);
        csv.AppendBlankLine();

        int count = 0;
        count += AppendCategoryWithValueSection(
            csv,
            "Properties by Listing Status",
            "Listing Status",
            "Properties Count",
            "Total Inventory Value (₱)",
            report.ByListingStatus,
            formatKeyAsEnum: true);
        csv.AppendBlankLine();

        count += AppendCategoryWithValueSection(
            csv,
            "Properties by Property Type",
            "Property Type",
            "Properties Count",
            "Total Inventory Value (₱)",
            report.ByPropertyType,
            formatKeyAsEnum: false);

        return new CsvExportResult(csv.ToString(), count);
    }

    public static CsvExportResult BuildLeadsCustomersCsv(
        LeadsCustomersCsvInput report,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Leads and Customers Report", companyLabel, context, exportedAtUtc);

        csv.AppendSectionHeader("Leads and Customers Summary");
        csv.AppendRow("Metric", "Value");
        csv.AppendKeyValue("Total Active Leads", CsvExportWriter.FormatInt(report.TotalActiveLeads));
        csv.AppendKeyValue("Converted Leads", CsvExportWriter.FormatInt(report.ConvertedLeadsCount));
        csv.AppendKeyValue("Unconverted Leads", CsvExportWriter.FormatInt(report.UnconvertedLeadsCount));
        csv.AppendKeyValue("Lead Conversion Rate (%)", CsvExportWriter.FormatPercent(report.ConversionRatePercent));
        csv.AppendKeyValue("Buyer Leads", CsvExportWriter.FormatInt(report.BuyerLeadsCount));
        csv.AppendKeyValue("Seller Leads", CsvExportWriter.FormatInt(report.SellerLeadsCount));
        csv.AppendKeyValue("Total Customers", CsvExportWriter.FormatInt(report.TotalCustomersCount));
        csv.AppendKeyValue("Active Customers", CsvExportWriter.FormatInt(report.ActiveCustomersCount));
        csv.AppendKeyValue("Inactive Customers", CsvExportWriter.FormatInt(report.InactiveCustomersCount));
        csv.AppendKeyValue("Buyer Customers", CsvExportWriter.FormatInt(report.BuyerCustomersCount));
        csv.AppendKeyValue("Seller Customers", CsvExportWriter.FormatInt(report.SellerCustomersCount));
        csv.AppendKeyValue("Average Days to Convert", CsvExportWriter.FormatDecimal(report.AverageDaysToConvert));
        AppendRetentionKpiRows(csv, report.CustomerRetention);
        csv.AppendBlankLine();

        int count = 0;
        count += AppendCategoryCountOnlySection(
            csv,
            "Leads by Funnel Status",
            "Lead Status",
            "Leads Count",
            "Share of Leads (%)",
            report.ByLeadStatus);
        csv.AppendBlankLine();

        count += AppendCategoryCountOnlySection(
            csv,
            "Leads by Lead Type",
            "Lead Type",
            "Leads Count",
            "Share of Leads (%)",
            report.ByLeadType);
        csv.AppendBlankLine();

        count += AppendLeadSourceSection(csv, report.ByLeadSource);
        csv.AppendBlankLine();

        count += AppendMonthlyLeadTrendSection(csv, report.MonthlyTrend);

        return new CsvExportResult(csv.ToString(), count);
    }

    public static CsvExportResult BuildSalesPerformanceCsv(
        SalesPerformanceCsvInput report,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Sales Performance Report", companyLabel, context, exportedAtUtc);

        csv.AppendSectionHeader("Sales and Payments Summary");
        csv.AppendRow("Metric", "Value");
        csv.AppendKeyValue("Total Active Opportunities", CsvExportWriter.FormatInt(report.TotalActiveOpportunities));
        csv.AppendKeyValue("Open Opportunities", CsvExportWriter.FormatInt(report.OpenOpportunitiesCount));
        csv.AppendKeyValue("Won Opportunities", CsvExportWriter.FormatInt(report.WonOpportunitiesCount));
        csv.AppendKeyValue("Lost Opportunities", CsvExportWriter.FormatInt(report.LostOpportunitiesCount));
        csv.AppendKeyValue("Cancelled Opportunities", CsvExportWriter.FormatInt(report.CancelledOpportunitiesCount));
        csv.AppendKeyValue("Win Rate (%)", CsvExportWriter.FormatPercent(report.WinRatePercent));
        csv.AppendKeyValue("Open Pipeline Value (₱)", CsvExportWriter.FormatCurrency(report.TotalOpenPipelineValue));
        csv.AppendKeyValue("Closed Won Revenue (₱)", CsvExportWriter.FormatCurrency(report.TotalWonValue));
        csv.AppendKeyValue("Average Won Deal Value (₱)", CsvExportWriter.FormatCurrency(report.AverageWonDealValue));
        csv.AppendKeyValue("Accepted Offers", CsvExportWriter.FormatInt(report.AcceptedOffersCount));
        csv.AppendKeyValue("Average Accepted Offer Amount (₱)", CsvExportWriter.FormatCurrency(report.AverageAcceptedOfferAmount));
        csv.AppendKeyValue("Completed Payments Collected (₱)", CsvExportWriter.FormatCurrency(report.TotalCompletedPaymentsCollected));
        csv.AppendKeyValue("Payment Collection Rate (%)", CsvExportWriter.FormatPercent(report.CollectionRatePercent));
        csv.AppendBlankLine();

        int count = 0;
        count += AppendCategoryWithValueSection(
            csv,
            "Sales Pipeline by Stage",
            "Pipeline Stage",
            "Opportunities Count",
            "Total Value (₱)",
            report.ByStage,
            formatKeyAsEnum: true);
        csv.AppendBlankLine();

        count += AppendMonthlyWonSalesSection(csv, report.MonthlyWonSales);

        return new CsvExportResult(csv.ToString(), count);
    }

    public static CsvExportResult BuildAgentPerformanceCsv(
        AgentPerformanceCsvInput report,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Agent Performance Report", companyLabel, context, exportedAtUtc);

        var agents = report.Agents ?? Array.Empty<GraphAgentPerformancePoint>();
        int totalLeads = agents.Sum(a => a.ActiveLeadsCount);
        int totalConverted = agents.Sum(a => a.ConvertedCustomersCount);
        int totalWon = agents.Sum(a => a.WonOpportunitiesCount);
        int totalLost = agents.Sum(a => a.LostOpportunitiesCount);

        csv.AppendSectionHeader("Agent Performance Summary");
        csv.AppendRow("Metric", "Value");
        csv.AppendKeyValue("Visible Agents", CsvExportWriter.FormatInt(agents.Count > 0 ? agents.Count : report.AgentCount));
        csv.AppendKeyValue("Total Active Leads", CsvExportWriter.FormatInt(totalLeads));
        csv.AppendKeyValue("Total Converted Customers", CsvExportWriter.FormatInt(agents.Count > 0 ? totalConverted : report.TotalConvertedCustomers));
        csv.AppendKeyValue("Overall Lead Conversion Rate (%)", CsvExportWriter.FormatPercent(ComputeRate(totalConverted, totalLeads)));
        csv.AppendKeyValue("Overall Win Rate (%)", CsvExportWriter.FormatPercent(ComputeRate(totalWon, totalWon + totalLost)));
        csv.AppendKeyValue("Total Closed Won Revenue (₱)", CsvExportWriter.FormatCurrency(agents.Count > 0 ? agents.Sum(a => a.TotalWonValue) : report.TotalWonValue));
        csv.AppendKeyValue("Total Payments Collected (₱)", CsvExportWriter.FormatCurrency(agents.Count > 0 ? agents.Sum(a => a.TotalCompletedPaymentsCollected) : report.TotalPaymentsCollected));
        csv.AppendBlankLine();

        int dataRowCount = AppendAgentScorecardSection(csv, "Agent Performance Scorecard", agents);
        return new CsvExportResult(csv.ToString(), dataRowCount);
    }

    public static CsvExportResult BuildActivityCsv(
        ActivityCsvInput report,
        ReportFilterContext context,
        string? companyLabel,
        DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var csv = new CsvDocumentBuilder();
        AppendMetadataHeader(csv, "Activity and Follow-Up Report", companyLabel, context, exportedAtUtc);

        csv.AppendSectionHeader("Activity Summary");
        csv.AppendRow("Metric", "Value");
        csv.AppendKeyValue("Total Follow-Ups", CsvExportWriter.FormatInt(report.TotalFollowUps));
        csv.AppendKeyValue("Pending Follow-Ups", CsvExportWriter.FormatInt(report.PendingFollowUpsCount));
        csv.AppendKeyValue("Completed Follow-Ups", CsvExportWriter.FormatInt(report.CompletedFollowUpsCount));
        csv.AppendKeyValue("Cancelled Follow-Ups", CsvExportWriter.FormatInt(report.CancelledFollowUpsCount));
        csv.AppendKeyValue("Overdue Follow-Ups", CsvExportWriter.FormatInt(report.OverdueFollowUpsCount));
        csv.AppendKeyValue("Follow-Up Completion Rate (%)", CsvExportWriter.FormatPercent(report.FollowUpCompletionRatePercent));
        csv.AppendKeyValue("Total Viewing Appointments", CsvExportWriter.FormatInt(report.TotalViewingAppointments));
        csv.AppendKeyValue("Scheduled Viewings", CsvExportWriter.FormatInt(report.ScheduledViewingsCount));
        csv.AppendKeyValue("Confirmed Viewings", CsvExportWriter.FormatInt(report.ConfirmedViewingsCount));
        csv.AppendKeyValue("Completed Viewings", CsvExportWriter.FormatInt(report.CompletedViewingsCount));
        csv.AppendKeyValue("Cancelled Viewings", CsvExportWriter.FormatInt(report.CancelledViewingsCount));
        csv.AppendKeyValue("No-Show Viewings", CsvExportWriter.FormatInt(report.NoShowViewingsCount));
        csv.AppendKeyValue("Viewing Completion Rate (%)", CsvExportWriter.FormatPercent(report.ViewingCompletionRatePercent));
        csv.AppendKeyValue("Viewing No-Show Rate (%)", CsvExportWriter.FormatPercent(report.ViewingNoShowRatePercent));
        csv.AppendKeyValue("Total Logged Interactions", CsvExportWriter.FormatInt(report.TotalInteractionsCount));
        csv.AppendBlankLine();

        int count = 0;
        count += AppendCategoryCountOnlySection(
            csv,
            "Follow-Up Activities by Status",
            "Follow-Up Status",
            "Activities Count",
            "Share (%)",
            report.ByFollowUpStatus);
        csv.AppendBlankLine();

        count += AppendCategoryCountOnlySection(
            csv,
            "Viewing Appointments by Status",
            "Appointment Status",
            "Appointments Count",
            "Share (%)",
            report.ByAppointmentStatus);
        csv.AppendBlankLine();

        count += AppendCategoryCountOnlySection(
            csv,
            "Customer Interactions by Type",
            "Interaction Type",
            "Interactions Count",
            "Share (%)",
            report.ByInteractionType);

        return new CsvExportResult(csv.ToString(), count);
    }

    private static void AppendMetadataHeader(
        CsvDocumentBuilder csv,
        string reportTitle,
        string? companyLabel,
        ReportFilterContext context,
        DateTime? exportedAtUtc)
    {
        csv.AppendKeyValue("Report", reportTitle);
        csv.AppendKeyValue("Company", CsvExportWriter.FormatTextOrMissing(companyLabel));
        csv.AppendKeyValue("Scope", ReportGraphAnalytics.FormatScopeSummary(context));
        csv.AppendKeyValue("Date Range", CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel));
        csv.AppendKeyValue("Active Filters", ReportGraphAnalytics.FormatActiveFiltersSummary(context));
        csv.AppendKeyValue("Report Snapshot (UTC)", CsvExportWriter.FormatUtcTimestamp(context.GeneratedAtUtc));
        csv.AppendKeyValue("Exported At (UTC)", CsvExportWriter.FormatUtcTimestamp(exportedAtUtc ?? DateTime.UtcNow));
        csv.AppendBlankLine();
    }

    private static void AppendPropertyKpiRows(
        CsvDocumentBuilder csv,
        PropertyInventoryCsvInput report,
        bool isAdmin)
    {
        csv.AppendKeyValue("Total Active Properties", CsvExportWriter.FormatInt(report.TotalActiveProperties));
        csv.AppendKeyValue("Published Properties", CsvExportWriter.FormatInt(report.PublishedCount));
        if (isAdmin && report.PendingReviewCount.HasValue)
        {
            csv.AppendKeyValue("Pending Approval Properties", CsvExportWriter.FormatInt(report.PendingReviewCount.Value));
        }

        if (isAdmin && report.ArchivedPropertiesCount.HasValue)
        {
            csv.AppendKeyValue("Archived Properties", CsvExportWriter.FormatInt(report.ArchivedPropertiesCount.Value));
        }

        csv.AppendKeyValue("Total Inventory Value (₱)", CsvExportWriter.FormatCurrency(report.TotalInventoryValue));
        csv.AppendKeyValue("Published Inventory Value (₱)", CsvExportWriter.FormatCurrency(report.PublishedInventoryValue));
        csv.AppendKeyValue("Average Property Price (₱)", CsvExportWriter.FormatCurrency(report.AveragePropertyPrice));
    }

    private static int AppendAgentScorecardSection(
        CsvDocumentBuilder csv,
        string sectionTitle,
        IReadOnlyList<GraphAgentPerformancePoint>? rawAgents)
    {
        var agents = rawAgents ?? Array.Empty<GraphAgentPerformancePoint>();
        csv.AppendSectionHeader(sectionTitle);
        csv.AppendRow(
            "Agent Name",
            "Agent Email",
            "Account Status",
            "Active Leads",
            "Converted Customers",
            "Lead Conversion Rate (%)",
            "Open Deals",
            "Won Deals",
            "Lost Deals",
            "Win Rate (%)",
            "Won Revenue (₱)",
            "Payments Collected (₱)",
            "Completed Follow-Ups",
            "Overdue Follow-Ups",
            "Completed Viewings");

        if (agents.Count == 0)
        {
            csv.AppendRow("No agent performance records match the active filters.");
            return 0;
        }

        int totalLeads = 0;
        int totalConverted = 0;
        int totalOpen = 0;
        int totalWon = 0;
        int totalLost = 0;
        decimal totalWonValue = 0m;
        decimal totalCollected = 0m;
        int totalCompletedFollowUps = 0;
        int totalOverdueFollowUps = 0;
        int totalCompletedViewings = 0;

        foreach (var a in agents)
        {
            totalLeads += a.ActiveLeadsCount;
            totalConverted += a.ConvertedCustomersCount;
            totalOpen += a.OpenOpportunitiesCount;
            totalWon += a.WonOpportunitiesCount;
            totalLost += a.LostOpportunitiesCount;
            totalWonValue += a.TotalWonValue;
            totalCollected += a.TotalCompletedPaymentsCollected;
            totalCompletedFollowUps += a.CompletedFollowUpsCount;
            totalOverdueFollowUps += a.OverdueFollowUpsCount;
            totalCompletedViewings += a.CompletedViewingsCount;

            csv.AppendRow(
                CsvExportWriter.FormatTextOrMissing(a.AgentFullName),
                CsvExportWriter.FormatTextOrMissing(a.AgentEmail),
                CsvExportWriter.FormatAccountStatus(a.IsActive),
                CsvExportWriter.FormatInt(a.ActiveLeadsCount),
                CsvExportWriter.FormatInt(a.ConvertedCustomersCount),
                CsvExportWriter.FormatPercent(a.LeadConversionRatePercent),
                CsvExportWriter.FormatInt(a.OpenOpportunitiesCount),
                CsvExportWriter.FormatInt(a.WonOpportunitiesCount),
                CsvExportWriter.FormatInt(a.LostOpportunitiesCount),
                CsvExportWriter.FormatPercent(a.WinRatePercent),
                CsvExportWriter.FormatCurrency(a.TotalWonValue),
                CsvExportWriter.FormatCurrency(a.TotalCompletedPaymentsCollected),
                CsvExportWriter.FormatInt(a.CompletedFollowUpsCount),
                CsvExportWriter.FormatInt(a.OverdueFollowUpsCount),
                CsvExportWriter.FormatInt(a.CompletedViewingsCount));
        }

        csv.AppendRow(
            "Total",
            string.Empty,
            $"{CsvExportWriter.FormatInt(agents.Count)} agent(s)",
            CsvExportWriter.FormatInt(totalLeads),
            CsvExportWriter.FormatInt(totalConverted),
            CsvExportWriter.FormatPercent(ComputeRate(totalConverted, totalLeads)),
            CsvExportWriter.FormatInt(totalOpen),
            CsvExportWriter.FormatInt(totalWon),
            CsvExportWriter.FormatInt(totalLost),
            CsvExportWriter.FormatPercent(ComputeRate(totalWon, totalWon + totalLost)),
            CsvExportWriter.FormatCurrency(totalWonValue),
            CsvExportWriter.FormatCurrency(totalCollected),
            CsvExportWriter.FormatInt(totalCompletedFollowUps),
            CsvExportWriter.FormatInt(totalOverdueFollowUps),
            CsvExportWriter.FormatInt(totalCompletedViewings));

        return agents.Count;
    }

    private static int AppendCategoryWithValueSection(
        CsvDocumentBuilder csv,
        string sectionTitle,
        string labelHeader,
        string countHeader,
        string valueHeader,
        IReadOnlyList<GraphCategoryPoint>? rawItems,
        bool formatKeyAsEnum)
    {
        var items = rawItems ?? Array.Empty<GraphCategoryPoint>();
        csv.AppendSectionHeader(sectionTitle);
        csv.AppendRow(labelHeader, countHeader, "Share of Count (%)", valueHeader, "Share of Value (%)");

        if (items.Count == 0)
        {
            csv.AppendRow("No matching records found.");
            return 0;
        }

        int totalCount = items.Sum(x => x.Count);
        decimal totalValue = items.Sum(x => x.TotalValue ?? 0m);

        foreach (var item in items)
        {
            decimal value = item.TotalValue ?? 0m;
            string label = formatKeyAsEnum
                ? ReportGraphAnalytics.FormatEnumLabel(item.Key)
                : (string.IsNullOrWhiteSpace(item.Key) ? "Unspecified" : item.Key.Trim());

            csv.AppendRow(
                label,
                CsvExportWriter.FormatInt(item.Count),
                CsvExportWriter.FormatPercent(ComputeShare(item.Count, totalCount)),
                CsvExportWriter.FormatCurrency(value),
                CsvExportWriter.FormatPercent(ComputeShare(value, totalValue)));
        }

        csv.AppendRow(
            "Total",
            CsvExportWriter.FormatInt(totalCount),
            CsvExportWriter.FormatPercent(totalCount > 0 ? 100m : 0m),
            CsvExportWriter.FormatCurrency(totalValue),
            CsvExportWriter.FormatPercent(totalValue > 0m ? 100m : 0m));

        return items.Count;
    }

    private static int AppendCategoryCountOnlySection(
        CsvDocumentBuilder csv,
        string sectionTitle,
        string labelHeader,
        string countHeader,
        string shareHeader,
        IReadOnlyList<GraphCategoryPoint>? rawItems)
    {
        var items = rawItems ?? Array.Empty<GraphCategoryPoint>();
        csv.AppendSectionHeader(sectionTitle);
        csv.AppendRow(labelHeader, countHeader, shareHeader);

        if (items.Count == 0)
        {
            csv.AppendRow("No matching records found.");
            return 0;
        }

        int totalCount = items.Sum(x => x.Count);
        foreach (var item in items)
        {
            csv.AppendRow(
                ReportGraphAnalytics.FormatEnumLabel(item.Key),
                CsvExportWriter.FormatInt(item.Count),
                CsvExportWriter.FormatPercent(ComputeShare(item.Count, totalCount)));
        }

        csv.AppendRow(
            "Total",
            CsvExportWriter.FormatInt(totalCount),
            CsvExportWriter.FormatPercent(totalCount > 0 ? 100m : 0m));

        return items.Count;
    }

    private static int AppendLeadSourceSection(
        CsvDocumentBuilder csv,
        IReadOnlyList<GraphLeadSourcePoint>? rawSources)
    {
        var items = rawSources ?? Array.Empty<GraphLeadSourcePoint>();
        csv.AppendSectionHeader("Conversion by Lead Source");
        csv.AppendRow("Lead Source", "Leads Count", "Converted Leads", "Conversion Rate (%)", "Share of Leads (%)");

        if (items.Count == 0)
        {
            csv.AppendRow("No lead source data matches the active filters.");
            return 0;
        }

        int totalLeads = items.Sum(s => s.LeadsCount);
        int totalConverted = items.Sum(s => s.ConvertedCount);

        foreach (var s in items)
        {
            string source = string.IsNullOrWhiteSpace(s.Source) ? "Unspecified" : s.Source.Trim();
            csv.AppendRow(
                source,
                CsvExportWriter.FormatInt(s.LeadsCount),
                CsvExportWriter.FormatInt(s.ConvertedCount),
                CsvExportWriter.FormatPercent(s.ConversionRatePercent),
                CsvExportWriter.FormatPercent(ComputeShare(s.LeadsCount, totalLeads)));
        }

        csv.AppendRow(
            "Total",
            CsvExportWriter.FormatInt(totalLeads),
            CsvExportWriter.FormatInt(totalConverted),
            CsvExportWriter.FormatPercent(ComputeRate(totalConverted, totalLeads)),
            CsvExportWriter.FormatPercent(totalLeads > 0 ? 100m : 0m));

        return items.Count;
    }

    private static int AppendMonthlyLeadTrendSection(
        CsvDocumentBuilder csv,
        IReadOnlyList<MonthlyLeadTrendPoint>? rawMonths)
    {
        var items = rawMonths ?? Array.Empty<MonthlyLeadTrendPoint>();
        csv.AppendSectionHeader("Monthly Lead and Conversion Trend");
        csv.AppendRow("Month", "New Leads", "Converted Leads", "Conversion Rate (%)");

        if (items.Count == 0)
        {
            csv.AppendRow("No monthly lead trend data matches the active filters.");
            return 0;
        }

        int totalNew = 0;
        int totalConverted = 0;

        foreach (var m in items)
        {
            totalNew += m.NewLeadsCount;
            totalConverted += m.ConvertedCount;

            csv.AppendRow(
                CsvExportWriter.FormatTextOrMissing(m.Label),
                CsvExportWriter.FormatInt(m.NewLeadsCount),
                CsvExportWriter.FormatInt(m.ConvertedCount),
                CsvExportWriter.FormatPercent(ComputeRate(m.ConvertedCount, m.NewLeadsCount)));
        }

        csv.AppendRow(
            "Total",
            CsvExportWriter.FormatInt(totalNew),
            CsvExportWriter.FormatInt(totalConverted),
            CsvExportWriter.FormatPercent(ComputeRate(totalConverted, totalNew)));

        return items.Count;
    }

    private static int AppendMonthlyWonSalesSection(
        CsvDocumentBuilder csv,
        IReadOnlyList<GraphMonthlyWonPoint>? rawMonths)
    {
        var items = rawMonths ?? Array.Empty<GraphMonthlyWonPoint>();
        csv.AppendSectionHeader("Monthly Closed Won Revenue");
        csv.AppendRow("Month", "Period Status", "Closed Won Deals", "Won Revenue (₱)", "Share of Revenue (%)");

        if (items.Count == 0)
        {
            csv.AppendRow("No monthly Closed Won sales match the active filters.");
            return 0;
        }

        int totalDeals = items.Sum(m => m.WonCount);
        decimal totalRevenue = items.Sum(m => m.WonValue);

        foreach (var m in items)
        {
            csv.AppendRow(
                m.IsMonthToDate ? $"{m.Label} (MTD)" : m.Label,
                m.IsMonthToDate ? "Month-to-date" : "Closed month",
                CsvExportWriter.FormatInt(m.WonCount),
                CsvExportWriter.FormatCurrency(m.WonValue),
                CsvExportWriter.FormatPercent(ComputeShare(m.WonValue, totalRevenue)));
        }

        csv.AppendRow(
            "Total",
            $"{items.Count} month(s)",
            CsvExportWriter.FormatInt(totalDeals),
            CsvExportWriter.FormatCurrency(totalRevenue),
            CsvExportWriter.FormatPercent(totalRevenue > 0m ? 100m : 0m));

        return items.Count;
    }

    private static void AppendRetentionKpiRows(
        CsvDocumentBuilder csv,
        CustomerRetentionCsvInput? retention)
    {
        if (retention is null)
        {
            return;
        }

        string periodRange = !string.IsNullOrWhiteSpace(retention.PeriodStart) && !string.IsNullOrWhiteSpace(retention.PeriodEnd)
            ? $"{retention.PeriodStart} to {retention.PeriodEnd}" + (retention.IsDefaultPeriod ? " (Default 90d)" : string.Empty)
            : "Current Reporting Period";

        csv.AppendKeyValue("Customer Retention Period", periodRange);
        csv.AppendKeyValue("Customers at Period Start (Cohort)", CsvExportWriter.FormatInt(retention.CustomersAtPeriodStart));
        csv.AppendKeyValue("New Customers in Period (Excluded from Numerator)", CsvExportWriter.FormatInt(retention.NewCustomersInPeriod));
        csv.AppendKeyValue("Retained Existing Customers", CsvExportWriter.FormatInt(retention.RetainedCustomersCount));
        csv.AppendKeyValue(
            "Customer Retention Rate (%)",
            retention.HasSufficientBaseline
                ? CsvExportWriter.FormatPercent(retention.RetentionRatePercent)
                : "N/A (0 starting cohort)");
        csv.AppendKeyValue("Customers With Completed Business", CsvExportWriter.FormatInt(retention.CustomersWithCompletedBusinessCount));
        csv.AppendKeyValue("Repeat Customers (>=2 Completed Deals/Submissions)", CsvExportWriter.FormatInt(retention.RepeatCustomersCount));
        csv.AppendKeyValue("Repeat Customer Rate (%)", CsvExportWriter.FormatPercent(retention.RepeatCustomerRatePercent));
    }

    private static decimal ComputeRate(int numerator, int denominator) =>
        denominator > 0
            ? decimal.Round(numerator * 100m / denominator, 2, MidpointRounding.AwayFromZero)
            : 0m;

    private static decimal ComputeShare(int part, int total) =>
        total > 0
            ? decimal.Round(part * 100m / total, 2, MidpointRounding.AwayFromZero)
            : 0m;

    private static decimal ComputeShare(decimal part, decimal total) =>
        total > 0m
            ? decimal.Round(part * 100m / total, 2, MidpointRounding.AwayFromZero)
            : 0m;
}

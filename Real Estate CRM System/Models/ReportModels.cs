namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Reports & Business Intelligence (matched to ReportEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class ReportQuery
{
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public DateOnly? RetentionDateFrom { get; set; }
    public DateOnly? RetentionDateTo { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string? ListingStatus { get; set; }
    public string? PropertyType { get; set; }
    public string? LeadType { get; set; }
    public string? LeadStatus { get; set; }
    public string? Source { get; set; }
    public string? Stage { get; set; }
    public string? FollowUpStatus { get; set; }
    public string? AppointmentStatus { get; set; }
}

public sealed class ReportCategoryMetricDto
{
    public string Key { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal? TotalValue { get; set; }
}

public sealed class LeadSourceConversionDto
{
    public string Source { get; set; } = string.Empty;
    public int LeadsCount { get; set; }
    public int ConvertedCount { get; set; }
    public decimal ConversionRatePercent { get; set; }
}

public sealed class MonthlyLeadTrendDto
{
    public string MonthKey { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int NewLeadsCount { get; set; }
    public int ConvertedCount { get; set; }
}

public sealed class MonthlyWonSalesDto
{
    public string MonthKey { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string MonthStart { get; set; } = string.Empty;
    public bool IsMonthToDate { get; set; }
    public int WonCount { get; set; }
    public decimal WonValue { get; set; }
}

public sealed class PropertyInventoryReportDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public int TotalActiveProperties { get; set; }
    public int? ArchivedPropertiesCount { get; set; }
    public int? PendingReviewCount { get; set; }
    public int PublishedCount { get; set; }
    public decimal TotalInventoryValue { get; set; }
    public decimal PublishedInventoryValue { get; set; }
    public decimal AveragePropertyPrice { get; set; }
    public IReadOnlyList<ReportCategoryMetricDto> ByListingStatus { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<ReportCategoryMetricDto> ByPropertyType { get; set; } = Array.Empty<ReportCategoryMetricDto>();
}

public sealed class CustomerRetentionReportDto
{
    public string MetricLabel { get; set; } = string.Empty;
    public string FormulaDescription { get; set; } = string.Empty;
    public string PeriodStart { get; set; } = string.Empty;
    public string PeriodEnd { get; set; } = string.Empty;
    public bool IsDefaultPeriod { get; set; }
    public int CustomersAtPeriodStart { get; set; }
    public int NewCustomersInPeriod { get; set; }
    public int RetainedCustomersCount { get; set; }
    public decimal RetentionRatePercent { get; set; }
    public bool HasSufficientBaseline { get; set; }
    public int CustomersWithCompletedBusinessCount { get; set; }
    public int RepeatCustomersCount { get; set; }
    public decimal RepeatCustomerRatePercent { get; set; }
}

public sealed class LeadsCustomersReportDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public int TotalActiveLeads { get; set; }
    public int ConvertedLeadsCount { get; set; }
    public int UnconvertedLeadsCount { get; set; }
    public decimal ConversionRatePercent { get; set; }
    public int BuyerLeadsCount { get; set; }
    public int SellerLeadsCount { get; set; }
    public int TotalCustomersCount { get; set; }
    public int ActiveCustomersCount { get; set; }
    public int InactiveCustomersCount { get; set; }
    public int BuyerCustomersCount { get; set; }
    public int SellerCustomersCount { get; set; }
    public decimal AverageDaysToConvert { get; set; }
    public CustomerRetentionReportDto CustomerRetention { get; set; } = new();
    public IReadOnlyList<ReportCategoryMetricDto> ByLeadStatus { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<ReportCategoryMetricDto> ByLeadType { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<LeadSourceConversionDto> ByLeadSource { get; set; } = Array.Empty<LeadSourceConversionDto>();
    public IReadOnlyList<MonthlyLeadTrendDto> MonthlyTrend { get; set; } = Array.Empty<MonthlyLeadTrendDto>();
}

public sealed class SalesPerformanceReportDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public int TotalActiveOpportunities { get; set; }
    public int OpenOpportunitiesCount { get; set; }
    public int WonOpportunitiesCount { get; set; }
    public int LostOpportunitiesCount { get; set; }
    public int CancelledOpportunitiesCount { get; set; }
    public decimal WinRatePercent { get; set; }
    public decimal TotalOpenPipelineValue { get; set; }
    public decimal TotalWonValue { get; set; }
    public decimal AverageWonDealValue { get; set; }
    public int AcceptedOffersCount { get; set; }
    public decimal AverageAcceptedOfferAmount { get; set; }
    public decimal TotalCompletedPaymentsCollected { get; set; }
    public decimal CollectionRatePercent { get; set; }
    public IReadOnlyList<ReportCategoryMetricDto> ByStage { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<MonthlyWonSalesDto> MonthlyWonSales { get; set; } = Array.Empty<MonthlyWonSalesDto>();
}

public sealed class AgentPerformanceRowDto
{
    public string AgentUserId { get; set; } = string.Empty;
    public string AgentFullName { get; set; } = string.Empty;
    public string AgentEmail { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int ActiveLeadsCount { get; set; }
    public int ConvertedCustomersCount { get; set; }
    public decimal LeadConversionRatePercent { get; set; }
    public int OpenOpportunitiesCount { get; set; }
    public int WonOpportunitiesCount { get; set; }
    public int LostOpportunitiesCount { get; set; }
    public decimal WinRatePercent { get; set; }
    public decimal TotalWonValue { get; set; }
    public decimal TotalCompletedPaymentsCollected { get; set; }
    public int CompletedFollowUpsCount { get; set; }
    public int OverdueFollowUpsCount { get; set; }
    public int CompletedViewingsCount { get; set; }
}

public sealed class AgentPerformanceReportDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public int AgentCount { get; set; }
    public decimal TotalWonValue { get; set; }
    public decimal TotalPaymentsCollected { get; set; }
    public int TotalConvertedCustomers { get; set; }
    public IReadOnlyList<AgentPerformanceRowDto> Agents { get; set; } = Array.Empty<AgentPerformanceRowDto>();
}

public sealed class ActivityReportDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public int TotalFollowUps { get; set; }
    public int PendingFollowUpsCount { get; set; }
    public int CompletedFollowUpsCount { get; set; }
    public int CancelledFollowUpsCount { get; set; }
    public int OverdueFollowUpsCount { get; set; }
    public decimal FollowUpCompletionRatePercent { get; set; }
    public int TotalViewingAppointments { get; set; }
    public int ScheduledViewingsCount { get; set; }
    public int ConfirmedViewingsCount { get; set; }
    public int CompletedViewingsCount { get; set; }
    public int CancelledViewingsCount { get; set; }
    public int NoShowViewingsCount { get; set; }
    public decimal ViewingCompletionRatePercent { get; set; }
    public decimal ViewingNoShowRatePercent { get; set; }
    public int TotalInteractionsCount { get; set; }
    public IReadOnlyList<ReportCategoryMetricDto> ByFollowUpStatus { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<ReportCategoryMetricDto> ByAppointmentStatus { get; set; } = Array.Empty<ReportCategoryMetricDto>();
    public IReadOnlyList<ReportCategoryMetricDto> ByInteractionType { get; set; } = Array.Empty<ReportCategoryMetricDto>();
}

public sealed class ReportsOverviewDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public string Scope { get; set; } = string.Empty;
    public string? DateFrom { get; set; }
    public string? DateTo { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public PropertyInventoryReportDto PropertyInventory { get; set; } = new();
    public LeadsCustomersReportDto LeadsAndCustomers { get; set; } = new();
    public SalesPerformanceReportDto SalesPerformance { get; set; } = new();
    public AgentPerformanceReportDto AgentPerformance { get; set; } = new();
    public ActivityReportDto ActivitySummary { get; set; } = new();
}

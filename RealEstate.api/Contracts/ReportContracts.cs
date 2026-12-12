namespace RealEstate.api.Contracts;

public sealed class ReportCategoryMetricResponse
{
    public required string Key { get; init; }
    public required int Count { get; init; }
    public decimal? TotalValue { get; init; }
}

public sealed class LeadSourceConversionResponse
{
    public required string Source { get; init; }
    public required int LeadsCount { get; init; }
    public required int ConvertedCount { get; init; }
    public required decimal ConversionRatePercent { get; init; }
}

public sealed class MonthlyLeadTrendResponse
{
    public required string MonthKey { get; init; }
    public required string Label { get; init; }
    public required int NewLeadsCount { get; init; }
    public required int ConvertedCount { get; init; }
}

public sealed class MonthlyWonSalesResponse
{
    public required string MonthKey { get; init; }
    public required string Label { get; init; }
    public required DateOnly MonthStart { get; init; }
    public required bool IsMonthToDate { get; init; }
    public required int WonCount { get; init; }
    public required decimal WonValue { get; init; }
}

public sealed class PropertyInventoryReportResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public required int TotalActiveProperties { get; init; }
    public int? ArchivedPropertiesCount { get; init; }
    public int? PendingReviewCount { get; init; }
    public required int PublishedCount { get; init; }
    public required decimal TotalInventoryValue { get; init; }
    public required decimal PublishedInventoryValue { get; init; }
    public required decimal AveragePropertyPrice { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByListingStatus { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByPropertyType { get; init; }
}

public sealed class CustomerRetentionReportResponse
{
    public required string MetricLabel { get; init; }
    public required string FormulaDescription { get; init; }
    public required DateOnly PeriodStart { get; init; }
    public required DateOnly PeriodEnd { get; init; }
    public required bool IsDefaultPeriod { get; init; }
    public required int CustomersAtPeriodStart { get; init; }
    public required int NewCustomersInPeriod { get; init; }
    public required int RetainedCustomersCount { get; init; }
    public required decimal RetentionRatePercent { get; init; }
    public required bool HasSufficientBaseline { get; init; }
    public required int CustomersWithCompletedBusinessCount { get; init; }
    public required int RepeatCustomersCount { get; init; }
    public required decimal RepeatCustomerRatePercent { get; init; }
}

public sealed class LeadsCustomersReportResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public required int TotalActiveLeads { get; init; }
    public required int ConvertedLeadsCount { get; init; }
    public required int UnconvertedLeadsCount { get; init; }
    public required decimal ConversionRatePercent { get; init; }
    public required int BuyerLeadsCount { get; init; }
    public required int SellerLeadsCount { get; init; }
    public required int TotalCustomersCount { get; init; }
    public required int ActiveCustomersCount { get; init; }
    public required int InactiveCustomersCount { get; init; }
    public required int BuyerCustomersCount { get; init; }
    public required int SellerCustomersCount { get; init; }
    public required decimal AverageDaysToConvert { get; init; }
    public required CustomerRetentionReportResponse CustomerRetention { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByLeadStatus { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByLeadType { get; init; }
    public required IReadOnlyList<LeadSourceConversionResponse> ByLeadSource { get; init; }
    public required IReadOnlyList<MonthlyLeadTrendResponse> MonthlyTrend { get; init; }
}

public sealed class SalesPerformanceReportResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public required int TotalActiveOpportunities { get; init; }
    public required int OpenOpportunitiesCount { get; init; }
    public required int WonOpportunitiesCount { get; init; }
    public required int LostOpportunitiesCount { get; init; }
    public required int CancelledOpportunitiesCount { get; init; }
    public required decimal WinRatePercent { get; init; }
    public required decimal TotalOpenPipelineValue { get; init; }
    public required decimal TotalWonValue { get; init; }
    public required decimal AverageWonDealValue { get; init; }
    public required int AcceptedOffersCount { get; init; }
    public required decimal AverageAcceptedOfferAmount { get; init; }
    public required decimal TotalCompletedPaymentsCollected { get; init; }
    public required decimal CollectionRatePercent { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByStage { get; init; }
    public required IReadOnlyList<MonthlyWonSalesResponse> MonthlyWonSales { get; init; }
}

public sealed class AgentPerformanceRowResponse
{
    public required string AgentUserId { get; init; }
    public required string AgentFullName { get; init; }
    public required string AgentEmail { get; init; }
    public required bool IsActive { get; init; }
    public required int ActiveLeadsCount { get; init; }
    public required int ConvertedCustomersCount { get; init; }
    public required decimal LeadConversionRatePercent { get; init; }
    public required int OpenOpportunitiesCount { get; init; }
    public required int WonOpportunitiesCount { get; init; }
    public required int LostOpportunitiesCount { get; init; }
    public required decimal WinRatePercent { get; init; }
    public required decimal TotalWonValue { get; init; }
    public required decimal TotalCompletedPaymentsCollected { get; init; }
    public required int CompletedFollowUpsCount { get; init; }
    public required int OverdueFollowUpsCount { get; init; }
    public required int CompletedViewingsCount { get; init; }
}

public sealed class AgentPerformanceReportResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public required int AgentCount { get; init; }
    public required decimal TotalWonValue { get; init; }
    public required decimal TotalPaymentsCollected { get; init; }
    public required int TotalConvertedCustomers { get; init; }
    public required IReadOnlyList<AgentPerformanceRowResponse> Agents { get; init; }
}

public sealed class ActivityReportResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public required int TotalFollowUps { get; init; }
    public required int PendingFollowUpsCount { get; init; }
    public required int CompletedFollowUpsCount { get; init; }
    public required int CancelledFollowUpsCount { get; init; }
    public required int OverdueFollowUpsCount { get; init; }
    public required decimal FollowUpCompletionRatePercent { get; init; }
    public required int TotalViewingAppointments { get; init; }
    public required int ScheduledViewingsCount { get; init; }
    public required int ConfirmedViewingsCount { get; init; }
    public required int CompletedViewingsCount { get; init; }
    public required int CancelledViewingsCount { get; init; }
    public required int NoShowViewingsCount { get; init; }
    public required decimal ViewingCompletionRatePercent { get; init; }
    public required decimal ViewingNoShowRatePercent { get; init; }
    public required int TotalInteractionsCount { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByFollowUpStatus { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByAppointmentStatus { get; init; }
    public required IReadOnlyList<ReportCategoryMetricResponse> ByInteractionType { get; init; }
}

public sealed class ReportsOverviewResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required string Scope { get; init; }
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public required PropertyInventoryReportResponse PropertyInventory { get; init; }
    public required LeadsCustomersReportResponse LeadsAndCustomers { get; init; }
    public required SalesPerformanceReportResponse SalesPerformance { get; init; }
    public required AgentPerformanceReportResponse AgentPerformance { get; init; }
    public required ActivityReportResponse ActivitySummary { get; init; }
}

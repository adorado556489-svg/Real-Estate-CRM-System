namespace RealEstate.api.Contracts;

public sealed class DashboardCategoryCount
{
    public required string Key { get; init; }
    public required int Count { get; init; }
}

public sealed class DashboardPropertiesSummary
{
    public required int TotalActive { get; init; }
    public required IReadOnlyList<DashboardCategoryCount> ByListingStatus { get; init; }
    public int? PendingApprovalCount { get; init; }
}

public sealed class DashboardLeadsSummary
{
    public required int TotalActive { get; init; }
    public required IReadOnlyList<DashboardCategoryCount> ByStatus { get; init; }
    public required IReadOnlyList<DashboardCategoryCount> ByType { get; init; }
}

public sealed class DashboardSalesOpportunitiesSummary
{
    public required int TotalActive { get; init; }
    public required IReadOnlyList<DashboardCategoryCount> ByStage { get; init; }
    public required int WonCount { get; init; }
    public required int LostCount { get; init; }
    public required decimal WonTotalValue { get; init; }
}

public sealed class DashboardUpcomingAppointmentItem
{
    public required int ViewingAppointmentId { get; init; }
    public required DateTime ScheduledStartAt { get; init; }
    public required DateTime ScheduledEndAt { get; init; }
    public required string Status { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadFullName { get; init; }
    public required string AssignedAgentUserId { get; init; }
}

public sealed class DashboardFollowUpSummary
{
    public required int PendingCount { get; init; }
    public required int OverduePendingCount { get; init; }
    public required int DueTodayCount { get; init; }
}

public sealed class DashboardRecentInteractionItem
{
    public required int CustomerInteractionId { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadFullName { get; init; }
    public required DateTime InteractionDate { get; init; }
    public required string InteractionType { get; init; }
    public string? Subject { get; init; }
    public string? Outcome { get; init; }
}

public sealed class DashboardAppliedFiltersResponse
{
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public string? PropertyType { get; init; }
    public required string Scope { get; init; }
}

public sealed class DashboardSummaryResponse
{
    public required DateTime GeneratedAtUtc { get; init; }
    public required DashboardPropertiesSummary Properties { get; init; }
    public required DashboardLeadsSummary Leads { get; init; }
    public required DashboardSalesOpportunitiesSummary SalesOpportunities { get; init; }
    public required IReadOnlyList<DashboardUpcomingAppointmentItem> UpcomingAppointments { get; init; }
    public int UpcomingAppointmentsTotalCount { get; init; }
    public required DashboardFollowUpSummary FollowUpSummary { get; init; }
    public required IReadOnlyList<DashboardRecentInteractionItem> RecentInteractions { get; init; }
    public IReadOnlyList<string> AvailablePropertyTypes { get; init; } = Array.Empty<string>();
    public DashboardAppliedFiltersResponse? AppliedFilters { get; init; }
}

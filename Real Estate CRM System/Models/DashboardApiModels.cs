namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Dashboard Summary DTOs (matched to DashboardEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class DashboardCategoryCountDto
{
    public string Key { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class DashboardPropertiesSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByListingStatus { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public int? PendingApprovalCount { get; set; }
}

public sealed class DashboardLeadsSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByStatus { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public IReadOnlyList<DashboardCategoryCountDto> ByType { get; set; } = Array.Empty<DashboardCategoryCountDto>();
}

public sealed class DashboardSalesOpportunitiesSummaryDto
{
    public int TotalActive { get; set; }
    public IReadOnlyList<DashboardCategoryCountDto> ByStage { get; set; } = Array.Empty<DashboardCategoryCountDto>();
    public int WonCount { get; set; }
    public int LostCount { get; set; }
    public decimal WonTotalValue { get; set; }
}

public sealed class DashboardUpcomingAppointmentItemDto
{
    public int ViewingAppointmentId { get; set; }
    public DateTime ScheduledStartAt { get; set; }
    public DateTime ScheduledEndAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public string AssignedAgentUserId { get; set; } = string.Empty;
}

public sealed class DashboardFollowUpSummaryDto
{
    public int PendingCount { get; set; }
    public int OverduePendingCount { get; set; }
    public int DueTodayCount { get; set; }
}

public sealed class DashboardRecentInteractionItemDto
{
    public int CustomerInteractionId { get; set; }
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public DateTime InteractionDate { get; set; }
    public string InteractionType { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string? Outcome { get; set; }
}

public sealed class DashboardFilterQuery
{
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string? PropertyType { get; set; }
}

public sealed class DashboardAppliedFiltersDto
{
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string? PropertyType { get; set; }
    public string Scope { get; set; } = string.Empty;
}

public sealed class DashboardSummaryDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public DashboardPropertiesSummaryDto Properties { get; set; } = new();
    public DashboardLeadsSummaryDto Leads { get; set; } = new();
    public DashboardSalesOpportunitiesSummaryDto SalesOpportunities { get; set; } = new();
    public IReadOnlyList<DashboardUpcomingAppointmentItemDto> UpcomingAppointments { get; set; } = Array.Empty<DashboardUpcomingAppointmentItemDto>();
    public int? UpcomingAppointmentsTotalCount { get; set; }
    public DashboardFollowUpSummaryDto FollowUpSummary { get; set; } = new();
    public IReadOnlyList<DashboardRecentInteractionItemDto> RecentInteractions { get; set; } = Array.Empty<DashboardRecentInteractionItemDto>();
    public IReadOnlyList<string> AvailablePropertyTypes { get; set; } = Array.Empty<string>();
    public DashboardAppliedFiltersDto? AppliedFilters { get; set; }
}

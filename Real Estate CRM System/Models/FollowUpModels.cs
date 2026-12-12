namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Follow-up Activities (Buyer & Seller Leads + Cross-Lead Agenda)
// ---------------------------------------------------------------------------
public static class FollowUpStatuses
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, Completed, Cancelled];

    public static bool IsPending(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Pending, StringComparison.OrdinalIgnoreCase);

    public static bool IsCompleted(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Completed, StringComparison.OrdinalIgnoreCase);

    public static bool IsCancelled(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        string.Equals(status.Trim(), Cancelled, StringComparison.OrdinalIgnoreCase);
}

public sealed class FollowUpActivityDto
{
    public int FollowUpActivityId { get; set; }
    public int LeadId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime DueDate { get; set; }
    public string Status { get; set; } = FollowUpStatuses.Pending;
    public DateTime? CompletedAt { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SaveFollowUpActivityDto
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public DateTime? DueDate { get; set; }
    public string? Status { get; set; }
}

public sealed class FollowUpAgendaItemDto
{
    public int FollowUpActivityId { get; set; }
    public int LeadId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime DueDate { get; set; }
    public string Status { get; set; } = FollowUpStatuses.Pending;
    public DateTime? CompletedAt { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string LeadStatus { get; set; } = string.Empty;
}

public sealed class PaginatedFollowUpAgendaDto
{
    public IReadOnlyList<FollowUpAgendaItemDto> Items { get; set; } = Array.Empty<FollowUpAgendaItemDto>();
    public int Page { get; set; } = FollowUpAgendaQuery.DefaultPage;
    public int PageSize { get; set; } = FollowUpAgendaQuery.DefaultPageSize;
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class FollowUpAgendaQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    public string? Status { get; set; }
    public DateTime? DueFromUtc { get; set; }
    public DateTime? DueToUtc { get; set; }
    public bool OverdueOnly { get; set; }
    public bool TodayOnly { get; set; }
    public int? LeadId { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}

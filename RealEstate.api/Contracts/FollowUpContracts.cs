using RealEstate.domain.entities;

namespace RealEstate.api.Contracts;

// Client-editable fields for creating a follow-up activity.
// Server-controlled fields (FollowUpActivityId, LeadId, CompletedAt, CreatedAt) are excluded.
public sealed class CreateFollowUpActivityRequest
{
    public string? Title { get; set; }

    public string? Description { get; set; }

    public DateTime? DueDate { get; set; }

    public string? Status { get; set; } = FollowUpStatuses.Pending;

    public string? AssignedAgentUserId { get; set; }
}

// Client-editable fields for updating an existing follow-up activity.
// Server-controlled fields (FollowUpActivityId, LeadId, CompletedAt, CreatedAt) are excluded.
public sealed class UpdateFollowUpActivityRequest
{
    public string? Title { get; set; }

    public string? Description { get; set; }

    public DateTime? DueDate { get; set; }

    public string? Status { get; set; }

    public string? AssignedAgentUserId { get; set; }
}

public sealed class UpdateFollowUpStatusRequest
{
    public string? Status { get; set; }
}

public sealed class FollowUpActivityResponse
{
    public required int FollowUpActivityId { get; init; }
    public required int LeadId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required DateTime DueDate { get; init; }
    public required string Status { get; init; }
    public DateTime? CompletedAt { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public required DateTime CreatedAt { get; init; }
}

public sealed class FollowUpAgendaItemResponse
{
    public required int FollowUpActivityId { get; init; }
    public required int LeadId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required DateTime DueDate { get; init; }
    public required string Status { get; init; }
    public DateTime? CompletedAt { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadFullName { get; init; }
    public required string LeadType { get; init; }
    public required string LeadStatus { get; init; }
}

public sealed class PaginatedFollowUpAgendaResponse
{
    public required IReadOnlyList<FollowUpAgendaItemResponse> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }
    public required int TotalPages { get; init; }
}

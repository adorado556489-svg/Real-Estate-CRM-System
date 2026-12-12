namespace RealEstate.api.Contracts;

public sealed class AuditLogActorOptionResponse
{
    public required string UserId { get; init; }

    public required string DisplayName { get; init; }

    public string? Email { get; init; }
}

public sealed class AuditLogListItemResponse
{
    public required long AuditLogId { get; init; }

    public required string ActorUserId { get; init; }

    public required string ActorDisplayName { get; init; }

    public string? ActorEmail { get; init; }

    public string? ActorRole { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public required string EntityId { get; init; }

    public string? EntityDisplayLabel { get; init; }

    public required string Description { get; init; }

    public bool HasFieldChanges { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class AuditLogDetailResponse
{
    public required long AuditLogId { get; init; }

    public required string ActorUserId { get; init; }

    public required string ActorDisplayName { get; init; }

    public string? ActorEmail { get; init; }

    public string? ActorRole { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public required string EntityId { get; init; }

    public string? EntityDisplayLabel { get; init; }

    public required string Description { get; init; }

    public string? OldValues { get; init; }

    public string? NewValues { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class PaginatedAuditLogsResponse
{
    public required IReadOnlyList<AuditLogListItemResponse> Items { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }

    public required IReadOnlyList<AuditLogActorOptionResponse> AvailableActors { get; init; }
}

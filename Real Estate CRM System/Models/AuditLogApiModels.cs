namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Audit Logs (matched to AuditLogEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class AuditLogActorOptionDto
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
}

public sealed class AuditLogListItemDto
{
    public long AuditLogId { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorDisplayName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string? ActorRole { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string? EntityDisplayLabel { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool HasFieldChanges { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class AuditLogDetailDto
{
    public long AuditLogId { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorDisplayName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string? ActorRole { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string? EntityDisplayLabel { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PaginatedAuditLogsDto
{
    public IReadOnlyList<AuditLogListItemDto> Items { get; set; } = Array.Empty<AuditLogListItemDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public IReadOnlyList<AuditLogActorOptionDto> AvailableActors { get; set; } = Array.Empty<AuditLogActorOptionDto>();
}

public sealed class AuditLogsQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? ActorUserId { get; set; }
    public string? EntityType { get; set; }
    public string? Action { get; set; }
    public string? Search { get; set; }
}

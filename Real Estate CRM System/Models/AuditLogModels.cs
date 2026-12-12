namespace RealEstate.desktop.Models;

/// <summary>Filter state used by <see cref="Controllers.AuditLogsController"/> and the Audit Logs view.</summary>
public sealed class AuditLogFilterModel
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
    public bool UseDateRange { get; set; }
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? ActorUserId { get; set; }
    public string? EntityType { get; set; }
    public string? Action { get; set; }
    public string? Search { get; set; }

    public AuditLogFilterModel Clone() => new()
    {
        Page = Page,
        PageSize = PageSize,
        UseDateRange = UseDateRange,
        DateFrom = DateFrom,
        DateTo = DateTo,
        ActorUserId = ActorUserId,
        EntityType = EntityType,
        Action = Action,
        Search = Search,
    };
}

public sealed record AuditLogOptionModel(string Label, string? Code, string? EntityType = null);

public sealed record AuditLogActorOptionModel(string UserId, string DisplayName, string? Email)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(Email)
            ? DisplayName
            : $"{DisplayName} ({Email})";
}

public sealed record AuditLogFieldChangeModel(string FieldLabel, string BeforeValue, string AfterValue);

public sealed class AuditLogSummaryModel
{
    public long AuditLogId { get; init; }
    public string TimestampDisplay { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }
    public string ActorUserId { get; init; } = string.Empty;
    public string ActorDisplay { get; init; } = string.Empty;
    public string? ActorEmail { get; init; }
    public string? ActorRole { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string ActionLabel { get; init; } = string.Empty;
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleLabel { get; init; } = string.Empty;
    public string EntityId { get; init; } = string.Empty;
    public string TargetDisplay { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool HasFieldChanges { get; init; }
}

public sealed class AuditLogDetailModel
{
    public long AuditLogId { get; init; }
    public string TimestampDisplay { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }
    public string ActorDisplay { get; init; } = string.Empty;
    public string? ActorEmail { get; init; }
    public string? ActorRole { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string ActionLabel { get; init; } = string.Empty;
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleLabel { get; init; } = string.Empty;
    public string EntityId { get; init; } = string.Empty;
    public string TargetDisplay { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<AuditLogFieldChangeModel> FieldChanges { get; init; } = Array.Empty<AuditLogFieldChangeModel>();
}

public sealed class AuditLogPageModel
{
    public IReadOnlyList<AuditLogSummaryModel> Items { get; init; } = Array.Empty<AuditLogSummaryModel>();
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = AuditLogFilterModel.DefaultPageSize;
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyList<AuditLogActorOptionModel> AvailableActors { get; init; } = Array.Empty<AuditLogActorOptionModel>();
}

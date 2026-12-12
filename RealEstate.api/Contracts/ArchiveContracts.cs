namespace RealEstate.api.Contracts;

public sealed class ArchivedRecordItemResponse
{
    public required string Module { get; init; }
    public required string ModuleLabel { get; init; }
    public required int RecordId { get; init; }
    public int? ParentRecordId { get; init; }
    public required string RecordCode { get; init; }
    public required string Title { get; init; }
    public required string SecondaryContext { get; init; }
    public required string LifecycleStatus { get; init; }
    public required string ArchiveState { get; init; }
    public decimal? Amount { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public required bool CanRestore { get; init; }
    public string? RestoreBlockReason { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? ArchivedOrUpdatedAt { get; init; }
}

public sealed class ArchivedRecordsResponse
{
    public required IReadOnlyList<string> AvailableModules { get; init; }
    public required int TotalCount { get; init; }
    public required IReadOnlyList<ArchivedRecordItemResponse> Items { get; init; }
}

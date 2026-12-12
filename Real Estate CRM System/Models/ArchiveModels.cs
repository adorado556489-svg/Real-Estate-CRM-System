namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Archived Records & Role-Based Restore (matched to ArchivedRecordsEndpoints.cs)
// ---------------------------------------------------------------------------
public static class ArchivedModules
{
    public const string Properties = "Properties";
    public const string Leads = "Leads";
    public const string SalesOpportunities = "SalesOpportunities";
    public const string Offers = "Offers";

    public static string ToDisplayLabel(string? module) => module?.Trim() switch
    {
        Properties => "Properties",
        Leads => "Leads",
        SalesOpportunities => "Sales Opportunities",
        Offers => "Offers",
        _ => module?.Trim() ?? string.Empty,
    };

    public static string ToShortBadgeLabel(string? module) => module?.Trim() switch
    {
        Properties => "Property",
        Leads => "Lead",
        SalesOpportunities => "Opportunity",
        Offers => "Offer",
        _ => module?.Trim() ?? "Record",
    };
}

public sealed class ArchivedRecordItemDto
{
    public string Module { get; set; } = string.Empty;
    public string ModuleLabel { get; set; } = string.Empty;
    public int RecordId { get; set; }
    public int? ParentRecordId { get; set; }
    public string RecordCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string SecondaryContext { get; set; } = string.Empty;
    public string LifecycleStatus { get; set; } = string.Empty;
    public string ArchiveState { get; set; } = "Archived";
    public decimal? Amount { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public bool CanRestore { get; set; }
    public string? RestoreBlockReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ArchivedOrUpdatedAt { get; set; }
}

public sealed class ArchivedRecordsResponseDto
{
    public IReadOnlyList<string> AvailableModules { get; set; } = Array.Empty<string>();
    public int TotalCount { get; set; }
    public IReadOnlyList<ArchivedRecordItemDto> Items { get; set; } = Array.Empty<ArchivedRecordItemDto>();
}

public sealed class ArchivedRecordsQuery
{
    public string? Module { get; set; }
    public string? Search { get; set; }
}

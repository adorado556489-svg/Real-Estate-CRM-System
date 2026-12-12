namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Properties
// ---------------------------------------------------------------------------
public static class PropertyListingStatuses
{
    public const string Draft = "Draft";
    public const string PendingReview = "PendingReview";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Published = "Published";
    public const string Unpublished = "Unpublished";

    public static string ToDisplayLabel(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Unknown";
        }

        string trimmed = status.Trim();
        if (Matches(trimmed, PendingReview)) return "Pending Review";
        if (Matches(trimmed, Draft)) return Draft;
        if (Matches(trimmed, Approved)) return Approved;
        if (Matches(trimmed, Rejected)) return Rejected;
        if (Matches(trimmed, Published)) return Published;
        if (Matches(trimmed, Unpublished)) return Unpublished;
        return trimmed;
    }

    public static bool CanEdit(string? status) =>
        Matches(status, Draft) ||
        Matches(status, Rejected) ||
        Matches(status, Approved) ||
        Matches(status, Unpublished);

    public static bool CanSubmitForReview(string? status) =>
        Matches(status, Draft) || Matches(status, Rejected);

    public static bool CanReview(string? status) =>
        Matches(status, PendingReview);

    public static bool CanPublish(string? status) =>
        Matches(status, Approved) || Matches(status, Unpublished);

    public static bool CanUnpublish(string? status) =>
        Matches(status, Published);

    public static bool ResetsToDraftOnEdit(string? status) =>
        Matches(status, Approved) || Matches(status, Unpublished);

    public static bool IsSchedulable(string? status) =>
        Matches(status, Published) || Matches(status, Approved);

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class PropertyDto
{
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public string ListingStatus { get; set; } = string.Empty;
    public DateTime? SubmittedForReviewAt { get; set; }
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNotes { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? PublishedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SavePropertyDto
{
    public string? PropertyCode { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public string? AssignedAgentUserId { get; set; }
}

public sealed class ApprovePropertyDto
{
    public string? ReviewNotes { get; set; }
}

public sealed class RejectPropertyDto
{
    public string RejectionReason { get; set; } = string.Empty;
    public string? ReviewNotes { get; set; }
}

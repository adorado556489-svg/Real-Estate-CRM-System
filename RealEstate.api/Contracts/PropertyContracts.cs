namespace RealEstate.api.Contracts;

// Client-editable fields for creating a property record (always starts as Draft).
// Server-controlled fields (PropertyId, ListingStatus, IsActive, CreatedAt, UpdatedAt,
// SubmittedForReviewAt, ReviewedByUserId, ReviewedAt, ReviewNotes, RejectionReason, PublishedAt) are excluded.
public sealed class CreatePropertyRequest
{
    public string? PropertyCode { get; set; }

    public string? PropertyName { get; set; }

    public string? PropertyType { get; set; }

    public string? Address { get; set; }

    public decimal? Price { get; set; }

    public string? Description { get; set; }

    public string? AssignedAgentUserId { get; set; }

    public int? SellerLeadId { get; set; }

    public bool? RequiresRepresentativeAuthorization { get; set; }
}

// Client-editable fields for updating a property record.
// Workflow state, IsActive, CreatedAt, review metadata, and publication metadata are server-controlled.
public sealed class UpdatePropertyRequest
{
    public string? PropertyCode { get; set; }

    public string? PropertyName { get; set; }

    public string? PropertyType { get; set; }

    public string? Address { get; set; }

    public decimal? Price { get; set; }

    public string? Description { get; set; }

    public string? AssignedAgentUserId { get; set; }

    public int? SellerLeadId { get; set; }

    public bool? RequiresRepresentativeAuthorization { get; set; }
}

public sealed class ApprovePropertyRequest
{
    public string? ReviewedByUserId { get; set; }

    public string? ReviewNotes { get; set; }
}

public sealed class RejectPropertyRequest
{
    public string? ReviewedByUserId { get; set; }

    public string? RejectionReason { get; set; }

    public string? ReviewNotes { get; set; }
}

public sealed class PropertyResponse
{
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required string PropertyType { get; init; }
    public required string Address { get; init; }
    public required decimal Price { get; init; }
    public string? Description { get; init; }
    public string? AssignedAgentUserId { get; init; }

    public int? SellerLeadId { get; init; }

    public bool RequiresRepresentativeAuthorization { get; init; }

    public required string ListingStatus { get; init; }
    public DateTime? SubmittedForReviewAt { get; init; }
    public string? ReviewedByUserId { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public string? ReviewNotes { get; init; }
    public string? RejectionReason { get; init; }
    public DateTime? PublishedAt { get; init; }
    public required bool IsActive { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

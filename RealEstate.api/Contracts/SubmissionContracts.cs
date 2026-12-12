using RealEstate.domain.entities;

namespace RealEstate.api.Contracts;

// Client-editable fields for creating a seller property submission.
// Server-controlled fields (PropertySubmissionId, LeadId, CreatedAt) are excluded.
public sealed class CreatePropertySubmissionRequest
{
    public string? PropertyName { get; set; }

    public string? PropertyType { get; set; }

    public string? Address { get; set; }

    public decimal? AskingPrice { get; set; }

    public string? Description { get; set; }

    public string? Status { get; set; } = PropertySubmissionStatuses.Pending;

    public DateTime? SubmittedAt { get; set; }
}

// Client-editable fields for updating an existing property submission.
// Server-controlled fields (PropertySubmissionId, LeadId, CreatedAt) are excluded.
public sealed class UpdatePropertySubmissionRequest
{
    public string? PropertyName { get; set; }

    public string? PropertyType { get; set; }

    public string? Address { get; set; }

    public decimal? AskingPrice { get; set; }

    public string? Description { get; set; }

    public string? Status { get; set; }

    public DateTime? SubmittedAt { get; set; }
}

public sealed class UpdateSubmissionStatusRequest
{
    public string? Status { get; set; }
}

public sealed class PropertySubmissionResponse
{
    public required int PropertySubmissionId { get; init; }
    public required string SubmissionCode { get; init; }
    public required int LeadId { get; init; }
    public required string PropertyName { get; init; }
    public required string PropertyType { get; init; }
    public required string Address { get; init; }
    public required decimal AskingPrice { get; init; }
    public string? Description { get; init; }
    public required string Status { get; init; }
    public required DateTime SubmittedAt { get; init; }
    public required DateTime CreatedAt { get; init; }
}

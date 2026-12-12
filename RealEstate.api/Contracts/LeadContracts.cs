using RealEstate.domain.entities;

namespace RealEstate.api.Contracts;

// Client-editable fields for creating a lead.
// Server-controlled fields (LeadId, CreatedAt, UpdatedAt, AssignedAt, IsActive) are excluded.
public sealed class CreateLeadRequest
{
    public string? LeadCode { get; set; }

    public string? LeadType { get; set; }

    public string? FirstName { get; set; }

    public string? MiddleName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Status { get; set; } = LeadStatuses.New;

    public string? Source { get; set; }

    public string? Notes { get; set; }

    public int? ReferredByCustomerId { get; set; }

    public string? ReferralNotes { get; set; }

    public string? AssignedAgentUserId { get; set; }
}

// Client-editable fields for updating an existing lead.
// Server-controlled fields (LeadId, CreatedAt, UpdatedAt, AssignedAt, IsActive) are excluded.
public sealed class UpdateLeadRequest
{
    public string? LeadCode { get; set; }

    public string? LeadType { get; set; }

    public string? FirstName { get; set; }

    public string? MiddleName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Status { get; set; }

    public string? Source { get; set; }

    public string? Notes { get; set; }

    public int? ReferredByCustomerId { get; set; }

    public string? ReferralNotes { get; set; }

    public bool ClearReferral { get; set; }

    public string? AssignedAgentUserId { get; set; }
}

public sealed class AssignLeadRequest
{
    public string? AssignedAgentUserId { get; set; }
}

public sealed class LeadResponse
{
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadType { get; init; }
    public required string FirstName { get; init; }
    public string? MiddleName { get; init; }
    public required string LastName { get; init; }
    public string? Email { get; init; }
    public string? PhoneNumber { get; init; }
    public required string Status { get; init; }
    public string? Source { get; init; }
    public string? Notes { get; init; }
    public int? ReferredByCustomerId { get; init; }
    public string? ReferredByCustomerCode { get; init; }
    public string? ReferralNotes { get; init; }
    public string? AssignedAgentUserId { get; init; }
    public DateTime? AssignedAt { get; init; }
    public required bool IsActive { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public bool IsConverted { get; init; }
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public DateTime? ConvertedAt { get; init; }
}

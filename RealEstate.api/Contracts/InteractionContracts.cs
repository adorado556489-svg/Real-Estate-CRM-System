namespace RealEstate.api.Contracts;

// Client-editable fields for recording a new customer interaction.
// Server-controlled fields (CustomerInteractionId, LeadId, CreatedAt) are excluded.
public sealed class CreateCustomerInteractionRequest
{
    public string? InteractionType { get; set; }

    public DateTime? InteractionDate { get; set; }

    public string? Subject { get; set; }

    public string? Notes { get; set; }

    public string? Outcome { get; set; }

    public string? RecordedByUserId { get; set; }
}

// Client-editable fields for updating an existing customer interaction.
// Server-controlled/immutable fields (CustomerInteractionId, LeadId, RecordedByUserId, CreatedAt) are excluded.
public sealed class UpdateCustomerInteractionRequest
{
    public string? InteractionType { get; set; }

    public DateTime? InteractionDate { get; set; }

    public string? Subject { get; set; }

    public string? Notes { get; set; }

    public string? Outcome { get; set; }
}

public sealed class CustomerInteractionResponse
{
    public required int CustomerInteractionId { get; init; }
    public required int LeadId { get; init; }
    public required string InteractionType { get; init; }
    public required DateTime InteractionDate { get; init; }
    public string? Subject { get; init; }
    public required string Notes { get; init; }
    public string? Outcome { get; init; }
    public string? RecordedByUserId { get; init; }
    public required DateTime CreatedAt { get; init; }
}

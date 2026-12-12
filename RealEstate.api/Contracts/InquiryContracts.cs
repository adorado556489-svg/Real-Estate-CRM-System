namespace RealEstate.api.Contracts;

// Client-editable fields for creating a buyer inquiry.
// Server-controlled fields (BuyerInquiryId, LeadId, CreatedAt) are excluded.
public sealed class CreateBuyerInquiryRequest
{
    public int? PropertyId { get; set; }

    public string? PreferredPropertyType { get; set; }

    public string? PreferredLocation { get; set; }

    public decimal? MinBudget { get; set; }

    public decimal? MaxBudget { get; set; }

    public string? Message { get; set; }

    public DateTime? InquiryDate { get; set; }
}

// Client-editable fields for updating an existing buyer inquiry.
// Server-controlled fields (BuyerInquiryId, LeadId, CreatedAt) are excluded.
public sealed class UpdateBuyerInquiryRequest
{
    public int? PropertyId { get; set; }

    public string? PreferredPropertyType { get; set; }

    public string? PreferredLocation { get; set; }

    public decimal? MinBudget { get; set; }

    public decimal? MaxBudget { get; set; }

    public string? Message { get; set; }

    public DateTime? InquiryDate { get; set; }
}

public sealed class BuyerInquiryResponse
{
    public required int BuyerInquiryId { get; init; }
    public required string InquiryCode { get; init; }
    public required int LeadId { get; init; }
    public int? PropertyId { get; init; }
    public string? PreferredPropertyType { get; init; }
    public string? PreferredLocation { get; init; }
    public decimal? MinBudget { get; init; }
    public decimal? MaxBudget { get; init; }
    public string? Message { get; init; }
    public required DateTime InquiryDate { get; init; }
    public required DateTime CreatedAt { get; init; }
}

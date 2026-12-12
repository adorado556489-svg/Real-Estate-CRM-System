namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Buyer Inquiries (Buyer Leads only)
// ---------------------------------------------------------------------------
public sealed class BuyerInquiryDto
{
    public int BuyerInquiryId { get; set; }
    public string InquiryCode { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public int? PropertyId { get; set; }
    public string? PreferredPropertyType { get; set; }
    public string? PreferredLocation { get; set; }
    public decimal? MinBudget { get; set; }
    public decimal? MaxBudget { get; set; }
    public string? Message { get; set; }
    public DateTime InquiryDate { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SaveBuyerInquiryDto
{
    public int? PropertyId { get; set; }
    public string? PreferredPropertyType { get; set; }
    public string? PreferredLocation { get; set; }
    public decimal? MinBudget { get; set; }
    public decimal? MaxBudget { get; set; }
    public string? Message { get; set; }
    public DateTime? InquiryDate { get; set; }
}

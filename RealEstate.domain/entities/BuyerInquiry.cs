using System;

namespace RealEstate.domain.entities
{
    public class BuyerInquiry
    {
        public int BuyerInquiryId { get; set; }

        public string InquiryCode { get; set; } = string.Empty;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        // Optional link to an existing listing. Set to null if the property is deleted.
        public int? PropertyId { get; set; }

        public Property? Property { get; set; }

        public string? PreferredPropertyType { get; set; }

        public string? PreferredLocation { get; set; }

        public decimal? MinBudget { get; set; }

        public decimal? MaxBudget { get; set; }

        public string? Message { get; set; }

        public DateTime InquiryDate { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}

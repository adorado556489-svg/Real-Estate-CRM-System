using System;

namespace RealEstate.domain.entities
{
    public class CustomerBenefitRedemption
    {
        public int CustomerBenefitRedemptionId { get; set; }

        public string RedemptionCode { get; set; } = string.Empty;

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        public int? LoyaltyTierBenefitId { get; set; }

        public LoyaltyTierBenefit? LoyaltyTierBenefit { get; set; }

        public int? PromotionId { get; set; }

        public Promotion? Promotion { get; set; }

        // Optional non-financial contextual reference to a SalesOpportunity.
        public int? SalesOpportunityId { get; set; }

        public SalesOpportunity? SalesOpportunity { get; set; }

        public string TierCodeSnapshot { get; set; } = LoyaltyTierCodes.Standard;

        public string BenefitOrPromotionTitleSnapshot { get; set; } = string.Empty;

        public string Status { get; set; } = CustomerBenefitRedemptionStatuses.Recorded;

        public string? IdempotencyKey { get; set; }

        public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string RecordedByUserId { get; set; } = string.Empty;

        public DateTime? FulfilledAtUtc { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string? FulfilledByUserId { get; set; }

        public DateTime? VoidedAtUtc { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string? VoidedByUserId { get; set; }

        public string? VoidReason { get; set; }

        public string? Notes { get; set; }

        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }

    public static class CustomerBenefitRedemptionStatuses
    {
        public const string Recorded = "Recorded";
        public const string Fulfilled = "Fulfilled";
        public const string Voided = "Voided";

        public static readonly string[] All =
        {
            Recorded,
            Fulfilled,
            Voided
        };
    }
}

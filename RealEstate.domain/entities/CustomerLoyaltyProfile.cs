using System;

namespace RealEstate.domain.entities
{
    public class CustomerLoyaltyProfile
    {
        public int CustomerLoyaltyProfileId { get; set; }

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        // Nullable: Standard / NotApplicable customers have no configured tier row assigned.
        public int? CurrentTierConfigId { get; set; }

        public LoyaltyTierConfig? CurrentTierConfig { get; set; }

        public int CompletedPurchasesCount { get; set; }

        public decimal VerifiedTransactionValue { get; set; }

        public DateTime? QualifiedAt { get; set; }

        public DateTime LastEvaluatedAt { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }
}

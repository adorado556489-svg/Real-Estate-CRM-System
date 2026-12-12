using System;

namespace RealEstate.domain.entities
{
    public class CustomerLoyaltyHistory
    {
        public long CustomerLoyaltyHistoryId { get; set; }

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        public string FromTierCode { get; set; } = LoyaltyTierCodes.Standard;

        public string ToTierCode { get; set; } = LoyaltyTierCodes.Standard;

        public int CompletedPurchasesCount { get; set; }

        public decimal VerifiedTransactionValue { get; set; }

        public string TriggerSource { get; set; } = string.Empty;

        public string? TriggerReferenceId { get; set; }

        public DateTime ChangedAt { get; set; } = DateTime.UtcNow;

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string? ChangedByUserId { get; set; }

        public string? Notes { get; set; }
    }
}

using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class LoyaltyTierConfig
    {
        public int LoyaltyTierConfigId { get; set; }

        public string TierCode { get; set; } = string.Empty;

        public string TierName { get; set; } = string.Empty;

        public int TierRank { get; set; }

        public int MinimumCompletedPurchases { get; set; }

        public decimal MinimumVerifiedTransactionValue { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        // MasterCRM AspNetUsers.Id references. No cross-database foreign key.
        public string? CreatedByUserId { get; set; }

        public string? UpdatedByUserId { get; set; }

        public ICollection<CustomerLoyaltyProfile> Profiles { get; set; } = new List<CustomerLoyaltyProfile>();

        public ICollection<LoyaltyTierBenefit> Benefits { get; set; } = new List<LoyaltyTierBenefit>();
    }

    public static class LoyaltyTierCodes
    {
        public const string NotApplicable = "NotApplicable";
        public const string Standard = "Standard";
        public const string Silver = "Silver";
        public const string Gold = "Gold";
        public const string Platinum = "Platinum";

        public static readonly string[] Configurable =
        {
            Silver,
            Gold,
            Platinum
        };

        public static readonly string[] AllHistoryCodes =
        {
            NotApplicable,
            Standard,
            Silver,
            Gold,
            Platinum
        };
    }

    public static class LoyaltyEligibilityStatuses
    {
        public const string Eligible = "Eligible";
        public const string Inactive = "Inactive";
        public const string NotApplicable = "NotApplicable";

        public static readonly string[] All =
        {
            Eligible,
            Inactive,
            NotApplicable
        };
    }

    public static class LoyaltyTriggerSources
    {
        public const string PaymentCompleted = "PaymentCompleted";
        public const string PaymentVoided = "PaymentVoided";
        public const string PaymentRefunded = "PaymentRefunded";
        public const string OfferAccepted = "OfferAccepted";
        public const string OfferArchived = "OfferArchived";
        public const string OfferRestored = "OfferRestored";
        public const string OpportunityCancelled = "OpportunityCancelled";
        public const string OpportunityArchived = "OpportunityArchived";
        public const string OpportunityRestored = "OpportunityRestored";
        public const string LeadArchived = "LeadArchived";
        public const string LeadRestored = "LeadRestored";
        public const string LeadConverted = "LeadConverted";
        public const string CustomerStatusChanged = "CustomerStatusChanged";
        public const string TierConfigUpdated = "TierConfigUpdated";
        public const string ManualRecalculation = "ManualRecalculation";
        public const string BulkRecalculation = "BulkRecalculation";
        public const string InitialEvaluation = "InitialEvaluation";

        public static readonly string[] All =
        {
            PaymentCompleted,
            PaymentVoided,
            PaymentRefunded,
            OfferAccepted,
            OfferArchived,
            OfferRestored,
            OpportunityCancelled,
            OpportunityArchived,
            OpportunityRestored,
            LeadArchived,
            LeadRestored,
            LeadConverted,
            CustomerStatusChanged,
            TierConfigUpdated,
            ManualRecalculation,
            BulkRecalculation,
            InitialEvaluation
        };
    }
}

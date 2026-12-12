using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class Promotion
    {
        public int PromotionId { get; set; }

        public string PromotionCode { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string Category { get; set; } = PromotionCategories.ReturnBuyerOffer;

        public string TargetAudience { get; set; } = PromotionTargetAudiences.AllActiveBuyers;

        // Canonical rank-ordered comma-separated tier codes (e.g. "Silver,Gold") when TargetAudience == SpecificLoyaltyTiers.
        public string? AllowedTierCodes { get; set; }

        public DateTime StartAtUtc { get; set; }

        public DateTime EndAtUtc { get; set; }

        public string Status { get; set; } = PromotionStatuses.Draft;

        public int? GlobalRedemptionLimit { get; set; }

        public int? PerCustomerRedemptionLimit { get; set; }

        public int CurrentRedemptionCount { get; set; }

        public string? TermsAndConditions { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string CreatedByUserId { get; set; } = string.Empty;

        public DateTime? UpdatedAtUtc { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string? UpdatedByUserId { get; set; }

        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public ICollection<CustomerBenefitRedemption> Redemptions { get; set; } = new List<CustomerBenefitRedemption>();
    }

    public static class PromotionCategories
    {
        public const string ReturnBuyerOffer = "ReturnBuyerOffer";
        public const string LoyaltyExclusive = "LoyaltyExclusive";
        public const string ReferralCampaign = "ReferralCampaign";
        public const string ServicePrivilege = "ServicePrivilege";
        public const string PartnerDiscount = "PartnerDiscount";
        public const string SeasonalOffer = "SeasonalOffer";

        public static readonly string[] All =
        {
            ReturnBuyerOffer,
            LoyaltyExclusive,
            ReferralCampaign,
            ServicePrivilege,
            PartnerDiscount,
            SeasonalOffer
        };
    }

    public static class PromotionTargetAudiences
    {
        public const string AllActiveBuyers = "AllActiveBuyers";
        public const string SpecificLoyaltyTiers = "SpecificLoyaltyTiers";
        public const string FirstTimeBuyers = "FirstTimeBuyers";
        public const string RepeatBuyers = "RepeatBuyers";
        public const string ReferredBuyers = "ReferredBuyers";

        public static readonly string[] All =
        {
            AllActiveBuyers,
            SpecificLoyaltyTiers,
            FirstTimeBuyers,
            RepeatBuyers,
            ReferredBuyers
        };
    }

    public static class PromotionStatuses
    {
        public const string Draft = "Draft";
        public const string Active = "Active";
        public const string Paused = "Paused";
        public const string Ended = "Ended";
        public const string Archived = "Archived";

        public static readonly string[] All =
        {
            Draft,
            Active,
            Paused,
            Ended,
            Archived
        };
    }
}

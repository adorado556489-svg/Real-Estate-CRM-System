using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class LoyaltyTierBenefit
    {
        public int LoyaltyTierBenefitId { get; set; }

        public string BenefitCode { get; set; } = string.Empty;

        public int LoyaltyTierConfigId { get; set; }

        public LoyaltyTierConfig LoyaltyTierConfig { get; set; } = null!;

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string Category { get; set; } = LoyaltyBenefitCategories.ServicePrivilege;

        public bool IncludeHigherTiers { get; set; }

        public string RedemptionLimitType { get; set; } = LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer;

        public int? MaxRedemptionsPerCustomer { get; set; }

        public DateTime? ValidFromUtc { get; set; }

        public DateTime? ValidUntilUtc { get; set; }

        public bool IsActive { get; set; } = true;

        public int DisplayOrder { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string CreatedByUserId { get; set; } = string.Empty;

        public DateTime? UpdatedAtUtc { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string? UpdatedByUserId { get; set; }

        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public ICollection<CustomerBenefitRedemption> Redemptions { get; set; } = new List<CustomerBenefitRedemption>();
    }

    public static class LoyaltyBenefitCategories
    {
        public const string ServicePrivilege = "ServicePrivilege";
        public const string ConsultationAssistance = "ConsultationAssistance";
        public const string DocumentationAssistance = "DocumentationAssistance";
        public const string PartnerDiscount = "PartnerDiscount";
        public const string ReferralPerk = "ReferralPerk";
        public const string ExclusiveOffer = "ExclusiveOffer";

        public static readonly string[] All =
        {
            ServicePrivilege,
            ConsultationAssistance,
            DocumentationAssistance,
            PartnerDiscount,
            ReferralPerk,
            ExclusiveOffer
        };
    }

    public static class LoyaltyBenefitRedemptionLimitTypes
    {
        public const string Unlimited = "Unlimited";
        public const string OncePerCustomer = "OncePerCustomer";
        public const string MaxPerCustomer = "MaxPerCustomer";
        public const string OncePerYear = "OncePerYear";

        public static readonly string[] All =
        {
            Unlimited,
            OncePerCustomer,
            MaxPerCustomer,
            OncePerYear
        };
    }
}

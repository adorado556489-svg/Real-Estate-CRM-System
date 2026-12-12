using System.Globalization;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Models;

public static class LoyaltyTierCodes
{
    public const string Standard = "Standard";
    public const string Silver = "Silver";
    public const string Gold = "Gold";
    public const string Platinum = "Platinum";

    public static readonly string[] All = [Standard, Silver, Gold, Platinum];
    public static readonly string[] Configurable = [Silver, Gold, Platinum];
}

public static class LoyaltyEligibilityStatuses
{
    public const string Eligible = "Eligible";
    public const string InactiveCustomer = "InactiveCustomer";
    public const string NotApplicable = "NotApplicable";
}

public static class OfferOverallEligibilityStates
{
    public const string Eligible = "Eligible";
    public const string ProfileNotEvaluated = "ProfileNotEvaluated";
    public const string PendingRecalculation = "PendingRecalculation";
    public const string InactiveCustomer = "InactiveCustomer";
    public const string NotApplicable = "NotApplicable";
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
    [
        ServicePrivilege,
        ConsultationAssistance,
        DocumentationAssistance,
        PartnerDiscount,
        ReferralPerk,
        ExclusiveOffer,
    ];
}

public static class LoyaltyBenefitRedemptionLimitTypes
{
    public const string Unlimited = "Unlimited";
    public const string OncePerCustomer = "OncePerCustomer";
    public const string MaxPerCustomer = "MaxPerCustomer";
    public const string OncePerYear = "OncePerYear";

    public static readonly string[] All =
    [
        Unlimited,
        OncePerCustomer,
        MaxPerCustomer,
        OncePerYear,
    ];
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
    [
        ReturnBuyerOffer,
        LoyaltyExclusive,
        ReferralCampaign,
        ServicePrivilege,
        PartnerDiscount,
        SeasonalOffer,
    ];
}

public static class PromotionTargetAudiences
{
    public const string AllActiveBuyers = "AllActiveBuyers";
    public const string SpecificLoyaltyTiers = "SpecificLoyaltyTiers";
    public const string FirstTimeBuyers = "FirstTimeBuyers";
    public const string RepeatBuyers = "RepeatBuyers";
    public const string ReferredBuyers = "ReferredBuyers";

    public static readonly string[] All =
    [
        AllActiveBuyers,
        SpecificLoyaltyTiers,
        FirstTimeBuyers,
        RepeatBuyers,
        ReferredBuyers,
    ];
}

public static class PromotionStatuses
{
    public const string Draft = "Draft";
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Ended = "Ended";
    public const string Archived = "Archived";

    public static readonly string[] All =
    [
        Draft,
        Active,
        Paused,
        Ended,
        Archived,
    ];
}

public static class CustomerBenefitRedemptionStatuses
{
    public const string Recorded = "Recorded";
    public const string Fulfilled = "Fulfilled";
    public const string Voided = "Voided";

    public static readonly string[] All =
    [
        Recorded,
        Fulfilled,
        Voided,
    ];
}

public static class RedemptionSourceTypes
{
    public const string LoyaltyBenefit = "LoyaltyBenefit";
    public const string Promotion = "Promotion";

    public static readonly string[] All =
    [
        LoyaltyBenefit,
        Promotion,
    ];
}

public sealed class LoyaltyTierConfigDto
{
    public int LoyaltyTierConfigId { get; set; }
    public string TierCode { get; set; } = string.Empty;
    public string TierName { get; set; } = string.Empty;
    public int TierRank { get; set; }
    public int MinimumCompletedPurchases { get; set; }
    public decimal MinimumVerifiedTransactionValue { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class UpdateLoyaltyTierConfigRequestDto
{
    public string? TierName { get; set; }
    public int? MinimumCompletedPurchases { get; set; }
    public decimal? MinimumVerifiedTransactionValue { get; set; }
    public bool? IsActive { get; set; }
}

public sealed class LoyaltyRecalculationResponseDto
{
    public int EvaluatedCount { get; set; }
    public int ProfilesCreatedCount { get; set; }
    public int ProfilesUpdatedCount { get; set; }
    public int TierChangedCount { get; set; }
    public int UpgradedCount { get; set; }
    public int DowngradedCount { get; set; }
    public int UnchangedCount { get; set; }
    public DateTime ExecutedAtUtc { get; set; }
}

public sealed class UpdateLoyaltyTierConfigResponseDto
{
    public bool TierUpdated { get; set; }
    public string RecalculationStatus { get; set; } = string.Empty;
    public long? RecalculationRequestId { get; set; }
    public LoyaltyTierConfigDto Tier { get; set; } = new();
    public LoyaltyRecalculationResponseDto? Recalculation { get; set; }
    public string? Message { get; set; }
}

public sealed class LoyaltyTierCountDto
{
    public string TierCode { get; set; } = string.Empty;
    public string TierName { get; set; } = string.Empty;
    public int TierRank { get; set; }
    public bool IsActive { get; set; }
    public int CustomerCount { get; set; }
    public decimal TotalVerifiedTransactionValue { get; set; }
}

public sealed class CustomerLoyaltySummaryResponseDto
{
    public int TotalCustomers { get; set; }
    public int EligibleCustomersCount { get; set; }
    public int InactiveCustomersCount { get; set; }
    public int NotApplicableCustomersCount { get; set; }
    public int EvaluatedProfilesCount { get; set; }
    public int PendingRecalculationsCount { get; set; }
    public int TotalCompletedPurchases { get; set; }
    public decimal TotalVerifiedTransactionValue { get; set; }
    public IReadOnlyList<LoyaltyTierCountDto> TierBreakdown { get; set; } = Array.Empty<LoyaltyTierCountDto>();
}

public sealed class CustomerLoyaltyDirectoryItemDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string CustomerType { get; set; } = string.Empty;
    public string CustomerStatus { get; set; } = string.Empty;
    public bool LeadIsActive { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public string? AssignedAgentFullName { get; set; }
    public string CurrentTierCode { get; set; } = string.Empty;
    public string CurrentTierName { get; set; } = string.Empty;
    public string EligibilityStatus { get; set; } = string.Empty;
    public bool CanRedeemBenefits { get; set; }
    public int CompletedPurchasesCount { get; set; }
    public decimal VerifiedTransactionValue { get; set; }
    public DateTime? QualifiedAt { get; set; }
    public DateTime? LastEvaluatedAt { get; set; }
    public bool HasProfile { get; set; }
}

public sealed class PaginatedCustomerLoyaltyResponseDto
{
    public IReadOnlyList<CustomerLoyaltyDirectoryItemDto> Items { get; set; } = Array.Empty<CustomerLoyaltyDirectoryItemDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class NextTierProgressDto
{
    public string TierCode { get; set; } = string.Empty;
    public string TierName { get; set; } = string.Empty;
    public int MinimumCompletedPurchases { get; set; }
    public decimal MinimumVerifiedTransactionValue { get; set; }
    public int RemainingPurchasesNeeded { get; set; }
    public decimal RemainingTransactionValueNeeded { get; set; }
}

public sealed class CustomerLoyaltyHistoryDto
{
    public long CustomerLoyaltyHistoryId { get; set; }
    public string FromTierCode { get; set; } = string.Empty;
    public string ToTierCode { get; set; } = string.Empty;
    public int CompletedPurchasesCount { get; set; }
    public decimal VerifiedTransactionValue { get; set; }
    public string TriggerSource { get; set; } = string.Empty;
    public string? TriggerReferenceId { get; set; }
    public DateTime ChangedAt { get; set; }
    public string? ChangedByUserId { get; set; }
    public string? ChangedByDisplayName { get; set; }
    public string? Notes { get; set; }
}

public sealed class CustomerLoyaltyDetailResponseDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string CustomerType { get; set; } = string.Empty;
    public string CustomerStatus { get; set; } = string.Empty;
    public bool LeadIsActive { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public string? AssignedAgentFullName { get; set; }
    public string CurrentTierCode { get; set; } = string.Empty;
    public string CurrentTierName { get; set; } = string.Empty;
    public int? CurrentTierConfigId { get; set; }
    public string EligibilityStatus { get; set; } = string.Empty;
    public bool CanRedeemBenefits { get; set; }
    public int CompletedPurchasesCount { get; set; }
    public decimal VerifiedTransactionValue { get; set; }
    public DateTime? QualifiedAt { get; set; }
    public DateTime? LastEvaluatedAt { get; set; }
    public NextTierProgressDto? NextTier { get; set; }
    public IReadOnlyList<CustomerLoyaltyHistoryDto> History { get; set; } = Array.Empty<CustomerLoyaltyHistoryDto>();
}

public sealed class LoyaltyTierBenefitDto
{
    public int LoyaltyTierBenefitId { get; set; }
    public string BenefitCode { get; set; } = string.Empty;
    public int LoyaltyTierConfigId { get; set; }
    public string TierCode { get; set; } = string.Empty;
    public string TierName { get; set; } = string.Empty;
    public int TierRank { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IncludeHigherTiers { get; set; }
    public string RedemptionLimitType { get; set; } = string.Empty;
    public int? MaxRedemptionsPerCustomer { get; set; }
    public DateTime? ValidFromUtc { get; set; }
    public DateTime? ValidUntilUtc { get; set; }
    public bool IsActive { get; set; }
    public int DisplayOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string RowVersion { get; set; } = string.Empty;
}

public sealed class CreateLoyaltyTierBenefitRequestDto
{
    public string? TierCode { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public bool? IncludeHigherTiers { get; set; }
    public string? RedemptionLimitType { get; set; }
    public int? MaxRedemptionsPerCustomer { get; set; }
    public DateTime? ValidFromUtc { get; set; }
    public DateTime? ValidUntilUtc { get; set; }
    public bool? IsActive { get; set; }
    public int? DisplayOrder { get; set; }
}

public sealed class UpdateLoyaltyTierBenefitRequestDto
{
    public string? TierCode { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public bool? IncludeHigherTiers { get; set; }
    public string? RedemptionLimitType { get; set; }
    public int? MaxRedemptionsPerCustomer { get; set; }
    public DateTime? ValidFromUtc { get; set; }
    public DateTime? ValidUntilUtc { get; set; }
    public int? DisplayOrder { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class UpdateLoyaltyTierBenefitStatusRequestDto
{
    public bool? IsActive { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class PromotionDto
{
    public int PromotionId { get; set; }
    public string PromotionCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string TargetAudience { get; set; } = string.Empty;
    public IReadOnlyList<string> AllowedTierCodes { get; set; } = Array.Empty<string>();
    public DateTime StartAtUtc { get; set; }
    public DateTime EndAtUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? GlobalRedemptionLimit { get; set; }
    public int? PerCustomerRedemptionLimit { get; set; }
    public int CurrentRedemptionCount { get; set; }
    public int? RemainingGlobalRedemptions { get; set; }
    public bool IsCurrentlyWithinWindow { get; set; }
    public string? TermsAndConditions { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string RowVersion { get; set; } = string.Empty;
}

public sealed class PaginatedPromotionsResponseDto
{
    public IReadOnlyList<PromotionDto> Items { get; set; } = Array.Empty<PromotionDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class CreatePromotionRequestDto
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string? TargetAudience { get; set; }
    public IReadOnlyList<string>? AllowedTierCodes { get; set; }
    public DateTime? StartAtUtc { get; set; }
    public DateTime? EndAtUtc { get; set; }
    public string? Status { get; set; }
    public int? GlobalRedemptionLimit { get; set; }
    public int? PerCustomerRedemptionLimit { get; set; }
    public string? TermsAndConditions { get; set; }
}

public sealed class UpdatePromotionRequestDto
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string? TargetAudience { get; set; }
    public IReadOnlyList<string>? AllowedTierCodes { get; set; }
    public DateTime? StartAtUtc { get; set; }
    public DateTime? EndAtUtc { get; set; }
    public int? GlobalRedemptionLimit { get; set; }
    public int? PerCustomerRedemptionLimit { get; set; }
    public string? TermsAndConditions { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class UpdatePromotionStatusRequestDto
{
    public string? Status { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class EligibleLoyaltyBenefitDto
{
    public int LoyaltyTierBenefitId { get; set; }
    public string BenefitCode { get; set; } = string.Empty;
    public string TierCode { get; set; } = string.Empty;
    public string TierName { get; set; } = string.Empty;
    public int TierRank { get; set; }
    public bool IncludeHigherTiers { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string RedemptionLimitType { get; set; } = string.Empty;
    public int? MaxRedemptionsPerCustomer { get; set; }
    public int CustomerRedemptionCount { get; set; }
    public int? RemainingCustomerRedemptions { get; set; }
    public DateTime? ValidFromUtc { get; set; }
    public DateTime? ValidUntilUtc { get; set; }
    public bool IsEligible { get; set; }
    public string? IneligibilityReason { get; set; }
}

public sealed class EligiblePromotionDto
{
    public int PromotionId { get; set; }
    public string PromotionCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string TargetAudience { get; set; } = string.Empty;
    public IReadOnlyList<string> AllowedTierCodes { get; set; } = Array.Empty<string>();
    public DateTime StartAtUtc { get; set; }
    public DateTime EndAtUtc { get; set; }
    public int? GlobalRedemptionLimit { get; set; }
    public int? PerCustomerRedemptionLimit { get; set; }
    public int CurrentRedemptionCount { get; set; }
    public int? RemainingGlobalRedemptions { get; set; }
    public int CustomerRedemptionCount { get; set; }
    public int? RemainingCustomerRedemptions { get; set; }
    public string? TermsAndConditions { get; set; }
    public bool IsEligible { get; set; }
    public string? IneligibilityReason { get; set; }
}

public sealed class CustomerEligibleOffersResponseDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string EligibilityStatus { get; set; } = string.Empty;
    public string OverallEligibilityState { get; set; } = string.Empty;
    public bool CanEvaluateOrRedeem { get; set; }
    public bool HasLoyaltyProfile { get; set; }
    public bool IsLoyaltyRecalculationPending { get; set; }
    public string CurrentTierCode { get; set; } = string.Empty;
    public string CurrentTierName { get; set; } = string.Empty;
    public int? CurrentTierRank { get; set; }
    public int CompletedPurchasesCount { get; set; }
    public decimal VerifiedTransactionValue { get; set; }
    public bool IsReferredBuyer { get; set; }
    public DateTime EvaluatedAtUtc { get; set; }
    public IReadOnlyList<EligibleLoyaltyBenefitDto> Benefits { get; set; } = Array.Empty<EligibleLoyaltyBenefitDto>();
    public IReadOnlyList<EligiblePromotionDto> Promotions { get; set; } = Array.Empty<EligiblePromotionDto>();
}

public sealed class CustomerBenefitRedemptionDto
{
    public int CustomerBenefitRedemptionId { get; set; }
    public string RedemptionCode { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public string? CustomerFullName { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public int? LoyaltyTierBenefitId { get; set; }
    public string? BenefitCode { get; set; }
    public int? PromotionId { get; set; }
    public string? PromotionCode { get; set; }
    public int? SalesOpportunityId { get; set; }
    public string? SalesOpportunityCode { get; set; }
    public string TierCodeSnapshot { get; set; } = string.Empty;
    public string BenefitOrPromotionTitleSnapshot { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public DateTime RecordedAtUtc { get; set; }
    public string RecordedByUserId { get; set; } = string.Empty;
    public string? RecordedByFullName { get; set; }
    public DateTime? FulfilledAtUtc { get; set; }
    public string? FulfilledByUserId { get; set; }
    public string? FulfilledByFullName { get; set; }
    public DateTime? VoidedAtUtc { get; set; }
    public string? VoidedByUserId { get; set; }
    public string? VoidedByFullName { get; set; }
    public string? VoidReason { get; set; }
    public string? Notes { get; set; }
    public string RowVersion { get; set; } = string.Empty;
}

public sealed class RecordCustomerRedemptionRequestDto
{
    public int? LoyaltyTierBenefitId { get; set; }
    public int? PromotionId { get; set; }
    public int? SalesOpportunityId { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? Notes { get; set; }
}

public sealed class RecordCustomerRedemptionResponseDto
{
    public bool IsIdempotentReplay { get; set; }
    public CustomerBenefitRedemptionDto Redemption { get; set; } = new();
}

public sealed class FulfillRedemptionRequestDto
{
    public string? Notes { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class VoidRedemptionRequestDto
{
    public string? Reason { get; set; }
    public string? RowVersion { get; set; }
}

public sealed class PaginatedRedemptionsResponseDto
{
    public IReadOnlyList<CustomerBenefitRedemptionDto> Items { get; set; } = Array.Empty<CustomerBenefitRedemptionDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
}

public sealed class CustomerReferralReferrerDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string CustomerType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}

public sealed class ReferredLeadSummaryDto
{
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsConverted { get; set; }
    public int? ConvertedCustomerId { get; set; }
    public string? ConvertedCustomerCode { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CustomerReferralSummaryResponseDto
{
    public int CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public CustomerReferralReferrerDto? ReferredBy { get; set; }
    public string? ReferralNotes { get; set; }
    public int TotalReferredLeadsCount { get; set; }
    public int ActiveReferredLeadsCount { get; set; }
    public int ConvertedReferralsCount { get; set; }
    public IReadOnlyList<ReferredLeadSummaryDto> ReferredLeads { get; set; } = Array.Empty<ReferredLeadSummaryDto>();
}

public sealed class LoyaltyBenefitQuery
{
    public string? TierCode { get; set; }
    public string? Category { get; set; }
    public bool IncludeInactive { get; set; }
    public string? Search { get; set; }
}

public sealed class PromotionQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public string? Status { get; set; }
    public string? Category { get; set; }
    public string? TargetAudience { get; set; }
    public bool? ActiveWindowOnly { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}

public sealed class RedemptionQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public int? CustomerId { get; set; }
    public string? SourceType { get; set; }
    public string? Status { get; set; }
    public int? PromotionId { get; set; }
    public int? BenefitId { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}

public sealed class ReferrerCustomerOptionDto
{
    public int? CustomerId { get; init; }
    public int? LeadId { get; init; }
    public string CustomerCode { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string DisplayText { get; init; } = string.Empty;

    public override string ToString() => DisplayText;
}

public sealed class CustomerLoyaltyBundleDto
{
    public CustomerLoyaltyDetailResponseDto? Detail { get; set; }
    public CustomerEligibleOffersResponseDto? EligibleOffers { get; set; }
    public PaginatedRedemptionsResponseDto? Redemptions { get; set; }
    public CustomerReferralSummaryResponseDto? Referrals { get; set; }

    public string? DetailError { get; set; }
    public string? EligibleOffersError { get; set; }
    public string? RedemptionsError { get; set; }
    public string? ReferralsError { get; set; }

    public bool HasAnyError =>
        !string.IsNullOrWhiteSpace(DetailError) ||
        !string.IsNullOrWhiteSpace(EligibleOffersError) ||
        !string.IsNullOrWhiteSpace(RedemptionsError) ||
        !string.IsNullOrWhiteSpace(ReferralsError);
}

public sealed record ComboFilterOption(string Label, string? Value)
{
    public override string ToString() => Label;
}

public static class LoyaltyPresentationHelper
{
    public static string FormatLabel(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return "—";
        }

        return code.Trim() switch
        {
            LoyaltyTierCodes.Standard => "Standard",
            LoyaltyTierCodes.Silver => "Silver",
            LoyaltyTierCodes.Gold => "Gold",
            LoyaltyTierCodes.Platinum => "Platinum",
            LoyaltyEligibilityStatuses.Eligible => "Eligible",
            LoyaltyEligibilityStatuses.InactiveCustomer => "Inactive Customer",
            LoyaltyEligibilityStatuses.NotApplicable => "N/A (Seller)",
            OfferOverallEligibilityStates.ProfileNotEvaluated => "Profile Not Evaluated",
            OfferOverallEligibilityStates.PendingRecalculation => "Pending Recalculation",
            LoyaltyBenefitCategories.ServicePrivilege => "Service Privilege",
            LoyaltyBenefitCategories.ConsultationAssistance => "Consultation Assistance",
            LoyaltyBenefitCategories.DocumentationAssistance => "Documentation Assistance",
            LoyaltyBenefitCategories.PartnerDiscount => "Partner Discount",
            LoyaltyBenefitCategories.ReferralPerk => "Referral Perk",
            LoyaltyBenefitCategories.ExclusiveOffer => "Exclusive Offer",
            LoyaltyBenefitRedemptionLimitTypes.Unlimited => "Unlimited",
            LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer => "Once Per Customer",
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer => "Max Per Customer",
            LoyaltyBenefitRedemptionLimitTypes.OncePerYear => "Once Per Year",
            PromotionCategories.ReturnBuyerOffer => "Return Buyer Offer",
            PromotionCategories.LoyaltyExclusive => "Loyalty Exclusive",
            PromotionCategories.ReferralCampaign => "Referral Campaign",
            PromotionCategories.SeasonalOffer => "Seasonal Offer",
            PromotionTargetAudiences.AllActiveBuyers => "All Active Buyers",
            PromotionTargetAudiences.SpecificLoyaltyTiers => "Specific Loyalty Tiers",
            PromotionTargetAudiences.FirstTimeBuyers => "First-Time Buyers",
            PromotionTargetAudiences.RepeatBuyers => "Repeat Buyers",
            PromotionTargetAudiences.ReferredBuyers => "Referred Buyers",
            RedemptionSourceTypes.LoyaltyBenefit => "Loyalty Benefit",
            RedemptionSourceTypes.Promotion => "Promotion",
            CustomerBenefitRedemptionStatuses.Recorded => "Recorded",
            CustomerBenefitRedemptionStatuses.Fulfilled => "Fulfilled",
            CustomerBenefitRedemptionStatuses.Voided => "Voided",
            "PaymentCompleted" => "Payment Completed",
            "PaymentVoided" => "Payment Voided",
            "PaymentRefunded" => "Payment Refunded",
            "OfferWithdrawn" => "Offer Withdrawn",
            "OpportunityClosed" => "Opportunity Closed",
            "TierThresholdUpdated" => "Tier Rules Updated",
            "ManualRecalculate" => "Manual Recalculation",
            "CustomerConverted" => "Customer Converted",
            _ => code.Trim(),
        };
    }

    public static string FormatCurrency(decimal value) =>
        "₱" + value.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string FormatTimestamp(DateTime? utc)
    {
        if (!utc.HasValue)
        {
            return "—";
        }

        DateTime normalizedUtc = utc.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc)
            : utc.Value.ToUniversalTime();

        return normalizedUtc.ToLocalTime().ToString("MMM dd, yyyy h:mm tt", CultureInfo.InvariantCulture);
    }

    public static string FormatDateRange(DateTime? fromUtc, DateTime? untilUtc)
    {
        if (!fromUtc.HasValue && !untilUtc.HasValue)
        {
            return "Always active (no date window)";
        }

        string start = fromUtc.HasValue ? FormatTimestamp(fromUtc) : "Immediate";
        string end = untilUtc.HasValue ? FormatTimestamp(untilUtc) : "No end date";
        return $"{start} – {end}";
    }

    public static string FormatNextTierSummary(CustomerLoyaltyDetailResponseDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        if (string.Equals(detail.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.OrdinalIgnoreCase))
        {
            return "N/A (Seller customers do not participate in Buyer loyalty tiers)";
        }

        if (detail.NextTier is null)
        {
            return string.Equals(detail.CurrentTierCode, LoyaltyTierCodes.Platinum, StringComparison.OrdinalIgnoreCase)
                ? "Highest tier achieved (Platinum)"
                : "No higher active tier configured";
        }

        var parts = new List<string>();
        if (detail.NextTier.RemainingPurchasesNeeded > 0)
        {
            parts.Add($"{detail.NextTier.RemainingPurchasesNeeded} more completed purchase(s)");
        }

        if (detail.NextTier.RemainingTransactionValueNeeded > 0m)
        {
            parts.Add($"{FormatCurrency(detail.NextTier.RemainingTransactionValueNeeded)} more verified value");
        }

        return parts.Count == 0
            ? $"Qualifies for {detail.NextTier.TierName} (pending recalculation)"
            : $"Next: {detail.NextTier.TierName} — needs {string.Join(" and ", parts)}";
    }

    public static IReadOnlyList<string> GetAllowedPromotionTransitions(string? currentStatus) =>
        currentStatus?.Trim() switch
        {
            PromotionStatuses.Draft => [PromotionStatuses.Active, PromotionStatuses.Archived],
            PromotionStatuses.Active => [PromotionStatuses.Paused, PromotionStatuses.Ended],
            PromotionStatuses.Paused => [PromotionStatuses.Active, PromotionStatuses.Ended],
            PromotionStatuses.Ended => [PromotionStatuses.Archived],
            _ => Array.Empty<string>(),
        };

    public static bool CanVoidRedemption(string? status, bool isAdmin) =>
        isAdmin && string.Equals(status?.Trim(), CustomerBenefitRedemptionStatuses.Recorded, StringComparison.OrdinalIgnoreCase);

    public static bool CanFulfillRedemption(string? status, bool canAccessTenantLoyalty) =>
        canAccessTenantLoyalty && string.Equals(status?.Trim(), CustomerBenefitRedemptionStatuses.Recorded, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<ReferrerCustomerOptionDto> FilterEligibleReferrers(
        IEnumerable<CustomerDto> customers,
        int? excludeLeadId,
        string? currentUserId,
        bool isAdmin)
    {
        ArgumentNullException.ThrowIfNull(customers);

        return customers
            .Where(c =>
                c.CustomerId > 0 &&
                LeadTypes.IsBuyer(c.CustomerType) &&
                string.Equals(c.Status?.Trim(), CustomerStatuses.Active, StringComparison.OrdinalIgnoreCase) &&
                c.LeadIsActive &&
                (!excludeLeadId.HasValue || c.LeadId != excludeLeadId.Value) &&
                (isAdmin || (!string.IsNullOrWhiteSpace(currentUserId) &&
                             string.Equals(c.AssignedAgentUserId?.Trim(), currentUserId.Trim(), StringComparison.OrdinalIgnoreCase))))
            .OrderBy(c => c.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.CustomerCode, StringComparer.OrdinalIgnoreCase)
            .Select(c => new ReferrerCustomerOptionDto
            {
                CustomerId = c.CustomerId,
                LeadId = c.LeadId,
                CustomerCode = c.CustomerCode,
                FullName = c.FullName,
                DisplayText = $"{c.FullName} ({c.CustomerCode})",
            })
            .ToArray();
    }

    public static IReadOnlyList<string> ValidateBenefitInput(
        string? tierCode,
        string? title,
        string? description,
        string? category,
        string? redemptionLimitType,
        int? maxRedemptionsPerCustomer,
        DateTime? validFromUtc,
        DateTime? validUntilUtc,
        int displayOrder)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(tierCode) ||
            !LoyaltyTierCodes.Configurable.Any(t => string.Equals(t, tierCode.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("Tier must be Silver, Gold, or Platinum.");
        }

        string trimmedTitle = title?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            errors.Add("Benefit title is required.");
        }
        else if (trimmedTitle.Length > 150)
        {
            errors.Add("Benefit title must be 150 characters or fewer.");
        }

        string trimmedDescription = description?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDescription))
        {
            errors.Add("Benefit description is required.");
        }
        else if (trimmedDescription.Length > 1000)
        {
            errors.Add("Benefit description must be 1000 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(category) ||
            !LoyaltyBenefitCategories.All.Any(c => string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("Select a valid benefit category.");
        }

        string limit = redemptionLimitType?.Trim() ?? string.Empty;
        if (!LoyaltyBenefitRedemptionLimitTypes.All.Any(l => string.Equals(l, limit, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("Select a valid redemption limit type.");
        }
        else if (string.Equals(limit, LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer, StringComparison.OrdinalIgnoreCase))
        {
            if (!maxRedemptionsPerCustomer.HasValue || maxRedemptionsPerCustomer.Value < 1)
            {
                errors.Add("Max redemptions per customer must be at least 1 when using Max Per Customer.");
            }
        }
        else if (maxRedemptionsPerCustomer.HasValue)
        {
            errors.Add("Max redemptions per customer must be empty unless limit type is Max Per Customer.");
        }

        if (validFromUtc.HasValue && validUntilUtc.HasValue && validUntilUtc.Value <= validFromUtc.Value)
        {
            errors.Add("Valid Until must be later than Valid From.");
        }

        if (displayOrder < 0)
        {
            errors.Add("Display order must be 0 or greater.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidatePromotionInput(
        string? title,
        string? description,
        string? category,
        string? targetAudience,
        IReadOnlyCollection<string>? allowedTierCodes,
        DateTime startAtUtc,
        DateTime endAtUtc,
        string? initialStatus,
        bool isCreate,
        int? globalRedemptionLimit,
        int? perCustomerRedemptionLimit,
        string? termsAndConditions)
    {
        var errors = new List<string>();

        string trimmedTitle = title?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            errors.Add("Promotion title is required.");
        }
        else if (trimmedTitle.Length > 150)
        {
            errors.Add("Promotion title must be 150 characters or fewer.");
        }

        string trimmedDescription = description?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDescription))
        {
            errors.Add("Promotion description is required.");
        }
        else if (trimmedDescription.Length > 1500)
        {
            errors.Add("Promotion description must be 1500 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(category) ||
            !PromotionCategories.All.Any(c => string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("Select a valid promotion category.");
        }

        string audience = targetAudience?.Trim() ?? string.Empty;
        if (!PromotionTargetAudiences.All.Any(a => string.Equals(a, audience, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("Select a valid target audience.");
        }
        else if (string.Equals(audience, PromotionTargetAudiences.SpecificLoyaltyTiers, StringComparison.OrdinalIgnoreCase))
        {
            if (allowedTierCodes is null || allowedTierCodes.Count == 0)
            {
                errors.Add("Select at least one allowed tier (Silver, Gold, or Platinum) for Specific Loyalty Tiers.");
            }
            else if (allowedTierCodes.Any(t => !LoyaltyTierCodes.Configurable.Any(c => string.Equals(c, t?.Trim(), StringComparison.OrdinalIgnoreCase))))
            {
                errors.Add("Allowed tiers may only include Silver, Gold, or Platinum.");
            }
        }
        else if (allowedTierCodes is not null && allowedTierCodes.Count > 0)
        {
            errors.Add("Allowed tiers may only be specified when Target Audience is Specific Loyalty Tiers.");
        }

        if (endAtUtc <= startAtUtc)
        {
            errors.Add("End date/time must be later than Start date/time.");
        }

        if (isCreate)
        {
            string st = initialStatus?.Trim() ?? string.Empty;
            if (!string.Equals(st, PromotionStatuses.Draft, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(st, PromotionStatuses.Active, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Initial promotion status must be Draft or Active.");
            }
        }

        if (globalRedemptionLimit.HasValue && globalRedemptionLimit.Value < 1)
        {
            errors.Add("Global redemption limit must be at least 1.");
        }

        if (perCustomerRedemptionLimit.HasValue && perCustomerRedemptionLimit.Value < 1)
        {
            errors.Add("Per-customer redemption limit must be at least 1.");
        }

        if (globalRedemptionLimit.HasValue && perCustomerRedemptionLimit.HasValue &&
            perCustomerRedemptionLimit.Value > globalRedemptionLimit.Value)
        {
            errors.Add("Per-customer redemption limit cannot exceed the global redemption limit.");
        }

        if (!string.IsNullOrWhiteSpace(termsAndConditions) && termsAndConditions.Trim().Length > 2000)
        {
            errors.Add("Terms and conditions must be 2000 characters or fewer.");
        }

        return errors;
    }

    public static string? ValidateVoidReason(string? reason)
    {
        string trimmed = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "A void reason is required (minimum 5 characters).";
        }

        if (trimmed.Length < 5)
        {
            return "Void reason must be at least 5 characters.";
        }

        if (trimmed.Length > 500)
        {
            return "Void reason must be 500 characters or fewer.";
        }

        return null;
    }

    public static string FormatApiError(ApiClientException ex, string defaultContext)
    {
        ArgumentNullException.ThrowIfNull(ex);

        if (ex.IsConflict)
        {
            string msg = string.IsNullOrWhiteSpace(ex.Message)
                ? "This record was modified or conflicted with another update."
                : ex.Message;
            return $"{msg} Please click Refresh to load the latest state before trying again.";
        }

        return string.IsNullOrWhiteSpace(ex.Message)
            ? $"Unable to complete {defaultContext}."
            : ex.Message;
    }
}

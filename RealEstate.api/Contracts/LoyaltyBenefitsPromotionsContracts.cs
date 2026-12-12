namespace RealEstate.api.Contracts;

public sealed class LoyaltyTierBenefitDto
{
    public required int LoyaltyTierBenefitId { get; init; }

    public required string BenefitCode { get; init; }

    public required int LoyaltyTierConfigId { get; init; }

    public required string TierCode { get; init; }

    public required string TierName { get; init; }

    public required int TierRank { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }

    public required string Category { get; init; }

    public required bool IncludeHigherTiers { get; init; }

    public required string RedemptionLimitType { get; init; }

    public int? MaxRedemptionsPerCustomer { get; init; }

    public DateTime? ValidFromUtc { get; init; }

    public DateTime? ValidUntilUtc { get; init; }

    public required bool IsActive { get; init; }

    public required int DisplayOrder { get; init; }

    public required DateTime CreatedAtUtc { get; init; }

    public DateTime? UpdatedAtUtc { get; init; }

    public required string RowVersion { get; init; }
}

public sealed class CreateLoyaltyTierBenefitRequest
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

public sealed class UpdateLoyaltyTierBenefitRequest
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

public sealed class UpdateLoyaltyTierBenefitStatusRequest
{
    public bool? IsActive { get; set; }

    public string? RowVersion { get; set; }
}

public sealed class PromotionDto
{
    public required int PromotionId { get; init; }

    public required string PromotionCode { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }

    public required string Category { get; init; }

    public required string TargetAudience { get; init; }

    public required IReadOnlyList<string> AllowedTierCodes { get; init; }

    public required DateTime StartAtUtc { get; init; }

    public required DateTime EndAtUtc { get; init; }

    public required string Status { get; init; }

    public int? GlobalRedemptionLimit { get; init; }

    public int? PerCustomerRedemptionLimit { get; init; }

    public required int CurrentRedemptionCount { get; init; }

    public int? RemainingGlobalRedemptions { get; init; }

    public required bool IsCurrentlyWithinWindow { get; init; }

    public string? TermsAndConditions { get; init; }

    public required DateTime CreatedAtUtc { get; init; }

    public DateTime? UpdatedAtUtc { get; init; }

    public required string RowVersion { get; init; }
}

public sealed class PaginatedPromotionsResponse
{
    public required IReadOnlyList<PromotionDto> Items { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }
}

public sealed class CreatePromotionRequest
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

public sealed class UpdatePromotionRequest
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

public sealed class UpdatePromotionStatusRequest
{
    public string? Status { get; set; }

    public string? RowVersion { get; set; }
}

public sealed class EligibleLoyaltyBenefitDto
{
    public required int LoyaltyTierBenefitId { get; init; }

    public required string BenefitCode { get; init; }

    public required string TierCode { get; init; }

    public required string TierName { get; init; }

    public required int TierRank { get; init; }

    public required bool IncludeHigherTiers { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }

    public required string Category { get; init; }

    public required string RedemptionLimitType { get; init; }

    public int? MaxRedemptionsPerCustomer { get; init; }

    public required int CustomerRedemptionCount { get; init; }

    public int? RemainingCustomerRedemptions { get; init; }

    public DateTime? ValidFromUtc { get; init; }

    public DateTime? ValidUntilUtc { get; init; }

    public required bool IsEligible { get; init; }

    public string? IneligibilityReason { get; init; }
}

public sealed class EligiblePromotionDto
{
    public required int PromotionId { get; init; }

    public required string PromotionCode { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }

    public required string Category { get; init; }

    public required string TargetAudience { get; init; }

    public required IReadOnlyList<string> AllowedTierCodes { get; init; }

    public required DateTime StartAtUtc { get; init; }

    public required DateTime EndAtUtc { get; init; }

    public int? GlobalRedemptionLimit { get; init; }

    public int? PerCustomerRedemptionLimit { get; init; }

    public required int CurrentRedemptionCount { get; init; }

    public int? RemainingGlobalRedemptions { get; init; }

    public required int CustomerRedemptionCount { get; init; }

    public int? RemainingCustomerRedemptions { get; init; }

    public string? TermsAndConditions { get; init; }

    public required bool IsEligible { get; init; }

    public string? IneligibilityReason { get; init; }
}

public sealed class CustomerEligibleOffersResponse
{
    public required int CustomerId { get; init; }

    public required string CustomerCode { get; init; }

    public required string FullName { get; init; }

    public required string EligibilityStatus { get; init; }

    public required string OverallEligibilityState { get; init; }

    public required bool CanEvaluateOrRedeem { get; init; }

    public required bool HasLoyaltyProfile { get; init; }

    public required bool IsLoyaltyRecalculationPending { get; init; }

    public required string CurrentTierCode { get; init; }

    public required string CurrentTierName { get; init; }

    public int? CurrentTierRank { get; init; }

    public required int CompletedPurchasesCount { get; init; }

    public required decimal VerifiedTransactionValue { get; init; }

    public required bool IsReferredBuyer { get; init; }

    public required DateTime EvaluatedAtUtc { get; init; }

    public required IReadOnlyList<EligibleLoyaltyBenefitDto> Benefits { get; init; }

    public required IReadOnlyList<EligiblePromotionDto> Promotions { get; init; }
}

public sealed class CustomerBenefitRedemptionDto
{
    public required int CustomerBenefitRedemptionId { get; init; }

    public required string RedemptionCode { get; init; }

    public required int CustomerId { get; init; }

    public string? CustomerCode { get; init; }

    public string? CustomerFullName { get; init; }

    public required string SourceType { get; init; }

    public int? LoyaltyTierBenefitId { get; init; }

    public string? BenefitCode { get; init; }

    public int? PromotionId { get; init; }

    public string? PromotionCode { get; init; }

    public int? SalesOpportunityId { get; init; }

    public string? SalesOpportunityCode { get; init; }

    public required string TierCodeSnapshot { get; init; }

    public required string BenefitOrPromotionTitleSnapshot { get; init; }

    public required string Status { get; init; }

    public string? IdempotencyKey { get; init; }

    public required DateTime RecordedAtUtc { get; init; }

    public required string RecordedByUserId { get; init; }

    public string? RecordedByFullName { get; init; }

    public DateTime? FulfilledAtUtc { get; init; }

    public string? FulfilledByUserId { get; init; }

    public string? FulfilledByFullName { get; init; }

    public DateTime? VoidedAtUtc { get; init; }

    public string? VoidedByUserId { get; init; }

    public string? VoidedByFullName { get; init; }

    public string? VoidReason { get; init; }

    public string? Notes { get; init; }

    public required string RowVersion { get; init; }
}

public sealed class RecordCustomerRedemptionRequest
{
    public int? LoyaltyTierBenefitId { get; set; }

    public int? PromotionId { get; set; }

    public int? SalesOpportunityId { get; set; }

    public string? IdempotencyKey { get; set; }

    public string? Notes { get; set; }
}

public sealed class RecordCustomerRedemptionResponse
{
    public required bool IsIdempotentReplay { get; init; }

    public required CustomerBenefitRedemptionDto Redemption { get; init; }
}

public sealed class FulfillRedemptionRequest
{
    public string? Notes { get; set; }

    public string? RowVersion { get; set; }
}

public sealed class VoidRedemptionRequest
{
    public string? Reason { get; set; }

    public string? RowVersion { get; set; }
}

public sealed class PaginatedRedemptionsResponse
{
    public required IReadOnlyList<CustomerBenefitRedemptionDto> Items { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }
}

public sealed class UpdateLeadReferralRequest
{
    public int? ReferredByCustomerId { get; set; }

    public string? ReferralNotes { get; set; }
}

public sealed class CustomerReferralReferrerDto
{
    public required int CustomerId { get; init; }

    public required string CustomerCode { get; init; }

    public required string FullName { get; init; }

    public required string CustomerType { get; init; }

    public required string Status { get; init; }
}

public sealed class ReferredLeadSummaryDto
{
    public required int LeadId { get; init; }

    public required string LeadCode { get; init; }

    public required string LeadType { get; init; }

    public required string Status { get; init; }

    public required bool IsActive { get; init; }

    public required bool IsConverted { get; init; }

    public int? ConvertedCustomerId { get; init; }

    public string? ConvertedCustomerCode { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class CustomerReferralSummaryResponse
{
    public required int CustomerId { get; init; }

    public required string CustomerCode { get; init; }

    public required string FullName { get; init; }

    public CustomerReferralReferrerDto? ReferredBy { get; init; }

    public string? ReferralNotes { get; init; }

    public required int TotalReferredLeadsCount { get; init; }

    public required int ActiveReferredLeadsCount { get; init; }

    public required int ConvertedReferralsCount { get; init; }

    public required IReadOnlyList<ReferredLeadSummaryDto> ReferredLeads { get; init; }
}

namespace RealEstate.api.Contracts;

public sealed class LoyaltyTierConfigDto
{
    public required int LoyaltyTierConfigId { get; init; }

    public required string TierCode { get; init; }

    public required string TierName { get; init; }

    public required int TierRank { get; init; }

    public required int MinimumCompletedPurchases { get; init; }

    public required decimal MinimumVerifiedTransactionValue { get; init; }

    public required bool IsActive { get; init; }

    public required DateTime CreatedAt { get; init; }

    public DateTime? UpdatedAt { get; init; }
}

public sealed class UpdateLoyaltyTierConfigRequest
{
    public string? TierName { get; set; }

    public int? MinimumCompletedPurchases { get; set; }

    public decimal? MinimumVerifiedTransactionValue { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class LoyaltyRecalculationResponse
{
    public required int EvaluatedCount { get; init; }

    public required int ProfilesCreatedCount { get; init; }

    public required int ProfilesUpdatedCount { get; init; }

    public required int TierChangedCount { get; init; }

    public required int UpgradedCount { get; init; }

    public required int DowngradedCount { get; init; }

    public required int UnchangedCount { get; init; }

    public required DateTime ExecutedAtUtc { get; init; }
}

public sealed class UpdateLoyaltyTierConfigResponse
{
    public required bool TierUpdated { get; init; }

    public required string RecalculationStatus { get; init; }

    public long? RecalculationRequestId { get; init; }

    public required LoyaltyTierConfigDto Tier { get; init; }

    public LoyaltyRecalculationResponse? Recalculation { get; init; }

    public string? Message { get; init; }
}

public sealed class InitializeLoyaltyTiersResponse
{
    public required int InitializedCount { get; init; }

    public required IReadOnlyList<LoyaltyTierConfigDto> Tiers { get; init; }
}

public sealed class LoyaltyRecalculationRequestDto
{
    public required long LoyaltyRecalculationRequestId { get; init; }

    public required string Scope { get; init; }

    public int? CustomerId { get; init; }

    public int? LeadId { get; init; }

    public required string Status { get; init; }

    public required string TriggerSource { get; init; }

    public string? TriggerReferenceId { get; init; }

    public required int AttemptCount { get; init; }

    public string? LastError { get; init; }

    public required DateTime RequestedAt { get; init; }

    public DateTime? LastAttemptedAt { get; init; }

    public DateTime? CompletedAt { get; init; }

    public DateTime? LockedUntilUtc { get; init; }

    public bool IsLeaseExpired { get; init; }

    public string? Notes { get; init; }
}

public sealed class LoyaltyRecalculationQueueResponse
{
    public required int PendingCount { get; init; }

    public required int ProcessingCount { get; init; }

    public required int ExpiredProcessingCount { get; init; }

    public required int FailedCount { get; init; }

    public int CompletedCount { get; init; }

    public int SupersededCount { get; init; }

    public required int TotalOpenCount { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 50;

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }

    public required IReadOnlyList<LoyaltyRecalculationRequestDto> Items { get; init; }
}

public sealed class RetryLoyaltyRecalculationQueueResponse
{
    public required int ProcessedCount { get; init; }

    public required int SucceededCount { get; init; }

    public required int FailedCount { get; init; }

    public int SupersededCount { get; init; }

    public required int SkippedActiveLeaseCount { get; init; }

    public required int RemainingOpenCount { get; init; }

    public required DateTime ExecutedAtUtc { get; init; }

    public required IReadOnlyList<LoyaltyRecalculationRequestDto> Items { get; init; }
}

public sealed class LoyaltyTierCountDto
{
    public required string TierCode { get; init; }

    public required string TierName { get; init; }

    public required int TierRank { get; init; }

    public required bool IsActive { get; init; }

    public required int CustomerCount { get; init; }

    public required decimal TotalVerifiedTransactionValue { get; init; }
}

public sealed class CustomerLoyaltySummaryResponse
{
    public required int TotalCustomers { get; init; }

    public required int EligibleCustomersCount { get; init; }

    public required int InactiveCustomersCount { get; init; }

    public required int NotApplicableCustomersCount { get; init; }

    public required int EvaluatedProfilesCount { get; init; }

    public required int PendingRecalculationsCount { get; init; }

    public required int TotalCompletedPurchases { get; init; }

    public required decimal TotalVerifiedTransactionValue { get; init; }

    public required IReadOnlyList<LoyaltyTierCountDto> TierBreakdown { get; init; }
}

public sealed class CustomerLoyaltyDirectoryItemDto
{
    public required int CustomerId { get; init; }

    public required string CustomerCode { get; init; }

    public required int LeadId { get; init; }

    public required string FullName { get; init; }

    public required string CustomerType { get; init; }

    public required string CustomerStatus { get; init; }

    public required bool LeadIsActive { get; init; }

    public required string AssignedAgentUserId { get; init; }

    public string? AssignedAgentFullName { get; init; }

    public required string CurrentTierCode { get; init; }

    public required string CurrentTierName { get; init; }

    public required string EligibilityStatus { get; init; }

    public required bool CanRedeemBenefits { get; init; }

    public required int CompletedPurchasesCount { get; init; }

    public required decimal VerifiedTransactionValue { get; init; }

    public DateTime? QualifiedAt { get; init; }

    public DateTime? LastEvaluatedAt { get; init; }

    public required bool HasProfile { get; init; }
}

public sealed class PaginatedCustomerLoyaltyResponse
{
    public required IReadOnlyList<CustomerLoyaltyDirectoryItemDto> Items { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }
}

public sealed class NextTierProgressDto
{
    public required string TierCode { get; init; }

    public required string TierName { get; init; }

    public required int MinimumCompletedPurchases { get; init; }

    public required decimal MinimumVerifiedTransactionValue { get; init; }

    public required int RemainingPurchasesNeeded { get; init; }

    public required decimal RemainingTransactionValueNeeded { get; init; }
}

public sealed class CustomerLoyaltyHistoryDto
{
    public required long CustomerLoyaltyHistoryId { get; init; }

    public required string FromTierCode { get; init; }

    public required string ToTierCode { get; init; }

    public required int CompletedPurchasesCount { get; init; }

    public required decimal VerifiedTransactionValue { get; init; }

    public required string TriggerSource { get; init; }

    public string? TriggerReferenceId { get; init; }

    public required DateTime ChangedAt { get; init; }

    public string? ChangedByUserId { get; init; }

    public string? ChangedByDisplayName { get; init; }

    public string? Notes { get; init; }
}

public sealed class CustomerLoyaltyDetailResponse
{
    public required int CustomerId { get; init; }

    public required string CustomerCode { get; init; }

    public required int LeadId { get; init; }

    public required string LeadCode { get; init; }

    public required string FullName { get; init; }

    public required string CustomerType { get; init; }

    public required string CustomerStatus { get; init; }

    public required bool LeadIsActive { get; init; }

    public required string AssignedAgentUserId { get; init; }

    public string? AssignedAgentFullName { get; init; }

    public required string CurrentTierCode { get; init; }

    public required string CurrentTierName { get; init; }

    public int? CurrentTierConfigId { get; init; }

    public required string EligibilityStatus { get; init; }

    public required bool CanRedeemBenefits { get; init; }

    public required int CompletedPurchasesCount { get; init; }

    public required decimal VerifiedTransactionValue { get; init; }

    public DateTime? QualifiedAt { get; init; }

    public DateTime? LastEvaluatedAt { get; init; }

    public NextTierProgressDto? NextTier { get; init; }

    public required IReadOnlyList<CustomerLoyaltyHistoryDto> History { get; init; }
}

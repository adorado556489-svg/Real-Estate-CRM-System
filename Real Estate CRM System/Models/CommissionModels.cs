namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Commission Management (matched to CommissionEndpoints.cs v2)
// ---------------------------------------------------------------------------
public static class AgentCommissionStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Paid = "Paid";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, Approved, Paid, Cancelled];
}

public static class CommissionPayoutMethods
{
    public const string BankTransfer = "BankTransfer";
    public const string Check = "Check";
    public const string Cash = "Cash";
    public const string OnlinePayment = "OnlinePayment";
    public const string Other = "Other";

    public static readonly string[] All = [BankTransfer, Check, Cash, OnlinePayment, Other];

    public static string ToDisplayLabel(string? method) => method?.Trim() switch
    {
        BankTransfer => "Bank Transfer",
        Check => "Check",
        Cash => "Cash",
        OnlinePayment => "Online Payment",
        Other => "Other",
        _ => method?.Trim() ?? string.Empty,
    };
}

public sealed class CommissionRuleDto
{
    public int CommissionRuleId { get; set; }
    public string RuleCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CalculationType { get; set; } = "Percentage";
    public decimal RatePercent { get; set; }
    public bool IsActive { get; set; }
    public bool? IsReferencedByCommissions { get; set; }
    public int? ReferencedCommissionCount { get; set; }
    public string? CreatedByUserId { get; set; }
    public string? UpdatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class ActiveCommissionRuleResponseDto
{
    public bool HasActiveRule { get; set; }
    public CommissionRuleDto? ActiveRule { get; set; }
}

public sealed class CreateCommissionRuleRequestDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal RatePercent { get; set; }
    public bool ActivateImmediately { get; set; } = true;
}

public sealed class UpdateCommissionRuleRequestDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal? RatePercent { get; set; }
}

public sealed class EligibleCommissionDealDto
{
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string OpportunityTitle { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyType { get; set; } = string.Empty;
    public int OfferId { get; set; }
    public decimal OfferAmount { get; set; }
    public decimal ClosedAmount { get; set; }
    public DateTime ClosedAt { get; set; }
    public string EarnedDate { get; set; } = string.Empty;
    public string CreditedAgentUserId { get; set; } = string.Empty;
    public string? CreditedAgentFullName { get; set; }
    public bool IsCreditedAgentEligible { get; set; }
    public string? CreditedAgentIneligibilityReason { get; set; }
    public string DealPaymentProgressStatus { get; set; } = string.Empty;
    public string DealPaymentProgressDisplay { get; set; } = string.Empty;
    public decimal DealTotalCompletedAmount { get; set; }
    public decimal? DealRemainingBalance { get; set; }
    public bool HasActiveCommissionRule { get; set; }
    public int? ActiveRuleId { get; set; }
    public string? ActiveRuleCode { get; set; }
    public string? ActiveRuleName { get; set; }
    public decimal? ActiveRatePercent { get; set; }
    public decimal? EstimatedCommissionAmount { get; set; }
}

public sealed class CommissionPreviewDto
{
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string OpportunityTitle { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int OfferId { get; set; }
    public string CreditedAgentUserId { get; set; } = string.Empty;
    public string CreditedAgentFullName { get; set; } = string.Empty;
    public string? CreditedAgentEmail { get; set; }
    public int CommissionRuleId { get; set; }
    public string AppliedRuleCode { get; set; } = string.Empty;
    public string AppliedRuleName { get; set; } = string.Empty;
    public string AppliedCalculationType { get; set; } = "Percentage";
    public decimal AppliedRatePercent { get; set; }
    public decimal BasisAmount { get; set; }
    public decimal CommissionAmount { get; set; }
    public string EarnedDate { get; set; } = string.Empty;
    public string DealPaymentProgressStatus { get; set; } = string.Empty;
    public string DealPaymentProgressDisplay { get; set; } = string.Empty;
    public decimal DealTotalCompletedAmount { get; set; }
    public decimal? DealRemainingBalance { get; set; }
}

public sealed class CreateCommissionRequestDto
{
    public int SalesOpportunityId { get; set; }
    public int? ExpectedCommissionRuleId { get; set; }
    public decimal? ExpectedRatePercent { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
}

public sealed class MarkCommissionPaidRequestDto
{
    public string PayoutDate { get; set; } = string.Empty;
    public string PayoutMethod { get; set; } = CommissionPayoutMethods.BankTransfer;
    public string? PayoutReference { get; set; }
}

public sealed class CancelCommissionRequestDto
{
    public string Reason { get; set; } = string.Empty;
}

public sealed class AgentCommissionDto
{
    public int AgentCommissionId { get; set; }
    public string CommissionCode { get; set; } = string.Empty;
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string OpportunityTitle { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadType { get; set; } = string.Empty;
    public string LeadFullName { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public string? CustomerCode { get; set; }
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public int OfferId { get; set; }
    public int CommissionRuleId { get; set; }
    public string AppliedRuleCode { get; set; } = string.Empty;
    public string AppliedRuleName { get; set; } = string.Empty;
    public string AppliedCalculationType { get; set; } = "Percentage";
    public decimal AppliedRatePercent { get; set; }
    public decimal BasisAmount { get; set; }
    public decimal CommissionAmount { get; set; }
    public string Status { get; set; } = AgentCommissionStatuses.Pending;
    public string EarnedDate { get; set; } = string.Empty;
    public string CreditedAgentUserId { get; set; } = string.Empty;
    public string? CreditedAgentFullName { get; set; }
    public string? CreditedAgentEmail { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? Notes { get; set; }
    public string CreatedByUserId { get; set; } = string.Empty;
    public string? CreatedByFullName { get; set; }
    public string? ApprovedByUserId { get; set; }
    public string? ApprovedByFullName { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? PaidByUserId { get; set; }
    public string? PaidByFullName { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? PayoutDate { get; set; }
    public string? PayoutMethod { get; set; }
    public string? PayoutReference { get; set; }
    public string? CancelledByUserId { get; set; }
    public string? CancelledByFullName { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string DealPaymentProgressStatus { get; set; } = string.Empty;
    public string DealPaymentProgressDisplay { get; set; } = string.Empty;
    public decimal DealTotalCompletedAmount { get; set; }
    public decimal? DealRemainingBalance { get; set; }
}

public sealed class PaginatedAgentCommissionsDto
{
    public IReadOnlyList<AgentCommissionDto> Items { get; set; } = Array.Empty<AgentCommissionDto>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int ActiveCount { get; set; }
    public int TotalPages { get; set; }
    public decimal TotalPendingAmount { get; set; }
    public decimal TotalApprovedAmount { get; set; }
    public decimal TotalPaidAmount { get; set; }
    public decimal TotalActiveAmount { get; set; }
}

public sealed class CommissionsQuery
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;

    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? CreditedAgentUserId { get; set; }
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
}

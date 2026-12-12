using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RealEstate.api.Contracts;

file static class CommissionDeserializationContext
{
    internal static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();
}

public sealed class CreateCommissionRuleRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public decimal? RatePercent { get; set; }
    public bool? ActivateImmediately { get; set; }
}

public sealed class UpdateCommissionRuleRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public decimal? RatePercent { get; set; }
}

public sealed class SetCommissionRuleStatusRequest
{
    public bool? IsActive { get; set; }
}

public sealed class PreviewCommissionRequest
{
    public int? SalesOpportunityId { get; set; }
}

public sealed class CreateCommissionRequest
{
    public int? SalesOpportunityId { get; set; }
    public int? ExpectedCommissionRuleId { get; set; }
    public decimal? ExpectedRatePercent { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
}

public sealed class MarkCommissionPaidRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    [JsonConverter(typeof(StrictPayoutDateConverter))]
    public DateOnly? PayoutDate { get; set; }

    public string? PayoutMethod { get; set; }

    public string? PayoutReference { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        CommissionDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = CommissionDeserializationContext.ActiveDeserializationErrors.Value;
        CommissionDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

public sealed class CancelCommissionRequest
{
    public string? Reason { get; set; }
}

public sealed class CommissionRuleResponse
{
    public required int CommissionRuleId { get; init; }
    public required string RuleCode { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public required string CalculationType { get; init; }
    public required decimal RatePercent { get; init; }
    public required bool IsActive { get; init; }
    public bool? IsReferencedByCommissions { get; init; }
    public int? ReferencedCommissionCount { get; init; }
    public string? CreatedByUserId { get; init; }
    public string? UpdatedByUserId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

public sealed class ActiveCommissionRuleResponse
{
    public required bool HasActiveRule { get; init; }
    public CommissionRuleResponse? ActiveRule { get; init; }
}

public sealed class EligibleCommissionDealResponse
{
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string OpportunityTitle { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadType { get; init; }
    public required string LeadFullName { get; init; }
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required string PropertyType { get; init; }
    public required int OfferId { get; init; }
    public required decimal OfferAmount { get; init; }
    public required decimal ClosedAmount { get; init; }
    public required DateTime ClosedAt { get; init; }
    public required DateOnly EarnedDate { get; init; }
    public required string CreditedAgentUserId { get; init; }
    public string? CreditedAgentFullName { get; init; }
    public required bool IsCreditedAgentEligible { get; init; }
    public string? CreditedAgentIneligibilityReason { get; init; }
    public required string DealPaymentProgressStatus { get; init; }
    public required string DealPaymentProgressDisplay { get; init; }
    public required decimal DealTotalCompletedAmount { get; init; }
    public decimal? DealRemainingBalance { get; init; }
    public required bool HasActiveCommissionRule { get; init; }
    public int? ActiveRuleId { get; init; }
    public string? ActiveRuleCode { get; init; }
    public string? ActiveRuleName { get; init; }
    public decimal? ActiveRatePercent { get; init; }
    public decimal? EstimatedCommissionAmount { get; init; }
}

public sealed class CommissionPreviewResponse
{
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string OpportunityTitle { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadType { get; init; }
    public required string LeadFullName { get; init; }
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required int OfferId { get; init; }
    public required string CreditedAgentUserId { get; init; }
    public required string CreditedAgentFullName { get; init; }
    public string? CreditedAgentEmail { get; init; }
    public required int CommissionRuleId { get; init; }
    public required string AppliedRuleCode { get; init; }
    public required string AppliedRuleName { get; init; }
    public required string AppliedCalculationType { get; init; }
    public required decimal AppliedRatePercent { get; init; }
    public required decimal BasisAmount { get; init; }
    public required decimal CommissionAmount { get; init; }
    public required DateOnly EarnedDate { get; init; }
    public required string DealPaymentProgressStatus { get; init; }
    public required string DealPaymentProgressDisplay { get; init; }
    public required decimal DealTotalCompletedAmount { get; init; }
    public decimal? DealRemainingBalance { get; init; }
}

public sealed class AgentCommissionResponse
{
    public required int AgentCommissionId { get; init; }
    public required string CommissionCode { get; init; }
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string OpportunityTitle { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required string LeadType { get; init; }
    public required string LeadFullName { get; init; }
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required int OfferId { get; init; }
    public required int CommissionRuleId { get; init; }
    public required string AppliedRuleCode { get; init; }
    public required string AppliedRuleName { get; init; }
    public required string AppliedCalculationType { get; init; }
    public required decimal AppliedRatePercent { get; init; }
    public required decimal BasisAmount { get; init; }
    public required decimal CommissionAmount { get; init; }
    public required string Status { get; init; }
    public required DateOnly EarnedDate { get; init; }
    public required string CreditedAgentUserId { get; init; }
    public string? CreditedAgentFullName { get; init; }
    public string? CreditedAgentEmail { get; init; }
    public string? IdempotencyKey { get; init; }
    public string? Notes { get; init; }
    public required string CreatedByUserId { get; init; }
    public string? CreatedByFullName { get; init; }
    public string? ApprovedByUserId { get; init; }
    public string? ApprovedByFullName { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public string? PaidByUserId { get; init; }
    public string? PaidByFullName { get; init; }
    public DateTime? PaidAt { get; init; }
    public DateOnly? PayoutDate { get; init; }
    public string? PayoutMethod { get; init; }
    public string? PayoutReference { get; init; }
    public string? CancelledByUserId { get; init; }
    public string? CancelledByFullName { get; init; }
    public DateTime? CancelledAt { get; init; }
    public string? CancellationReason { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public required string DealPaymentProgressStatus { get; init; }
    public required string DealPaymentProgressDisplay { get; init; }
    public required decimal DealTotalCompletedAmount { get; init; }
    public decimal? DealRemainingBalance { get; init; }
}

public sealed class PaginatedAgentCommissionsResponse
{
    public required IReadOnlyList<AgentCommissionResponse> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }
    public required int ActiveCount { get; init; }
    public required int TotalPages { get; init; }
    public required decimal TotalPendingAmount { get; init; }
    public required decimal TotalApprovedAmount { get; init; }
    public required decimal TotalPaidAmount { get; init; }
    public required decimal TotalActiveAmount { get; init; }
}

internal sealed class StrictPayoutDateConverter : JsonConverter<DateOnly?>
{
    public override DateOnly? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            RecordError("PayoutDate must be an ISO 8601 calendar date string in 'yyyy-MM-dd' format.");
            reader.Skip();
            return null;
        }

        var raw = reader.GetString()?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        if (!DateOnly.TryParseExact(
                raw,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            RecordError("PayoutDate must be a valid calendar date in 'yyyy-MM-dd' format.");
            return null;
        }

        return parsed;
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateOnly? value,
        JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteStringValue(value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static void RecordError(string message)
    {
        var errors = CommissionDeserializationContext.ActiveDeserializationErrors.Value;
        if (errors is not null)
        {
            errors[nameof(MarkCommissionPaidRequest.PayoutDate)] = message;
        }
    }
}

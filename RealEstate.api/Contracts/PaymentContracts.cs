using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RealEstate.api.Contracts;

file static class PaymentDeserializationContext
{
    internal static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();
}

public sealed class RecordCustomerPaymentRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public int? CustomerId { get; set; }

    public int? SalesOpportunityId { get; set; }

    public int? OfferId { get; set; }

    public decimal? Amount { get; set; }

    [JsonConverter(typeof(StrictPaymentDateConverter))]
    public DateOnly? PaymentDate { get; set; }

    public string? PaymentType { get; set; }

    public string? PaymentMethod { get; set; }

    public string? ReferenceNumber { get; set; }

    public string? IdempotencyKey { get; set; }

    public string? Notes { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        PaymentDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = PaymentDeserializationContext.ActiveDeserializationErrors.Value;
        PaymentDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

public sealed class ReverseCustomerPaymentRequest
{
    public string? Reason { get; set; }
}

public sealed class CustomerPaymentResponse
{
    public required int CustomerPaymentId { get; init; }
    public required string PaymentCode { get; init; }
    public required int CustomerId { get; init; }
    public required string CustomerCode { get; init; }
    public required string CustomerFullName { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string OpportunityTitle { get; init; }
    public required string OpportunityStage { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required int OfferId { get; init; }
    public required decimal OfferAmount { get; init; }
    public required decimal Amount { get; init; }
    public required DateOnly PaymentDate { get; init; }
    public required string PaymentType { get; init; }
    public required string PaymentMethod { get; init; }
    public string? ReferenceNumber { get; init; }
    public string? IdempotencyKey { get; init; }
    public required string Status { get; init; }
    public string? StatusReason { get; init; }
    public required string AssignedAgentUserId { get; init; }
    public string? AssignedAgentFullName { get; init; }
    public required string RecordedByUserId { get; init; }
    public string? RecordedByFullName { get; init; }
    public string? RecordedByRole { get; init; }
    public string? ReversedByUserId { get; init; }
    public string? ReversedByFullName { get; init; }
    public string? ReversedByRole { get; init; }
    public DateTime? ReversedAt { get; init; }
    public string? Notes { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }

    // Deal payment balance snapshot derived from Completed payments on this SalesOpportunity
    public required decimal DealTotalCompletedAmount { get; init; }
    public required decimal DealRemainingBalance { get; init; }
    public required string DealPaymentProgressStatus { get; init; }
}

public sealed class PaginatedCustomerPaymentsResponse
{
    public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }
    public required int TotalPages { get; init; }
    public required decimal TotalCompletedAmount { get; init; }
}

public sealed class CustomerPaymentHistoryResponse
{
    public required int CustomerId { get; init; }
    public required string CustomerCode { get; init; }
    public required string CustomerFullName { get; init; }
    public required string AssignedAgentUserId { get; init; }
    public string? AssignedAgentFullName { get; init; }
    public required decimal TotalCompletedAmount { get; init; }
    public required int CompletedPaymentCount { get; init; }
    public required int TotalPaymentCount { get; init; }
    public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
}

public sealed class OpportunityPaymentSummaryResponse
{
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string OpportunityTitle { get; init; }
    public required string OpportunityStage { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required int LeadId { get; init; }
    public required string LeadCode { get; init; }
    public int? CustomerId { get; init; }
    public string? CustomerCode { get; init; }
    public string? CustomerFullName { get; init; }
    public required bool IsLeadConverted { get; init; }
    public int? AcceptedOfferId { get; init; }
    public decimal? AcceptedOfferAmount { get; init; }
    public required decimal TotalCompletedAmount { get; init; }
    public decimal? RemainingBalance { get; init; }
    public required string PaymentProgressStatus { get; init; }
    public required int CompletedPaymentCount { get; init; }
    public required int TotalPaymentCount { get; init; }
    public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
}

internal sealed class StrictPaymentDateConverter : JsonConverter<DateOnly?>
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
            RecordError("PaymentDate must be an ISO 8601 calendar date string in 'yyyy-MM-dd' format.");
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
            RecordError("PaymentDate must be a valid calendar date in 'yyyy-MM-dd' format.");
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
        var errors = PaymentDeserializationContext.ActiveDeserializationErrors.Value;
        if (errors is not null)
        {
            errors[nameof(RecordCustomerPaymentRequest.PaymentDate)] = message;
        }
    }
}

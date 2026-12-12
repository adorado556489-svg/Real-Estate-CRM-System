using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RealEstate.api.Contracts;

file static class OfferDeserializationContext
{
    internal static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();
}

// Client-supplied fields for creating a Draft offer under a SalesOpportunity.
// Server-controlled fields (OfferId, SalesOpportunityId, Status, SubmittedAt, RespondedAt,
// DecisionNotes, WithdrawnAt, WithdrawalReason, IsActive, CreatedAt, UpdatedAt) are excluded.
public sealed class CreateOfferRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public decimal? OfferAmount { get; set; }

    public string? FinancingType { get; set; }

    public bool? RequiresSourceOfFundsVerification { get; set; }

    public string? RequiredAdditionalDocumentTypes { get; set; }

    [JsonConverter(typeof(ProposedClosingDateConverter))]
    public DateOnly? ProposedClosingDate { get; set; }

    [JsonConverter(typeof(ExpirationDateConverter))]
    public DateOnly? ExpirationDate { get; set; }

    public string? TermsAndConditions { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        OfferDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = OfferDeserializationContext.ActiveDeserializationErrors.Value;
        OfferDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

// Client-editable fields for updating an existing Draft offer.
// Status, lifecycle timestamps, decision/withdrawal metadata, IsActive, and CreatedAt are excluded.
public sealed class UpdateOfferRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public decimal? OfferAmount { get; set; }

    public string? FinancingType { get; set; }

    public bool? RequiresSourceOfFundsVerification { get; set; }

    public string? RequiredAdditionalDocumentTypes { get; set; }

    [JsonConverter(typeof(ProposedClosingDateConverter))]
    public DateOnly? ProposedClosingDate { get; set; }

    [JsonConverter(typeof(ExpirationDateConverter))]
    public DateOnly? ExpirationDate { get; set; }

    public string? TermsAndConditions { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        OfferDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = OfferDeserializationContext.ActiveDeserializationErrors.Value;
        OfferDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

public sealed class AcceptOfferRequest
{
    public string? DecisionNotes { get; set; }

    public string? OutcomeNotes { get; set; }
}

public sealed class RejectOfferRequest
{
    public string? DecisionNotes { get; set; }
}

public sealed class WithdrawOfferRequest
{
    public string? WithdrawalReason { get; set; }
}

public sealed class ExpireOfferRequest
{
    public string? DecisionNotes { get; set; }
}

public sealed class OfferResponse
{
    public required int OfferId { get; init; }
    public required string OfferCode { get; init; }
    public required int SalesOpportunityId { get; init; }
    public required decimal OfferAmount { get; init; }
    public required string Status { get; init; }
    public string? FinancingType { get; init; }
    public bool RequiresSourceOfFundsVerification { get; init; }
    public string? RequiredAdditionalDocumentTypes { get; init; }
    public DateOnly? ProposedClosingDate { get; init; }
    public DateOnly? ExpirationDate { get; init; }
    public string? TermsAndConditions { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? RespondedAt { get; init; }
    public string? DecisionNotes { get; init; }
    public DateTime? WithdrawnAt { get; init; }
    public string? WithdrawalReason { get; init; }
    public required bool IsActive { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

internal abstract class StrictIsoDateOnlyConverter(string fieldName) : JsonConverter<DateOnly?>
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
            RecordError($"{fieldName} must be an ISO 8601 calendar date string in 'yyyy-MM-dd' format.");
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
            RecordError($"{fieldName} must be a valid calendar date in 'yyyy-MM-dd' format.");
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

    private void RecordError(string message)
    {
        var errors = OfferDeserializationContext.ActiveDeserializationErrors.Value;
        if (errors is not null)
        {
            errors[fieldName] = message;
        }
    }
}

internal sealed class ProposedClosingDateConverter()
    : StrictIsoDateOnlyConverter(nameof(CreateOfferRequest.ProposedClosingDate));

internal sealed class ExpirationDateConverter()
    : StrictIsoDateOnlyConverter(nameof(CreateOfferRequest.ExpirationDate));

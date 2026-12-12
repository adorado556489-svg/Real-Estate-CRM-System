using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RealEstate.api.Contracts;

file static class SalesOpportunityDeserializationContext
{
    internal static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();
}

// Client-supplied fields for creating a new sales opportunity (always starts in Prospecting stage).
// Server-controlled fields (SalesOpportunityId, AssignedAgentUserId, AssignedAt, Stage, StageChangedAt,
// ClosedAmount, ClosedAt, LossReason, OutcomeNotes, CancellationReason, CancelledAt, IsActive, CreatedAt, UpdatedAt) are excluded.
// AssignedAgentUserId is automatically inherited from Lead.AssignedAgentUserId first, then Property.AssignedAgentUserId.
public sealed class CreateSalesOpportunityRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public string? OpportunityCode { get; set; }

    public string? Title { get; set; }

    public int? LeadId { get; set; }

    public int? PropertyId { get; set; }

    public decimal? EstimatedValue { get; set; }

    [JsonConverter(typeof(ExpectedCloseDateConverter))]
    public DateOnly? ExpectedCloseDate { get; set; }

    public string? Notes { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value;
        SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

// Client-editable fields for updating an existing open sales opportunity.
// LeadId, PropertyId, AssignedAgentUserId, AssignedAt, Stage, StageChangedAt, ClosedAmount, ClosedAt,
// LossReason, OutcomeNotes, CancellationReason, CancelledAt, IsActive, CreatedAt, and UpdatedAt are immutable/server-controlled and excluded.
public sealed class UpdateSalesOpportunityRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public string? OpportunityCode { get; set; }

    public string? Title { get; set; }

    public decimal? EstimatedValue { get; set; }

    [JsonConverter(typeof(ExpectedCloseDateConverter))]
    public DateOnly? ExpectedCloseDate { get; set; }

    public string? Notes { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? DeserializationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        DeserializationErrors = SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value;
        SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

public sealed class ChangeSalesOpportunityStageRequest
{
    public string? Stage { get; set; }
}

public sealed class LoseSalesOpportunityRequest
{
    public string? LossReason { get; set; }

    public string? OutcomeNotes { get; set; }
}

public sealed class CancelSalesOpportunityRequest
{
    public string? CancellationReason { get; set; }
}

public sealed class SalesOpportunityResponse
{
    public required int SalesOpportunityId { get; init; }
    public required string OpportunityCode { get; init; }
    public required string Title { get; init; }
    public required int LeadId { get; init; }
    public required string LeadName { get; init; }
    public required int PropertyId { get; init; }
    public required string PropertyCode { get; init; }
    public required string PropertyName { get; init; }
    public required string AssignedAgentUserId { get; init; }
    public required DateTime AssignedAt { get; init; }
    public required string Stage { get; init; }
    public required DateTime StageChangedAt { get; init; }
    public decimal? EstimatedValue { get; init; }
    public DateOnly? ExpectedCloseDate { get; init; }
    public string? Notes { get; init; }
    public decimal? ClosedAmount { get; init; }
    public DateTime? ClosedAt { get; init; }
    public string? LossReason { get; init; }
    public string? OutcomeNotes { get; init; }
    public string? CancellationReason { get; init; }
    public DateTime? CancelledAt { get; init; }
    public required bool IsActive { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

internal sealed class ExpectedCloseDateConverter : JsonConverter<DateOnly?>
{
    private const string FieldName = nameof(CreateSalesOpportunityRequest.ExpectedCloseDate);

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
            RecordError($"{FieldName} must be an ISO 8601 calendar date string in 'yyyy-MM-dd' format.");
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
            RecordError($"{FieldName} must be a valid calendar date in 'yyyy-MM-dd' format.");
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
        var errors = SalesOpportunityDeserializationContext.ActiveDeserializationErrors.Value;
        if (errors is not null)
        {
            errors[FieldName] = message;
        }
    }
}

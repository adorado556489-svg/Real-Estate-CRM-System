using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using RealEstate.api.Endpoints;

namespace RealEstate.api.Contracts;

file static class AppointmentDeserializationContext
{
    internal static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();
}

// Client-supplied fields for scheduling a new viewing appointment (always starts as Scheduled).
// Server-controlled fields (ViewingAppointmentId, Status, CancellationReason, CompletedAt,
// CancelledAt, CreatedAt, UpdatedAt) are excluded.
public sealed class CreateViewingAppointmentRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public int? PropertyId { get; set; }

    public int? LeadId { get; set; }

    public string? AssignedAgentUserId { get; set; }

    [JsonConverter(typeof(ScheduledStartAtOffsetConverter))]
    public DateTimeOffset? ScheduledStartAt { get; set; }

    [JsonConverter(typeof(ScheduledEndAtOffsetConverter))]
    public DateTimeOffset? ScheduledEndAt { get; set; }

    public string? Notes { get; set; }

    public string? OutcomeNotes { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? TimeZoneValidationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        AppointmentDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        TimeZoneValidationErrors = AppointmentDeserializationContext.ActiveDeserializationErrors.Value;
        AppointmentDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

// Client-editable fields for updating/rescheduling a Scheduled or Confirmed appointment.
// Workflow status, cancellation fields, and server timestamps remain server-controlled.
public sealed class UpdateViewingAppointmentRequest : IJsonOnDeserializing, IJsonOnDeserialized
{
    public int? PropertyId { get; set; }

    public int? LeadId { get; set; }

    public string? AssignedAgentUserId { get; set; }

    [JsonConverter(typeof(ScheduledStartAtOffsetConverter))]
    public DateTimeOffset? ScheduledStartAt { get; set; }

    [JsonConverter(typeof(ScheduledEndAtOffsetConverter))]
    public DateTimeOffset? ScheduledEndAt { get; set; }

    public string? Notes { get; set; }

    public string? OutcomeNotes { get; set; }

    [JsonIgnore]
    internal Dictionary<string, string>? TimeZoneValidationErrors { get; private set; }

    void IJsonOnDeserializing.OnDeserializing() =>
        AppointmentDeserializationContext.ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        TimeZoneValidationErrors = AppointmentDeserializationContext.ActiveDeserializationErrors.Value;
        AppointmentDeserializationContext.ActiveDeserializationErrors.Value = null;
    }
}

public sealed class CompleteViewingAppointmentRequest
{
    public string? OutcomeNotes { get; set; }
}

public sealed class CancelViewingAppointmentRequest
{
    public string? CancellationReason { get; set; }
}

public sealed class NoShowViewingAppointmentRequest
{
    public string? OutcomeNotes { get; set; }
}

public sealed class ViewingAppointmentResponse
{
    public required int ViewingAppointmentId { get; init; }
    public required string AppointmentCode { get; init; }
    public required int PropertyId { get; init; }
    public required int LeadId { get; init; }
    public required string AssignedAgentUserId { get; init; }
    public required DateTime ScheduledStartAt { get; init; }
    public required DateTime ScheduledEndAt { get; init; }
    public required string Status { get; init; }
    public string? Notes { get; init; }
    public string? OutcomeNotes { get; init; }
    public string? CancellationReason { get; init; }
    public DateTime? CompletedAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

internal abstract class ExplicitOffsetDateTimeOffsetConverter(string fieldName) : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(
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
            RecordError(
                $"{fieldName} must be an ISO 8601 timestamp string with an explicit UTC marker ('Z') or timezone offset (e.g., '+08:00').");
            reader.Skip();
            return null;
        }

        var raw = reader.GetString()?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        if (!ViewingAppointmentEndpoints.HasExplicitTimeZoneOffset(raw))
        {
            RecordError(
                $"{fieldName} must include an explicit UTC marker ('Z') or timezone offset (e.g., '+08:00').");
            return null;
        }

        if (!DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            RecordError($"{fieldName} is not a valid ISO 8601 timestamp.");
            return null;
        }

        return parsed;
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset? value,
        JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteStringValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private void RecordError(string message)
    {
        var errors = AppointmentDeserializationContext.ActiveDeserializationErrors.Value;
        if (errors is not null)
        {
            errors[fieldName] = message;
        }
    }
}

internal sealed class ScheduledStartAtOffsetConverter()
    : ExplicitOffsetDateTimeOffsetConverter(nameof(CreateViewingAppointmentRequest.ScheduledStartAt));

internal sealed class ScheduledEndAtOffsetConverter()
    : ExplicitOffsetDateTimeOffsetConverter(nameof(CreateViewingAppointmentRequest.ScheduledEndAt));

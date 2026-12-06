using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static partial class ViewingAppointmentEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;

    private static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();

    // Matches ISO 8601 date-time values that explicitly include a UTC marker ('Z'/'z')
    // or a numeric timezone offset ('+HH:mm', '-HH:mm', '+HHmm', '-HHmm', '+HH', '-HH').
    [GeneratedRegex(
        @"^\d{4}-\d{2}-\d{2}[Tt ]\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?([Zz]|[+-]\d{2}(:?\d{2})?)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ExplicitTimeZoneIso8601Regex();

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
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            TimeZoneValidationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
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
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            TimeZoneValidationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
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

    private sealed class ValidatedAppointmentInput
    {
        public required int PropertyId { get; init; }
        public required int LeadId { get; init; }
        public string? ExplicitAgentUserId { get; init; }
        public required DateTime ScheduledStartAt { get; init; }
        public required DateTime ScheduledEndAt { get; init; }
        public string? Notes { get; init; }
        public string? OutcomeNotes { get; init; }
    }

    private abstract class ExplicitOffsetDateTimeOffsetConverter(string fieldName) : JsonConverter<DateTimeOffset?>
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

            if (!HasExplicitTimeZoneOffset(raw))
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
            var errors = ActiveDeserializationErrors.Value;
            if (errors is not null)
            {
                errors[fieldName] = message;
            }
        }
    }

    private sealed class ScheduledStartAtOffsetConverter()
        : ExplicitOffsetDateTimeOffsetConverter(nameof(CreateViewingAppointmentRequest.ScheduledStartAt));

    private sealed class ScheduledEndAtOffsetConverter()
        : ExplicitOffsetDateTimeOffsetConverter(nameof(CreateViewingAppointmentRequest.ScheduledEndAt));

    public static IEndpointRouteBuilder MapViewingAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        var appointments = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/viewing-appointments")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a viewing appointment (Agent only; parent Buyer lead must belong to Agent; Status = Scheduled; concurrency-safe Serializable transaction)
        appointments.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            CreateViewingAppointmentRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateAppointmentInput(
                request.PropertyId,
                request.LeadId,
                request.AssignedAgentUserId,
                request.ScheduledStartAt,
                request.ScheduledEndAt,
                request.Notes,
                request.OutcomeNotes,
                request.TimeZoneValidationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            if (input!.ExplicitAgentUserId is not null &&
                !string.Equals(input.ExplicitAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("AssignedAgentUserId cannot differ from the authenticated Agent's user ID.");
            }

            var effectiveAgentUserId = currentUser.UserId!;

            // Validate MasterCRM agent eligibility before opening the tenant database and Serializable transaction.
            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, effectiveAgentUserId, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var leadError = await ValidateActiveBuyerLeadAsync(db, input.LeadId, effectiveAgentUserId, ct);
                    if (leadError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return leadError;
                    }

                    var propertyError = await ValidateSchedulablePropertyAsync(db, input.PropertyId, ct);
                    if (propertyError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return propertyError;
                    }

                    var conflictError = await CheckSchedulingConflictAsync(
                        db,
                        input.PropertyId,
                        effectiveAgentUserId,
                        input.ScheduledStartAt,
                        input.ScheduledEndAt,
                        excludeAppointmentId: null,
                        ct);

                    if (conflictError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return conflictError;
                    }

                    var appointmentCode = await recordCodeGenerator.GenerateNextCodeAsync(
                        db,
                        currentUser.CompanyId!.Value,
                        RecordCodePrefixes.ViewingAppointment,
                        ct);

                    var appointment = new ViewingAppointment
                    {
                        AppointmentCode = appointmentCode,
                        PropertyId = input.PropertyId,
                        LeadId = input.LeadId,
                        AssignedAgentUserId = effectiveAgentUserId,
                        ScheduledStartAt = input.ScheduledStartAt,
                        ScheduledEndAt = input.ScheduledEndAt,
                        Status = ViewingAppointmentStatuses.Scheduled,
                        Notes = input.Notes,
                        OutcomeNotes = input.OutcomeNotes,
                        CreatedAt = DateTime.UtcNow
                    };

                    db.ViewingAppointments.Add(appointment);
                    await db.SaveChangesAsync(ct);

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.AppointmentScheduled,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"Scheduled viewing appointment '{appointment.AppointmentCode}' for Property #{appointment.PropertyId} and Lead #{appointment.LeadId}.",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["AppointmentCode"] = appointment.AppointmentCode,
                                ["PropertyId"] = appointment.PropertyId,
                                ["LeadId"] = appointment.LeadId,
                                ["ScheduledStartAt"] = appointment.ScheduledStartAt,
                                ["ScheduledEndAt"] = appointment.ScheduledEndAt,
                                ["Status"] = appointment.Status,
                                ["Notes"] = appointment.Notes,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Created(
                        $"/companies/{companyId}/databases/{companyDatabaseId}/viewing-appointments/{appointment.ViewingAppointmentId}",
                        ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List viewing appointments (Admin: read-only all; Agent: automatically scoped to own appointments)
        appointments.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? status,
            int? propertyId,
            int? leadId,
            string? assignedAgentUserId,
            DateTimeOffset? fromDate,
            DateTimeOffset? toDate,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            var filterErrors = new Dictionary<string, string>();

            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                matchedStatus = MatchStatus(status);
                if (matchedStatus is null)
                {
                    filterErrors["status"] =
                        $"status must be one of: {string.Join(", ", ViewingAppointmentStatuses.All)}.";
                }
            }

            if (propertyId.HasValue && propertyId.Value <= 0)
            {
                filterErrors["propertyId"] = "propertyId must be a positive integer.";
            }

            if (leadId.HasValue && leadId.Value <= 0)
            {
                filterErrors["leadId"] = "leadId must be a positive integer.";
            }

            var trimmedAgentId = TrimOrNull(assignedAgentUserId);
            if (trimmedAgentId is not null && trimmedAgentId.Length > 450)
            {
                filterErrors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
            }

            if (httpContext.Request.Query.TryGetValue("fromDate", out var rawFromValues))
            {
                foreach (var rawFrom in rawFromValues)
                {
                    var trimmedFrom = rawFrom?.Trim();
                    if (!string.IsNullOrEmpty(trimmedFrom) && !HasExplicitTimeZoneOffset(trimmedFrom))
                    {
                        filterErrors["fromDate"] =
                            "fromDate must include an explicit UTC marker ('Z') or timezone offset (e.g., '+08:00').";
                        break;
                    }
                }
            }

            if (httpContext.Request.Query.TryGetValue("toDate", out var rawToValues))
            {
                foreach (var rawTo in rawToValues)
                {
                    var trimmedTo = rawTo?.Trim();
                    if (!string.IsNullOrEmpty(trimmedTo) && !HasExplicitTimeZoneOffset(trimmedTo))
                    {
                        filterErrors["toDate"] =
                            "toDate must include an explicit UTC marker ('Z') or timezone offset (e.g., '+08:00').";
                        break;
                    }
                }
            }

            DateTime? fromDateUtc = !filterErrors.ContainsKey("fromDate") && fromDate.HasValue
                ? fromDate.Value.UtcDateTime
                : null;
            DateTime? toDateUtc = !filterErrors.ContainsKey("toDate") && toDate.HasValue
                ? toDate.Value.UtcDateTime
                : null;

            if (fromDateUtc.HasValue && toDateUtc.HasValue && toDateUtc.Value < fromDateUtc.Value)
            {
                filterErrors["toDate"] = "toDate cannot be earlier than fromDate.";
            }

            if (filterErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = filterErrors });
            }

            if (currentUser.IsAgent &&
                trimmedAgentId is not null &&
                !string.Equals(trimmedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: Agents can only view their own viewing appointments.");
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.ViewingAppointments.AsNoTracking().AsQueryable();

            if (currentUser.IsAgent)
            {
                query = query.Where(va => va.AssignedAgentUserId == currentUser.UserId);
            }
            else if (trimmedAgentId is not null)
            {
                query = query.Where(va => va.AssignedAgentUserId == trimmedAgentId);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(va => va.Status == matchedStatus);
            }

            if (propertyId.HasValue)
            {
                query = query.Where(va => va.PropertyId == propertyId.Value);
            }

            if (leadId.HasValue)
            {
                query = query.Where(va => va.LeadId == leadId.Value);
            }

            if (fromDateUtc.HasValue)
            {
                query = query.Where(va => va.ScheduledStartAt >= fromDateUtc.Value);
            }

            if (toDateUtc.HasValue)
            {
                query = query.Where(va => va.ScheduledStartAt <= toDateUtc.Value);
            }

            var list = await query
                .OrderBy(va => va.ScheduledStartAt)
                .ThenBy(va => va.ViewingAppointmentId)
                .ToListAsync(cancellationToken);

            return Results.Ok(list.Select(ToResponse));
        });

        // 3. Retrieve viewing appointment details by ID (Admin: read-only all; Agent: own appointment only)
        appointments.MapGet("/{appointmentId:int}", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var appointment = await db.ViewingAppointments
                .AsNoTracking()
                .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, cancellationToken);

            if (appointment is null)
            {
                return Results.NotFound(new
                {
                    message = $"Viewing appointment with ID {appointmentId} does not exist."
                });
            }

            if (currentUser.IsAgent &&
                !string.Equals(appointment.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only access viewing appointments assigned to you.");
            }

            return Results.Ok(ToResponse(appointment));
        });

        // 4. Update viewing appointment details and schedule (Agent only; own appointment and Buyer lead only; concurrency-safe Serializable transaction)
        appointments.MapPut("/{appointmentId:int}", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            UpdateViewingAppointmentRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateAppointmentInput(
                request.PropertyId,
                request.LeadId,
                request.AssignedAgentUserId,
                request.ScheduledStartAt,
                request.ScheduledEndAt,
                request.Notes,
                request.OutcomeNotes,
                request.TimeZoneValidationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            if (input!.ExplicitAgentUserId is not null &&
                !string.Equals(input.ExplicitAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("AssignedAgentUserId cannot differ from the authenticated Agent's user ID.");
            }

            var effectiveAgentUserId = currentUser.UserId!;

            // Validate MasterCRM agent eligibility before opening the tenant database and Serializable transaction.
            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, effectiveAgentUserId, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var appointment = await db.ViewingAppointments
                        .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, ct);

                    if (appointment is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Viewing appointment with ID {appointmentId} does not exist."
                        });
                    }

                    if (!string.Equals(appointment.AssignedAgentUserId, effectiveAgentUserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only update viewing appointments assigned to you.");
                    }

                    if (!IsActiveSchedulingStatus(appointment.Status))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot update viewing appointment {appointmentId} while in '{appointment.Status}' status. Only '{ViewingAppointmentStatuses.Scheduled}' or '{ViewingAppointmentStatuses.Confirmed}' appointments can be updated."
                        });
                    }

                    var leadError = await ValidateActiveBuyerLeadAsync(db, input.LeadId, effectiveAgentUserId, ct);
                    if (leadError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return leadError;
                    }

                    var propertyError = await ValidateSchedulablePropertyAsync(db, input.PropertyId, ct);
                    if (propertyError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return propertyError;
                    }

                    var conflictError = await CheckSchedulingConflictAsync(
                        db,
                        input.PropertyId,
                        effectiveAgentUserId,
                        input.ScheduledStartAt,
                        input.ScheduledEndAt,
                        excludeAppointmentId: appointmentId,
                        ct);

                    if (conflictError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return conflictError;
                    }

                    var oldStartAt = appointment.ScheduledStartAt;
                    var oldEndAt = appointment.ScheduledEndAt;
                    var oldSnapshot = new Dictionary<string, object?>
                    {
                        ["PropertyId"] = appointment.PropertyId,
                        ["LeadId"] = appointment.LeadId,
                        ["ScheduledStartAt"] = appointment.ScheduledStartAt,
                        ["ScheduledEndAt"] = appointment.ScheduledEndAt,
                        ["Notes"] = appointment.Notes,
                        ["OutcomeNotes"] = appointment.OutcomeNotes,
                    };

                    appointment.PropertyId = input.PropertyId;
                    appointment.LeadId = input.LeadId;
                    appointment.AssignedAgentUserId = effectiveAgentUserId;
                    appointment.ScheduledStartAt = input.ScheduledStartAt;
                    appointment.ScheduledEndAt = input.ScheduledEndAt;
                    appointment.Notes = input.Notes;
                    appointment.OutcomeNotes = input.OutcomeNotes;
                    appointment.UpdatedAt = DateTime.UtcNow;

                    bool rescheduled = oldStartAt != appointment.ScheduledStartAt || oldEndAt != appointment.ScheduledEndAt;
                    string action = rescheduled
                        ? AuditActions.AppointmentRescheduled
                        : AuditActions.AppointmentUpdated;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            action,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"{(rescheduled ? "Rescheduled" : "Updated")} viewing appointment '{appointment.AppointmentCode}'.",
                            OldValues: oldSnapshot,
                            NewValues: new Dictionary<string, object?>
                            {
                                ["PropertyId"] = appointment.PropertyId,
                                ["LeadId"] = appointment.LeadId,
                                ["ScheduledStartAt"] = appointment.ScheduledStartAt,
                                ["ScheduledEndAt"] = appointment.ScheduledEndAt,
                                ["Notes"] = appointment.Notes,
                                ["OutcomeNotes"] = appointment.OutcomeNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Confirm a Scheduled appointment (Agent only; own appointment only; Scheduled -> Confirmed; concurrency-safe Serializable transaction)
        appointments.MapPatch("/{appointmentId:int}/confirm", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var appointment = await db.ViewingAppointments
                        .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, ct);

                    if (appointment is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Viewing appointment with ID {appointmentId} does not exist."
                        });
                    }

                    if (!string.Equals(appointment.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only confirm viewing appointments assigned to you.");
                    }

                    if (!string.Equals(appointment.Status, ViewingAppointmentStatuses.Scheduled, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot confirm viewing appointment {appointmentId} from status '{appointment.Status}'. Appointment must be in '{ViewingAppointmentStatuses.Scheduled}' status."
                        });
                    }

                    var leadError = await ValidateActiveBuyerLeadAsync(
                        db, appointment.LeadId, currentUser.UserId!, ct);
                    if (leadError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return leadError;
                    }

                    var propertyError = await ValidateSchedulablePropertyAsync(
                        db, appointment.PropertyId, ct);
                    if (propertyError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return propertyError;
                    }

                    var conflictError = await CheckSchedulingConflictAsync(
                        db,
                        appointment.PropertyId,
                        appointment.AssignedAgentUserId,
                        appointment.ScheduledStartAt,
                        appointment.ScheduledEndAt,
                        excludeAppointmentId: appointmentId,
                        ct);

                    if (conflictError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return conflictError;
                    }

                    var oldStatus = appointment.Status;
                    appointment.Status = ViewingAppointmentStatuses.Confirmed;
                    appointment.UpdatedAt = DateTime.UtcNow;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.AppointmentConfirmed,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"Confirmed viewing appointment '{appointment.AppointmentCode}'.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?> { ["Status"] = appointment.Status }),
                        ct);

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Complete a Scheduled or Confirmed appointment (Agent only; own appointment only; Scheduled | Confirmed -> Completed; concurrency-safe Serializable transaction)
        appointments.MapPatch("/{appointmentId:int}/complete", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CompleteViewingAppointmentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            var outcomeNotes = TrimOrNull(request?.OutcomeNotes);
            if (outcomeNotes is not null && outcomeNotes.Length > 1000)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["OutcomeNotes"] = "OutcomeNotes cannot exceed 1000 characters."
                    }
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var appointment = await db.ViewingAppointments
                        .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, ct);

                    if (appointment is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Viewing appointment with ID {appointmentId} does not exist."
                        });
                    }

                    if (!string.Equals(appointment.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only complete viewing appointments assigned to you.");
                    }

                    if (!IsActiveSchedulingStatus(appointment.Status))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot complete viewing appointment {appointmentId} from status '{appointment.Status}'. Allowed source statuses: {ViewingAppointmentStatuses.Scheduled}, {ViewingAppointmentStatuses.Confirmed}."
                        });
                    }

                    var oldStatus = appointment.Status;
                    var now = DateTime.UtcNow;
                    appointment.Status = ViewingAppointmentStatuses.Completed;
                    appointment.CompletedAt = now;
                    if (outcomeNotes is not null)
                    {
                        appointment.OutcomeNotes = outcomeNotes;
                    }
                    appointment.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.AppointmentCompleted,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"Completed viewing appointment '{appointment.AppointmentCode}'.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = appointment.Status,
                                ["OutcomeNotes"] = appointment.OutcomeNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 7. Cancel a Scheduled or Confirmed appointment (Agent only; own appointment only; Scheduled | Confirmed -> Cancelled; requires CancellationReason; concurrency-safe Serializable transaction)
        appointments.MapPatch("/{appointmentId:int}/cancel", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            CancelViewingAppointmentRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var cancellationReason = TrimOrNull(request.CancellationReason);
            if (cancellationReason is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["CancellationReason"] = "CancellationReason is required when cancelling an appointment."
                    }
                });
            }

            if (cancellationReason.Length > 500)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["CancellationReason"] = "CancellationReason cannot exceed 500 characters."
                    }
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var appointment = await db.ViewingAppointments
                        .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, ct);

                    if (appointment is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Viewing appointment with ID {appointmentId} does not exist."
                        });
                    }

                    if (!string.Equals(appointment.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only cancel viewing appointments assigned to you.");
                    }

                    if (!IsActiveSchedulingStatus(appointment.Status))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot cancel viewing appointment {appointmentId} from status '{appointment.Status}'. Allowed source statuses: {ViewingAppointmentStatuses.Scheduled}, {ViewingAppointmentStatuses.Confirmed}."
                        });
                    }

                    var oldStatus = appointment.Status;
                    var now = DateTime.UtcNow;
                    appointment.Status = ViewingAppointmentStatuses.Cancelled;
                    appointment.CancellationReason = cancellationReason;
                    appointment.CancelledAt = now;
                    appointment.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.AppointmentCancelled,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"Cancelled viewing appointment '{appointment.AppointmentCode}'.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = appointment.Status,
                                ["CancellationReason"] = appointment.CancellationReason,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 8. Mark a Scheduled or Confirmed appointment as NoShow (Agent only; own appointment only; Scheduled | Confirmed -> NoShow; concurrency-safe Serializable transaction)
        appointments.MapPatch("/{appointmentId:int}/no-show", async (
            int companyId,
            int companyDatabaseId,
            int appointmentId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] NoShowViewingAppointmentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || appointmentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and appointmentId must be positive integers."
                });
            }

            var outcomeNotes = TrimOrNull(request?.OutcomeNotes);
            if (outcomeNotes is not null && outcomeNotes.Length > 1000)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["OutcomeNotes"] = "OutcomeNotes cannot exceed 1000 characters."
                    }
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableSchedulingAsync(
                db,
                async (transaction, ct) =>
                {
                    var appointment = await db.ViewingAppointments
                        .FirstOrDefaultAsync(va => va.ViewingAppointmentId == appointmentId, ct);

                    if (appointment is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Viewing appointment with ID {appointmentId} does not exist."
                        });
                    }

                    if (!string.Equals(appointment.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only mark viewing appointments assigned to you as NoShow.");
                    }

                    if (!IsActiveSchedulingStatus(appointment.Status))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot mark viewing appointment {appointmentId} as '{ViewingAppointmentStatuses.NoShow}' from status '{appointment.Status}'. Allowed source statuses: {ViewingAppointmentStatuses.Scheduled}, {ViewingAppointmentStatuses.Confirmed}."
                        });
                    }

                    var oldStatus = appointment.Status;
                    appointment.Status = ViewingAppointmentStatuses.NoShow;
                    if (outcomeNotes is not null)
                    {
                        appointment.OutcomeNotes = outcomeNotes;
                    }
                    appointment.UpdatedAt = DateTime.UtcNow;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.AppointmentNoShow,
                            AuditEntityTypes.ViewingAppointment,
                            appointment.ViewingAppointmentId.ToString(),
                            $"{appointment.AppointmentCode} (Property #{appointment.PropertyId})",
                            $"Marked viewing appointment '{appointment.AppointmentCode}' as No-Show.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = appointment.Status,
                                ["OutcomeNotes"] = appointment.OutcomeNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(appointment));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        return app;
    }

    private static IResult? VerifyCompanyMemberAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return Results.Unauthorized();
        }

        if (currentUser.CompanyId.Value != routeCompanyId)
        {
            return Forbidden("Forbidden: you do not have permission to access resources belonging to another company.");
        }

        return null;
    }

    private static IResult? VerifyAgentAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        var memberError = VerifyCompanyMemberAccess(currentUser, routeCompanyId);
        if (memberError is not null)
        {
            return memberError;
        }

        if (!currentUser.IsAgent)
        {
            return Forbidden("Forbidden: only Agents can create, update, or transition viewing appointments.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    // Executes a conflict-check-and-save operation inside a SQL Server Serializable transaction.
    // If two simultaneous requests collide on key-range lock conversion (SQL error 1205),
    // clears tracked state and retries so the surviving booking commits and the competing booking
    // cleanly observes the committed row and returns 409 Conflict (without leaking SQL internals).
    private static async Task<IResult> ExecuteSerializableSchedulingAsync(
        TenantCRMdbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= MaxSerializableRetries; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

                return await operation(transaction, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransientSerializationDeadlock(ex))
            {
                db.ChangeTracker.Clear();

                if (attempt == MaxSerializableRetries)
                {
                    return Results.Conflict(new
                    {
                        message = "Scheduling conflict: another concurrent booking modified the same property or agent schedule. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Scheduling conflict: the viewing appointment was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the viewing appointment due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Scheduling conflict: unable to complete the booking due to concurrent updates."
        });
    }

    private static bool IsTransientSerializationDeadlock(Exception ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    // Recognizes SQL Server constraint violations: 547 (FK/CHECK), 2601 & 2627 (unique index/constraint).
    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

    // Only active, non-Closed, non-Lost Buyer leads assigned to the authenticated Agent can have viewing appointments scheduled or confirmed.
    private static async Task<IResult?> ValidateActiveBuyerLeadAsync(
        TenantCRMdbContext db,
        int leadId,
        string requiredAgentUserId,
        CancellationToken cancellationToken)
    {
        var lead = await db.Leads
            .AsNoTracking()
            .Where(l => l.LeadId == leadId && l.IsActive)
            .Select(l => new
            {
                l.LeadId,
                l.LeadType,
                l.Status,
                l.AssignedAgentUserId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (lead is null)
        {
            return Results.NotFound(new
            {
                message = $"Active Lead with ID {leadId} does not exist."
            });
        }

        if (!string.Equals(lead.AssignedAgentUserId, requiredAgentUserId, StringComparison.Ordinal))
        {
            return Forbidden("Forbidden: you can only schedule viewing appointments for Buyer leads assigned to you.");
        }

        if (!string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new
            {
                message = $"Viewing appointments can only be scheduled for Buyer leads. Lead {leadId} has LeadType '{lead.LeadType}'."
            });
        }

        if (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new
            {
                message = $"Cannot schedule or confirm viewing appointments for Lead {leadId} because its status is '{lead.Status}'."
            });
        }

        return null;
    }

    // Only active properties with ListingStatus Published or Approved are visible/schedulable for Agents.
    // Returns uniform 404 NotFound for missing, inactive, unpublished, or unapproved properties so hidden records are not exposed.
    private static async Task<IResult?> ValidateSchedulablePropertyAsync(
        TenantCRMdbContext db,
        int propertyId,
        CancellationToken cancellationToken)
    {
        var isVisible = await db.Properties
            .AsNoTracking()
            .AnyAsync(
                p => p.PropertyId == propertyId
                  && p.IsActive
                  && (p.ListingStatus == PropertyListingStatuses.Published
                      || p.ListingStatus == PropertyListingStatuses.Approved),
                cancellationToken);

        if (!isVisible)
        {
            return Results.NotFound(new
            {
                message = $"Property with ID {propertyId} does not exist."
            });
        }

        return null;
    }

    // Prevents overlapping Scheduled or Confirmed appointments for the same property or assigned agent.
    // Runs two targeted indexed queries inside the active Serializable transaction so SQL Server acquires
    // narrow key-range locks on the composite PropertyId and AssignedAgentUserId indexes rather than scanning the table.
    // Completed, Cancelled, and NoShow appointments do not block scheduling.
    private static async Task<IResult?> CheckSchedulingConflictAsync(
        TenantCRMdbContext db,
        int propertyId,
        string assignedAgentUserId,
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        int? excludeAppointmentId,
        CancellationToken cancellationToken)
    {
        var propertyConflictQuery = db.ViewingAppointments
            .AsNoTracking()
            .Where(va =>
                va.PropertyId == propertyId &&
                (va.Status == ViewingAppointmentStatuses.Scheduled ||
                 va.Status == ViewingAppointmentStatuses.Confirmed) &&
                va.ScheduledStartAt < scheduledEndUtc &&
                va.ScheduledEndAt > scheduledStartUtc);

        if (excludeAppointmentId.HasValue)
        {
            propertyConflictQuery = propertyConflictQuery.Where(
                va => va.ViewingAppointmentId != excludeAppointmentId.Value);
        }

        var propertyConflict = await propertyConflictQuery
            .OrderBy(va => va.ScheduledStartAt)
            .Select(va => new
            {
                va.ViewingAppointmentId,
                va.AssignedAgentUserId,
                va.ScheduledStartAt,
                va.ScheduledEndAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        var agentConflictQuery = db.ViewingAppointments
            .AsNoTracking()
            .Where(va =>
                va.AssignedAgentUserId == assignedAgentUserId &&
                (va.Status == ViewingAppointmentStatuses.Scheduled ||
                 va.Status == ViewingAppointmentStatuses.Confirmed) &&
                va.ScheduledStartAt < scheduledEndUtc &&
                va.ScheduledEndAt > scheduledStartUtc);

        if (excludeAppointmentId.HasValue)
        {
            agentConflictQuery = agentConflictQuery.Where(
                va => va.ViewingAppointmentId != excludeAppointmentId.Value);
        }

        var agentConflict = await agentConflictQuery
            .OrderBy(va => va.ScheduledStartAt)
            .Select(va => new
            {
                va.ViewingAppointmentId,
                va.ScheduledStartAt,
                va.ScheduledEndAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (propertyConflict is null && agentConflict is null)
        {
            return null;
        }

        if (propertyConflict is not null && agentConflict is not null)
        {
            var primary = propertyConflict.ScheduledStartAt <= agentConflict.ScheduledStartAt
                ? (Id: propertyConflict.ViewingAppointmentId, Start: propertyConflict.ScheduledStartAt, End: propertyConflict.ScheduledEndAt)
                : (Id: agentConflict.ViewingAppointmentId, Start: agentConflict.ScheduledStartAt, End: agentConflict.ScheduledEndAt);

            return Results.Conflict(new
            {
                message = $"Scheduling conflict: Property {propertyId} and Agent '{assignedAgentUserId}' already have an overlapping viewing appointment (ID {primary.Id}) from {SpecifyUtc(primary.Start):O} to {SpecifyUtc(primary.End):O}."
            });
        }

        if (propertyConflict is not null)
        {
            return Results.Conflict(new
            {
                message = $"Scheduling conflict: Property {propertyId} already has an overlapping viewing appointment (ID {propertyConflict.ViewingAppointmentId}) from {SpecifyUtc(propertyConflict.ScheduledStartAt):O} to {SpecifyUtc(propertyConflict.ScheduledEndAt):O}."
            });
        }

        return Results.Conflict(new
        {
            message = $"Scheduling conflict: Agent '{assignedAgentUserId}' already has an overlapping viewing appointment (ID {agentConflict!.ViewingAppointmentId}) from {SpecifyUtc(agentConflict.ScheduledStartAt):O} to {SpecifyUtc(agentConflict.ScheduledEndAt):O}."
        });
    }

    // Verifies that the selected MasterCRM user exists, belongs to companyId,
    // is active, is not currently locked out, and holds the Agent role.
    private static async Task<IResult?> ValidateAgentEligibilityAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        string agentUserId,
        CancellationToken cancellationToken)
    {
        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();

        var user = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.Id == agentUserId)
            .Select(u => new
            {
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.LockoutEnabled,
                u.LockoutEnd,
                HasAgentRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Results.NotFound(new
            {
                message = $"Agent user with ID '{agentUserId}' does not exist."
            });
        }

        if (user.CompanyId != companyId)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for viewing appointment assignment."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for viewing appointment assignment."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for viewing appointment assignment."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for viewing appointment assignment."
            });
        }

        return null;
    }

    private static async Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        ITenantDbContextFactory tenantDbContextFactory,
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken)
    {
        try
        {
            var tenantDb = await tenantDbContextFactory.CreateDbContextAsync(
                companyId,
                companyDatabaseId,
                cancellationToken);

            return (tenantDb, null);
        }
        catch (TenantAuthenticationRequiredException)
        {
            return (null, Results.Unauthorized());
        }
        catch (TenantAccessForbiddenException)
        {
            return (null, Forbidden("Forbidden: you do not have permission to access resources belonging to another company."));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("No active tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.NotFound(new
            {
                message = "The requested tenant database registration does not exist or is inactive."
            }));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Multiple active tenant database registrations", StringComparison.Ordinal))
        {
            return (null, Results.BadRequest(new
            {
                message = "Multiple active tenant database registrations exist for this company. Specify an explicit companyDatabaseId."
            }));
        }
        catch (TenantConfigurationException)
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("is not configured under", StringComparison.Ordinal) ||
                                                   ex.Message.Contains("is missing on tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException)
        {
            return (null, Results.BadRequest(new
            {
                message = "Unable to resolve the target tenant database request."
            }));
        }
    }

    private static (ValidatedAppointmentInput? Input, Dictionary<string, string> Errors) ValidateAppointmentInput(
        int? rawPropertyId,
        int? rawLeadId,
        string? rawAssignedAgentUserId,
        DateTimeOffset? rawScheduledStartAt,
        DateTimeOffset? rawScheduledEndAt,
        string? rawNotes,
        string? rawOutcomeNotes,
        Dictionary<string, string>? timeZoneErrors)
    {
        var errors = new Dictionary<string, string>();

        if (!rawPropertyId.HasValue)
        {
            errors["PropertyId"] = "PropertyId is required.";
        }
        else if (rawPropertyId.Value <= 0)
        {
            errors["PropertyId"] = "PropertyId must be a positive integer.";
        }

        if (!rawLeadId.HasValue)
        {
            errors["LeadId"] = "LeadId is required.";
        }
        else if (rawLeadId.Value <= 0)
        {
            errors["LeadId"] = "LeadId must be a positive integer.";
        }

        var explicitAgentUserId = TrimOrNull(rawAssignedAgentUserId);
        if (explicitAgentUserId is not null && explicitAgentUserId.Length > 450)
        {
            errors["AssignedAgentUserId"] = "AssignedAgentUserId cannot exceed 450 characters.";
        }

        DateTime scheduledStartUtc = default;
        if (timeZoneErrors is not null && timeZoneErrors.TryGetValue(nameof(CreateViewingAppointmentRequest.ScheduledStartAt), out var startTzError))
        {
            errors["ScheduledStartAt"] = startTzError;
        }
        else if (!rawScheduledStartAt.HasValue)
        {
            errors["ScheduledStartAt"] = "ScheduledStartAt is required.";
        }
        else
        {
            scheduledStartUtc = rawScheduledStartAt.Value.UtcDateTime;
        }

        DateTime scheduledEndUtc = default;
        if (timeZoneErrors is not null && timeZoneErrors.TryGetValue(nameof(CreateViewingAppointmentRequest.ScheduledEndAt), out var endTzError))
        {
            errors["ScheduledEndAt"] = endTzError;
        }
        else if (!rawScheduledEndAt.HasValue)
        {
            errors["ScheduledEndAt"] = "ScheduledEndAt is required.";
        }
        else
        {
            scheduledEndUtc = rawScheduledEndAt.Value.UtcDateTime;
        }

        if (!errors.ContainsKey("ScheduledStartAt") &&
            !errors.ContainsKey("ScheduledEndAt") &&
            scheduledEndUtc <= scheduledStartUtc)
        {
            errors["ScheduledEndAt"] = "ScheduledEndAt must be later than ScheduledStartAt.";
        }

        var notes = TrimOrNull(rawNotes);
        if (notes is not null && notes.Length > 1000)
        {
            errors["Notes"] = "Notes cannot exceed 1000 characters.";
        }

        var outcomeNotes = TrimOrNull(rawOutcomeNotes);
        if (outcomeNotes is not null && outcomeNotes.Length > 1000)
        {
            errors["OutcomeNotes"] = "OutcomeNotes cannot exceed 1000 characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedAppointmentInput
        {
            PropertyId = rawPropertyId!.Value,
            LeadId = rawLeadId!.Value,
            ExplicitAgentUserId = explicitAgentUserId,
            ScheduledStartAt = scheduledStartUtc,
            ScheduledEndAt = scheduledEndUtc,
            Notes = notes,
            OutcomeNotes = outcomeNotes
        }, errors);
    }

    private static bool HasExplicitTimeZoneOffset(string rawTimestamp) =>
        ExplicitTimeZoneIso8601Regex().IsMatch(rawTimestamp);

    // SQL Server datetime2 columns materialize with DateTimeKind.Unspecified when read back by EF Core;
    // tagging stored UTC values with DateTimeKind.Utc ensures API JSON responses always serialize with 'Z'.
    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;

    private static bool IsActiveSchedulingStatus(string? status) =>
        string.Equals(status, ViewingAppointmentStatuses.Scheduled, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, ViewingAppointmentStatuses.Confirmed, StringComparison.OrdinalIgnoreCase);

    private static string? MatchStatus(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return ViewingAppointmentStatuses.All.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static ViewingAppointmentResponse ToResponse(ViewingAppointment appointment) => new()
    {
        ViewingAppointmentId = appointment.ViewingAppointmentId,
        AppointmentCode = appointment.AppointmentCode,
        PropertyId = appointment.PropertyId,
        LeadId = appointment.LeadId,
        AssignedAgentUserId = appointment.AssignedAgentUserId,
        ScheduledStartAt = SpecifyUtc(appointment.ScheduledStartAt),
        ScheduledEndAt = SpecifyUtc(appointment.ScheduledEndAt),
        Status = appointment.Status,
        Notes = appointment.Notes,
        OutcomeNotes = appointment.OutcomeNotes,
        CancellationReason = appointment.CancellationReason,
        CompletedAt = SpecifyUtc(appointment.CompletedAt),
        CancelledAt = SpecifyUtc(appointment.CancelledAt),
        CreatedAt = SpecifyUtc(appointment.CreatedAt),
        UpdatedAt = SpecifyUtc(appointment.UpdatedAt)
    };
}

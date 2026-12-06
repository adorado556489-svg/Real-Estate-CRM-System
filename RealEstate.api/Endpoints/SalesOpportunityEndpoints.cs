using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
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

// Authorization & Ownership Rules:
// - Every request requires CompanyMember authorization and route companyId matching the authenticated user's company_id claim.
// - Admin users have READ-ONLY access across all Sales Opportunities in their company database (GET list and GET by ID)
//   and receive 403 Forbidden on POST, PUT, and all PATCH endpoints in this module (stage, lose, cancel, archive).
// - Agent users can manage ONLY their own opportunities:
//   * GET list automatically scopes to the authenticated Agent's user ID (overriding any query filter).
//   * GET by ID, PUT update, PATCH stage, PATCH lose, PATCH cancel, and PATCH archive verify that
//     SalesOpportunity.AssignedAgentUserId equals the authenticated Agent's user ID (403 Forbidden otherwise).
//   * POST create verifies that the parent Buyer Lead belongs to the authenticated Agent and that the inherited
//     AssignedAgentUserId matches the authenticated Agent's user ID (403 Forbidden otherwise).
public static class SalesOpportunityEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;

    private static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();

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
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            DeserializationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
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
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            DeserializationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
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

    private sealed class ValidatedCreateOpportunityInput
    {
        public required string Title { get; init; }
        public required int LeadId { get; init; }
        public required int PropertyId { get; init; }
        public decimal? EstimatedValue { get; init; }
        public DateOnly? ExpectedCloseDate { get; init; }
        public string? Notes { get; init; }
    }

    private sealed class ValidatedUpdateOpportunityInput
    {
        public required string Title { get; init; }
        public decimal? EstimatedValue { get; init; }
        public DateOnly? ExpectedCloseDate { get; init; }
        public string? Notes { get; init; }
    }

    private sealed class SalesOpportunityProjection
    {
        public required int SalesOpportunityId { get; init; }
        public required string OpportunityCode { get; init; }
        public required string Title { get; init; }
        public required int LeadId { get; init; }
        public required string LeadFirstName { get; init; }
        public string? LeadMiddleName { get; init; }
        public required string LeadLastName { get; init; }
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

    private sealed class ExpectedCloseDateConverter : JsonConverter<DateOnly?>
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
            var errors = ActiveDeserializationErrors.Value;
            if (errors is not null)
            {
                errors[FieldName] = message;
            }
        }
    }

    public static IEndpointRouteBuilder MapSalesOpportunityEndpoints(this IEndpointRouteBuilder app)
    {
        var opportunities = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/sales-opportunities")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a sales opportunity (Agent only; parent Buyer Lead must belong to Agent; Stage = Prospecting)
        opportunities.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            CreateSalesOpportunityRequest request,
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

            var (input, errors) = ValidateCreateInput(
                request.Title,
                request.LeadId,
                request.PropertyId,
                request.EstimatedValue,
                request.ExpectedCloseDate,
                request.Notes,
                request.DeserializationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var (leadInfo, leadError) = await ValidateEligibleBuyerLeadAsync(
                        db, input!.LeadId, currentUser.UserId!, ct);
                    if (leadError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return leadError;
                    }

                    var (propertyInfo, propertyError) = await ValidateEligiblePropertyAsync(
                        db, input.PropertyId, ct);
                    if (propertyError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return propertyError;
                    }

                    var propertyAlreadyWon = await db.SalesOpportunities
                        .AsNoTracking()
                        .AnyAsync(
                            so => so.PropertyId == input.PropertyId
                               && so.IsActive
                               && so.Stage == SalesOpportunityStages.Won,
                            ct);

                    if (propertyAlreadyWon)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot create a sales opportunity for Property {input.PropertyId} because it already has an active '{SalesOpportunityStages.Won}' sales opportunity."
                        });
                    }

                    var resolvedLead = leadInfo!.Value;
                    var resolvedProperty = propertyInfo!.Value;

                    // Agent inheritance priority: Lead.AssignedAgentUserId first, then Property.AssignedAgentUserId.
                    var inheritedAgentUserId =
                        TrimOrNull(resolvedLead.AssignedAgentUserId)
                        ?? TrimOrNull(resolvedProperty.AssignedAgentUserId);

                    if (inheritedAgentUserId is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new
                        {
                            message = "Validation failed.",
                            errors = new Dictionary<string, string>
                            {
                                ["AssignedAgentUserId"] =
                                    "Cannot create a sales opportunity because neither the Lead nor the Property has an assigned agent."
                            }
                        });
                    }

                    if (!string.Equals(inheritedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: inherited AssignedAgentUserId must match the authenticated Agent's user ID.");
                    }

                    var duplicateOpenExists = await db.SalesOpportunities
                        .AnyAsync(
                            so => so.LeadId == input.LeadId
                               && so.PropertyId == input.PropertyId
                               && so.IsActive
                               && SalesOpportunityStages.Open.Contains(so.Stage),
                            ct);

                    if (duplicateOpenExists)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"An active open sales opportunity already exists for Lead {input.LeadId} and Property {input.PropertyId}."
                        });
                    }

                    var opportunityCode = await recordCodeGenerator.GenerateNextCodeAsync(
                        db,
                        currentUser.CompanyId!.Value,
                        RecordCodePrefixes.SalesOpportunity,
                        ct);

                    var now = DateTime.UtcNow;
                    var opportunity = new SalesOpportunity
                    {
                        OpportunityCode = opportunityCode,
                        Title = input.Title,
                        LeadId = input.LeadId,
                        PropertyId = input.PropertyId,
                        AssignedAgentUserId = inheritedAgentUserId,
                        AssignedAt = now,
                        Stage = SalesOpportunityStages.Prospecting,
                        StageChangedAt = now,
                        EstimatedValue = input.EstimatedValue,
                        ExpectedCloseDate = input.ExpectedCloseDate,
                        Notes = input.Notes,
                        ClosedAmount = null,
                        ClosedAt = null,
                        LossReason = null,
                        OutcomeNotes = null,
                        CancellationReason = null,
                        CancelledAt = null,
                        IsActive = true,
                        CreatedAt = now,
                        UpdatedAt = null
                    };

                    db.SalesOpportunities.Add(opportunity);

                    try
                    {
                        await db.SaveChangesAsync(ct);
                    }
                    catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                    {
                        await transaction.RollbackAsync(ct);
                        db.ChangeTracker.Clear();

                        var sqlMessage = (ex.InnerException as SqlException)?.Message ?? string.Empty;
                        if (sqlMessage.Contains("UX_SalesOpportunities_Lead_Property_Open", StringComparison.OrdinalIgnoreCase))
                        {
                            return Results.Conflict(new
                            {
                                message = $"An active open sales opportunity already exists for Lead {input.LeadId} and Property {input.PropertyId}."
                            });
                        }

                        return Results.Conflict(new
                        {
                            message = $"A sales opportunity with OpportunityCode '{opportunity.OpportunityCode}' already exists."
                        });
                    }

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityCreated,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Created sales opportunity '{opportunity.OpportunityCode} — {opportunity.Title}'.",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["OpportunityCode"] = opportunity.OpportunityCode,
                                ["Title"] = opportunity.Title,
                                ["LeadId"] = opportunity.LeadId,
                                ["PropertyId"] = opportunity.PropertyId,
                                ["Stage"] = opportunity.Stage,
                                ["EstimatedValue"] = opportunity.EstimatedValue,
                                ["ExpectedCloseDate"] = opportunity.ExpectedCloseDate,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Created(
                        $"/companies/{companyId}/databases/{companyDatabaseId}/sales-opportunities/{opportunity.SalesOpportunityId}",
                        ToResponse(
                            opportunity,
                            resolvedLead.FirstName,
                            resolvedLead.MiddleName,
                            resolvedLead.LastName,
                            resolvedProperty.PropertyCode,
                            resolvedProperty.PropertyName));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List sales opportunities (Admin: read-only all; Agent: own opportunities only)
        opportunities.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? assignedAgentUserId,
            string? stage,
            int? leadId,
            int? propertyId,
            bool? isActive,
            bool? openOnly,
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

            var trimmedAgentId = TrimOrNull(assignedAgentUserId);
            if (trimmedAgentId is not null && trimmedAgentId.Length > 450)
            {
                filterErrors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
            }

            string? matchedStage = null;
            if (!string.IsNullOrWhiteSpace(stage))
            {
                matchedStage = MatchStage(stage);
                if (matchedStage is null)
                {
                    filterErrors["stage"] =
                        $"stage must be one of: {string.Join(", ", SalesOpportunityStages.All)}.";
                }
            }

            if (leadId.HasValue && leadId.Value <= 0)
            {
                filterErrors["leadId"] = "leadId must be a positive integer.";
            }

            if (propertyId.HasValue && propertyId.Value <= 0)
            {
                filterErrors["propertyId"] = "propertyId must be a positive integer.";
            }

            if (filterErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = filterErrors });
            }

            if (currentUser.IsAgent &&
                trimmedAgentId is not null &&
                !string.Equals(trimmedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: Agents can only view their own sales opportunities.");
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.SalesOpportunities.AsNoTracking().AsQueryable();

            // Defaults to active records unless explicitly requested otherwise.
            var effectiveIsActive = isActive ?? true;
            query = query.Where(so => so.IsActive == effectiveIsActive);

            if (currentUser.IsAgent)
            {
                query = query.Where(so => so.AssignedAgentUserId == currentUser.UserId);
            }
            else if (trimmedAgentId is not null)
            {
                query = query.Where(so => so.AssignedAgentUserId == trimmedAgentId);
            }

            if (matchedStage is not null)
            {
                query = query.Where(so => so.Stage == matchedStage);
            }

            if (leadId.HasValue)
            {
                query = query.Where(so => so.LeadId == leadId.Value);
            }

            if (propertyId.HasValue)
            {
                query = query.Where(so => so.PropertyId == propertyId.Value);
            }

            if (openOnly == true)
            {
                query = query.Where(so => SalesOpportunityStages.Open.Contains(so.Stage));
            }

            var projections = await query
                .OrderByDescending(so => so.StageChangedAt)
                .ThenBy(so => so.SalesOpportunityId)
                .Select(so => new SalesOpportunityProjection
                {
                    SalesOpportunityId = so.SalesOpportunityId,
                    OpportunityCode = so.OpportunityCode,
                    Title = so.Title,
                    LeadId = so.LeadId,
                    LeadFirstName = so.Lead.FirstName,
                    LeadMiddleName = so.Lead.MiddleName,
                    LeadLastName = so.Lead.LastName,
                    PropertyId = so.PropertyId,
                    PropertyCode = so.Property.PropertyCode,
                    PropertyName = so.Property.PropertyName,
                    AssignedAgentUserId = so.AssignedAgentUserId,
                    AssignedAt = so.AssignedAt,
                    Stage = so.Stage,
                    StageChangedAt = so.StageChangedAt,
                    EstimatedValue = so.EstimatedValue,
                    ExpectedCloseDate = so.ExpectedCloseDate,
                    Notes = so.Notes,
                    ClosedAmount = so.ClosedAmount,
                    ClosedAt = so.ClosedAt,
                    LossReason = so.LossReason,
                    OutcomeNotes = so.OutcomeNotes,
                    CancellationReason = so.CancellationReason,
                    CancelledAt = so.CancelledAt,
                    IsActive = so.IsActive,
                    CreatedAt = so.CreatedAt,
                    UpdatedAt = so.UpdatedAt
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(projections.Select(ToResponse));
        });

        // 3. Retrieve sales opportunity details by ID (Admin: read-only all; Agent: own opportunity only)
        opportunities.MapGet("/{opportunityId:int}", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var projection = await ProjectByIdAsync(db, opportunityId, cancellationToken);

            if (projection is null)
            {
                return Results.NotFound(new
                {
                    message = $"Sales opportunity with ID {opportunityId} does not exist."
                });
            }

            if (currentUser.IsAgent &&
                !string.Equals(projection.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only access sales opportunities assigned to you.");
            }

            return Results.Ok(ToResponse(projection));
        });

        // 4. Update editable sales opportunity fields (Agent only; own opportunity only; LeadId, PropertyId, AssignedAgentUserId, Stage, Outcome fields, CreatedAt are immutable)
        opportunities.MapPut("/{opportunityId:int}", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            UpdateSalesOpportunityRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateUpdateInput(
                request.Title,
                request.EstimatedValue,
                request.ExpectedCloseDate,
                request.Notes,
                request.DeserializationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    if (opportunity is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} does not exist."
                        });
                    }

                    if (!string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only update sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} is archived and cannot be edited."
                        });
                    }

                    if (!IsOpenStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} cannot be edited while in '{opportunity.Stage}' stage."
                        });
                    }

                    var oldValues = new Dictionary<string, object?>
                    {
                        ["OpportunityCode"] = opportunity.OpportunityCode,
                        ["Title"] = opportunity.Title,
                        ["EstimatedValue"] = opportunity.EstimatedValue,
                        ["ExpectedCloseDate"] = opportunity.ExpectedCloseDate,
                        ["Notes"] = opportunity.Notes,
                    };

                    // OpportunityCode is immutable once generated.
                    opportunity.Title = input!.Title;
                    opportunity.EstimatedValue = input.EstimatedValue;
                    opportunity.ExpectedCloseDate = input.ExpectedCloseDate;
                    opportunity.Notes = input.Notes;
                    opportunity.UpdatedAt = DateTime.UtcNow;

                    try
                    {
                        await db.SaveChangesAsync(ct);
                    }
                    catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                    {
                        await transaction.RollbackAsync(ct);
                        db.ChangeTracker.Clear();

                        return Results.Conflict(new
                        {
                            message = $"Unable to save changes to sales opportunity '{opportunity.OpportunityCode}' due to a database constraint conflict."
                        });
                    }

                    var newValues = new Dictionary<string, object?>
                    {
                        ["OpportunityCode"] = opportunity.OpportunityCode,
                        ["Title"] = opportunity.Title,
                        ["EstimatedValue"] = opportunity.EstimatedValue,
                        ["ExpectedCloseDate"] = opportunity.ExpectedCloseDate,
                        ["Notes"] = opportunity.Notes,
                    };

                    var updatedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityUpdated,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Updated sales opportunity '{opportunity.OpportunityCode} — {opportunity.Title}'.",
                            OldValues: oldValues,
                            NewValues: newValues),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(updatedProjection!));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Transition between open stages (Agent only; own opportunity only; Prospecting, Qualified, Viewing, Negotiation, OnHold)
        opportunities.MapPatch("/{opportunityId:int}/stage", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            ChangeSalesOpportunityStageRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var rawStage = TrimOrNull(request.Stage);
            if (rawStage is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Stage"] = "Stage is required."
                    }
                });
            }

            if (string.Equals(rawStage, SalesOpportunityStages.Cancelled, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Stage"] = $"Cannot transition to '{SalesOpportunityStages.Cancelled}' via the stage endpoint. Use the cancel endpoint so a CancellationReason is recorded."
                    }
                });
            }

            if (string.Equals(rawStage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Stage"] = $"Cannot transition directly to '{SalesOpportunityStages.Won}' via the stage endpoint. Accept a submitted offer to mark the opportunity as Won."
                    }
                });
            }

            if (string.Equals(rawStage, SalesOpportunityStages.Lost, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Stage"] = $"Cannot transition to '{SalesOpportunityStages.Lost}' via the stage endpoint. Use the lose endpoint so a LossReason is recorded."
                    }
                });
            }

            var matchedOpenStage = MatchOpenStage(rawStage);
            if (matchedOpenStage is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Stage"] = $"Stage must be one of the open stages: {string.Join(", ", SalesOpportunityStages.Open)}."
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    if (opportunity is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} does not exist."
                        });
                    }

                    if (!string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only change the stage of sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} is archived and its stage cannot be changed."
                        });
                    }

                    if (!IsOpenStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot change stage of sales opportunity {opportunityId} from terminal stage '{opportunity.Stage}'."
                        });
                    }

                    if (string.Equals(opportunity.Stage, matchedOpenStage, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity {opportunityId} is already in '{opportunity.Stage}' stage."
                        });
                    }

                    // Advancing into Viewing or Negotiation requires an active owned non-Closed/non-Lost Buyer Lead,
                    // an active Approved/Published Property, and no competing active Won opportunity on the same Property.
                    if (string.Equals(matchedOpenStage, SalesOpportunityStages.Viewing, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(matchedOpenStage, SalesOpportunityStages.Negotiation, StringComparison.OrdinalIgnoreCase))
                    {
                        var (_, leadError) = await ValidateEligibleBuyerLeadAsync(
                            db,
                            opportunity.LeadId,
                            currentUser.UserId!,
                            ct,
                            $"move sales opportunity {opportunityId} to '{matchedOpenStage}'");

                        if (leadError is not null)
                        {
                            await transaction.RollbackAsync(ct);
                            return leadError;
                        }

                        var (_, propertyError) = await ValidateEligiblePropertyAsync(
                            db, opportunity.PropertyId, ct);

                        if (propertyError is not null)
                        {
                            await transaction.RollbackAsync(ct);
                            return propertyError;
                        }

                        var propertyWonByAnother = await db.SalesOpportunities
                            .AsNoTracking()
                            .AnyAsync(
                                so => so.PropertyId == opportunity.PropertyId
                                   && so.SalesOpportunityId != opportunityId
                                   && so.IsActive
                                   && so.Stage == SalesOpportunityStages.Won,
                                ct);

                        if (propertyWonByAnother)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot move sales opportunity {opportunityId} to '{matchedOpenStage}' because Property {opportunity.PropertyId} already has an active '{SalesOpportunityStages.Won}' sales opportunity."
                            });
                        }
                    }

                    var now = DateTime.UtcNow;
                    string oldStage = opportunity.Stage;
                    opportunity.Stage = matchedOpenStage;
                    opportunity.StageChangedAt = now;
                    opportunity.UpdatedAt = now;

                    await db.SaveChangesAsync(ct);

                    var updatedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityStageChanged,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Changed stage of sales opportunity '{opportunity.OpportunityCode}' from '{oldStage}' to '{opportunity.Stage}'.",
                            OldValues: new Dictionary<string, object?> { ["Stage"] = oldStage },
                            NewValues: new Dictionary<string, object?> { ["Stage"] = opportunity.Stage }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(updatedProjection!));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Record a Lost deal outcome on an active Open sales opportunity (Agent only; own opportunity only)
        opportunities.MapPatch("/{opportunityId:int}/lose", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            LoseSalesOpportunityRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var validationErrors = new Dictionary<string, string>();
            var lossReason = TrimOrNull(request.LossReason);
            var outcomeNotes = TrimOrNull(request.OutcomeNotes);

            if (lossReason is null)
            {
                validationErrors["LossReason"] = "LossReason is required when marking a sales opportunity as Lost.";
            }
            else if (lossReason.Length > 500)
            {
                validationErrors["LossReason"] = "LossReason cannot exceed 500 characters.";
            }

            if (outcomeNotes is not null && outcomeNotes.Length > 1000)
            {
                validationErrors["OutcomeNotes"] = "OutcomeNotes cannot exceed 1000 characters.";
            }

            if (validationErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = validationErrors });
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    if (opportunity is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} does not exist."
                        });
                    }

                    if (!string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only mark sales opportunities assigned to you as Lost.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} is archived and cannot be marked as '{SalesOpportunityStages.Lost}'."
                        });
                    }

                    if (!IsOpenStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot mark sales opportunity {opportunityId} as '{SalesOpportunityStages.Lost}' from stage '{opportunity.Stage}'. Allowed source stages: {string.Join(", ", SalesOpportunityStages.Open)}."
                        });
                    }

                    var hasPendingSubmittedOffer = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && o.IsActive
                              && o.Status == OfferStatuses.Submitted,
                            ct);

                    if (hasPendingSubmittedOffer)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot mark sales opportunity {opportunityId} as '{SalesOpportunityStages.Lost}' while an active '{OfferStatuses.Submitted}' offer is still pending decision. Reject, withdraw, or expire the submitted offer first."
                        });
                    }

                    var now = DateTime.UtcNow;

                    // Automatically withdraw remaining active Draft offers on this opportunity.
                    var draftOffers = await db.Offers
                        .Where(o => o.SalesOpportunityId == opportunityId
                                 && o.IsActive
                                 && o.Status == OfferStatuses.Draft)
                        .ToListAsync(ct);

                    foreach (var draft in draftOffers)
                    {
                        draft.Status = OfferStatuses.Withdrawn;
                        draft.WithdrawnAt = now;
                        draft.WithdrawalReason = "Opportunity marked as Lost";
                        draft.UpdatedAt = now;
                    }

                    string oldStage = opportunity.Stage;
                    opportunity.Stage = SalesOpportunityStages.Lost;
                    opportunity.StageChangedAt = now;
                    opportunity.ClosedAt = now;
                    opportunity.ClosedAmount = null;
                    opportunity.LossReason = lossReason;
                    opportunity.OutcomeNotes = outcomeNotes;
                    opportunity.UpdatedAt = now;

                    await db.SaveChangesAsync(ct);

                    var updatedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityMarkedLost,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Marked sales opportunity '{opportunity.OpportunityCode}' as Lost.",
                            OldValues: new Dictionary<string, object?> { ["Stage"] = oldStage },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Stage"] = opportunity.Stage,
                                ["LossReason"] = opportunity.LossReason,
                                ["OutcomeNotes"] = opportunity.OutcomeNotes,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(updatedProjection!));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 7. Cancel an open sales opportunity (Agent only; own opportunity only; blocked once any active non-Draft offer exists)
        opportunities.MapPatch("/{opportunityId:int}/cancel", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            CancelSalesOpportunityRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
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
                        ["CancellationReason"] = "CancellationReason is required when cancelling a sales opportunity."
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    if (opportunity is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} does not exist."
                        });
                    }

                    if (!string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only cancel sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} is archived and cannot be cancelled."
                        });
                    }

                    if (!IsOpenStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot cancel sales opportunity {opportunityId} from stage '{opportunity.Stage}'. Allowed source stages: {string.Join(", ", SalesOpportunityStages.Open)}."
                        });
                    }

                    var hasSubmittedOrActiveNonDraftOffer = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && ((o.IsActive && o.Status != OfferStatuses.Draft) || o.SubmittedAt != null),
                            ct);

                    if (hasSubmittedOrActiveNonDraftOffer)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot cancel sales opportunity {opportunityId} because it has a formally submitted or non-Draft offer in its history. Close the opportunity through '{SalesOpportunityStages.Won}' or '{SalesOpportunityStages.Lost}' instead of '{SalesOpportunityStages.Cancelled}'."
                        });
                    }

                    var now = DateTime.UtcNow;

                    // Withdraw any unsubmitted Draft offers when cancelling the opportunity.
                    var draftOffers = await db.Offers
                        .Where(o => o.SalesOpportunityId == opportunityId
                                 && o.IsActive
                                 && o.Status == OfferStatuses.Draft)
                        .ToListAsync(ct);

                    foreach (var draft in draftOffers)
                    {
                        draft.Status = OfferStatuses.Withdrawn;
                        draft.WithdrawnAt = now;
                        draft.WithdrawalReason = "Opportunity cancelled";
                        draft.UpdatedAt = now;
                    }

                    string oldStage = opportunity.Stage;
                    opportunity.Stage = SalesOpportunityStages.Cancelled;
                    opportunity.CancellationReason = cancellationReason;
                    opportunity.CancelledAt = now;
                    opportunity.StageChangedAt = now;
                    opportunity.UpdatedAt = now;

                    await db.SaveChangesAsync(ct);

                    var updatedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityCancelled,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Cancelled sales opportunity '{opportunity.OpportunityCode}'.",
                            OldValues: new Dictionary<string, object?> { ["Stage"] = oldStage },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Stage"] = opportunity.Stage,
                                ["CancellationReason"] = opportunity.CancellationReason,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(updatedProjection!));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 8. Soft-archive a sales opportunity (Agent only; own opportunity only; Serializable transaction; blocked for Won opportunities or Accepted/Submitted offers)
        opportunities.MapPatch("/{opportunityId:int}/archive", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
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

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    if (opportunity is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} does not exist."
                        });
                    }

                    if (!string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                    {
                        await transaction.RollbackAsync(ct);
                        return Forbidden("Forbidden: you can only archive sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        var alreadyArchivedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                        await transaction.RollbackAsync(ct);
                        return Results.Ok(ToResponse(alreadyArchivedProjection!));
                    }

                    if (string.Equals(opportunity.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} has stage '{SalesOpportunityStages.Won}' and cannot be archived."
                        });
                    }

                    var hasAcceptedOffer = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && o.Status == OfferStatuses.Accepted,
                            ct);

                    if (hasAcceptedOffer)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} has an '{OfferStatuses.Accepted}' offer and cannot be archived."
                        });
                    }

                    var hasPendingSubmittedOffer = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && o.IsActive
                              && o.Status == OfferStatuses.Submitted,
                            ct);

                    if (hasPendingSubmittedOffer)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity with ID {opportunityId} has an active '{OfferStatuses.Submitted}' offer and cannot be archived until that offer is resolved."
                        });
                    }

                    var now = DateTime.UtcNow;

                    // Automatically withdraw any active Draft offers within the same transaction.
                    var draftOffers = await db.Offers
                        .Where(o => o.SalesOpportunityId == opportunityId
                                 && o.IsActive
                                 && o.Status == OfferStatuses.Draft)
                        .ToListAsync(ct);

                    foreach (var draft in draftOffers)
                    {
                        draft.Status = OfferStatuses.Withdrawn;
                        draft.WithdrawnAt = now;
                        draft.WithdrawalReason = "Parent opportunity archived";
                        draft.UpdatedAt = now;
                    }

                    opportunity.IsActive = false;
                    opportunity.UpdatedAt = now;

                    await db.SaveChangesAsync(ct);

                    var archivedProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityArchived,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Archived sales opportunity '{opportunity.OpportunityCode}'.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = true },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = false }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(archivedProjection!));
                },
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 9. Restore an archived sales opportunity (Admin: any eligible opportunity; Agent: own eligible opportunities only; enforces parent/index/lifecycle guards)
        opportunities.MapPatch("/{opportunityId:int}/restore", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            var userError = await ArchiveRestoreRules.ValidateActingUserEligibilityAsync(
                masterDb, companyId, currentUser, cancellationToken);
            if (userError is not null)
            {
                return userError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    Lead? parentLead = null;
                    Property? parentProperty = null;
                    bool hasCompetingOpen = false;
                    bool hasCompetingWon = false;
                    bool hasAcceptedOffer = false;

                    if (opportunity is not null)
                    {
                        parentLead = await db.Leads
                            .AsNoTracking()
                            .FirstOrDefaultAsync(l => l.LeadId == opportunity.LeadId, ct);

                        parentProperty = await db.Properties
                            .AsNoTracking()
                            .FirstOrDefaultAsync(p => p.PropertyId == opportunity.PropertyId, ct);

                        hasCompetingOpen = await db.SalesOpportunities
                            .AsNoTracking()
                            .AnyAsync(
                                so => so.SalesOpportunityId != opportunityId
                                   && so.LeadId == opportunity.LeadId
                                   && so.PropertyId == opportunity.PropertyId
                                   && so.IsActive
                                   && SalesOpportunityStages.Open.Contains(so.Stage),
                                ct);

                        hasCompetingWon = await db.SalesOpportunities
                            .AsNoTracking()
                            .AnyAsync(
                                so => so.SalesOpportunityId != opportunityId
                                   && so.PropertyId == opportunity.PropertyId
                                   && so.IsActive
                                   && so.Stage == SalesOpportunityStages.Won,
                                ct);

                        hasAcceptedOffer = await db.Offers
                            .AsNoTracking()
                            .AnyAsync(
                                o => o.SalesOpportunityId == opportunityId
                                  && o.IsActive
                                  && o.Status == OfferStatuses.Accepted,
                                ct);
                    }

                    var decision = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
                        currentUser,
                        companyId,
                        new ArchiveRestoreRules.SalesOpportunityRestoreContext
                        {
                            Opportunity = opportunity,
                            ParentLead = parentLead,
                            ParentProperty = parentProperty,
                            HasCompetingActiveOpenForLeadAndProperty = hasCompetingOpen,
                            HasCompetingActiveWonForProperty = hasCompetingWon,
                            HasActiveAcceptedOfferForOpportunity = hasAcceptedOffer
                        });

                    if (!decision.IsAllowed)
                    {
                        await transaction.RollbackAsync(ct);
                        return ArchiveRestoreRules.ToHttpResult(decision);
                    }

                    ArchiveRestoreRules.ApplyRestore(opportunity!, DateTime.UtcNow);
                    await db.SaveChangesAsync(ct);

                    var restoredProjection = await ProjectByIdAsync(db, opportunityId, ct);
                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.SalesOpportunityRestored,
                            AuditEntityTypes.SalesOpportunity,
                            opportunity!.SalesOpportunityId.ToString(),
                            $"{opportunity.OpportunityCode} — {opportunity.Title}",
                            $"Restored archived sales opportunity '{opportunity.OpportunityCode}'.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = false },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = true }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    await transaction.CommitAsync(ct);

                    return Results.Ok(ToResponse(restoredProjection!));
                },
                cancellationToken);
        });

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
            return Forbidden("Forbidden: only Agents can create, update, or transition sales opportunities.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult> ExecuteSerializableAsync(
        TenantCRMdbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSerializableRetries; attempt++)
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
                        message = "Concurrency conflict: another concurrent update modified the sales opportunity or its offers. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the sales opportunity was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                var sqlMessage = (ex.InnerException as SqlException)?.Message ?? string.Empty;
                if (sqlMessage.Contains("UX_SalesOpportunities_Lead_Property_Open", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        message = "An active open sales opportunity already exists for this Lead and Property."
                    });
                }

                if (sqlMessage.Contains("UX_SalesOpportunities_Property_Won", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        message = "This Property already has an active Won sales opportunity."
                    });
                }

                return Results.Conflict(new
                {
                    message = "Unable to save the sales opportunity update due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the sales opportunity update due to concurrent modifications."
        });
    }

    private static bool IsTransientSerializationDeadlock(Exception ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

    private static async Task<SalesOpportunityProjection?> ProjectByIdAsync(
        TenantCRMdbContext db,
        int opportunityId,
        CancellationToken cancellationToken)
    {
        return await db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.SalesOpportunityId == opportunityId)
            .Select(so => new SalesOpportunityProjection
            {
                SalesOpportunityId = so.SalesOpportunityId,
                OpportunityCode = so.OpportunityCode,
                Title = so.Title,
                LeadId = so.LeadId,
                LeadFirstName = so.Lead.FirstName,
                LeadMiddleName = so.Lead.MiddleName,
                LeadLastName = so.Lead.LastName,
                PropertyId = so.PropertyId,
                PropertyCode = so.Property.PropertyCode,
                PropertyName = so.Property.PropertyName,
                AssignedAgentUserId = so.AssignedAgentUserId,
                AssignedAt = so.AssignedAt,
                Stage = so.Stage,
                StageChangedAt = so.StageChangedAt,
                EstimatedValue = so.EstimatedValue,
                ExpectedCloseDate = so.ExpectedCloseDate,
                Notes = so.Notes,
                ClosedAmount = so.ClosedAmount,
                ClosedAt = so.ClosedAt,
                LossReason = so.LossReason,
                OutcomeNotes = so.OutcomeNotes,
                CancellationReason = so.CancellationReason,
                CancelledAt = so.CancelledAt,
                IsActive = so.IsActive,
                CreatedAt = so.CreatedAt,
                UpdatedAt = so.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Only active Buyer leads assigned to the authenticated Agent that are not Closed or Lost are eligible.
    private static async Task<((string FirstName, string? MiddleName, string LastName, string? AssignedAgentUserId)? LeadInfo, IResult? Error)> ValidateEligibleBuyerLeadAsync(
        TenantCRMdbContext db,
        int leadId,
        string requiredAgentUserId,
        CancellationToken cancellationToken,
        string actionDescription = "create a sales opportunity")
    {
        var lead = await db.Leads
            .AsNoTracking()
            .Where(l => l.LeadId == leadId && l.IsActive)
            .Select(l => new
            {
                l.LeadId,
                l.LeadType,
                l.Status,
                l.FirstName,
                l.MiddleName,
                l.LastName,
                l.AssignedAgentUserId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (lead is null)
        {
            return (null, Results.NotFound(new
            {
                message = $"Active Lead with ID {leadId} does not exist."
            }));
        }

        if (!string.Equals(lead.AssignedAgentUserId, requiredAgentUserId, StringComparison.Ordinal))
        {
            return (null, Forbidden($"Forbidden: you can only {actionDescription} for Buyer leads assigned to you."));
        }

        if (!string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return (null, Results.BadRequest(new
            {
                message = $"Sales opportunities require a Buyer lead. Lead {leadId} has LeadType '{lead.LeadType}'."
            }));
        }

        if (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase))
        {
            return (null, Results.Conflict(new
            {
                message = $"Cannot {actionDescription} for Lead {leadId} because its status is '{lead.Status}'."
            }));
        }

        return ((lead.FirstName, lead.MiddleName, lead.LastName, lead.AssignedAgentUserId), null);
    }

    // Only active properties with ListingStatus Approved or Published are visible/eligible for Agents.
    // Returns uniform 404 NotFound for missing, inactive, unpublished, or unapproved properties so hidden records are not exposed.
    private static async Task<((string PropertyCode, string PropertyName, string? AssignedAgentUserId)? PropertyInfo, IResult? Error)> ValidateEligiblePropertyAsync(
        TenantCRMdbContext db,
        int propertyId,
        CancellationToken cancellationToken)
    {
        var property = await db.Properties
            .AsNoTracking()
            .Where(p => p.PropertyId == propertyId
                     && p.IsActive
                     && (p.ListingStatus == PropertyListingStatuses.Approved ||
                         p.ListingStatus == PropertyListingStatuses.Published))
            .Select(p => new
            {
                p.PropertyId,
                p.PropertyCode,
                p.PropertyName,
                p.AssignedAgentUserId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (property is null)
        {
            return (null, Results.NotFound(new
            {
                message = $"Property with ID {propertyId} does not exist."
            }));
        }

        return ((property.PropertyCode, property.PropertyName, property.AssignedAgentUserId), null);
    }

    // Verifies that the resolved MasterCRM user exists, belongs to companyId,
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
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for sales opportunity assignment."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for sales opportunity assignment."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for sales opportunity assignment."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for sales opportunity assignment."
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

    private static (ValidatedCreateOpportunityInput? Input, Dictionary<string, string> Errors) ValidateCreateInput(
        string? rawTitle,
        int? rawLeadId,
        int? rawPropertyId,
        decimal? rawEstimatedValue,
        DateOnly? rawExpectedCloseDate,
        string? rawNotes,
        Dictionary<string, string>? deserializationErrors)
    {
        var errors = new Dictionary<string, string>();

        ValidateEditableFields(
            rawTitle,
            rawEstimatedValue,
            rawNotes,
            deserializationErrors,
            errors,
            out var title,
            out var notes);

        if (!rawLeadId.HasValue)
        {
            errors["LeadId"] = "LeadId is required.";
        }
        else if (rawLeadId.Value <= 0)
        {
            errors["LeadId"] = "LeadId must be a positive integer.";
        }

        if (!rawPropertyId.HasValue)
        {
            errors["PropertyId"] = "PropertyId is required.";
        }
        else if (rawPropertyId.Value <= 0)
        {
            errors["PropertyId"] = "PropertyId must be a positive integer.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedCreateOpportunityInput
        {
            Title = title,
            LeadId = rawLeadId!.Value,
            PropertyId = rawPropertyId!.Value,
            EstimatedValue = rawEstimatedValue,
            ExpectedCloseDate = rawExpectedCloseDate,
            Notes = notes
        }, errors);
    }

    private static (ValidatedUpdateOpportunityInput? Input, Dictionary<string, string> Errors) ValidateUpdateInput(
        string? rawTitle,
        decimal? rawEstimatedValue,
        DateOnly? rawExpectedCloseDate,
        string? rawNotes,
        Dictionary<string, string>? deserializationErrors)
    {
        var errors = new Dictionary<string, string>();

        ValidateEditableFields(
            rawTitle,
            rawEstimatedValue,
            rawNotes,
            deserializationErrors,
            errors,
            out var title,
            out var notes);

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedUpdateOpportunityInput
        {
            Title = title,
            EstimatedValue = rawEstimatedValue,
            ExpectedCloseDate = rawExpectedCloseDate,
            Notes = notes
        }, errors);
    }

    private static void ValidateEditableFields(
        string? rawTitle,
        decimal? rawEstimatedValue,
        string? rawNotes,
        Dictionary<string, string>? deserializationErrors,
        Dictionary<string, string> errors,
        out string title,
        out string? notes)
    {
        title = rawTitle?.Trim() ?? string.Empty;
        notes = TrimOrNull(rawNotes);

        if (title.Length == 0)
        {
            errors["Title"] = "Title is required.";
        }
        else if (title.Length > 200)
        {
            errors["Title"] = "Title cannot exceed 200 characters.";
        }

        if (rawEstimatedValue.HasValue)
        {
            if (rawEstimatedValue.Value <= 0)
            {
                errors["EstimatedValue"] = "EstimatedValue must be greater than zero.";
            }
            else if (rawEstimatedValue.Value >= 10_000_000_000_000_000m)
            {
                errors["EstimatedValue"] = "EstimatedValue is too large.";
            }
            else if (decimal.Round(rawEstimatedValue.Value, 2) != rawEstimatedValue.Value)
            {
                errors["EstimatedValue"] = "EstimatedValue cannot have more than 2 decimal places.";
            }
        }

        if (deserializationErrors is not null &&
            deserializationErrors.TryGetValue(nameof(CreateSalesOpportunityRequest.ExpectedCloseDate), out var dateError))
        {
            errors["ExpectedCloseDate"] = dateError;
        }

        if (notes is not null && notes.Length > 1000)
        {
            errors["Notes"] = "Notes cannot exceed 1000 characters.";
        }
    }

    private static bool IsOpenStage(string? stage) =>
        SalesOpportunityStages.Open.Any(s => string.Equals(s, stage, StringComparison.OrdinalIgnoreCase));

    private static string? MatchStage(string? rawStage)
    {
        var trimmed = rawStage?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return SalesOpportunityStages.All.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? MatchOpenStage(string? rawStage)
    {
        var trimmed = rawStage?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return SalesOpportunityStages.Open.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool IsDuplicateKeyError(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    // SQL Server datetime2 columns materialize with DateTimeKind.Unspecified when read back by EF Core;
    // tagging stored UTC values with DateTimeKind.Utc ensures API JSON responses always serialize with 'Z'.
    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;

    private static SalesOpportunityResponse ToResponse(SalesOpportunityProjection p) => new()
    {
        SalesOpportunityId = p.SalesOpportunityId,
        OpportunityCode = p.OpportunityCode,
        Title = p.Title,
        LeadId = p.LeadId,
        LeadName = RealEstate.domain.PersonNameFormatter.FormatFullName(p.LeadFirstName, p.LeadMiddleName, p.LeadLastName),
        PropertyId = p.PropertyId,
        PropertyCode = p.PropertyCode,
        PropertyName = p.PropertyName,
        AssignedAgentUserId = p.AssignedAgentUserId,
        AssignedAt = SpecifyUtc(p.AssignedAt),
        Stage = p.Stage,
        StageChangedAt = SpecifyUtc(p.StageChangedAt),
        EstimatedValue = p.EstimatedValue,
        ExpectedCloseDate = p.ExpectedCloseDate,
        Notes = p.Notes,
        ClosedAmount = p.ClosedAmount,
        ClosedAt = SpecifyUtc(p.ClosedAt),
        LossReason = p.LossReason,
        OutcomeNotes = p.OutcomeNotes,
        CancellationReason = p.CancellationReason,
        CancelledAt = SpecifyUtc(p.CancelledAt),
        IsActive = p.IsActive,
        CreatedAt = SpecifyUtc(p.CreatedAt),
        UpdatedAt = SpecifyUtc(p.UpdatedAt)
    };

    private static SalesOpportunityResponse ToResponse(
        SalesOpportunity opportunity,
        string leadFirstName,
        string? leadMiddleName,
        string leadLastName,
        string propertyCode,
        string propertyName) => new()
    {
        SalesOpportunityId = opportunity.SalesOpportunityId,
        OpportunityCode = opportunity.OpportunityCode,
        Title = opportunity.Title,
        LeadId = opportunity.LeadId,
        LeadName = RealEstate.domain.PersonNameFormatter.FormatFullName(leadFirstName, leadMiddleName, leadLastName),
        PropertyId = opportunity.PropertyId,
        PropertyCode = propertyCode,
        PropertyName = propertyName,
        AssignedAgentUserId = opportunity.AssignedAgentUserId,
        AssignedAt = SpecifyUtc(opportunity.AssignedAt),
        Stage = opportunity.Stage,
        StageChangedAt = SpecifyUtc(opportunity.StageChangedAt),
        EstimatedValue = opportunity.EstimatedValue,
        ExpectedCloseDate = opportunity.ExpectedCloseDate,
        Notes = opportunity.Notes,
        ClosedAmount = opportunity.ClosedAmount,
        ClosedAt = SpecifyUtc(opportunity.ClosedAt),
        LossReason = opportunity.LossReason,
        OutcomeNotes = opportunity.OutcomeNotes,
        CancellationReason = opportunity.CancellationReason,
        CancelledAt = SpecifyUtc(opportunity.CancelledAt),
        IsActive = opportunity.IsActive,
        CreatedAt = SpecifyUtc(opportunity.CreatedAt),
        UpdatedAt = SpecifyUtc(opportunity.UpdatedAt)
    };
}

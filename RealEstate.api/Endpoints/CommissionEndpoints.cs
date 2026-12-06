using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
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

public static class CommissionEndpoints
{
    private const int MaxSerializableRetries = 5;
    private const int SqlDeadlockErrorNumber = 1205;
    private const int SqlLockTimeoutErrorNumber = 1222;
    private const int MaxSearchLength = 200;

    private static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();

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
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            DeserializationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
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

    private sealed record ResolvedActorInfo(string FullName, string? Email, string? Role);

    private sealed class CommissionProjection
    {
        public required AgentCommission Commission { get; init; }
        public required SalesOpportunity Opportunity { get; init; }
        public required Lead Lead { get; init; }
        public Customer? Customer { get; init; }
        public required Property Property { get; init; }
        public required Offer Offer { get; init; }
    }

    private sealed class StrictPayoutDateConverter : JsonConverter<DateOnly?>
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
            var errors = ActiveDeserializationErrors.Value;
            if (errors is not null)
            {
                errors[nameof(MarkCommissionPaidRequest.PayoutDate)] = message;
            }
        }
    }

    public static IEndpointRouteBuilder MapCommissionEndpoints(this IEndpointRouteBuilder app)
    {
        var tenant = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. List commission rules (Admin: all rules + reference counts; Agent: active rule only, 403 if isActive=false)
        tenant.MapGet("/commission-rules", async (
            int companyId,
            int companyDatabaseId,
            bool? isActive,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.EvaluateRuleListAccess(currentUser, companyId, isActive);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var query = tenantDb.CommissionRules.AsNoTracking();

            if (currentUser.IsAgent)
            {
                query = query.Where(r => r.IsActive);
            }
            else if (isActive.HasValue)
            {
                query = query.Where(r => r.IsActive == isActive.Value);
            }

            var rules = await query
                .OrderByDescending(r => r.IsActive)
                .ThenByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.CommissionRuleId)
                .ToListAsync(cancellationToken);

            Dictionary<int, int>? refCounts = null;
            if (currentUser.IsAdmin && rules.Count > 0)
            {
                var ruleIds = rules.Select(r => r.CommissionRuleId).ToList();
                refCounts = await tenantDb.AgentCommissions
                    .AsNoTracking()
                    .Where(c => ruleIds.Contains(c.CommissionRuleId))
                    .GroupBy(c => c.CommissionRuleId)
                    .Select(g => new { RuleId = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.RuleId, x => x.Count, cancellationToken);
            }

            var items = rules
                .Select(r => currentUser.IsAdmin
                    ? ToAdminRuleResponse(r, refCounts?.GetValueOrDefault(r.CommissionRuleId) ?? 0)
                    : ToAgentActiveRuleResponse(r))
                .ToList();

            return Results.Ok(items);
        });

        // 2. Get currently active company-wide commission rule (Admin & Agent)
        tenant.MapGet("/commission-rules/active", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var activeRule = await tenantDb.CommissionRules
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.IsActive, cancellationToken);

            return Results.Ok(new ActiveCommissionRuleResponse
            {
                HasActiveRule = activeRule is not null,
                ActiveRule = activeRule is not null ? ToAgentActiveRuleResponse(activeRule) : null
            });
        });

        // 3. Get rule details by ID (Admin only)
        tenant.MapGet("/commission-rules/{ruleId:int}", async (
            int companyId,
            int companyDatabaseId,
            int ruleId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || ruleId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and ruleId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var rule = await tenantDb.CommissionRules
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.CommissionRuleId == ruleId, cancellationToken);

            if (rule is null)
            {
                return Results.NotFound(new { message = "Commission rule does not exist." });
            }

            var refCount = await tenantDb.AgentCommissions
                .AsNoTracking()
                .CountAsync(c => c.CommissionRuleId == ruleId, cancellationToken);

            return Results.Ok(ToAdminRuleResponse(rule, refCount));
        });

        // 4. Create percentage commission rule (Admin only; Serializable; atomically deactivates prior active rule when activateImmediately=true)
        tenant.MapPost("/commission-rules", async (
            int companyId,
            int companyDatabaseId,
            CreateCommissionRuleRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (input, validationErrors) = CommissionWorkflowRules.ValidateCreateRuleInput(
                request.Name, request.RatePercent, request.Description, request.ActivateImmediately);

            if (validationErrors.Count > 0 || input is null)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = validationErrors });
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            return await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var now = DateTime.UtcNow;
                var ruleCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    tenantDb,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.CommissionRule,
                    ct);

                if (input.ActivateImmediately)
                {
                    var currentActives = await tenantDb.CommissionRules
                        .Where(r => r.IsActive)
                        .ToListAsync(ct);

                    if (currentActives.Count > 0)
                    {
                        foreach (var prior in currentActives)
                        {
                            prior.IsActive = false;
                            prior.UpdatedByUserId = currentUser.UserId!;
                            prior.UpdatedAt = now;
                        }

                        // Persist deactivation before inserting the new active row inside the same Serializable transaction
                        // so SQL Server UX_CommissionRules_SingleActive is never momentarily violated.
                        await tenantDb.SaveChangesAsync(ct);
                    }
                }

                var rule = new CommissionRule
                {
                    RuleCode = ruleCode,
                    Name = input.Name,
                    Description = input.Description,
                    CalculationType = CommissionCalculationTypes.Percentage,
                    RatePercent = input.RatePercent!.Value,
                    IsActive = input.ActivateImmediately,
                    CreatedByUserId = currentUser.UserId!,
                    CreatedAt = now
                };

                tenantDb.CommissionRules.Add(rule);

                try
                {
                    await tenantDb.SaveChangesAsync(ct);
                    await auditRecorder.AddAsync(
                        tenantDb,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.CommissionRuleCreated,
                            AuditEntityTypes.CommissionRule,
                            rule.CommissionRuleId.ToString(),
                            $"{rule.RuleCode} — {rule.Name}",
                            $"Created commission rule '{rule.RuleCode} — {rule.Name}' ({rule.RatePercent:0.##}%).",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["RuleCode"] = rule.RuleCode,
                                ["Name"] = rule.Name,
                                ["Description"] = rule.Description,
                                ["RatePercent"] = rule.RatePercent,
                                ["IsActive"] = rule.IsActive,
                            }),
                        ct);
                    await tenantDb.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                {
                    await SafeRollbackAsync(transaction);
                    return MapUniqueConflictResult(ex);
                }

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/commission-rules/{rule.CommissionRuleId}",
                    ToAdminRuleResponse(rule, 0));
            }, cancellationToken);
        });

        // 5. Update commission rule (Admin only; RatePercent immutable once referenced by any AgentCommission)
        tenant.MapPut("/commission-rules/{ruleId:int}", async (
            int companyId,
            int companyDatabaseId,
            int ruleId,
            UpdateCommissionRuleRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || ruleId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and ruleId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (input, validationErrors) = CommissionWorkflowRules.ValidateUpdateRuleInput(
                request.Name, request.RatePercent, request.Description);

            if (validationErrors.Count > 0 || input is null)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = validationErrors });
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            return await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var rule = await tenantDb.CommissionRules
                    .FirstOrDefaultAsync(r => r.CommissionRuleId == ruleId, ct);

                var refCount = rule is null
                    ? 0
                    : await tenantDb.AgentCommissions
                        .AsNoTracking()
                        .CountAsync(c => c.CommissionRuleId == ruleId, ct);

                var updateDecision = CommissionWorkflowRules.EvaluateRuleUpdate(
                    rule,
                    isReferencedByCommissions: refCount > 0,
                    input.RatePercent);

                if (!updateDecision.IsAllowed)
                {
                    await SafeRollbackAsync(transaction);
                    return CommissionWorkflowRules.ToHttpResult(updateDecision);
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["Name"] = rule!.Name,
                    ["Description"] = rule.Description,
                    ["RatePercent"] = rule.RatePercent,
                };

                rule.Name = input.Name;
                rule.Description = input.Description;
                if (refCount == 0 && input.RatePercent.HasValue)
                {
                    rule.RatePercent = input.RatePercent.Value;
                }

                rule.UpdatedByUserId = currentUser.UserId!;
                rule.UpdatedAt = DateTime.UtcNow;

                await auditRecorder.AddAsync(
                    tenantDb,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CommissionRuleUpdated,
                        AuditEntityTypes.CommissionRule,
                        rule.CommissionRuleId.ToString(),
                        $"{rule.RuleCode} — {rule.Name}",
                        $"Updated commission rule '{rule.RuleCode} — {rule.Name}'.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["Name"] = rule.Name,
                            ["Description"] = rule.Description,
                            ["RatePercent"] = rule.RatePercent,
                        }),
                    ct);

                await tenantDb.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToAdminRuleResponse(rule, refCount));
            }, cancellationToken);
        });

        // 6. Activate / deactivate a commission rule atomically (Admin only; Serializable)
        tenant.MapPatch("/commission-rules/{ruleId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            int ruleId,
            SetCommissionRuleStatusRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || ruleId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and ruleId must be positive integers." });
            }

            if (request is null || !request.IsActive.HasValue)
            {
                return Results.BadRequest(new { message = "IsActive is required." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            return await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var rule = await tenantDb.CommissionRules
                    .FirstOrDefaultAsync(r => r.CommissionRuleId == ruleId, ct);

                if (rule is null)
                {
                    await SafeRollbackAsync(transaction);
                    return Results.NotFound(new { message = "Commission rule does not exist." });
                }

                var now = DateTime.UtcNow;
                bool targetActive = request.IsActive.Value;

                if (targetActive && !rule.IsActive)
                {
                    var activeOthers = await tenantDb.CommissionRules
                        .Where(r => r.IsActive && r.CommissionRuleId != ruleId)
                        .ToListAsync(ct);

                    if (activeOthers.Count > 0)
                    {
                        foreach (var other in activeOthers)
                        {
                            other.IsActive = false;
                            other.UpdatedByUserId = currentUser.UserId!;
                            other.UpdatedAt = now;
                        }

                        await tenantDb.SaveChangesAsync(ct);
                    }
                }

                if (rule.IsActive != targetActive)
                {
                    bool oldActive = rule.IsActive;
                    rule.IsActive = targetActive;
                    rule.UpdatedByUserId = currentUser.UserId!;
                    rule.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        tenantDb,
                        currentUser,
                        new AuditLogEntry(
                            targetActive ? AuditActions.CommissionRuleActivated : AuditActions.CommissionRuleDeactivated,
                            AuditEntityTypes.CommissionRule,
                            rule.CommissionRuleId.ToString(),
                            $"{rule.RuleCode} — {rule.Name}",
                            $"{(targetActive ? "Activated" : "Deactivated")} commission rule '{rule.RuleCode} — {rule.Name}'.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = oldActive },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = targetActive }),
                        ct);

                    try
                    {
                        await tenantDb.SaveChangesAsync(ct);
                    }
                    catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                    {
                        await SafeRollbackAsync(transaction);
                        return MapUniqueConflictResult(ex);
                    }
                }

                var refCount = await tenantDb.AgentCommissions
                    .AsNoTracking()
                    .CountAsync(c => c.CommissionRuleId == ruleId, ct);

                await transaction.CommitAsync(ct);
                return Results.Ok(ToAdminRuleResponse(rule, refCount));
            }, cancellationToken);
        });

        // 7. List eligible Won opportunities (Buyer & Seller) without an active commission (Admin only)
        tenant.MapGet("/commissions/eligible-deals", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var activeRule = await tenantDb.CommissionRules
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.IsActive, cancellationToken);

            var activeOppIdsWithCommission = tenantDb.AgentCommissions
                .AsNoTracking()
                .Where(c => c.Status != AgentCommissionStatuses.Cancelled)
                .Select(c => c.SalesOpportunityId);

            var deals = await tenantDb.SalesOpportunities
                .AsNoTracking()
                .Where(so => so.IsActive &&
                             so.Stage == SalesOpportunityStages.Won &&
                             so.ClosedAt != null &&
                             so.ClosedAmount != null &&
                             !activeOppIdsWithCommission.Contains(so.SalesOpportunityId))
                .Select(so => new
                {
                    so.SalesOpportunityId,
                    so.OpportunityCode,
                    so.Title,
                    so.LeadId,
                    LeadCode = so.Lead.LeadCode,
                    LeadType = so.Lead.LeadType,
                    LeadFirstName = so.Lead.FirstName,
                    LeadMiddleName = so.Lead.MiddleName,
                    LeadLastName = so.Lead.LastName,
                    CustomerId = so.Lead.Customer != null ? (int?)so.Lead.Customer.CustomerId : null,
                    CustomerCode = so.Lead.Customer != null ? so.Lead.Customer.CustomerCode : null,
                    so.PropertyId,
                    PropertyCode = so.Property.PropertyCode,
                    PropertyName = so.Property.PropertyName,
                    PropertyType = so.Property.PropertyType,
                    so.ClosedAt,
                    so.ClosedAmount,
                    so.AssignedAgentUserId,
                    AcceptedOffer = so.Offers
                        .Where(o => o.IsActive && o.Status == OfferStatuses.Accepted)
                        .Select(o => new { o.OfferId, o.OfferAmount })
                        .FirstOrDefault(),
                    CompletedPaymentsTotal = so.Payments
                        .Where(p => p.Status == CustomerPaymentStatuses.Completed)
                        .Sum(p => (decimal?)p.Amount) ?? 0m
                })
                .Where(x => x.AcceptedOffer != null && x.ClosedAmount == x.AcceptedOffer.OfferAmount)
                .OrderByDescending(x => x.ClosedAt)
                .ThenByDescending(x => x.SalesOpportunityId)
                .ToListAsync(cancellationToken);

            var agentIds = deals
                .Select(d => d.AssignedAgentUserId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var agentStatusMap = await ResolveAgentEligibilityLookupAsync(masterDb, companyId, agentIds, cancellationToken);

            var items = deals.Select(d =>
            {
                var offerAmount = d.AcceptedOffer!.OfferAmount;
                var paymentCtx = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
                    d.LeadType,
                    d.CustomerId.HasValue,
                    offerAmount,
                    d.CompletedPaymentsTotal);

                agentStatusMap.TryGetValue(d.AssignedAgentUserId, out var agentInfo);

                return new EligibleCommissionDealResponse
                {
                    SalesOpportunityId = d.SalesOpportunityId,
                    OpportunityCode = d.OpportunityCode,
                    OpportunityTitle = d.Title,
                    LeadId = d.LeadId,
                    LeadCode = d.LeadCode,
                    LeadType = d.LeadType,
                    LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(d.LeadFirstName, d.LeadMiddleName, d.LeadLastName),
                    CustomerId = d.CustomerId,
                    CustomerCode = d.CustomerCode,
                    PropertyId = d.PropertyId,
                    PropertyCode = d.PropertyCode,
                    PropertyName = d.PropertyName,
                    PropertyType = d.PropertyType,
                    OfferId = d.AcceptedOffer.OfferId,
                    OfferAmount = offerAmount,
                    ClosedAmount = d.ClosedAmount!.Value,
                    ClosedAt = SpecifyIfUnspecifiedUtc(d.ClosedAt!.Value),
                    EarnedDate = CommissionWorkflowRules.DeriveEarnedDate(d.ClosedAt.Value),
                    CreditedAgentUserId = d.AssignedAgentUserId,
                    CreditedAgentFullName = agentInfo?.FullName ?? d.AssignedAgentUserId,
                    IsCreditedAgentEligible = agentInfo?.IsEligible ?? false,
                    CreditedAgentIneligibilityReason = agentInfo?.IneligibilityReason,
                    DealPaymentProgressStatus = paymentCtx.ProgressStatus,
                    DealPaymentProgressDisplay = paymentCtx.DisplayLabel,
                    DealTotalCompletedAmount = paymentCtx.TotalCompletedAmount,
                    DealRemainingBalance = paymentCtx.RemainingBalance,
                    HasActiveCommissionRule = activeRule is not null,
                    ActiveRuleId = activeRule?.CommissionRuleId,
                    ActiveRuleCode = activeRule?.RuleCode,
                    ActiveRuleName = activeRule?.Name,
                    ActiveRatePercent = activeRule?.RatePercent,
                    EstimatedCommissionAmount = activeRule is not null
                        ? CommissionWorkflowRules.CalculatePercentageCommission(offerAmount, activeRule.RatePercent)
                        : null
                };
            }).ToList();

            return Results.Ok(items);
        });

        // 8. Preview commission calculation (Admin only; read-only)
        tenant.MapPost("/commissions/preview", async (
            int companyId,
            int companyDatabaseId,
            PreviewCommissionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null || !request.SalesOpportunityId.HasValue || request.SalesOpportunityId.Value <= 0)
            {
                return Results.BadRequest(new { message = "SalesOpportunityId must be a positive integer." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var prep = await PrepareDealAndRuleAsync(
                tenantDb, masterDb, companyId, request.SalesOpportunityId.Value, cancellationToken);
            if (prep.Error is not null)
            {
                return prep.Error;
            }

            var basis = prep.AcceptedOffer!.OfferAmount;
            var commissionAmount = CommissionWorkflowRules.CalculatePercentageCommission(
                basis, prep.ActiveRule!.RatePercent);

            return Results.Ok(new CommissionPreviewResponse
            {
                SalesOpportunityId = prep.Opportunity!.SalesOpportunityId,
                OpportunityCode = prep.Opportunity.OpportunityCode,
                OpportunityTitle = prep.Opportunity.Title,
                LeadId = prep.Opportunity.LeadId,
                LeadCode = prep.Opportunity.Lead.LeadCode,
                LeadType = prep.Opportunity.Lead.LeadType,
                LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(
                    prep.Opportunity.Lead.FirstName,
                    prep.Opportunity.Lead.MiddleName,
                    prep.Opportunity.Lead.LastName),
                CustomerId = prep.Opportunity.Lead.Customer?.CustomerId,
                CustomerCode = prep.Opportunity.Lead.Customer?.CustomerCode,
                PropertyId = prep.Opportunity.PropertyId,
                PropertyCode = prep.Opportunity.Property.PropertyCode,
                PropertyName = prep.Opportunity.Property.PropertyName,
                OfferId = prep.AcceptedOffer.OfferId,
                CreditedAgentUserId = prep.CreditedAgent!.UserId,
                CreditedAgentFullName = prep.CreditedAgent.FullName!,
                CreditedAgentEmail = prep.CreditedAgent.Email,
                CommissionRuleId = prep.ActiveRule.CommissionRuleId,
                AppliedRuleCode = prep.ActiveRule.RuleCode,
                AppliedRuleName = prep.ActiveRule.Name,
                AppliedCalculationType = prep.ActiveRule.CalculationType,
                AppliedRatePercent = prep.ActiveRule.RatePercent,
                BasisAmount = basis,
                CommissionAmount = commissionAmount,
                EarnedDate = CommissionWorkflowRules.DeriveEarnedDate(prep.Opportunity.ClosedAt!.Value),
                DealPaymentProgressStatus = prep.PaymentContext!.ProgressStatus,
                DealPaymentProgressDisplay = prep.PaymentContext.DisplayLabel,
                DealTotalCompletedAmount = prep.PaymentContext.TotalCompletedAmount,
                DealRemainingBalance = prep.PaymentContext.RemainingBalance
            });
        });

        // 9. Create commission record with immutable snapshots (Admin only; Serializable; EarnedDate derived from ClosedAt)
        tenant.MapPost("/commissions", async (
            int companyId,
            int companyDatabaseId,
            CreateCommissionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null || !request.SalesOpportunityId.HasValue || request.SalesOpportunityId.Value <= 0)
            {
                return Results.BadRequest(new { message = "SalesOpportunityId must be a positive integer." });
            }

            var validationErrors = new Dictionary<string, string>(StringComparer.Ordinal);
            if (request.ExpectedCommissionRuleId.HasValue && request.ExpectedCommissionRuleId.Value <= 0)
            {
                validationErrors["ExpectedCommissionRuleId"] = "ExpectedCommissionRuleId must be a positive integer.";
            }

            if (request.ExpectedRatePercent.HasValue)
            {
                if (request.ExpectedRatePercent.Value <= 0m || request.ExpectedRatePercent.Value > CommissionWorkflowRules.MaxRatePercent)
                {
                    validationErrors["ExpectedRatePercent"] =
                        $"ExpectedRatePercent must be greater than 0 and at most {CommissionWorkflowRules.MaxRatePercent}.";
                }
                else if (decimal.Round(request.ExpectedRatePercent.Value, 4, MidpointRounding.AwayFromZero) != request.ExpectedRatePercent.Value)
                {
                    validationErrors["ExpectedRatePercent"] = "ExpectedRatePercent cannot have more than 4 decimal places.";
                }
            }

            var trimmedNotes = CommissionWorkflowRules.TrimOrNull(request.Notes);
            if (trimmedNotes is not null && trimmedNotes.Length > CommissionWorkflowRules.NotesMaxLength)
            {
                validationErrors["Notes"] = $"Notes cannot exceed {CommissionWorkflowRules.NotesMaxLength} characters.";
            }

            var trimmedIdempotencyKey = CommissionWorkflowRules.TrimOrNull(request.IdempotencyKey);
            if (trimmedIdempotencyKey is not null && trimmedIdempotencyKey.Length > CommissionWorkflowRules.IdempotencyKeyMaxLength)
            {
                validationErrors["IdempotencyKey"] = $"IdempotencyKey cannot exceed {CommissionWorkflowRules.IdempotencyKeyMaxLength} characters.";
            }

            if (validationErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = validationErrors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var (createdId, txError) = await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                // Acquire the Commission sequence application lock before taking Serializable key-range locks
                // on AgentCommissions so concurrent creates maintain a strict global lock order and cannot
                // deadlock with another transaction holding RangeS-S while waiting for sp_getapplock.
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    tenantDb,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Commission,
                    ct);

                if (trimmedIdempotencyKey is not null)
                {
                    var existingByKey = await tenantDb.AgentCommissions
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.IdempotencyKey == trimmedIdempotencyKey, ct);
                    if (existingByKey is not null)
                    {
                        await SafeRollbackAsync(transaction);
                        return (0, Results.Conflict(new
                        {
                            message = $"A commission record with IdempotencyKey '{trimmedIdempotencyKey}' has already been created ({existingByKey.CommissionCode})."
                        }));
                    }
                }

                var prep = await PrepareDealAndRuleAsync(
                    tenantDb, masterDb, companyId, request.SalesOpportunityId.Value, ct);
                if (prep.Error is not null)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, prep.Error);
                }

                var concurrencyDecision = CommissionWorkflowRules.EvaluatePreviewConcurrency(
                    prep.ActiveRule!, request.ExpectedCommissionRuleId, request.ExpectedRatePercent);
                if (!concurrencyDecision.IsAllowed)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, CommissionWorkflowRules.ToHttpResult(concurrencyDecision));
                }

                var basisAmount = prep.AcceptedOffer!.OfferAmount;
                var commissionAmount = CommissionWorkflowRules.CalculatePercentageCommission(
                    basisAmount, prep.ActiveRule!.RatePercent);
                var earnedDate = CommissionWorkflowRules.DeriveEarnedDate(prep.Opportunity!.ClosedAt!.Value);
                var commissionCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    tenantDb,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Commission,
                    ct);
                var now = DateTime.UtcNow;

                var entity = new AgentCommission
                {
                    CommissionCode = commissionCode,
                    SalesOpportunityId = prep.Opportunity.SalesOpportunityId,
                    OfferId = prep.AcceptedOffer.OfferId,
                    CommissionRuleId = prep.ActiveRule.CommissionRuleId,
                    CreditedAgentUserId = prep.CreditedAgent!.UserId,
                    AppliedRuleCode = prep.ActiveRule.RuleCode,
                    AppliedRuleName = prep.ActiveRule.Name,
                    AppliedCalculationType = prep.ActiveRule.CalculationType,
                    AppliedRatePercent = prep.ActiveRule.RatePercent,
                    BasisAmount = basisAmount,
                    CommissionAmount = commissionAmount,
                    Status = AgentCommissionStatuses.Pending,
                    EarnedDate = earnedDate,
                    IdempotencyKey = trimmedIdempotencyKey,
                    Notes = trimmedNotes,
                    CreatedByUserId = currentUser.UserId!,
                    CreatedAt = now
                };

                tenantDb.AgentCommissions.Add(entity);

                try
                {
                    await tenantDb.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                {
                    await SafeRollbackAsync(transaction);
                    return (0, MapUniqueConflictResult(ex));
                }

                await auditRecorder.AddAsync(
                    tenantDb,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CommissionCreated,
                        AuditEntityTypes.Commission,
                        entity.AgentCommissionId.ToString(),
                        entity.CommissionCode,
                        $"Created agent commission '{entity.CommissionCode}' for '{prep.Opportunity.OpportunityCode}'.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["CommissionCode"] = entity.CommissionCode,
                            ["SalesOpportunityId"] = entity.SalesOpportunityId,
                            ["CreditedAgentUserId"] = entity.CreditedAgentUserId,
                            ["BasisAmount"] = entity.BasisAmount,
                            ["AppliedRatePercent"] = entity.AppliedRatePercent,
                            ["CommissionAmount"] = entity.CommissionAmount,
                            ["Status"] = entity.Status,
                            ["EarnedDate"] = entity.EarnedDate,
                        }),
                    ct);

                await tenantDb.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return (entity.AgentCommissionId, (IResult?)null);
            }, cancellationToken);

            if (txError is not null)
            {
                return txError;
            }

            var createdResponse = await LoadSingleCommissionResponseAsync(
                tenantDb, masterDb, companyId, createdId, cancellationToken);

            return Results.Created(
                $"/companies/{companyId}/databases/{companyDatabaseId}/commissions/{createdId}",
                createdResponse);
        });

        // 10. List commissions (Admin: company-wide; Agent: own records only)
        tenant.MapGet("/commissions", async (
            int companyId,
            int companyDatabaseId,
            string? status,
            string? creditedAgentUserId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? search,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.EvaluateCommissionListAgentFilter(
                currentUser, companyId, creditedAgentUserId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var filterErrors = new Dictionary<string, string>(StringComparer.Ordinal);
            string? matchedStatus = null;
            var trimmedStatus = CommissionWorkflowRules.TrimOrNull(status);
            if (trimmedStatus is not null)
            {
                matchedStatus = AgentCommissionStatuses.All.FirstOrDefault(s =>
                    string.Equals(s, trimmedStatus, StringComparison.OrdinalIgnoreCase));
                if (matchedStatus is null)
                {
                    filterErrors["status"] = $"status must be one of: {string.Join(", ", AgentCommissionStatuses.All)}.";
                }
            }

            var trimmedAgent = CommissionWorkflowRules.TrimOrNull(creditedAgentUserId);
            if (trimmedAgent is not null && trimmedAgent.Length > 450)
            {
                filterErrors["creditedAgentUserId"] = "creditedAgentUserId cannot exceed 450 characters.";
            }

            if (dateFrom.HasValue && dateTo.HasValue && dateFrom.Value > dateTo.Value)
            {
                filterErrors["dateTo"] = "dateTo cannot be earlier than dateFrom.";
            }

            var trimmedSearch = CommissionWorkflowRules.TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
            {
                filterErrors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
            }

            int pageNumber = page ?? 1;
            int effectivePageSize = pageSize ?? 25;
            if (pageNumber < 1)
            {
                filterErrors["page"] = "page must be at least 1.";
            }

            if (effectivePageSize < 1 || effectivePageSize > 100)
            {
                filterErrors["pageSize"] = "pageSize must be between 1 and 100.";
            }

            if (filterErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = filterErrors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var query = BuildProjectionQuery(tenantDb);

            if (currentUser.IsAgent)
            {
                query = query.Where(x => x.Commission.CreditedAgentUserId == currentUser.UserId);
            }
            else if (trimmedAgent is not null)
            {
                query = query.Where(x => x.Commission.CreditedAgentUserId == trimmedAgent);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(x => x.Commission.Status == matchedStatus);
            }

            if (dateFrom.HasValue)
            {
                query = query.Where(x => x.Commission.EarnedDate >= dateFrom.Value);
            }

            if (dateTo.HasValue)
            {
                query = query.Where(x => x.Commission.EarnedDate <= dateTo.Value);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(x =>
                    EF.Functions.Like(x.Commission.CommissionCode, pattern, "\\") ||
                    EF.Functions.Like(x.Opportunity.OpportunityCode, pattern, "\\") ||
                    EF.Functions.Like(x.Opportunity.Title, pattern, "\\") ||
                    EF.Functions.Like(x.Property.PropertyCode, pattern, "\\") ||
                    EF.Functions.Like(x.Property.PropertyName, pattern, "\\") ||
                    EF.Functions.Like(x.Lead.FirstName + " " + x.Lead.LastName, pattern, "\\") ||
                    (x.Lead.MiddleName != null && EF.Functions.Like(x.Lead.MiddleName, pattern, "\\")) ||
                    (x.Lead.MiddleName != null && EF.Functions.Like(x.Lead.FirstName + " " + x.Lead.MiddleName + " " + x.Lead.LastName, pattern, "\\")) ||
                    EF.Functions.Like(x.Commission.AppliedRuleName, pattern, "\\") ||
                    (x.Commission.PayoutReference != null && EF.Functions.Like(x.Commission.PayoutReference, pattern, "\\")));
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var statusTotals = await query
                .GroupBy(x => x.Commission.Status)
                .Select(g => new
                {
                    Status = g.Key,
                    Count = g.Count(),
                    Total = g.Sum(x => x.Commission.CommissionAmount)
                })
                .ToListAsync(cancellationToken);

            int activeCount = statusTotals
                .Where(s => !string.Equals(s.Status, AgentCommissionStatuses.Cancelled, StringComparison.Ordinal))
                .Sum(s => s.Count);

            decimal totalPending = statusTotals
                .Where(s => string.Equals(s.Status, AgentCommissionStatuses.Pending, StringComparison.Ordinal))
                .Sum(s => s.Total);
            decimal totalApproved = statusTotals
                .Where(s => string.Equals(s.Status, AgentCommissionStatuses.Approved, StringComparison.Ordinal))
                .Sum(s => s.Total);
            decimal totalPaid = statusTotals
                .Where(s => string.Equals(s.Status, AgentCommissionStatuses.Paid, StringComparison.Ordinal))
                .Sum(s => s.Total);

            var projections = await query
                .OrderByDescending(x => x.Commission.EarnedDate)
                .ThenByDescending(x => x.Commission.CreatedAt)
                .ThenByDescending(x => x.Commission.AgentCommissionId)
                .Skip((pageNumber - 1) * effectivePageSize)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken);

            var items = await HydrateCommissionResponsesAsync(
                tenantDb, masterDb, companyId, projections, cancellationToken);

            var totalPages = totalCount == 0
                ? 0
                : (int)Math.Ceiling(totalCount / (double)effectivePageSize);

            return Results.Ok(new PaginatedAgentCommissionsResponse
            {
                Items = items,
                Page = pageNumber,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                ActiveCount = activeCount,
                TotalPages = totalPages,
                TotalPendingAmount = totalPending,
                TotalApprovedAmount = totalApproved,
                TotalPaidAmount = totalPaid,
                TotalActiveAmount = totalPending + totalApproved + totalPaid
            });
        });

        // 11. Get single commission record detail (Admin: any in company; Agent: own only)
        tenant.MapGet("/commissions/{commissionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int commissionId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var memberDecision = CommissionWorkflowRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!memberDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(memberDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || commissionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and commissionId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var projection = await BuildProjectionQuery(tenantDb)
                .FirstOrDefaultAsync(x => x.Commission.AgentCommissionId == commissionId, cancellationToken);

            var readDecision = CommissionWorkflowRules.EvaluateCommissionReadAccess(
                currentUser, companyId, projection?.Commission);
            if (!readDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(readDecision);
            }

            var hydrated = await HydrateCommissionResponsesAsync(
                tenantDb, masterDb, companyId, [projection!], cancellationToken);

            return Results.Ok(hydrated[0]);
        });

        // 12. Approve Pending commission (Admin only; Serializable)
        tenant.MapPatch("/commissions/{commissionId:int}/approve", async (
            int companyId,
            int companyDatabaseId,
            int commissionId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || commissionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and commissionId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var (_, txError) = await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var commission = await tenantDb.AgentCommissions
                    .FirstOrDefaultAsync(c => c.AgentCommissionId == commissionId, ct);

                var decision = CommissionWorkflowRules.EvaluateApprove(commission);
                if (!decision.IsAllowed)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, CommissionWorkflowRules.ToHttpResult(decision));
                }

                var now = DateTime.UtcNow;
                string oldStatus = commission!.Status;
                commission.Status = AgentCommissionStatuses.Approved;
                commission.ApprovedByUserId = currentUser.UserId!;
                commission.ApprovedAt = now;
                commission.UpdatedAt = now;

                await auditRecorder.AddAsync(
                    tenantDb,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CommissionApproved,
                        AuditEntityTypes.Commission,
                        commission.AgentCommissionId.ToString(),
                        commission.CommissionCode,
                        $"Approved agent commission '{commission.CommissionCode}'.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?> { ["Status"] = commission.Status }),
                    ct);

                await tenantDb.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return (commissionId, (IResult?)null);
            }, cancellationToken);

            if (txError is not null)
            {
                return txError;
            }

            var updated = await LoadSingleCommissionResponseAsync(
                tenantDb, masterDb, companyId, commissionId, cancellationToken);
            return Results.Ok(updated);
        });

        // 13. Mark Approved commission as Paid (Admin only; Serializable; validates all payout fields first)
        tenant.MapPatch("/commissions/{commissionId:int}/mark-paid", async (
            int companyId,
            int companyDatabaseId,
            int commissionId,
            MarkCommissionPaidRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || commissionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and commissionId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var (_, txError) = await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var commission = await tenantDb.AgentCommissions
                    .FirstOrDefaultAsync(c => c.AgentCommissionId == commissionId, ct);

                var (payoutInput, errors, statusConflict) = CommissionWorkflowRules.EvaluateMarkPaid(
                    commission,
                    request.PayoutDate,
                    request.PayoutMethod,
                    request.PayoutReference,
                    request.DeserializationErrors);

                if (statusConflict is not null)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, CommissionWorkflowRules.ToHttpResult(statusConflict));
                }

                if (errors.Count > 0 || payoutInput is null)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, Results.BadRequest(new { message = "Validation failed.", errors }));
                }

                var now = DateTime.UtcNow;
                string oldStatus = commission!.Status;
                commission.Status = AgentCommissionStatuses.Paid;
                commission.PaidByUserId = currentUser.UserId!;
                commission.PaidAt = now;
                commission.PayoutDate = payoutInput.PayoutDate;
                commission.PayoutMethod = payoutInput.PayoutMethod;
                commission.PayoutReference = payoutInput.PayoutReference;
                commission.UpdatedAt = now;

                await auditRecorder.AddAsync(
                    tenantDb,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CommissionMarkedPaid,
                        AuditEntityTypes.Commission,
                        commission.AgentCommissionId.ToString(),
                        commission.CommissionCode,
                        $"Marked agent commission '{commission.CommissionCode}' as paid.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["Status"] = commission.Status,
                            ["PayoutDate"] = commission.PayoutDate,
                            ["PayoutMethod"] = commission.PayoutMethod,
                            ["PayoutReference"] = commission.PayoutReference,
                        }),
                    ct);

                await tenantDb.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return (commissionId, (IResult?)null);
            }, cancellationToken);

            if (txError is not null)
            {
                return txError;
            }

            var updated = await LoadSingleCommissionResponseAsync(
                tenantDb, masterDb, companyId, commissionId, cancellationToken);
            return Results.Ok(updated);
        });

        // 14. Cancel Pending or Approved commission with mandatory reason (Admin only; Paid is terminal/immutable)
        tenant.MapPatch("/commissions/{commissionId:int}/cancel", async (
            int companyId,
            int companyDatabaseId,
            int commissionId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelCommissionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CommissionWorkflowRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CommissionWorkflowRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || commissionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and commissionId must be positive integers." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (db, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = db!;
            var (_, txError) = await ExecuteSerializableAsync(tenantDb, async (transaction, ct) =>
            {
                var commission = await tenantDb.AgentCommissions
                    .FirstOrDefaultAsync(c => c.AgentCommissionId == commissionId, ct);

                var (reason, error) = CommissionWorkflowRules.EvaluateCancel(commission, request?.Reason);
                if (error is not null)
                {
                    await SafeRollbackAsync(transaction);
                    return (0, CommissionWorkflowRules.ToHttpResult(error));
                }

                var now = DateTime.UtcNow;
                string oldStatus = commission!.Status;
                commission.Status = AgentCommissionStatuses.Cancelled;
                commission.CancelledByUserId = currentUser.UserId!;
                commission.CancelledAt = now;
                commission.CancellationReason = reason!;
                commission.UpdatedAt = now;

                await auditRecorder.AddAsync(
                    tenantDb,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CommissionCancelled,
                        AuditEntityTypes.Commission,
                        commission.AgentCommissionId.ToString(),
                        commission.CommissionCode,
                        $"Cancelled agent commission '{commission.CommissionCode}'.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["Status"] = commission.Status,
                            ["CancellationReason"] = commission.CancellationReason,
                        }),
                    ct);

                await tenantDb.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return (commissionId, (IResult?)null);
            }, cancellationToken);

            if (txError is not null)
            {
                return txError;
            }

            var updated = await LoadSingleCommissionResponseAsync(
                tenantDb, masterDb, companyId, commissionId, cancellationToken);
            return Results.Ok(updated);
        });

        return app;
    }

    private sealed record PreparedCommissionDeal(
        SalesOpportunity? Opportunity,
        Offer? AcceptedOffer,
        CommissionRule? ActiveRule,
        CommissionWorkflowRules.CreditedAgentResolution? CreditedAgent,
        CommissionWorkflowRules.DealPaymentContext? PaymentContext,
        IResult? Error);

    private static async Task<PreparedCommissionDeal> PrepareDealAndRuleAsync(
        TenantCRMdbContext tenantDb,
        MasterCRMdbContext masterDb,
        int companyId,
        int salesOpportunityId,
        CancellationToken cancellationToken)
    {
        var opportunity = await tenantDb.SalesOpportunities
            .AsNoTracking()
            .Include(so => so.Lead)
                .ThenInclude(l => l.Customer)
            .Include(so => so.Property)
            .FirstOrDefaultAsync(so => so.SalesOpportunityId == salesOpportunityId, cancellationToken);

        var acceptedOffer = opportunity is null
            ? null
            : await tenantDb.Offers
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    o => o.SalesOpportunityId == salesOpportunityId &&
                         o.IsActive &&
                         o.Status == OfferStatuses.Accepted,
                    cancellationToken);

        var hasActiveExistingCommission = opportunity is not null &&
            await tenantDb.AgentCommissions
                .AsNoTracking()
                .AnyAsync(
                    c => c.SalesOpportunityId == salesOpportunityId &&
                         c.Status != AgentCommissionStatuses.Cancelled,
                    cancellationToken);

        var activeRule = await tenantDb.CommissionRules
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.IsActive, cancellationToken);

        var dealDecision = CommissionWorkflowRules.EvaluateDealEligibility(
            opportunity, acceptedOffer, activeRule, hasActiveExistingCommission);

        if (!dealDecision.IsAllowed)
        {
            return new PreparedCommissionDeal(
                null, null, null, null, null, CommissionWorkflowRules.ToHttpResult(dealDecision));
        }

        var agentResolution = await CommissionWorkflowRules.ValidateCreditedAgentInMasterDbAsync(
            masterDb, companyId, opportunity!.AssignedAgentUserId, cancellationToken);

        if (!agentResolution.IsEligible)
        {
            return new PreparedCommissionDeal(
                null,
                null,
                null,
                null,
                null,
                Results.Conflict(new
                {
                    message = agentResolution.IneligibilityReason ??
                              "Assigned sales opportunity agent is not eligible for commission creation."
                }));
        }

        var completedPaymentsTotal = 0m;
        if (string.Equals(opportunity.Lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase) &&
            opportunity.Lead.Customer is not null)
        {
            completedPaymentsTotal = await tenantDb.CustomerPayments
                .AsNoTracking()
                .Where(p => p.SalesOpportunityId == salesOpportunityId &&
                            p.Status == CustomerPaymentStatuses.Completed)
                .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;
        }

        var paymentContext = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
            opportunity.Lead.LeadType,
            opportunity.Lead.Customer is not null,
            acceptedOffer!.OfferAmount,
            completedPaymentsTotal);

        return new PreparedCommissionDeal(
            opportunity,
            acceptedOffer,
            activeRule,
            agentResolution,
            paymentContext,
            null);
    }

    private static IQueryable<CommissionProjection> BuildProjectionQuery(TenantCRMdbContext db) =>
        db.AgentCommissions
            .AsNoTracking()
            .Select(c => new CommissionProjection
            {
                Commission = c,
                Opportunity = c.SalesOpportunity,
                Lead = c.SalesOpportunity.Lead,
                Customer = c.SalesOpportunity.Lead.Customer,
                Property = c.SalesOpportunity.Property,
                Offer = c.Offer
            });

    private static async Task<AgentCommissionResponse> LoadSingleCommissionResponseAsync(
        TenantCRMdbContext tenantDb,
        MasterCRMdbContext masterDb,
        int companyId,
        int agentCommissionId,
        CancellationToken cancellationToken)
    {
        var projection = await BuildProjectionQuery(tenantDb)
            .FirstAsync(x => x.Commission.AgentCommissionId == agentCommissionId, cancellationToken);

        var items = await HydrateCommissionResponsesAsync(tenantDb, masterDb, companyId, [projection], cancellationToken);
        return items[0];
    }

    private static async Task<IReadOnlyList<AgentCommissionResponse>> HydrateCommissionResponsesAsync(
        TenantCRMdbContext tenantDb,
        MasterCRMdbContext masterDb,
        int companyId,
        IReadOnlyList<CommissionProjection> projections,
        CancellationToken cancellationToken)
    {
        if (projections.Count == 0)
        {
            return Array.Empty<AgentCommissionResponse>();
        }

        var oppIds = projections
            .Select(p => p.Commission.SalesOpportunityId)
            .Distinct()
            .ToList();

        var completedByOpp = await tenantDb.CustomerPayments
            .AsNoTracking()
            .Where(p => oppIds.Contains(p.SalesOpportunityId) &&
                        p.Status == CustomerPaymentStatuses.Completed)
            .GroupBy(p => p.SalesOpportunityId)
            .Select(g => new { SalesOpportunityId = g.Key, Total = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.SalesOpportunityId, x => x.Total, cancellationToken);

        var userIds = projections
            .SelectMany(p => new[]
            {
                p.Commission.CreditedAgentUserId,
                p.Commission.CreatedByUserId,
                p.Commission.ApprovedByUserId,
                p.Commission.PaidByUserId,
                p.Commission.CancelledByUserId
            })
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var actorLookup = await ResolveActorsAsync(masterDb, companyId, userIds, cancellationToken);

        return projections.Select(p =>
        {
            var c = p.Commission;
            var paymentCtx = CommissionWorkflowRules.CalculateReadOnlyPaymentContext(
                p.Lead.LeadType,
                p.Customer is not null,
                p.Offer.OfferAmount,
                completedByOpp.GetValueOrDefault(c.SalesOpportunityId));

            actorLookup.TryGetValue(c.CreditedAgentUserId, out var creditedAgent);
            actorLookup.TryGetValue(c.CreatedByUserId, out var createdBy);
            ResolvedActorInfo? approvedBy = c.ApprovedByUserId is not null && actorLookup.TryGetValue(c.ApprovedByUserId, out var ap) ? ap : null;
            ResolvedActorInfo? paidBy = c.PaidByUserId is not null && actorLookup.TryGetValue(c.PaidByUserId, out var pd) ? pd : null;
            ResolvedActorInfo? cancelledBy = c.CancelledByUserId is not null && actorLookup.TryGetValue(c.CancelledByUserId, out var cn) ? cn : null;

            return new AgentCommissionResponse
            {
                AgentCommissionId = c.AgentCommissionId,
                CommissionCode = c.CommissionCode,
                SalesOpportunityId = c.SalesOpportunityId,
                OpportunityCode = p.Opportunity.OpportunityCode,
                OpportunityTitle = p.Opportunity.Title,
                LeadId = p.Lead.LeadId,
                LeadCode = p.Lead.LeadCode,
                LeadType = p.Lead.LeadType,
                LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(p.Lead.FirstName, p.Lead.MiddleName, p.Lead.LastName),
                CustomerId = p.Customer?.CustomerId,
                CustomerCode = p.Customer?.CustomerCode,
                PropertyId = p.Property.PropertyId,
                PropertyCode = p.Property.PropertyCode,
                PropertyName = p.Property.PropertyName,
                OfferId = c.OfferId,
                CommissionRuleId = c.CommissionRuleId,
                AppliedRuleCode = c.AppliedRuleCode,
                AppliedRuleName = c.AppliedRuleName,
                AppliedCalculationType = c.AppliedCalculationType,
                AppliedRatePercent = c.AppliedRatePercent,
                BasisAmount = c.BasisAmount,
                CommissionAmount = c.CommissionAmount,
                Status = c.Status,
                EarnedDate = c.EarnedDate,
                CreditedAgentUserId = c.CreditedAgentUserId,
                CreditedAgentFullName = creditedAgent?.FullName ?? c.CreditedAgentUserId,
                CreditedAgentEmail = creditedAgent?.Email,
                IdempotencyKey = c.IdempotencyKey,
                Notes = c.Notes,
                CreatedByUserId = c.CreatedByUserId,
                CreatedByFullName = createdBy?.FullName,
                ApprovedByUserId = c.ApprovedByUserId,
                ApprovedByFullName = approvedBy?.FullName,
                ApprovedAt = SpecifyIfUnspecifiedUtc(c.ApprovedAt),
                PaidByUserId = c.PaidByUserId,
                PaidByFullName = paidBy?.FullName,
                PaidAt = SpecifyIfUnspecifiedUtc(c.PaidAt),
                PayoutDate = c.PayoutDate,
                PayoutMethod = c.PayoutMethod,
                PayoutReference = c.PayoutReference,
                CancelledByUserId = c.CancelledByUserId,
                CancelledByFullName = cancelledBy?.FullName,
                CancelledAt = SpecifyIfUnspecifiedUtc(c.CancelledAt),
                CancellationReason = c.CancellationReason,
                CreatedAt = SpecifyIfUnspecifiedUtc(c.CreatedAt),
                UpdatedAt = SpecifyIfUnspecifiedUtc(c.UpdatedAt),
                DealPaymentProgressStatus = paymentCtx.ProgressStatus,
                DealPaymentProgressDisplay = paymentCtx.DisplayLabel,
                DealTotalCompletedAmount = paymentCtx.TotalCompletedAmount,
                DealRemainingBalance = paymentCtx.RemainingBalance
            };
        }).ToList();
    }

    private static async Task<Dictionary<string, CommissionWorkflowRules.CreditedAgentResolution>> ResolveAgentEligibilityLookupAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IReadOnlyList<string> agentIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, CommissionWorkflowRules.CreditedAgentResolution>(StringComparer.Ordinal);
        if (agentIds.Count == 0)
        {
            return result;
        }

        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();
        var users = await masterDb.Users
            .AsNoTracking()
            .Where(u => agentIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email,
                u.CompanyId,
                u.IsActive,
                HasAgentRole = masterDb.UserRoles.Any(ur =>
                    ur.UserId == u.Id &&
                    masterDb.Roles.Any(r =>
                        r.Id == ur.RoleId &&
                        (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))
            })
            .ToListAsync(cancellationToken);

        foreach (var u in users)
        {
            var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName);
            if (string.IsNullOrWhiteSpace(fullName))
            {
                fullName = u.Email ?? u.Id;
            }

            string? reason = u.CompanyId != companyId
                ? $"Credited agent '{fullName}' does not belong to company {companyId}."
                : !u.IsActive
                    ? $"Credited agent '{fullName}' is inactive."
                    : !u.HasAgentRole
                        ? $"Credited agent '{fullName}' no longer holds the '{AppRoles.Agent}' role."
                        : null;

            result[u.Id] = new CommissionWorkflowRules.CreditedAgentResolution(
                reason is null, u.Id, fullName, u.Email, reason);
        }

        foreach (var missingId in agentIds.Where(id => !result.ContainsKey(id)))
        {
            result[missingId] = new CommissionWorkflowRules.CreditedAgentResolution(
                false, missingId, missingId, null, $"Credited agent '{missingId}' no longer exists in MasterCRM.");
        }

        return result;
    }

    private static async Task<Dictionary<string, ResolvedActorInfo>> ResolveActorsAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IReadOnlyList<string> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<string, ResolvedActorInfo>(StringComparer.Ordinal);
        }

        var rows = await (
            from u in masterDb.Users.AsNoTracking()
            where u.CompanyId == companyId && userIds.Contains(u.Id)
            let roleName = (
                from ur in masterDb.UserRoles
                join r in masterDb.Roles on ur.RoleId equals r.Id
                where ur.UserId == u.Id
                select r.Name
            ).FirstOrDefault()
            select new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email,
                RoleName = roleName
            })
            .ToListAsync(cancellationToken);

        var dict = new Dictionary<string, ResolvedActorInfo>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(r.FirstName, r.MiddleName, r.LastName);
            if (string.IsNullOrWhiteSpace(fullName))
            {
                fullName = r.Email ?? r.Id;
            }

            dict[r.Id] = new ResolvedActorInfo(fullName, r.Email, r.RoleName);
        }

        return dict;
    }

    private static CommissionRuleResponse ToAdminRuleResponse(CommissionRule r, int referencedCount) => new()
    {
        CommissionRuleId = r.CommissionRuleId,
        RuleCode = r.RuleCode,
        Name = r.Name,
        Description = r.Description,
        CalculationType = r.CalculationType,
        RatePercent = r.RatePercent,
        IsActive = r.IsActive,
        IsReferencedByCommissions = referencedCount > 0,
        ReferencedCommissionCount = referencedCount,
        CreatedByUserId = r.CreatedByUserId,
        UpdatedByUserId = r.UpdatedByUserId,
        CreatedAt = SpecifyIfUnspecifiedUtc(r.CreatedAt),
        UpdatedAt = SpecifyIfUnspecifiedUtc(r.UpdatedAt)
    };

    private static CommissionRuleResponse ToAgentActiveRuleResponse(CommissionRule r) => new()
    {
        CommissionRuleId = r.CommissionRuleId,
        RuleCode = r.RuleCode,
        Name = r.Name,
        Description = r.Description,
        CalculationType = r.CalculationType,
        RatePercent = r.RatePercent,
        IsActive = r.IsActive,
        IsReferencedByCommissions = null,
        ReferencedCommissionCount = null,
        CreatedByUserId = null,
        UpdatedByUserId = null,
        CreatedAt = SpecifyIfUnspecifiedUtc(r.CreatedAt),
        UpdatedAt = null
    };

    private static IResult MapUniqueConflictResult(DbUpdateException ex)
    {
        var kind = CommissionWorkflowRules.ClassifyUniqueConstraintConflict(ex.InnerException?.Message);
        return kind switch
        {
            CommissionWorkflowRules.UniqueConstraintConflictKind.MultipleActiveRules => Results.Conflict(new
            {
                message = "Only one active company-wide commission rule may exist at a time. Please retry."
            }),
            CommissionWorkflowRules.UniqueConstraintConflictKind.DuplicateActiveOpportunityCommission => Results.Conflict(new
            {
                message = "This sales opportunity already has an active commission record."
            }),
            CommissionWorkflowRules.UniqueConstraintConflictKind.DuplicateIdempotencyKey => Results.Conflict(new
            {
                message = "A commission record with the supplied IdempotencyKey already exists."
            }),
            CommissionWorkflowRules.UniqueConstraintConflictKind.DuplicateRuleCode => Results.Conflict(new
            {
                message = "Commission rule code conflicted with a concurrent write. Please retry."
            }),
            CommissionWorkflowRules.UniqueConstraintConflictKind.DuplicateCommissionCode => Results.Conflict(new
            {
                message = "Commission code conflicted with a concurrent write. Please retry."
            }),
            _ => Results.Conflict(new
            {
                message = "The operation conflicted with a uniqueness constraint. Please retry."
            })
        };
    }

    private static async Task<IResult> ExecuteSerializableAsync(
        TenantCRMdbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        CancellationToken cancellationToken)
    {
        var (_, result) = await ExecuteSerializableAsync<object?>(
            db,
            async (tx, ct) => (null, await operation(tx, ct)),
            cancellationToken);

        return result!;
    }

    private static async Task<(T? Value, IResult? Result)> ExecuteSerializableAsync<T>(
        TenantCRMdbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<(T? Value, IResult? Error)>> operation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSerializableRetries; attempt++)
        {
            IDbContextTransaction? transaction = null;
            try
            {
                transaction = await db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

                return await operation(transaction, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await SafeRollbackAsync(transaction);
                throw;
            }
            catch (Exception ex) when (IsTransientSerializationConflict(ex))
            {
                await SafeRollbackAsync(transaction);
                await SafeDisposeTransactionAsync(transaction);
                transaction = null;
                await SafeCloseConnectionAsync(db);
                db.ChangeTracker.Clear();

                if (attempt == MaxSerializableRetries)
                {
                    break;
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            finally
            {
                if (transaction is not null)
                {
                    await SafeDisposeTransactionAsync(transaction);
                }
            }
        }

        return (
            default,
            Results.Conflict(new
            {
                message = "The operation conflicted with a concurrent update. Please retry."
            }));
    }

    private static async Task SafeRollbackAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore rollback errors when the transaction was already rolled back or aborted by SQL Server.
        }
    }

    private static async Task SafeDisposeTransactionAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.DisposeAsync();
        }
        catch
        {
            // Ignore dispose errors when a zombied transaction is torn down after SQL deadlock/abort.
        }
    }

    private static async Task SafeCloseConnectionAsync(TenantCRMdbContext db)
    {
        try
        {
            await db.Database.CloseConnectionAsync();
        }
        catch
        {
            // Best-effort reset of pooled connection state between retry attempts.
        }
    }

    private static bool ContainsSqlError(Exception? exception, params int[] errorNumbers)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx)
            {
                if (Array.IndexOf(errorNumbers, sqlEx.Number) >= 0)
                {
                    return true;
                }

                foreach (SqlError error in sqlEx.Errors)
                {
                    if (Array.IndexOf(errorNumbers, error.Number) >= 0)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool IsTransientSerializationConflict(Exception ex) =>
        ContainsSqlError(ex, SqlDeadlockErrorNumber, SqlLockTimeoutErrorNumber) ||
        RecordCodeLockConcurrencyException.IsTransientException(ex);

    private static async Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        ITenantDbContextFactory tenantDbContextFactory,
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken)
    {
        try
        {
            var tenantDb = await tenantDbContextFactory.CreateDbContextAsync(
                companyId, companyDatabaseId, cancellationToken);
            return (tenantDb, null);
        }
        catch (TenantAuthenticationRequiredException)
        {
            return (null, Results.Unauthorized());
        }
        catch (TenantAccessForbiddenException)
        {
            return (null, Results.Json(
                new { message = "Forbidden: you do not have permission to access resources belonging to another company." },
                statusCode: StatusCodes.Status403Forbidden));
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

    private static bool IsDuplicateKeyError(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    private static DateTime SpecifyIfUnspecifiedUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private static DateTime? SpecifyIfUnspecifiedUtc(DateTime? value) =>
        value.HasValue ? SpecifyIfUnspecifiedUtc(value.Value) : null;
}

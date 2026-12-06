using System.Data;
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

public static class FollowUpActivityEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;
    private const int DefaultAgendaPage = 1;
    private const int DefaultAgendaPageSize = 25;
    private const int MaxAgendaPageSize = 100;

    // Client-editable fields for creating a follow-up activity.
    // Server-controlled fields (FollowUpActivityId, LeadId, CompletedAt, CreatedAt) are excluded.
    public sealed class CreateFollowUpActivityRequest
    {
        public string? Title { get; set; }

        public string? Description { get; set; }

        public DateTime? DueDate { get; set; }

        public string? Status { get; set; } = FollowUpStatuses.Pending;

        public string? AssignedAgentUserId { get; set; }
    }

    // Client-editable fields for updating an existing follow-up activity.
    // Server-controlled fields (FollowUpActivityId, LeadId, CompletedAt, CreatedAt) are excluded.
    public sealed class UpdateFollowUpActivityRequest
    {
        public string? Title { get; set; }

        public string? Description { get; set; }

        public DateTime? DueDate { get; set; }

        public string? Status { get; set; }

        public string? AssignedAgentUserId { get; set; }
    }

    public sealed class UpdateFollowUpStatusRequest
    {
        public string? Status { get; set; }
    }

    public sealed class FollowUpActivityResponse
    {
        public required int FollowUpActivityId { get; init; }
        public required int LeadId { get; init; }
        public required string Title { get; init; }
        public string? Description { get; init; }
        public required DateTime DueDate { get; init; }
        public required string Status { get; init; }
        public DateTime? CompletedAt { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public required DateTime CreatedAt { get; init; }
    }

    public sealed class FollowUpAgendaItemResponse
    {
        public required int FollowUpActivityId { get; init; }
        public required int LeadId { get; init; }
        public required string Title { get; init; }
        public string? Description { get; init; }
        public required DateTime DueDate { get; init; }
        public required string Status { get; init; }
        public DateTime? CompletedAt { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public required DateTime CreatedAt { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFullName { get; init; }
        public required string LeadType { get; init; }
        public required string LeadStatus { get; init; }
    }

    public sealed class PaginatedFollowUpAgendaResponse
    {
        public required IReadOnlyList<FollowUpAgendaItemResponse> Items { get; init; }
        public required int Page { get; init; }
        public required int PageSize { get; init; }
        public required int TotalCount { get; init; }
        public required int TotalPages { get; init; }
    }

    private sealed class FollowUpAgendaProjection
    {
        public required int FollowUpActivityId { get; init; }
        public required int LeadId { get; init; }
        public required string Title { get; init; }
        public string? Description { get; init; }
        public required DateTime DueDate { get; init; }
        public required string Status { get; init; }
        public DateTime? CompletedAt { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public required DateTime CreatedAt { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFirstName { get; init; }
        public string? LeadMiddleName { get; init; }
        public required string LeadLastName { get; init; }
        public required string LeadType { get; init; }
        public required string LeadStatus { get; init; }
    }

    private sealed class ValidatedFollowUpInput
    {
        public required string Title { get; init; }
        public string? Description { get; init; }
        public required DateTime DueDate { get; init; }
        public required string Status { get; init; }
        public string? AssignedAgentUserId { get; init; }
    }

    public static IEndpointRouteBuilder MapFollowUpActivityEndpoints(this IEndpointRouteBuilder app)
    {
        var followUps = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/follow-ups")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a follow-up activity (Agent only; parent lead must belong to authenticated Agent; AssignedAgentUserId derived from claims)
        followUps.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            CreateFollowUpActivityRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and leadId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var suppliedAgentId = TrimOrNull(request.AssignedAgentUserId);
            if (suppliedAgentId is not null &&
                !string.Equals(suppliedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("AssignedAgentUserId cannot differ from the authenticated Agent's user ID.");
            }

            var effectiveAgentUserId = currentUser.UserId!;
            var (input, errors) = ValidateFollowUpInput(
                request.Title,
                request.Description,
                request.DueDate,
                request.Status ?? FollowUpStatuses.Pending,
                effectiveAgentUserId);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                effectiveAgentUserId,
                cancellationToken);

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

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var now = DateTime.UtcNow;

                var activity = new FollowUpActivity
                {
                    LeadId = leadId,
                    Title = input!.Title,
                    Description = input.Description,
                    DueDate = input.DueDate,
                    Status = input.Status,
                    CompletedAt = ResolveCompletedAt(currentStatus: null, currentCompletedAt: null, input.Status, now),
                    AssignedAgentUserId = effectiveAgentUserId,
                    CreatedAt = now
                };

                db.FollowUpActivities.Add(activity);
                await db.SaveChangesAsync(ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.FollowUpCreated,
                        AuditEntityTypes.FollowUpActivity,
                        activity.FollowUpActivityId.ToString(),
                        $"{activity.Title} (Lead #{leadId})",
                        $"Scheduled follow-up '{activity.Title}' for Lead #{leadId}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["LeadId"] = activity.LeadId,
                            ["Title"] = activity.Title,
                            ["Description"] = activity.Description,
                            ["DueDate"] = activity.DueDate,
                            ["Status"] = activity.Status,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{leadId}/follow-ups/{activity.FollowUpActivityId}",
                    ToResponse(activity)
                );
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List follow-up activities for a specific lead (Admin: read-only all; Agent: own assigned lead only)
        followUps.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and leadId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var activityList = await db.FollowUpActivities
                .AsNoTracking()
                .Where(fa => fa.LeadId == leadId)
                .OrderBy(fa => fa.DueDate)
                .ThenBy(fa => fa.FollowUpActivityId)
                .ToListAsync(cancellationToken);

            return Results.Ok(activityList.Select(ToResponse));
        });

        // 3. Retrieve a specific follow-up activity by ID (Admin: read-only all; Agent: own assigned lead only)
        followUps.MapGet("/{followUpId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int followUpId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || followUpId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and followUpId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var activity = await db.FollowUpActivities
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    fa => fa.FollowUpActivityId == followUpId && fa.LeadId == leadId,
                    cancellationToken);

            if (activity is null)
            {
                return Results.NotFound(new
                {
                    message = $"Follow-up activity with ID {followUpId} does not exist for Lead {leadId}."
                });
            }

            return Results.Ok(ToResponse(activity));
        });

        // 4. Update editable follow-up fields (Agent only; parent lead must belong to authenticated Agent; AssignedAgentUserId derived from claims)
        followUps.MapPut("/{followUpId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int followUpId,
            UpdateFollowUpActivityRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || followUpId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and followUpId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var suppliedAgentId = TrimOrNull(request.AssignedAgentUserId);
            if (suppliedAgentId is not null &&
                !string.Equals(suppliedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("AssignedAgentUserId cannot differ from the authenticated Agent's user ID.");
            }

            var effectiveAgentUserId = currentUser.UserId!;
            var (input, errors) = ValidateFollowUpInput(
                request.Title,
                request.Description,
                request.DueDate,
                request.Status,
                effectiveAgentUserId);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                effectiveAgentUserId,
                cancellationToken);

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

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var activity = await db.FollowUpActivities
                    .FirstOrDefaultAsync(
                        fa => fa.FollowUpActivityId == followUpId && fa.LeadId == leadId,
                        ct);

                if (activity is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Follow-up activity with ID {followUpId} does not exist for Lead {leadId}."
                    });
                }

                var now = DateTime.UtcNow;
                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["Title"] = activity.Title,
                    ["Description"] = activity.Description,
                    ["DueDate"] = activity.DueDate,
                    ["Status"] = activity.Status,
                };

                // FollowUpActivityId, LeadId, CompletedAt, AssignedAgentUserId, and CreatedAt remain server-controlled.
                activity.CompletedAt = ResolveCompletedAt(
                    activity.Status,
                    activity.CompletedAt,
                    input!.Status,
                    now);
                activity.Title = input.Title;
                activity.Description = input.Description;
                activity.DueDate = input.DueDate;
                activity.Status = input.Status;
                activity.AssignedAgentUserId = effectiveAgentUserId;

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.FollowUpUpdated,
                        AuditEntityTypes.FollowUpActivity,
                        activity.FollowUpActivityId.ToString(),
                        $"{activity.Title} (Lead #{leadId})",
                        $"Updated follow-up '{activity.Title}' for Lead #{leadId}.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["Title"] = activity.Title,
                            ["Description"] = activity.Description,
                            ["DueDate"] = activity.DueDate,
                            ["Status"] = activity.Status,
                        }),
                    ct);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(activity));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Update the activity status and manage CompletedAt (Agent only; parent lead must belong to authenticated Agent)
        followUps.MapPatch("/{followUpId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int followUpId,
            UpdateFollowUpStatusRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || followUpId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and followUpId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var matchedStatus = MatchStatus(request.Status);
            if (matchedStatus is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["Status"] = $"Status must be one of: {string.Join(", ", FollowUpStatuses.All)}."
                    }
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                cancellationToken);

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

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var activity = await db.FollowUpActivities
                    .FirstOrDefaultAsync(
                        fa => fa.FollowUpActivityId == followUpId && fa.LeadId == leadId,
                        ct);

                if (activity is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Follow-up activity with ID {followUpId} does not exist for Lead {leadId}."
                    });
                }

                if (string.Equals(activity.Status, matchedStatus, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Ok(ToResponse(activity));
                }

                var oldStatus = activity.Status;
                var now = DateTime.UtcNow;
                activity.CompletedAt = ResolveCompletedAt(
                    activity.Status,
                    activity.CompletedAt,
                    matchedStatus,
                    now);
                activity.Status = matchedStatus;

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.FollowUpStatusChanged,
                        AuditEntityTypes.FollowUpActivity,
                        activity.FollowUpActivityId.ToString(),
                        $"{activity.Title} (Lead #{leadId})",
                        $"Changed follow-up '{activity.Title}' status from '{oldStatus}' to '{matchedStatus}'.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?> { ["Status"] = matchedStatus }),
                    ct);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(activity));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Delete a follow-up activity (Agent only; parent lead must belong to authenticated Agent)
        followUps.MapDelete("/{followUpId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int followUpId,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || followUpId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and followUpId must be positive integers."
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                cancellationToken);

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

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateLeadAccessAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var activity = await db.FollowUpActivities
                    .FirstOrDefaultAsync(
                        fa => fa.FollowUpActivityId == followUpId && fa.LeadId == leadId,
                        ct);

                if (activity is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Follow-up activity with ID {followUpId} does not exist for Lead {leadId}."
                    });
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["LeadId"] = activity.LeadId,
                    ["Title"] = activity.Title,
                    ["Description"] = activity.Description,
                    ["DueDate"] = activity.DueDate,
                    ["Status"] = activity.Status,
                };

                db.FollowUpActivities.Remove(activity);
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.FollowUpDeleted,
                        AuditEntityTypes.FollowUpActivity,
                        activity.FollowUpActivityId.ToString(),
                        $"{activity.Title} (Lead #{leadId})",
                        $"Deleted follow-up '{activity.Title}' from Lead #{leadId}.",
                        OldValues: oldSnapshot),
                    ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.NoContent();
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        var agenda = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/follow-ups")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 7. Retrieve paginated cross-lead follow-up agenda (Admin: all active leads; Agent: own assigned active leads only)
        agenda.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? status,
            DateTime? dueFrom,
            DateTime? dueTo,
            bool? overdueOnly,
            bool? todayOnly,
            int? leadId,
            string? assignedAgentUserId,
            int? page,
            int? pageSize,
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

            var trimmedAssignedAgentUserId = TrimOrNull(assignedAgentUserId);
            if (currentUser.IsAgent &&
                trimmedAssignedAgentUserId is not null &&
                !string.Equals(trimmedAssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: Agents can only view follow-up activities for their own assigned leads.");
            }

            var errors = new Dictionary<string, string>();

            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                matchedStatus = MatchStatus(status);
                if (matchedStatus is null)
                {
                    errors["status"] = $"status must be one of: {string.Join(", ", FollowUpStatuses.All)}.";
                }
            }

            DateTime? dueFromUtc = dueFrom.HasValue ? NormalizeToUtc(dueFrom.Value) : null;
            DateTime? dueToUtc = dueTo.HasValue ? NormalizeToUtc(dueTo.Value) : null;

            if (dueFromUtc.HasValue && dueToUtc.HasValue && dueFromUtc.Value > dueToUtc.Value)
            {
                errors["dueFrom"] = "dueFrom cannot be later than dueTo.";
            }

            var isOverdueOnly = overdueOnly == true;
            var isTodayOnly = todayOnly == true;

            if (isOverdueOnly && isTodayOnly)
            {
                errors["overdueOnly"] = "overdueOnly and todayOnly cannot both be true.";
            }

            if ((isOverdueOnly || isTodayOnly) && (dueFromUtc.HasValue || dueToUtc.HasValue))
            {
                errors["dueFrom"] = "dueFrom and dueTo cannot be combined with overdueOnly or todayOnly.";
            }

            if (isOverdueOnly &&
                matchedStatus is not null &&
                !string.Equals(matchedStatus, FollowUpStatuses.Pending, StringComparison.OrdinalIgnoreCase))
            {
                errors["status"] = "overdueOnly can only be used with status 'Pending' or without a status filter.";
            }

            if (leadId.HasValue && leadId.Value <= 0)
            {
                errors["leadId"] = "leadId must be a positive integer.";
            }

            if (trimmedAssignedAgentUserId is not null && trimmedAssignedAgentUserId.Length > 450)
            {
                errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
            }

            TryValidateAgendaPagination(
                page,
                pageSize,
                out var effectivePage,
                out var effectivePageSize,
                out var skipCount,
                errors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.FollowUpActivities
                .AsNoTracking()
                .Where(fa => fa.Lead.IsActive);

            // Always apply ownership/agent scope before counting and pagination.
            if (currentUser.IsAgent)
            {
                var currentAgentUserId = currentUser.UserId!;
                query = query.Where(fa => fa.Lead.AssignedAgentUserId == currentAgentUserId);
            }
            else if (trimmedAssignedAgentUserId is not null)
            {
                query = query.Where(fa => fa.Lead.AssignedAgentUserId == trimmedAssignedAgentUserId);
            }

            if (leadId.HasValue)
            {
                var targetLeadId = leadId.Value;
                query = query.Where(fa => fa.LeadId == targetLeadId);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(fa => fa.Status == matchedStatus);
            }

            var utcNow = DateTime.UtcNow;
            if (isOverdueOnly)
            {
                query = query.Where(fa =>
                    fa.Status == FollowUpStatuses.Pending &&
                    fa.DueDate < utcNow);
            }
            else if (isTodayOnly)
            {
                var utcTodayStart = utcNow.Date;
                var utcTomorrowStart = utcTodayStart.AddDays(1);
                query = query.Where(fa =>
                    fa.DueDate >= utcTodayStart &&
                    fa.DueDate < utcTomorrowStart);
            }
            else
            {
                if (dueFromUtc.HasValue)
                {
                    var fromUtc = dueFromUtc.Value;
                    query = query.Where(fa => fa.DueDate >= fromUtc);
                }

                if (dueToUtc.HasValue)
                {
                    var toUtc = dueToUtc.Value;
                    query = query.Where(fa => fa.DueDate <= toUtc);
                }
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalPages = CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedFollowUpAgendaResponse
                {
                    Items = Array.Empty<FollowUpAgendaItemResponse>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var projectedItems = await query
                .OrderBy(fa => fa.DueDate)
                .ThenBy(fa => fa.FollowUpActivityId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .Select(fa => new FollowUpAgendaProjection
                {
                    FollowUpActivityId = fa.FollowUpActivityId,
                    LeadId = fa.LeadId,
                    Title = fa.Title,
                    Description = fa.Description,
                    DueDate = fa.DueDate,
                    Status = fa.Status,
                    CompletedAt = fa.CompletedAt,
                    AssignedAgentUserId = fa.AssignedAgentUserId,
                    CreatedAt = fa.CreatedAt,
                    LeadCode = fa.Lead.LeadCode,
                    LeadFirstName = fa.Lead.FirstName,
                    LeadMiddleName = fa.Lead.MiddleName,
                    LeadLastName = fa.Lead.LastName,
                    LeadType = fa.Lead.LeadType,
                    LeadStatus = fa.Lead.Status
                })
                .ToListAsync(cancellationToken);

            var items = projectedItems
                .Select(ToAgendaItemResponse)
                .ToList();

            return Results.Ok(new PaginatedFollowUpAgendaResponse
            {
                Items = items,
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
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
            return Forbidden("Forbidden: only Agents can create, update, or delete follow-up activities.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    // Follow-up activities are allowed for both Buyer and Seller leads as long as the lead exists and is active.
    private static async Task<IResult?> ValidateLeadAccessAsync(
        TenantCRMdbContext db,
        int leadId,
        IAuthenticatedUserAccessor currentUser,
        bool forWrite,
        CancellationToken cancellationToken)
    {
        var lead = await db.Leads
            .AsNoTracking()
            .Select(l => new
            {
                l.LeadId,
                l.Status,
                l.AssignedAgentUserId,
                l.IsActive
            })
            .FirstOrDefaultAsync(l => l.LeadId == leadId && l.IsActive, cancellationToken);

        if (lead is null)
        {
            return Results.NotFound(new
            {
                message = $"Lead with ID {leadId} does not exist."
            });
        }

        if (currentUser.IsAgent &&
            !string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
        {
            return Forbidden("Forbidden: you can only access follow-up activities for leads assigned to you.");
        }

        if (forWrite &&
            (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new
            {
                message = $"Cannot modify follow-up activities for Lead {leadId} because its status is '{lead.Status}'."
            });
        }

        return null;
    }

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
                        message = "Concurrency conflict: another concurrent update modified the follow-up activity or related records. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the follow-up activity was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the follow-up activity update due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the follow-up activity update due to concurrent modifications."
        });
    }

    private static bool IsTransientSerializationDeadlock(Exception ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

    // Follows LeadEndpoints.cs: verifies that the target MasterCRM user exists, belongs to the
    // specified company, is active, is not currently locked out, and holds the Agent role.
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
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for follow-up assignment."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for follow-up assignment."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for follow-up assignment."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for follow-up assignment."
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

    private static (ValidatedFollowUpInput? Input, Dictionary<string, string> Errors) ValidateFollowUpInput(
        string? rawTitle,
        string? rawDescription,
        DateTime? rawDueDate,
        string? rawStatus,
        string? rawAssignedAgentUserId)
    {
        var errors = new Dictionary<string, string>();

        var title = rawTitle?.Trim() ?? string.Empty;
        var description = TrimOrNull(rawDescription);
        var assignedAgentUserId = TrimOrNull(rawAssignedAgentUserId);

        if (title.Length == 0)
        {
            errors["Title"] = "Title is required.";
        }
        else if (title.Length > 200)
        {
            errors["Title"] = "Title cannot exceed 200 characters.";
        }

        if (description is not null && description.Length > 1000)
        {
            errors["Description"] = "Description cannot exceed 1000 characters.";
        }

        if (assignedAgentUserId is not null && assignedAgentUserId.Length > 450)
        {
            errors["AssignedAgentUserId"] = "AssignedAgentUserId cannot exceed 450 characters.";
        }

        DateTime dueDateUtc = default;
        if (!rawDueDate.HasValue)
        {
            errors["DueDate"] = "DueDate is required.";
        }
        else
        {
            dueDateUtc = NormalizeToUtc(rawDueDate.Value);
        }

        var matchedStatus = MatchStatus(rawStatus);
        if (matchedStatus is null)
        {
            errors["Status"] = $"Status must be one of: {string.Join(", ", FollowUpStatuses.All)}.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedFollowUpInput
        {
            Title = title,
            Description = description,
            DueDate = dueDateUtc,
            Status = matchedStatus!,
            AssignedAgentUserId = assignedAgentUserId
        }, errors);
    }

    private static DateTime? ResolveCompletedAt(
        string? currentStatus,
        DateTime? currentCompletedAt,
        string newStatus,
        DateTime utcNow)
    {
        if (!string.Equals(newStatus, FollowUpStatuses.Completed, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(currentStatus, FollowUpStatuses.Completed, StringComparison.OrdinalIgnoreCase))
        {
            return currentCompletedAt ?? utcNow;
        }

        return utcNow;
    }

    private static string? MatchStatus(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return FollowUpStatuses.All.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;

    private static FollowUpActivityResponse ToResponse(FollowUpActivity activity) => new()
    {
        FollowUpActivityId = activity.FollowUpActivityId,
        LeadId = activity.LeadId,
        Title = activity.Title,
        Description = activity.Description,
        DueDate = SpecifyUtc(activity.DueDate),
        Status = activity.Status,
        CompletedAt = SpecifyUtc(activity.CompletedAt),
        AssignedAgentUserId = activity.AssignedAgentUserId,
        CreatedAt = SpecifyUtc(activity.CreatedAt)
    };

    private static FollowUpAgendaItemResponse ToAgendaItemResponse(FollowUpAgendaProjection item) => new()
    {
        FollowUpActivityId = item.FollowUpActivityId,
        LeadId = item.LeadId,
        Title = item.Title,
        Description = item.Description,
        DueDate = SpecifyUtc(item.DueDate),
        Status = item.Status,
        CompletedAt = SpecifyUtc(item.CompletedAt),
        AssignedAgentUserId = item.AssignedAgentUserId,
        CreatedAt = SpecifyUtc(item.CreatedAt),
        LeadCode = item.LeadCode,
        LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(item.LeadFirstName, item.LeadMiddleName, item.LeadLastName),
        LeadType = item.LeadType,
        LeadStatus = item.LeadStatus
    };

    internal static bool TryValidateAgendaPagination(
        int? page,
        int? pageSize,
        out int effectivePage,
        out int effectivePageSize,
        out int skipCount,
        IDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        var errorCountBefore = errors.Count;

        effectivePage = page ?? DefaultAgendaPage;
        if (effectivePage < 1)
        {
            errors["page"] = "page must be greater than or equal to 1.";
        }

        effectivePageSize = pageSize ?? DefaultAgendaPageSize;
        if (effectivePageSize < 1 || effectivePageSize > MaxAgendaPageSize)
        {
            errors["pageSize"] = $"pageSize must be between 1 and {MaxAgendaPageSize}.";
        }

        long skip = 0;
        if (effectivePage >= 1 && effectivePageSize >= 1 && effectivePageSize <= MaxAgendaPageSize)
        {
            skip = ((long)effectivePage - 1L) * effectivePageSize;
            if (skip > int.MaxValue)
            {
                errors["page"] = "page is too large for the specified pageSize.";
            }
        }

        if (errors.Count > errorCountBefore)
        {
            skipCount = 0;
            return false;
        }

        skipCount = (int)skip;
        return true;
    }

    internal static int CalculateTotalPages(int totalCount, int pageSize)
    {
        if (totalCount <= 0 || pageSize <= 0)
        {
            return 0;
        }

        return (totalCount / pageSize) + (totalCount % pageSize > 0 ? 1 : 0);
    }
}

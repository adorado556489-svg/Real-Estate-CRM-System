using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class AuditLogEndpoints
{
    public static IEndpointRouteBuilder MapAuditLogEndpoints(this IEndpointRouteBuilder app)
    {
        var auditLogs = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}/audit-logs")
            .RequireAuthorization(AuthPolicies.AdminOnly)
            .RequireCompanyRouteMatch();

        // Append-only read endpoints (GET list + GET detail). No POST/PUT/PATCH/DELETE exposed.
        auditLogs.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            int? page,
            int? pageSize,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? actorUserId,
            string? entityType,
            string? action,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = AuditLogRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            var (validatedQuery, errors) = AuditLogRules.ValidateQuery(
                page, pageSize, dateFrom, dateTo, actorUserId, entityType, action, search);
            if (errors.Count > 0 || validatedQuery is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var (createdDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = createdDb!;

            var query = tenantDb.AuditLogs.AsNoTracking();

            if (validatedQuery.UtcStart.HasValue)
            {
                query = query.Where(a => a.CreatedAtUtc >= validatedQuery.UtcStart.Value);
            }

            if (validatedQuery.UtcEndExclusive.HasValue)
            {
                query = query.Where(a => a.CreatedAtUtc < validatedQuery.UtcEndExclusive.Value);
            }

            if (!string.IsNullOrEmpty(validatedQuery.ActorUserId))
            {
                query = query.Where(a => a.ActorUserId == validatedQuery.ActorUserId);
            }

            if (!string.IsNullOrEmpty(validatedQuery.EntityType))
            {
                query = query.Where(a => a.EntityType == validatedQuery.EntityType);
            }

            if (!string.IsNullOrEmpty(validatedQuery.Action))
            {
                query = query.Where(a => a.Action == validatedQuery.Action);
            }

            if (!string.IsNullOrEmpty(validatedQuery.Search))
            {
                string pattern = $"%{UserEndpoints.EscapeLikePattern(validatedQuery.Search)}%";
                query = query.Where(a =>
                    EF.Functions.Like(a.Description, pattern, "\\") ||
                    (a.EntityDisplayLabel != null && EF.Functions.Like(a.EntityDisplayLabel, pattern, "\\")) ||
                    EF.Functions.Like(a.EntityId, pattern, "\\") ||
                    EF.Functions.Like(a.ActorDisplayName, pattern, "\\") ||
                    (a.ActorEmail != null && EF.Functions.Like(a.ActorEmail, pattern, "\\")));
            }

            int totalCount = await query.CountAsync(cancellationToken);
            int totalPages = totalCount == 0
                ? 0
                : (int)Math.Ceiling(totalCount / (double)validatedQuery.PageSize);

            var items = await query
                .OrderByDescending(a => a.CreatedAtUtc)
                .ThenByDescending(a => a.AuditLogId)
                .Skip((validatedQuery.Page - 1) * validatedQuery.PageSize)
                .Take(validatedQuery.PageSize)
                .Select(a => new AuditLogListItemResponse
                {
                    AuditLogId = a.AuditLogId,
                    ActorUserId = a.ActorUserId,
                    ActorDisplayName = a.ActorDisplayName,
                    ActorEmail = a.ActorEmail,
                    ActorRole = a.ActorRole,
                    Action = a.Action,
                    EntityType = a.EntityType,
                    EntityId = a.EntityId,
                    EntityDisplayLabel = a.EntityDisplayLabel,
                    Description = a.Description,
                    HasFieldChanges = !string.IsNullOrEmpty(a.OldValues) || !string.IsNullOrEmpty(a.NewValues),
                    CreatedAtUtc = DateTime.SpecifyKind(a.CreatedAtUtc, DateTimeKind.Utc)
                })
                .ToListAsync(cancellationToken);

            var availableActors = await LoadActorOptionsAsync(tenantDb, masterDb, companyId, cancellationToken);

            return Results.Ok(new PaginatedAuditLogsResponse
            {
                Items = items,
                Page = validatedQuery.Page,
                PageSize = validatedQuery.PageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                AvailableActors = availableActors
            });
        });

        auditLogs.MapGet("/{auditLogId:long}", async (
            int companyId,
            int companyDatabaseId,
            long auditLogId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = AuditLogRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || auditLogId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and auditLogId must be positive integers."
                });
            }

            var (createdDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var tenantDb = createdDb!;

            var item = await tenantDb.AuditLogs
                .AsNoTracking()
                .Where(a => a.AuditLogId == auditLogId)
                .Select(a => new AuditLogDetailResponse
                {
                    AuditLogId = a.AuditLogId,
                    ActorUserId = a.ActorUserId,
                    ActorDisplayName = a.ActorDisplayName,
                    ActorEmail = a.ActorEmail,
                    ActorRole = a.ActorRole,
                    Action = a.Action,
                    EntityType = a.EntityType,
                    EntityId = a.EntityId,
                    EntityDisplayLabel = a.EntityDisplayLabel,
                    Description = a.Description,
                    OldValues = a.OldValues,
                    NewValues = a.NewValues,
                    CreatedAtUtc = DateTime.SpecifyKind(a.CreatedAtUtc, DateTimeKind.Utc)
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (item is null)
            {
                return Results.NotFound(new
                {
                    message = $"Audit log with ID {auditLogId} does not exist."
                });
            }

            return Results.Ok(item);
        });

        return app;
    }

    private static async Task<IReadOnlyList<AuditLogActorOptionResponse>> LoadActorOptionsAsync(
        TenantCRMdbContext tenantDb,
        MasterCRMdbContext masterDb,
        int companyId,
        CancellationToken cancellationToken)
    {
        var companyUsers = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email
            })
            .ToListAsync(cancellationToken);

        var actorsById = new Dictionary<string, AuditLogActorOptionResponse>(StringComparer.Ordinal);
        foreach (var u in companyUsers)
        {
            string fullName = PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName);
            string displayName = AuditLogRules.ResolveActorFallbackName(fullName, u.Email, u.Id);
            actorsById[u.Id] = new AuditLogActorOptionResponse
            {
                UserId = u.Id,
                DisplayName = displayName,
                Email = u.Email
            };
        }

        // Preserve historical actors recorded in this tenant's audit log even if the MasterCRM user was removed.
        var loggedActors = await tenantDb.AuditLogs
            .AsNoTracking()
            .GroupBy(a => a.ActorUserId)
            .Select(g => new
            {
                ActorUserId = g.Key,
                DisplayName = g.OrderByDescending(x => x.AuditLogId).Select(x => x.ActorDisplayName).FirstOrDefault(),
                Email = g.OrderByDescending(x => x.AuditLogId).Select(x => x.ActorEmail).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        foreach (var logged in loggedActors)
        {
            if (string.IsNullOrWhiteSpace(logged.ActorUserId) || actorsById.ContainsKey(logged.ActorUserId))
            {
                continue;
            }

            actorsById[logged.ActorUserId] = new AuditLogActorOptionResponse
            {
                UserId = logged.ActorUserId,
                DisplayName = AuditLogRules.ResolveActorFallbackName(logged.DisplayName, logged.Email, logged.ActorUserId),
                Email = logged.Email
            };
        }

        return actorsById.Values
            .OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.UserId, StringComparer.Ordinal)
            .ToList();
    }

    private static IResult ToHttpResult(AuditLogRules.AuditDecision decision)
    {
        if (decision.StatusCode == StatusCodes.Status401Unauthorized)
        {
            return Results.Unauthorized();
        }

        return Results.Json(
            new { message = decision.ErrorMessage ?? "Forbidden." },
            statusCode: decision.StatusCode);
    }
}

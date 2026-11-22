using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.api.Auth;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class LeadEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;

    // Client-editable fields for creating a lead.
    // Server-controlled fields (LeadId, CreatedAt, UpdatedAt, AssignedAt, IsActive) are excluded.
    public sealed class CreateLeadRequest
    {
        public string? LeadCode { get; set; }

        public string? LeadType { get; set; }

        public string? FirstName { get; set; }

        public string? LastName { get; set; }

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Status { get; set; } = LeadStatuses.New;

        public string? Source { get; set; }

        public string? Notes { get; set; }

        public string? AssignedAgentUserId { get; set; }
    }

    // Client-editable fields for updating an existing lead.
    // Server-controlled fields (LeadId, CreatedAt, UpdatedAt, AssignedAt, IsActive) are excluded.
    public sealed class UpdateLeadRequest
    {
        public string? LeadCode { get; set; }

        public string? LeadType { get; set; }

        public string? FirstName { get; set; }

        public string? LastName { get; set; }

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Status { get; set; }

        public string? Source { get; set; }

        public string? Notes { get; set; }

        public string? AssignedAgentUserId { get; set; }
    }

    public sealed class AssignLeadRequest
    {
        public string? AssignedAgentUserId { get; set; }
    }

    public sealed class LeadResponse
    {
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadType { get; init; }
        public required string FirstName { get; init; }
        public required string LastName { get; init; }
        public string? Email { get; init; }
        public string? PhoneNumber { get; init; }
        public required string Status { get; init; }
        public string? Source { get; init; }
        public string? Notes { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public DateTime? AssignedAt { get; init; }
        public required bool IsActive { get; init; }
        public required DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
    }

    private sealed class ValidatedLeadInput
    {
        public required string LeadCode { get; init; }
        public required string LeadType { get; init; }
        public required string FirstName { get; init; }
        public required string LastName { get; init; }
        public string? Email { get; init; }
        public string? PhoneNumber { get; init; }
        public required string Status { get; init; }
        public string? Source { get; init; }
        public string? Notes { get; init; }
        public string? AssignedAgentUserId { get; init; }
    }

    public static IEndpointRouteBuilder MapLeadEndpoints(this IEndpointRouteBuilder app)
    {
        var leads = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a new lead (Agent only; AssignedAgentUserId is derived from authenticated Agent claims)
        leads.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            CreateLeadRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var suppliedAgentId = TrimOrNull(request.AssignedAgentUserId);
            if (suppliedAgentId is not null &&
                !string.Equals(suppliedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Agents cannot create a lead assigned to another user.");
            }

            var (input, errors) = ValidateLeadInput(
                request.LeadCode,
                request.LeadType,
                request.FirstName,
                request.LastName,
                request.Email,
                request.PhoneNumber,
                request.Status,
                request.Source,
                request.Notes,
                currentUser.UserId);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var effectiveAgentUserId = currentUser.UserId!;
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

            var codeExists = await db.Leads
                .AnyAsync(l => l.LeadCode == input!.LeadCode, cancellationToken);

            if (codeExists)
            {
                return Results.Conflict(new { message = $"A lead with LeadCode '{input!.LeadCode}' already exists." });
            }

            var now = DateTime.UtcNow;
            var lead = new Lead
            {
                LeadCode = input!.LeadCode,
                LeadType = input.LeadType,
                FirstName = input.FirstName,
                LastName = input.LastName,
                Email = input.Email,
                PhoneNumber = input.PhoneNumber,
                Status = input.Status,
                Source = input.Source,
                Notes = input.Notes,
                AssignedAgentUserId = effectiveAgentUserId,
                AssignedAt = now,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = null
            };

            db.Leads.Add(lead);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
            {
                return Results.Conflict(new { message = $"A lead with LeadCode '{input.LeadCode}' already exists." });
            }

            return Results.Created(
                $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{lead.LeadId}",
                ToResponse(lead)
            );
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. Retrieve active leads (Admin: all company leads; Agent: own assigned leads only)
        leads.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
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
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.Leads
                .AsNoTracking()
                .Where(l => l.IsActive);

            if (currentUser.IsAgent)
            {
                query = query.Where(l => l.AssignedAgentUserId == currentUser.UserId);
            }

            var leadList = await query
                .OrderBy(l => l.LeadId)
                .ToListAsync(cancellationToken);

            return Results.Ok(leadList.Select(ToResponse));
        });

        // 3. Retrieve a specific active lead by ID (Admin: any company lead; Agent: own assigned lead only)
        leads.MapGet("/{leadId:int}", async (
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
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var lead = await db.Leads
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.LeadId == leadId && l.IsActive, cancellationToken);

            if (lead == null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only access leads assigned to you.");
            }

            return Results.Ok(ToResponse(lead));
        });

        // 4. Update lead information (Agent only; own assigned leads only; AssignedAgentUserId immutable here)
        leads.MapPut("/{leadId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            UpdateLeadRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var suppliedAgentId = TrimOrNull(request.AssignedAgentUserId);
            if (suppliedAgentId is not null &&
                !string.Equals(suppliedAgentId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Agents cannot change AssignedAgentUserId or reassign leads.");
            }

            var (input, errors) = ValidateLeadInput(
                request.LeadCode,
                request.LeadType,
                request.FirstName,
                request.LastName,
                request.Email,
                request.PhoneNumber,
                request.Status,
                request.Source,
                request.Notes,
                currentUser.UserId);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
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
                var lead = await db.Leads
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                if (lead == null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
                }

                if (!string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                {
                    await transaction.RollbackAsync(ct);
                    return Forbidden("Forbidden: you can only update leads assigned to you.");
                }

                if (!lead.IsActive)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Lead with ID {leadId} is archived and cannot be edited."
                    });
                }

                // Prevent changing LeadType when existing child records belong to the previous LeadType.
                if (!string.Equals(lead.LeadType, input!.LeadType, StringComparison.Ordinal))
                {
                    if (input.LeadType != LeadTypes.Buyer)
                    {
                        var hasBuyerInquiries = await db.BuyerInquiries
                            .AsNoTracking()
                            .AnyAsync(bi => bi.LeadId == leadId, ct);

                        if (hasBuyerInquiries)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot change LeadType from '{lead.LeadType}' to '{input.LeadType}' because Lead {leadId} has existing buyer inquiries."
                            });
                        }

                        var hasViewingAppointments = await db.ViewingAppointments
                            .AsNoTracking()
                            .AnyAsync(va => va.LeadId == leadId, ct);

                        if (hasViewingAppointments)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot change LeadType from '{lead.LeadType}' to '{input.LeadType}' because Lead {leadId} has existing viewing appointments."
                            });
                        }

                        var hasSalesOpportunities = await db.SalesOpportunities
                            .AsNoTracking()
                            .AnyAsync(so => so.LeadId == leadId, ct);

                        if (hasSalesOpportunities)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot change LeadType from '{lead.LeadType}' to '{input.LeadType}' because Lead {leadId} has existing sales opportunities."
                            });
                        }
                    }

                    if (input.LeadType != LeadTypes.Seller)
                    {
                        var hasPropertySubmissions = await db.PropertySubmissions
                            .AsNoTracking()
                            .AnyAsync(ps => ps.LeadId == leadId, ct);

                        if (hasPropertySubmissions)
                        {
                            await transaction.RollbackAsync(ct);
                            return Results.Conflict(new
                            {
                                message = $"Cannot change LeadType from '{lead.LeadType}' to '{input.LeadType}' because Lead {leadId} has existing property submissions."
                            });
                        }
                    }
                }

                if (!string.Equals(lead.Status, input.Status, StringComparison.Ordinal) &&
                    (input.Status == LeadStatuses.Closed || input.Status == LeadStatuses.Lost))
                {
                    var blockingResult = await ValidateNoBlockingDownstreamRecordsForStatusTransitionAsync(
                        db, leadId, input.Status, ct);

                    if (blockingResult is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return blockingResult;
                    }
                }

                var codeUsedByAnotherLead = await db.Leads
                    .AnyAsync(l => l.LeadCode == input.LeadCode && l.LeadId != leadId, ct);

                if (codeUsedByAnotherLead)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new { message = $"A lead with LeadCode '{input.LeadCode}' already exists." });
                }

                var now = DateTime.UtcNow;

                // Server-controlled and assignment fields (LeadId, CreatedAt, IsActive, AssignedAgentUserId, AssignedAt) remain unchanged.
                lead.LeadCode = input.LeadCode;
                lead.LeadType = input.LeadType;
                lead.FirstName = input.FirstName;
                lead.LastName = input.LastName;
                lead.Email = input.Email;
                lead.PhoneNumber = input.PhoneNumber;
                lead.Status = input.Status;
                lead.Source = input.Source;
                lead.Notes = input.Notes;
                lead.UpdatedAt = now;

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                {
                    await transaction.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                    return Results.Conflict(new { message = $"A lead with LeadCode '{input.LeadCode}' already exists." });
                }

                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Archive a lead (Agent only; own assigned leads only; soft archive: IsActive = false)
        leads.MapPatch("/{leadId:int}/archive", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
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
                var lead = await db.Leads
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                if (lead == null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
                }

                if (!string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
                {
                    await transaction.RollbackAsync(ct);
                    return Forbidden("Forbidden: you can only archive leads assigned to you.");
                }

                if (!lead.IsActive)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Ok(ToResponse(lead));
                }

                var blockingResult = await ValidateNoBlockingDownstreamRecordsForArchiveAsync(db, leadId, ct);
                if (blockingResult is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return blockingResult;
                }

                lead.IsActive = false;
                lead.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Assign or reassign a lead to an agent using MasterCRM user ID (Admin only)
        leads.MapPatch("/{leadId:int}/assign", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            AssignLeadRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAdminAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
            }

            var agentUserId = TrimOrNull(request?.AssignedAgentUserId);
            if (agentUserId is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["AssignedAgentUserId"] = "AssignedAgentUserId is required."
                    }
                });
            }

            if (agentUserId.Length > 450)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["AssignedAgentUserId"] = "AssignedAgentUserId cannot exceed 450 characters."
                    }
                });
            }

            var agentError = await ValidateAgentEligibilityAsync(masterDb, companyId, agentUserId, cancellationToken);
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
                var lead = await db.Leads
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                if (lead == null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
                }

                if (!lead.IsActive)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Lead with ID {leadId} is archived and cannot be assigned."
                    });
                }

                var now = DateTime.UtcNow;
                lead.AssignedAgentUserId = agentUserId;
                lead.AssignedAt = now;
                lead.UpdatedAt = now;

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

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

    private static IResult? VerifyAdminAccess(
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId)
    {
        var memberError = VerifyCompanyMemberAccess(currentUser, routeCompanyId);
        if (memberError is not null)
        {
            return memberError;
        }

        if (!currentUser.IsAdmin)
        {
            return Forbidden("Forbidden: only Administrators can assign or reassign leads.");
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
            return Forbidden("Forbidden: only Agents can create, update, or archive leads.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult?> ValidateNoBlockingDownstreamRecordsForArchiveAsync(
        TenantCRMdbContext db,
        int leadId,
        CancellationToken cancellationToken)
    {
        // ViewingAppointment does not have an IsActive column; Scheduled/Confirmed appointments block archival.
        var hasActiveViewingAppointment = await db.ViewingAppointments
            .AsNoTracking()
            .AnyAsync(
                va => va.LeadId == leadId
                   && (va.Status == ViewingAppointmentStatuses.Scheduled ||
                       va.Status == ViewingAppointmentStatuses.Confirmed),
                cancellationToken);

        if (hasActiveViewingAppointment)
        {
            return Results.Conflict(new
            {
                message = $"Cannot archive lead with ID {leadId} because it has an active '{ViewingAppointmentStatuses.Scheduled}' or '{ViewingAppointmentStatuses.Confirmed}' viewing appointment."
            });
        }

        return await ValidateNoBlockingOpportunitiesOrOffersAsync(
            db,
            leadId,
            $"archive lead with ID {leadId}",
            cancellationToken);
    }

    private static Task<IResult?> ValidateNoBlockingDownstreamRecordsForStatusTransitionAsync(
        TenantCRMdbContext db,
        int leadId,
        string targetStatus,
        CancellationToken cancellationToken) =>
        ValidateNoBlockingOpportunitiesOrOffersAsync(
            db,
            leadId,
            $"set lead with ID {leadId} to '{targetStatus}'",
            cancellationToken);

    private static async Task<IResult?> ValidateNoBlockingOpportunitiesOrOffersAsync(
        TenantCRMdbContext db,
        int leadId,
        string actionDescription,
        CancellationToken cancellationToken)
    {
        var hasActiveOpenOpportunity = await db.SalesOpportunities
            .AsNoTracking()
            .AnyAsync(
                so => so.LeadId == leadId
                   && so.IsActive
                   && SalesOpportunityStages.Open.Contains(so.Stage),
                cancellationToken);

        if (hasActiveOpenOpportunity)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionDescription} because it has an active open sales opportunity."
            });
        }

        var hasActiveSubmittedOffer = await db.Offers
            .AsNoTracking()
            .AnyAsync(
                o => o.SalesOpportunity.LeadId == leadId
                  && o.IsActive
                  && o.Status == OfferStatuses.Submitted,
                cancellationToken);

        if (hasActiveSubmittedOffer)
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionDescription} because it has an active '{OfferStatuses.Submitted}' offer."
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
                        message = "Concurrency conflict: another concurrent update modified the lead or related records. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the lead was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the lead update due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the lead update due to concurrent modifications."
        });
    }

    private static bool IsTransientSerializationDeadlock(Exception ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

    // Verifies that the target MasterCRM user exists, belongs to the specified company,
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
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for lead assignment."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for lead assignment."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for lead assignment."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for lead assignment."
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

    private static (ValidatedLeadInput? Input, Dictionary<string, string> Errors) ValidateLeadInput(
        string? rawLeadCode,
        string? rawLeadType,
        string? rawFirstName,
        string? rawLastName,
        string? rawEmail,
        string? rawPhoneNumber,
        string? rawStatus,
        string? rawSource,
        string? rawNotes,
        string? rawAssignedAgentUserId)
    {
        var errors = new Dictionary<string, string>();

        var leadCode = rawLeadCode?.Trim() ?? string.Empty;
        var leadType = rawLeadType?.Trim() ?? string.Empty;
        var firstName = rawFirstName?.Trim() ?? string.Empty;
        var lastName = rawLastName?.Trim() ?? string.Empty;
        var status = rawStatus?.Trim() ?? string.Empty;

        var email = TrimOrNull(rawEmail);
        var phoneNumber = TrimOrNull(rawPhoneNumber);
        var source = TrimOrNull(rawSource);
        var notes = TrimOrNull(rawNotes);
        var assignedAgentUserId = TrimOrNull(rawAssignedAgentUserId);

        if (leadCode.Length == 0)
            errors["LeadCode"] = "LeadCode is required.";
        else if (leadCode.Length > 50)
            errors["LeadCode"] = "LeadCode cannot exceed 50 characters.";

        var matchedType = LeadTypes.All.FirstOrDefault(t =>
            string.Equals(t, leadType, StringComparison.OrdinalIgnoreCase));

        if (matchedType is null)
            errors["LeadType"] = $"LeadType must be one of: {string.Join(", ", LeadTypes.All)}.";

        if (firstName.Length == 0)
            errors["FirstName"] = "FirstName is required.";
        else if (firstName.Length > 100)
            errors["FirstName"] = "FirstName cannot exceed 100 characters.";

        if (lastName.Length == 0)
            errors["LastName"] = "LastName is required.";
        else if (lastName.Length > 100)
            errors["LastName"] = "LastName cannot exceed 100 characters.";

        if (email is null && phoneNumber is null)
        {
            errors["Contact"] = "At least one of Email or PhoneNumber must be provided.";
        }

        if (email is not null)
        {
            if (email.Length > 256)
                errors["Email"] = "Email cannot exceed 256 characters.";
            else if (!new EmailAddressAttribute().IsValid(email))
                errors["Email"] = "Email is not a valid email address.";
        }

        if (phoneNumber is not null && phoneNumber.Length > 30)
            errors["PhoneNumber"] = "PhoneNumber cannot exceed 30 characters.";

        var matchedStatus = LeadStatuses.All.FirstOrDefault(s =>
            string.Equals(s, status, StringComparison.OrdinalIgnoreCase));

        if (matchedStatus is null)
            errors["Status"] = $"Status must be one of: {string.Join(", ", LeadStatuses.All)}.";

        if (source is not null && source.Length > 50)
            errors["Source"] = "Source cannot exceed 50 characters.";

        if (notes is not null && notes.Length > 1000)
            errors["Notes"] = "Notes cannot exceed 1000 characters.";

        if (assignedAgentUserId is not null && assignedAgentUserId.Length > 450)
            errors["AssignedAgentUserId"] = "AssignedAgentUserId cannot exceed 450 characters.";

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedLeadInput
        {
            LeadCode = leadCode,
            LeadType = matchedType!,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            PhoneNumber = phoneNumber,
            Status = matchedStatus!,
            Source = source,
            Notes = notes,
            AssignedAgentUserId = assignedAgentUserId
        }, errors);
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool IsDuplicateKeyError(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    private static LeadResponse ToResponse(Lead lead) => new()
    {
        LeadId = lead.LeadId,
        LeadCode = lead.LeadCode,
        LeadType = lead.LeadType,
        FirstName = lead.FirstName,
        LastName = lead.LastName,
        Email = lead.Email,
        PhoneNumber = lead.PhoneNumber,
        Status = lead.Status,
        Source = lead.Source,
        Notes = lead.Notes,
        AssignedAgentUserId = lead.AssignedAgentUserId,
        AssignedAt = SpecifyUtc(lead.AssignedAt),
        IsActive = lead.IsActive,
        CreatedAt = SpecifyUtc(lead.CreatedAt),
        UpdatedAt = SpecifyUtc(lead.UpdatedAt)
    };

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;
}

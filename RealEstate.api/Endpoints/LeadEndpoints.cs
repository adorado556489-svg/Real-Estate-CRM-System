using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class LeadEndpoints
{
    private const int MaxSerializableRetries = 5;
    private const int SqlDeadlockErrorNumber = 1205;
    private const int SqlLockTimeoutErrorNumber = 1222;

    // Client-editable fields for creating a lead.
    // Server-controlled fields (LeadId, CreatedAt, UpdatedAt, AssignedAt, IsActive) are excluded.
    public sealed class CreateLeadRequest
    {
        public string? LeadCode { get; set; }

        public string? LeadType { get; set; }

        public string? FirstName { get; set; }

        public string? MiddleName { get; set; }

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

        public string? MiddleName { get; set; }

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
        public string? MiddleName { get; init; }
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
        public bool IsConverted { get; init; }
        public int? CustomerId { get; init; }
        public string? CustomerCode { get; init; }
        public DateTime? ConvertedAt { get; init; }
    }

    private sealed class ValidatedLeadInput
    {
        public required string LeadType { get; init; }
        public required string FirstName { get; init; }
        public string? MiddleName { get; init; }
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

        // 1. Create a new lead (Agent only; AssignedAgentUserId is derived from authenticated Agent claims; Serializable transaction)
        leads.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            CreateLeadRequest request,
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
                request.LeadType,
                request.FirstName,
                request.MiddleName,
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

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Lead,
                    ct);

                var now = DateTime.UtcNow;
                var lead = new Lead
                {
                    LeadCode = leadCode,
                    LeadType = input!.LeadType,
                    FirstName = input.FirstName,
                    MiddleName = input.MiddleName,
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
                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.LeadCreated,
                        AuditEntityTypes.Lead,
                        lead.LeadId.ToString(),
                        $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                        $"Created {lead.LeadType} lead '{lead.LeadCode}'.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["LeadCode"] = lead.LeadCode,
                            ["LeadType"] = lead.LeadType,
                            ["FirstName"] = lead.FirstName,
                            ["MiddleName"] = lead.MiddleName,
                            ["LastName"] = lead.LastName,
                            ["Email"] = lead.Email,
                            ["PhoneNumber"] = lead.PhoneNumber,
                            ["Status"] = lead.Status,
                            ["Source"] = lead.Source,
                            ["Notes"] = lead.Notes,
                            ["AssignedAgentUserId"] = lead.AssignedAgentUserId,
                        }));
                await db.SaveChangesAsync(ct);

                var response = ToResponse(lead);
                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{lead.LeadId}",
                    response);
            }, cancellationToken);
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
                .Select(l => new
                {
                    Lead = l,
                    CustomerId = l.Customer != null ? (int?)l.Customer.CustomerId : null,
                    CustomerCode = l.Customer != null ? l.Customer.CustomerCode : null,
                    ConvertedAt = l.Customer != null ? (DateTime?)l.Customer.ConvertedAt : null
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(leadList.Select(x =>
                ToResponse(x.Lead, x.CustomerId, x.CustomerCode, x.ConvertedAt)));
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

            var item = await db.Leads
                .AsNoTracking()
                .Where(l => l.LeadId == leadId && l.IsActive)
                .Select(l => new
                {
                    Lead = l,
                    CustomerId = l.Customer != null ? (int?)l.Customer.CustomerId : null,
                    CustomerCode = l.Customer != null ? l.Customer.CustomerCode : null,
                    ConvertedAt = l.Customer != null ? (DateTime?)l.Customer.ConvertedAt : null
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (item == null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(item.Lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only access leads assigned to you.");
            }

            return Results.Ok(ToResponse(item.Lead, item.CustomerId, item.CustomerCode, item.ConvertedAt));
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
                request.LeadType,
                request.FirstName,
                request.MiddleName,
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

                var existingCustomer = await db.Customers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.LeadId == leadId, ct);

                // Prevent changing LeadType after conversion or when existing child records belong to the previous LeadType.
                if (!string.Equals(lead.LeadType, input!.LeadType, StringComparison.Ordinal))
                {
                    var typeChangeDecision = LeadConversionRules.EvaluateLeadTypeChange(
                        lead,
                        input.LeadType,
                        existingCustomer is not null);

                    if (!typeChangeDecision.IsAllowed)
                    {
                        await transaction.RollbackAsync(ct);
                        return LeadConversionRules.ToHttpResult(typeChangeDecision);
                    }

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

                var now = DateTime.UtcNow;

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["LeadCode"] = lead.LeadCode,
                    ["LeadType"] = lead.LeadType,
                    ["FirstName"] = lead.FirstName,
                    ["MiddleName"] = lead.MiddleName,
                    ["LastName"] = lead.LastName,
                    ["Email"] = lead.Email,
                    ["PhoneNumber"] = lead.PhoneNumber,
                    ["Status"] = lead.Status,
                    ["Source"] = lead.Source,
                    ["Notes"] = lead.Notes,
                };

                // Server-controlled and assignment fields (LeadId, LeadCode, CreatedAt, IsActive, AssignedAgentUserId, AssignedAt) remain unchanged.
                lead.LeadType = input.LeadType;
                lead.FirstName = input.FirstName;
                lead.MiddleName = input.MiddleName;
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
                    return Results.Conflict(new { message = "Unable to save the lead update due to a database constraint conflict." });
                }

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.LeadUpdated,
                        AuditEntityTypes.Lead,
                        lead.LeadId.ToString(),
                        $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                        $"Updated lead '{lead.LeadCode}'.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["LeadCode"] = lead.LeadCode,
                            ["LeadType"] = lead.LeadType,
                            ["FirstName"] = lead.FirstName,
                            ["MiddleName"] = lead.MiddleName,
                            ["LastName"] = lead.LastName,
                            ["Email"] = lead.Email,
                            ["PhoneNumber"] = lead.PhoneNumber,
                            ["Status"] = lead.Status,
                            ["Source"] = lead.Source,
                            ["Notes"] = lead.Notes,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead, existingCustomer));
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
                    var existingArchivedCustomer = await db.Customers
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.LeadId == leadId, ct);

                    await transaction.RollbackAsync(ct);
                    return Results.Ok(ToResponse(lead, existingArchivedCustomer));
                }

                var hasCustomer = await db.Customers
                    .AsNoTracking()
                    .AnyAsync(c => c.LeadId == leadId, ct);

                var archiveDecision = LeadConversionRules.EvaluateLeadArchive(lead, hasCustomer);
                if (!archiveDecision.IsAllowed)
                {
                    await transaction.RollbackAsync(ct);
                    return LeadConversionRules.ToHttpResult(archiveDecision);
                }

                var blockingResult = await ValidateNoBlockingDownstreamRecordsForArchiveAsync(db, leadId, ct);
                if (blockingResult is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return blockingResult;
                }

                lead.IsActive = false;
                lead.UpdatedAt = DateTime.UtcNow;
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.LeadArchived,
                        AuditEntityTypes.Lead,
                        lead.LeadId.ToString(),
                        $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                        $"Archived lead '{lead.LeadCode}'.",
                        OldValues: new Dictionary<string, object?> { ["IsActive"] = true },
                        NewValues: new Dictionary<string, object?> { ["IsActive"] = false }),
                    ct);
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
            IAuditLogRecorder auditRecorder,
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

                var oldAgentId = lead.AssignedAgentUserId;
                var now = DateTime.UtcNow;
                lead.AssignedAgentUserId = agentUserId;
                lead.AssignedAt = now;
                lead.UpdatedAt = now;

                var existingCustomer = await db.Customers
                    .FirstOrDefaultAsync(c => c.LeadId == leadId, ct);

                if (existingCustomer is not null)
                {
                    existingCustomer.AssignedAgentUserId = agentUserId;
                    existingCustomer.UpdatedAt = now;

                    var customerPayments = await db.CustomerPayments
                        .Where(p => p.CustomerId == existingCustomer.CustomerId)
                        .ToListAsync(ct);

                    foreach (var payment in customerPayments)
                    {
                        payment.AssignedAgentUserId = agentUserId;
                        payment.UpdatedAt = now;
                    }
                }

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.LeadReassigned,
                        AuditEntityTypes.Lead,
                        lead.LeadId.ToString(),
                        $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                        $"Reassigned lead '{lead.LeadCode}' to a company agent.",
                        OldValues: new Dictionary<string, object?> { ["AssignedAgentUserId"] = oldAgentId },
                        NewValues: new Dictionary<string, object?> { ["AssignedAgentUserId"] = agentUserId }),
                    ct);

                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead, existingCustomer));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 7. Restore an archived lead (Admin: any company lead; Agent: own assigned leads only; preserves status/ownership; Serializable transaction)
        leads.MapPatch("/{leadId:int}/restore", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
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

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var lead = await db.Leads
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                var decision = ArchiveRestoreRules.EvaluateLeadRestore(currentUser, companyId, lead);
                if (!decision.IsAllowed)
                {
                    await transaction.RollbackAsync(ct);
                    return ArchiveRestoreRules.ToHttpResult(decision);
                }

                ArchiveRestoreRules.ApplyRestore(lead!, DateTime.UtcNow);
                var existingCustomer = await db.Customers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.LeadId == leadId, ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.LeadRestored,
                        AuditEntityTypes.Lead,
                        lead!.LeadId.ToString(),
                        $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                        $"Restored archived lead '{lead.LeadCode}'.",
                        OldValues: new Dictionary<string, object?> { ["IsActive"] = false },
                        NewValues: new Dictionary<string, object?> { ["IsActive"] = true }),
                    ct);

                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead!, existingCustomer));
            }, cancellationToken);
        });

        // 8. Convert an active, Qualified Buyer or Seller lead into a Customer (Agent only; own assigned leads only; Serializable transaction)
        leads.MapPost("/{leadId:int}/convert", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var actorDecision = LeadConversionRules.AuthorizeConversionActor(currentUser, companyId);
            if (!actorDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(actorDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId and leadId must be positive integers." });
            }

            var agentError = await LeadConversionRules.ValidateActingAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser,
                cancellationToken);

            if (agentError is not null)
            {
                return agentError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                // Acquire the Customer sequence application lock before taking Serializable key-range locks
                // on Leads/Customers so concurrent conversions maintain a strict global lock order and
                // cannot deadlock with another transaction holding RangeS-S while waiting for sp_getapplock.
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Customer,
                    ct);

                var lead = await db.Leads
                    .AsNoTracking()
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                var hasExistingCustomer = lead is not null && await db.Customers
                    .AsNoTracking()
                    .AnyAsync(c => c.LeadId == leadId, ct);

                var decision = LeadConversionRules.EvaluateConversion(
                    currentUser,
                    companyId,
                    lead,
                    hasExistingCustomer);

                if (!decision.IsAllowed)
                {
                    await SafeRollbackAsync(transaction);
                    return LeadConversionRules.ToHttpResult(decision);
                }

                var customerCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Customer,
                    ct);

                var customer = LeadConversionRules.CreateCustomerFromLead(
                    lead!,
                    customerCode,
                    currentUser.UserId!,
                    DateTime.UtcNow);

                db.Customers.Add(customer);

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                {
                    var conflictKind = LeadConversionRules.ClassifyUniqueConstraintConflict(
                        ex.InnerException?.Message);

                    await SafeRollbackAsync(transaction);
                    db.ChangeTracker.Clear();

                    if (conflictKind == LeadConversionRules.UniqueConstraintConflictKind.DuplicateCustomerCode)
                    {
                        return Results.Conflict(new
                        {
                            message = "Unable to generate a unique CustomerCode due to concurrent conversions. Please retry."
                        });
                    }

                    return Results.Conflict(new
                    {
                        message = $"Lead with ID {leadId} has already been converted to a customer."
                    });
                }

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.LeadConverted,
                        AuditEntityTypes.Lead,
                        lead!.LeadId.ToString(),
                        $"{lead.LeadCode} -> {customer!.CustomerCode}",
                        $"Converted lead '{lead.LeadCode}' to customer '{customer.CustomerCode}'.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["LeadCode"] = lead.LeadCode,
                            ["CustomerId"] = customer.CustomerId,
                            ["CustomerCode"] = customer.CustomerCode,
                            ["CustomerType"] = customer.CustomerType,
                            ["CustomerName"] = PersonNameFormatter.FormatFullName(customer.FirstName, customer.MiddleName, customer.LastName),
                        }));
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                var response = CustomerEndpoints.ToResponse(customer!, lead!);
                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/customers/{customer!.CustomerId}",
                    response);
            }, cancellationToken, async ct =>
            {
                try
                {
                    var alreadyConverted = await db.Customers
                        .AsNoTracking()
                        .AnyAsync(c => c.LeadId == leadId, ct);

                    if (alreadyConverted)
                    {
                        return Results.Conflict(new
                        {
                            message = $"Lead with ID {leadId} has already been converted to a customer."
                        });
                    }
                }
                catch
                {
                    // Fall back to the standard concurrency conflict response if rechecking state fails.
                }

                return null;
            });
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
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<IResult?>>? onRetriesExhausted = null)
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
                    if (onRetriesExhausted is not null)
                    {
                        var exhaustedResult = await onRetriesExhausted(cancellationToken);
                        if (exhaustedResult is not null)
                        {
                            return exhaustedResult;
                        }
                    }

                    return Results.Conflict(new
                    {
                        message = "Concurrency conflict: another concurrent update modified the lead or related records. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await SafeRollbackAsync(transaction);
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the lead was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                await SafeRollbackAsync(transaction);
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the lead update due to a database constraint conflict."
                });
            }
            finally
            {
                if (transaction is not null)
                {
                    await SafeDisposeTransactionAsync(transaction);
                }
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the lead update due to concurrent modifications."
        });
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

    internal static bool IsTransientSerializationConflict(Exception ex) =>
        ContainsSqlError(ex, SqlDeadlockErrorNumber, SqlLockTimeoutErrorNumber) ||
        RecordCodeLockConcurrencyException.IsTransientException(ex);

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ContainsSqlError(ex, 547, 2601, 2627);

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
        string? rawLeadType,
        string? rawFirstName,
        string? rawMiddleName,
        string? rawLastName,
        string? rawEmail,
        string? rawPhoneNumber,
        string? rawStatus,
        string? rawSource,
        string? rawNotes,
        string? rawAssignedAgentUserId)
    {
        var errors = new Dictionary<string, string>();

        var leadType = rawLeadType?.Trim() ?? string.Empty;
        var firstName = rawFirstName?.Trim() ?? string.Empty;
        var middleName = TrimOrNull(rawMiddleName);
        var lastName = rawLastName?.Trim() ?? string.Empty;
        var status = rawStatus?.Trim() ?? string.Empty;

        var email = TrimOrNull(rawEmail);
        var phoneNumber = TrimOrNull(rawPhoneNumber);
        var source = TrimOrNull(rawSource);
        var notes = TrimOrNull(rawNotes);
        var assignedAgentUserId = TrimOrNull(rawAssignedAgentUserId);

        var matchedType = LeadTypes.All.FirstOrDefault(t =>
            string.Equals(t, leadType, StringComparison.OrdinalIgnoreCase));

        if (matchedType is null)
            errors["LeadType"] = $"LeadType must be one of: {string.Join(", ", LeadTypes.All)}.";

        if (firstName.Length == 0)
            errors["FirstName"] = "FirstName is required.";
        else if (firstName.Length > 100)
            errors["FirstName"] = "FirstName cannot exceed 100 characters.";

        if (middleName is not null && middleName.Length > 100)
            errors["MiddleName"] = "MiddleName cannot exceed 100 characters.";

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
            LeadType = matchedType!,
            FirstName = firstName,
            MiddleName = middleName,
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
        ContainsSqlError(ex, 2601, 2627);

    private static LeadResponse ToResponse(Lead lead, Customer? customer = null) =>
        ToResponse(lead, customer?.CustomerId, customer?.CustomerCode, customer?.ConvertedAt);

    private static LeadResponse ToResponse(
        Lead lead,
        int? customerId,
        string? customerCode,
        DateTime? convertedAt) => new()
    {
        LeadId = lead.LeadId,
        LeadCode = lead.LeadCode,
        LeadType = lead.LeadType,
        FirstName = lead.FirstName,
        MiddleName = lead.MiddleName,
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
        UpdatedAt = SpecifyUtc(lead.UpdatedAt),
        IsConverted = customerId.HasValue,
        CustomerId = customerId,
        CustomerCode = customerCode,
        ConvertedAt = SpecifyUtc(convertedAt)
    };

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;
}

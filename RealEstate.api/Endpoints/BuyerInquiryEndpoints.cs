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

public static class BuyerInquiryEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;

    // Client-editable fields for creating a buyer inquiry.
    // Server-controlled fields (BuyerInquiryId, LeadId, CreatedAt) are excluded.
    public sealed class CreateBuyerInquiryRequest
    {
        public int? PropertyId { get; set; }

        public string? PreferredPropertyType { get; set; }

        public string? PreferredLocation { get; set; }

        public decimal? MinBudget { get; set; }

        public decimal? MaxBudget { get; set; }

        public string? Message { get; set; }

        public DateTime? InquiryDate { get; set; }
    }

    // Client-editable fields for updating an existing buyer inquiry.
    // Server-controlled fields (BuyerInquiryId, LeadId, CreatedAt) are excluded.
    public sealed class UpdateBuyerInquiryRequest
    {
        public int? PropertyId { get; set; }

        public string? PreferredPropertyType { get; set; }

        public string? PreferredLocation { get; set; }

        public decimal? MinBudget { get; set; }

        public decimal? MaxBudget { get; set; }

        public string? Message { get; set; }

        public DateTime? InquiryDate { get; set; }
    }

    public sealed class BuyerInquiryResponse
    {
        public required int BuyerInquiryId { get; init; }
        public required string InquiryCode { get; init; }
        public required int LeadId { get; init; }
        public int? PropertyId { get; init; }
        public string? PreferredPropertyType { get; init; }
        public string? PreferredLocation { get; init; }
        public decimal? MinBudget { get; init; }
        public decimal? MaxBudget { get; init; }
        public string? Message { get; init; }
        public required DateTime InquiryDate { get; init; }
        public required DateTime CreatedAt { get; init; }
    }

    private sealed class ValidatedInquiryInput
    {
        public int? PropertyId { get; init; }
        public string? PreferredPropertyType { get; init; }
        public string? PreferredLocation { get; init; }
        public decimal? MinBudget { get; init; }
        public decimal? MaxBudget { get; init; }
        public string? Message { get; init; }
        public required DateTime InquiryDate { get; init; }
    }

    public static IEndpointRouteBuilder MapBuyerInquiryEndpoints(this IEndpointRouteBuilder app)
    {
        var inquiries = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/inquiries")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a buyer inquiry (Agent only; parent Buyer lead must belong to authenticated Agent)
        inquiries.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            CreateBuyerInquiryRequest request,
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

            var now = DateTime.UtcNow;
            var (input, errors) = ValidateInquiryInput(
                request.PropertyId,
                request.PreferredPropertyType,
                request.PreferredLocation,
                request.MinBudget,
                request.MaxBudget,
                request.Message,
                request.InquiryDate,
                now);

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
                var leadError = await ValidateBuyerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                if (input!.PropertyId.HasValue)
                {
                    var propertyVisible = await IsAgentVisiblePropertyAsync(db, input.PropertyId.Value, ct);
                    if (!propertyVisible)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {input.PropertyId.Value} does not exist."
                        });
                    }
                }

                var inquiryCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.BuyerInquiry,
                    ct);

                var inquiry = new BuyerInquiry
                {
                    InquiryCode = inquiryCode,
                    LeadId = leadId,
                    PropertyId = input.PropertyId,
                    PreferredPropertyType = input.PreferredPropertyType,
                    PreferredLocation = input.PreferredLocation,
                    MinBudget = input.MinBudget,
                    MaxBudget = input.MaxBudget,
                    Message = input.Message,
                    InquiryDate = input.InquiryDate,
                    CreatedAt = now
                };

                db.BuyerInquiries.Add(inquiry);
                await db.SaveChangesAsync(ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.BuyerInquiryCreated,
                        AuditEntityTypes.BuyerInquiry,
                        inquiry.BuyerInquiryId.ToString(),
                        $"{inquiry.InquiryCode} (Lead #{leadId})",
                        $"Created buyer inquiry '{inquiry.InquiryCode}' for Lead #{leadId}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["InquiryCode"] = inquiry.InquiryCode,
                            ["LeadId"] = inquiry.LeadId,
                            ["PropertyId"] = inquiry.PropertyId,
                            ["PreferredPropertyType"] = inquiry.PreferredPropertyType,
                            ["PreferredLocation"] = inquiry.PreferredLocation,
                            ["MinBudget"] = inquiry.MinBudget,
                            ["MaxBudget"] = inquiry.MaxBudget,
                            ["Message"] = inquiry.Message,
                            ["InquiryDate"] = inquiry.InquiryDate,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{leadId}/inquiries/{inquiry.BuyerInquiryId}",
                    ToResponse(inquiry)
                );
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List inquiries belonging to a specific buyer lead (Admin: read-only all; Agent: own assigned lead only)
        inquiries.MapGet("/", async (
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

            var leadError = await ValidateBuyerLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var inquiryList = await db.BuyerInquiries
                .AsNoTracking()
                .Where(bi => bi.LeadId == leadId)
                .OrderByDescending(bi => bi.InquiryDate)
                .ThenByDescending(bi => bi.BuyerInquiryId)
                .ToListAsync(cancellationToken);

            return Results.Ok(inquiryList.Select(ToResponse));
        });

        // 3. Retrieve a specific buyer inquiry by ID (Admin: read-only all; Agent: own assigned lead only)
        inquiries.MapGet("/{inquiryId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int inquiryId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || inquiryId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and inquiryId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadError = await ValidateBuyerLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var inquiry = await db.BuyerInquiries
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    bi => bi.BuyerInquiryId == inquiryId && bi.LeadId == leadId,
                    cancellationToken);

            if (inquiry is null)
            {
                return Results.NotFound(new
                {
                    message = $"Buyer inquiry with ID {inquiryId} does not exist for Lead {leadId}."
                });
            }

            return Results.Ok(ToResponse(inquiry));
        });

        // 4. Update an existing buyer inquiry (Agent only; parent Buyer lead must belong to authenticated Agent)
        inquiries.MapPut("/{inquiryId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int inquiryId,
            UpdateBuyerInquiryRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || inquiryId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and inquiryId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var now = DateTime.UtcNow;
            var (input, errors) = ValidateInquiryInput(
                request.PropertyId,
                request.PreferredPropertyType,
                request.PreferredLocation,
                request.MinBudget,
                request.MaxBudget,
                request.Message,
                request.InquiryDate,
                now);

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
                var leadError = await ValidateBuyerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var inquiry = await db.BuyerInquiries
                    .FirstOrDefaultAsync(
                        bi => bi.BuyerInquiryId == inquiryId && bi.LeadId == leadId,
                        ct);

                if (inquiry is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Buyer inquiry with ID {inquiryId} does not exist for Lead {leadId}."
                    });
                }

                if (input!.PropertyId.HasValue)
                {
                    var propertyVisible = await IsAgentVisiblePropertyAsync(db, input.PropertyId.Value, ct);
                    if (!propertyVisible)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Property with ID {input.PropertyId.Value} does not exist."
                        });
                    }
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["PropertyId"] = inquiry.PropertyId,
                    ["PreferredPropertyType"] = inquiry.PreferredPropertyType,
                    ["PreferredLocation"] = inquiry.PreferredLocation,
                    ["MinBudget"] = inquiry.MinBudget,
                    ["MaxBudget"] = inquiry.MaxBudget,
                    ["Message"] = inquiry.Message,
                    ["InquiryDate"] = inquiry.InquiryDate,
                };

                // BuyerInquiryId, LeadId, and CreatedAt remain server-controlled.
                inquiry.PropertyId = input.PropertyId;
                inquiry.PreferredPropertyType = input.PreferredPropertyType;
                inquiry.PreferredLocation = input.PreferredLocation;
                inquiry.MinBudget = input.MinBudget;
                inquiry.MaxBudget = input.MaxBudget;
                inquiry.Message = input.Message;
                inquiry.InquiryDate = input.InquiryDate;

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.BuyerInquiryUpdated,
                        AuditEntityTypes.BuyerInquiry,
                        inquiry.BuyerInquiryId.ToString(),
                        $"{inquiry.InquiryCode} (Lead #{leadId})",
                        $"Updated buyer inquiry '{inquiry.InquiryCode}' for Lead #{leadId}.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["PropertyId"] = inquiry.PropertyId,
                            ["PreferredPropertyType"] = inquiry.PreferredPropertyType,
                            ["PreferredLocation"] = inquiry.PreferredLocation,
                            ["MinBudget"] = inquiry.MinBudget,
                            ["MaxBudget"] = inquiry.MaxBudget,
                            ["Message"] = inquiry.Message,
                            ["InquiryDate"] = inquiry.InquiryDate,
                        }),
                    ct);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(inquiry));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Delete a buyer inquiry (Agent only; parent Buyer lead must belong to authenticated Agent)
        inquiries.MapDelete("/{inquiryId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int inquiryId,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || inquiryId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and inquiryId must be positive integers."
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
                var leadError = await ValidateBuyerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var inquiry = await db.BuyerInquiries
                    .FirstOrDefaultAsync(
                        bi => bi.BuyerInquiryId == inquiryId && bi.LeadId == leadId,
                        ct);

                if (inquiry is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Buyer inquiry with ID {inquiryId} does not exist for Lead {leadId}."
                    });
                }

                var deletedSnapshot = new Dictionary<string, object?>
                {
                    ["InquiryCode"] = inquiry.InquiryCode,
                    ["LeadId"] = inquiry.LeadId,
                    ["PropertyId"] = inquiry.PropertyId,
                    ["PreferredPropertyType"] = inquiry.PreferredPropertyType,
                    ["PreferredLocation"] = inquiry.PreferredLocation,
                    ["MinBudget"] = inquiry.MinBudget,
                    ["MaxBudget"] = inquiry.MaxBudget,
                    ["Message"] = inquiry.Message,
                    ["InquiryDate"] = inquiry.InquiryDate,
                };

                db.BuyerInquiries.Remove(inquiry);
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.BuyerInquiryDeleted,
                        AuditEntityTypes.BuyerInquiry,
                        inquiry.BuyerInquiryId.ToString(),
                        $"{inquiry.InquiryCode} (Lead #{leadId})",
                        $"Deleted buyer inquiry '{inquiry.InquiryCode}' for Lead #{leadId}.",
                        OldValues: deletedSnapshot),
                    ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.NoContent();
            }, cancellationToken);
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
            return Forbidden("Forbidden: only Agents can create, update, or delete buyer inquiries.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static Task<bool> IsAgentVisiblePropertyAsync(
        TenantCRMdbContext db,
        int propertyId,
        CancellationToken cancellationToken) =>
        db.Properties
            .AsNoTracking()
            .AnyAsync(
                p => p.PropertyId == propertyId
                  && p.IsActive
                  && (p.ListingStatus == PropertyListingStatuses.Approved
                      || p.ListingStatus == PropertyListingStatuses.Published),
                cancellationToken);

    private static async Task<IResult?> ValidateBuyerLeadAsync(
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
                l.LeadType,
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
            return Forbidden("Forbidden: you can only access buyer inquiries for leads assigned to you.");
        }

        if (!string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new
            {
                message = $"Lead {leadId} has LeadType '{lead.LeadType}'. Buyer inquiries require a lead with LeadType '{LeadTypes.Buyer}'."
            });
        }

        if (forWrite &&
            (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new
            {
                message = $"Cannot modify buyer inquiries for Lead {leadId} because its status is '{lead.Status}'."
            });
        }

        return null;
    }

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
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for buyer inquiry operations."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for buyer inquiry operations."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for buyer inquiry operations."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for buyer inquiry operations."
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
                        message = "Concurrency conflict: another concurrent update modified the buyer inquiry or related records. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the buyer inquiry was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the buyer inquiry update due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the buyer inquiry update due to concurrent modifications."
        });
    }

    private static bool IsTransientSerializationDeadlock(Exception ex) =>
        ex is SqlException { Number: SqlDeadlockErrorNumber } ||
        ex.InnerException is SqlException { Number: SqlDeadlockErrorNumber };

    private static bool IsConstraintConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 547 or 2601 or 2627 };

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

    private static (ValidatedInquiryInput? Input, Dictionary<string, string> Errors) ValidateInquiryInput(
        int? propertyId,
        string? rawPreferredPropertyType,
        string? rawPreferredLocation,
        decimal? minBudget,
        decimal? maxBudget,
        string? rawMessage,
        DateTime? rawInquiryDate,
        DateTime utcNow)
    {
        var errors = new Dictionary<string, string>();

        var preferredPropertyType = TrimOrNull(rawPreferredPropertyType);
        var preferredLocation = TrimOrNull(rawPreferredLocation);
        var message = TrimOrNull(rawMessage);

        if (propertyId.HasValue && propertyId.Value <= 0)
        {
            errors["PropertyId"] = "PropertyId must be a positive integer.";
        }

        if (preferredPropertyType is not null && preferredPropertyType.Length > 50)
        {
            errors["PreferredPropertyType"] = "PreferredPropertyType cannot exceed 50 characters.";
        }

        if (preferredLocation is not null && preferredLocation.Length > 200)
        {
            errors["PreferredLocation"] = "PreferredLocation cannot exceed 200 characters.";
        }

        if (message is not null && message.Length > 1000)
        {
            errors["Message"] = "Message cannot exceed 1000 characters.";
        }

        var minBudgetValid = true;
        if (minBudget.HasValue)
        {
            minBudgetValid = ValidateMoney(minBudget.Value, "MinBudget", errors);
        }

        var maxBudgetValid = true;
        if (maxBudget.HasValue)
        {
            maxBudgetValid = ValidateMoney(maxBudget.Value, "MaxBudget", errors);
        }

        if (minBudget.HasValue && maxBudget.HasValue && minBudgetValid && maxBudgetValid && minBudget.Value > maxBudget.Value)
        {
            errors["BudgetRange"] = "MinBudget cannot exceed MaxBudget.";
        }

        if (!propertyId.HasValue
            && preferredPropertyType is null
            && preferredLocation is null
            && !minBudget.HasValue
            && !maxBudget.HasValue
            && message is null)
        {
            errors["Inquiry"] =
                "At least one inquiry detail (PropertyId, PreferredPropertyType, PreferredLocation, MinBudget, MaxBudget, or Message) must be provided.";
        }

        var inquiryDateUtc = NormalizeToUtc(rawInquiryDate ?? utcNow);
        if (inquiryDateUtc > utcNow)
        {
            errors["InquiryDate"] = "InquiryDate cannot be in the future.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedInquiryInput
        {
            PropertyId = propertyId,
            PreferredPropertyType = preferredPropertyType,
            PreferredLocation = preferredLocation,
            MinBudget = minBudget,
            MaxBudget = maxBudget,
            Message = message,
            InquiryDate = inquiryDateUtc
        }, errors);
    }

    private static bool ValidateMoney(decimal amount, string fieldName, Dictionary<string, string> errors)
    {
        if (amount <= 0)
        {
            errors[fieldName] = $"{fieldName} must be greater than zero.";
            return false;
        }

        if (amount >= 10_000_000_000_000_000m)
        {
            errors[fieldName] = $"{fieldName} is too large.";
            return false;
        }

        if (decimal.Round(amount, 2) != amount)
        {
            errors[fieldName] = $"{fieldName} cannot have more than 2 decimal places.";
            return false;
        }

        return true;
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

    private static BuyerInquiryResponse ToResponse(BuyerInquiry inquiry) => new()
    {
        BuyerInquiryId = inquiry.BuyerInquiryId,
        InquiryCode = inquiry.InquiryCode,
        LeadId = inquiry.LeadId,
        PropertyId = inquiry.PropertyId,
        PreferredPropertyType = inquiry.PreferredPropertyType,
        PreferredLocation = inquiry.PreferredLocation,
        MinBudget = inquiry.MinBudget,
        MaxBudget = inquiry.MaxBudget,
        Message = inquiry.Message,
        InquiryDate = SpecifyUtc(inquiry.InquiryDate),
        CreatedAt = SpecifyUtc(inquiry.CreatedAt)
    };

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
}

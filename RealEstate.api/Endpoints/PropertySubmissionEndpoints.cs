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

public static class PropertySubmissionEndpoints
{
    private const int MaxSerializableRetries = 3;
    private const int SqlDeadlockErrorNumber = 1205;

    // Client-editable fields for creating a seller property submission.
    // Server-controlled fields (PropertySubmissionId, LeadId, CreatedAt) are excluded.
    public sealed class CreatePropertySubmissionRequest
    {
        public string? PropertyName { get; set; }

        public string? PropertyType { get; set; }

        public string? Address { get; set; }

        public decimal? AskingPrice { get; set; }

        public string? Description { get; set; }

        public string? Status { get; set; } = PropertySubmissionStatuses.Pending;

        public DateTime? SubmittedAt { get; set; }
    }

    // Client-editable fields for updating an existing property submission.
    // Server-controlled fields (PropertySubmissionId, LeadId, CreatedAt) are excluded.
    public sealed class UpdatePropertySubmissionRequest
    {
        public string? PropertyName { get; set; }

        public string? PropertyType { get; set; }

        public string? Address { get; set; }

        public decimal? AskingPrice { get; set; }

        public string? Description { get; set; }

        public string? Status { get; set; }

        public DateTime? SubmittedAt { get; set; }
    }

    public sealed class UpdateSubmissionStatusRequest
    {
        public string? Status { get; set; }
    }

    public sealed class PropertySubmissionResponse
    {
        public required int PropertySubmissionId { get; init; }
        public required string SubmissionCode { get; init; }
        public required int LeadId { get; init; }
        public required string PropertyName { get; init; }
        public required string PropertyType { get; init; }
        public required string Address { get; init; }
        public required decimal AskingPrice { get; init; }
        public string? Description { get; init; }
        public required string Status { get; init; }
        public required DateTime SubmittedAt { get; init; }
        public required DateTime CreatedAt { get; init; }
    }

    private sealed class ValidatedSubmissionInput
    {
        public required string PropertyName { get; init; }
        public required string PropertyType { get; init; }
        public required string Address { get; init; }
        public required decimal AskingPrice { get; init; }
        public string? Description { get; init; }
        public required string Status { get; init; }
        public required DateTime SubmittedAt { get; init; }
    }

    public static IEndpointRouteBuilder MapPropertySubmissionEndpoints(this IEndpointRouteBuilder app)
    {
        var submissions = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/submissions")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a property submission (Agent only; parent Seller lead must belong to authenticated Agent; always starts as Pending)
        submissions.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            CreatePropertySubmissionRequest request,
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
            var (input, errors) = ValidateSubmissionInput(
                request.PropertyName,
                request.PropertyType,
                request.Address,
                request.AskingPrice,
                request.Description,
                PropertySubmissionStatuses.Pending,
                request.SubmittedAt,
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
                var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var submissionCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.PropertySubmission,
                    ct);

                var submission = new PropertySubmission
                {
                    SubmissionCode = submissionCode,
                    LeadId = leadId,
                    PropertyName = input!.PropertyName,
                    PropertyType = input.PropertyType,
                    Address = input.Address,
                    AskingPrice = input.AskingPrice,
                    Description = input.Description,
                    Status = PropertySubmissionStatuses.Pending,
                    SubmittedAt = input.SubmittedAt,
                    CreatedAt = now
                };

                db.PropertySubmissions.Add(submission);
                await db.SaveChangesAsync(ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.PropertySubmissionCreated,
                        AuditEntityTypes.PropertySubmission,
                        submission.PropertySubmissionId.ToString(),
                        $"{submission.SubmissionCode} — {submission.PropertyName} (Lead #{leadId})",
                        $"Created property submission '{submission.SubmissionCode}' ({submission.PropertyName}) for Lead #{leadId}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["SubmissionCode"] = submission.SubmissionCode,
                            ["LeadId"] = submission.LeadId,
                            ["PropertyName"] = submission.PropertyName,
                            ["PropertyType"] = submission.PropertyType,
                            ["Address"] = submission.Address,
                            ["AskingPrice"] = submission.AskingPrice,
                            ["Description"] = submission.Description,
                            ["Status"] = submission.Status,
                            ["SubmittedAt"] = submission.SubmittedAt,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{leadId}/submissions/{submission.PropertySubmissionId}",
                    ToResponse(submission)
                );
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List submissions belonging to a seller lead (Admin: read-only all; Agent: own assigned lead only)
        submissions.MapGet("/", async (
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

            var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var submissionList = await db.PropertySubmissions
                .AsNoTracking()
                .Where(ps => ps.LeadId == leadId)
                .OrderByDescending(ps => ps.SubmittedAt)
                .ThenByDescending(ps => ps.PropertySubmissionId)
                .ToListAsync(cancellationToken);

            return Results.Ok(submissionList.Select(ToResponse));
        });

        // 3. Retrieve a specific property submission by ID (Admin: read-only all; Agent: own assigned lead only)
        submissions.MapGet("/{submissionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int submissionId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || submissionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and submissionId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var submission = await db.PropertySubmissions
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    ps => ps.PropertySubmissionId == submissionId && ps.LeadId == leadId,
                    cancellationToken);

            if (submission is null)
            {
                return Results.NotFound(new
                {
                    message = $"Property submission with ID {submissionId} does not exist for Lead {leadId}."
                });
            }

            return Results.Ok(ToResponse(submission));
        });

        // 4. Update submission details while Pending (Agent only; parent Seller lead must belong to authenticated Agent)
        submissions.MapPut("/{submissionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int submissionId,
            UpdatePropertySubmissionRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || submissionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and submissionId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var now = DateTime.UtcNow;
            var (input, errors) = ValidateSubmissionInput(
                request.PropertyName,
                request.PropertyType,
                request.Address,
                request.AskingPrice,
                request.Description,
                request.Status,
                request.SubmittedAt,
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
                var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var submission = await db.PropertySubmissions
                    .FirstOrDefaultAsync(
                        ps => ps.PropertySubmissionId == submissionId && ps.LeadId == leadId,
                        ct);

                if (submission is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Property submission with ID {submissionId} does not exist for Lead {leadId}."
                    });
                }

                if (!string.Equals(submission.Status, PropertySubmissionStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Property submission with ID {submissionId} has status '{submission.Status}' and cannot be edited."
                    });
                }

                if (!string.Equals(input!.Status, PropertySubmissionStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Cannot change property submission status to '{input.Status}' via PUT. Use PATCH /status to transition a Pending submission."
                    });
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["PropertyName"] = submission.PropertyName,
                    ["PropertyType"] = submission.PropertyType,
                    ["Address"] = submission.Address,
                    ["AskingPrice"] = submission.AskingPrice,
                    ["Description"] = submission.Description,
                    ["SubmittedAt"] = submission.SubmittedAt,
                };

                // PropertySubmissionId, LeadId, and CreatedAt remain server-controlled; status remains Pending.
                submission.PropertyName = input.PropertyName;
                submission.PropertyType = input.PropertyType;
                submission.Address = input.Address;
                submission.AskingPrice = input.AskingPrice;
                submission.Description = input.Description;
                submission.Status = PropertySubmissionStatuses.Pending;
                submission.SubmittedAt = input.SubmittedAt;

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.PropertySubmissionUpdated,
                        AuditEntityTypes.PropertySubmission,
                        submission.PropertySubmissionId.ToString(),
                        $"{submission.SubmissionCode} — {submission.PropertyName} (Lead #{leadId})",
                        $"Updated property submission '{submission.SubmissionCode}' ({submission.PropertyName}) for Lead #{leadId}.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["PropertyName"] = submission.PropertyName,
                            ["PropertyType"] = submission.PropertyType,
                            ["Address"] = submission.Address,
                            ["AskingPrice"] = submission.AskingPrice,
                            ["Description"] = submission.Description,
                            ["SubmittedAt"] = submission.SubmittedAt,
                        }),
                    ct);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(submission));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Transition review status from Pending (Agent only; parent Seller lead must belong to authenticated Agent)
        submissions.MapPatch("/{submissionId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int submissionId,
            UpdateSubmissionStatusRequest request,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || submissionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and submissionId must be positive integers."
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
                        ["Status"] = $"Status must be one of: {string.Join(", ", PropertySubmissionStatuses.All)}."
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
                var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var submission = await db.PropertySubmissions
                    .FirstOrDefaultAsync(
                        ps => ps.PropertySubmissionId == submissionId && ps.LeadId == leadId,
                        ct);

                if (submission is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Property submission with ID {submissionId} does not exist for Lead {leadId}."
                    });
                }

                if (!string.Equals(submission.Status, PropertySubmissionStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Property submission with ID {submissionId} has status '{submission.Status}' and cannot change status."
                    });
                }

                if (string.Equals(matchedStatus, PropertySubmissionStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Ok(ToResponse(submission));
                }

                var oldStatus = submission.Status;
                submission.Status = matchedStatus;
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.PropertySubmissionStatusChanged,
                        AuditEntityTypes.PropertySubmission,
                        submission.PropertySubmissionId.ToString(),
                        $"{submission.SubmissionCode} — {submission.PropertyName} (Lead #{leadId})",
                        $"Changed property submission '{submission.SubmissionCode}' status from '{oldStatus}' to '{matchedStatus}'.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?> { ["Status"] = matchedStatus }),
                    ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(submission));
            }, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Delete a Pending property submission (Agent only; parent Seller lead must belong to authenticated Agent)
        submissions.MapDelete("/{submissionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int submissionId,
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

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || submissionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and submissionId must be positive integers."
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
                var leadError = await ValidateSellerLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var submission = await db.PropertySubmissions
                    .FirstOrDefaultAsync(
                        ps => ps.PropertySubmissionId == submissionId && ps.LeadId == leadId,
                        ct);

                if (submission is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Property submission with ID {submissionId} does not exist for Lead {leadId}."
                    });
                }

                if (!string.Equals(submission.Status, PropertySubmissionStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new
                    {
                        message = $"Property submission with ID {submissionId} has status '{submission.Status}' and cannot be deleted."
                    });
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["SubmissionCode"] = submission.SubmissionCode,
                    ["LeadId"] = submission.LeadId,
                    ["PropertyName"] = submission.PropertyName,
                    ["PropertyType"] = submission.PropertyType,
                    ["Address"] = submission.Address,
                    ["AskingPrice"] = submission.AskingPrice,
                    ["Status"] = submission.Status,
                };

                db.PropertySubmissions.Remove(submission);
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.PropertySubmissionDeleted,
                        AuditEntityTypes.PropertySubmission,
                        submission.PropertySubmissionId.ToString(),
                        $"{submission.SubmissionCode} — {submission.PropertyName} (Lead #{leadId})",
                        $"Deleted property submission '{submission.SubmissionCode}' ({submission.PropertyName}) from Lead #{leadId}.",
                        OldValues: oldSnapshot),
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
            return Forbidden("Forbidden: only Agents can create, update, or delete property submissions.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult?> ValidateSellerLeadAsync(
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
            return Forbidden("Forbidden: you can only access property submissions for leads assigned to you.");
        }

        if (!string.Equals(lead.LeadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new
            {
                message = $"Lead {leadId} has LeadType '{lead.LeadType}'. Property submissions require a lead with LeadType '{LeadTypes.Seller}'."
            });
        }

        if (forWrite &&
            (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new
            {
                message = $"Cannot modify property submissions for Lead {leadId} because its status is '{lead.Status}'."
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
                message = $"User '{agentUserId}' does not belong to Company {companyId} and is not eligible for property submission operations."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is inactive and is not eligible for property submission operations."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' is currently locked out and is not eligible for property submission operations."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"User '{agentUserId}' does not have the '{AppRoles.Agent}' role and is not eligible for property submission operations."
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
                        message = "Concurrency conflict: another concurrent update modified the property submission or related records. Please retry."
                    });
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Concurrency conflict: the property submission was modified concurrently."
                });
            }
            catch (DbUpdateException ex) when (IsConstraintConflict(ex))
            {
                db.ChangeTracker.Clear();

                return Results.Conflict(new
                {
                    message = "Unable to save the property submission update due to a database constraint conflict."
                });
            }
        }

        return Results.Conflict(new
        {
            message = "Concurrency conflict: unable to complete the property submission update due to concurrent modifications."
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

    private static (ValidatedSubmissionInput? Input, Dictionary<string, string> Errors) ValidateSubmissionInput(
        string? rawPropertyName,
        string? rawPropertyType,
        string? rawAddress,
        decimal? askingPrice,
        string? rawDescription,
        string? rawStatus,
        DateTime? rawSubmittedAt,
        DateTime utcNow)
    {
        var errors = new Dictionary<string, string>();

        var propertyName = rawPropertyName?.Trim() ?? string.Empty;
        var propertyType = rawPropertyType?.Trim() ?? string.Empty;
        var address = rawAddress?.Trim() ?? string.Empty;
        var description = TrimOrNull(rawDescription);

        if (propertyName.Length == 0)
            errors["PropertyName"] = "PropertyName is required.";
        else if (propertyName.Length > 200)
            errors["PropertyName"] = "PropertyName cannot exceed 200 characters.";

        if (propertyType.Length == 0)
            errors["PropertyType"] = "PropertyType is required.";
        else if (propertyType.Length > 50)
            errors["PropertyType"] = "PropertyType cannot exceed 50 characters.";

        if (address.Length == 0)
            errors["Address"] = "Address is required.";
        else if (address.Length > 300)
            errors["Address"] = "Address cannot exceed 300 characters.";

        if (!askingPrice.HasValue)
        {
            errors["AskingPrice"] = "AskingPrice is required.";
        }
        else if (askingPrice.Value <= 0)
        {
            errors["AskingPrice"] = "AskingPrice must be greater than zero.";
        }
        else if (askingPrice.Value >= 10_000_000_000_000_000m)
        {
            errors["AskingPrice"] = "AskingPrice is too large.";
        }
        else if (decimal.Round(askingPrice.Value, 2) != askingPrice.Value)
        {
            errors["AskingPrice"] = "AskingPrice cannot have more than 2 decimal places.";
        }

        if (description is not null && description.Length > 1000)
        {
            errors["Description"] = "Description cannot exceed 1000 characters.";
        }

        var matchedStatus = MatchStatus(rawStatus);
        if (matchedStatus is null)
        {
            errors["Status"] = $"Status must be one of: {string.Join(", ", PropertySubmissionStatuses.All)}.";
        }

        var submittedAtUtc = NormalizeToUtc(rawSubmittedAt ?? utcNow);
        if (submittedAtUtc > utcNow)
        {
            errors["SubmittedAt"] = "SubmittedAt cannot be in the future.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedSubmissionInput
        {
            PropertyName = propertyName,
            PropertyType = propertyType,
            Address = address,
            AskingPrice = askingPrice!.Value,
            Description = description,
            Status = matchedStatus!,
            SubmittedAt = submittedAtUtc
        }, errors);
    }

    private static string? MatchStatus(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return PropertySubmissionStatuses.All.FirstOrDefault(s =>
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

    private static PropertySubmissionResponse ToResponse(PropertySubmission submission) => new()
    {
        PropertySubmissionId = submission.PropertySubmissionId,
        SubmissionCode = submission.SubmissionCode,
        LeadId = submission.LeadId,
        PropertyName = submission.PropertyName,
        PropertyType = submission.PropertyType,
        Address = submission.Address,
        AskingPrice = submission.AskingPrice,
        Description = submission.Description,
        Status = submission.Status,
        SubmittedAt = SpecifyUtc(submission.SubmittedAt),
        CreatedAt = SpecifyUtc(submission.CreatedAt)
    };

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
}

using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class CustomerInteractionEndpoints
{
    private static readonly SerializableTransactionOptions SerializableTransactionConfig =
        SerializableTransactionOptions.ForEntity("customer interaction");
    private const string AgentOnlyForbiddenMessage = "Forbidden: only Agents can create, update, or delete customer interactions.";
    private const string AgentEligibilityPurpose = "customer interaction operations";

    private sealed class ValidatedInteractionInput
    {
        public required string InteractionType { get; init; }
        public required DateTime InteractionDate { get; init; }
        public string? Subject { get; init; }
        public required string Notes { get; init; }
        public string? Outcome { get; init; }
        public string? RecordedByUserId { get; init; }
    }

    public static IEndpointRouteBuilder MapCustomerInteractionEndpoints(this IEndpointRouteBuilder app)
    {
        var interactions = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/leads/{leadId:int}/interactions")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a customer interaction (Agent only; parent lead must belong to authenticated Agent; RecordedByUserId derived from claims)
        interactions.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            CreateCustomerInteractionRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyAgentAccess(currentUser, companyId, AgentOnlyForbiddenMessage);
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

            var suppliedRecorderId = TrimOrNull(request.RecordedByUserId);
            if (suppliedRecorderId is not null &&
                !string.Equals(suppliedRecorderId, currentUser.UserId, StringComparison.Ordinal))
            {
                return CompanyAgentAccessHelper.Forbidden("RecordedByUserId cannot differ from the authenticated Agent's user ID.");
            }

            var recordedByUserId = currentUser.UserId!;
            var now = DateTime.UtcNow;
            var (input, errors) = ValidateInteractionInput(
                request.InteractionType,
                request.InteractionDate,
                request.Subject,
                request.Notes,
                request.Outcome,
                recordedByUserId,
                validateRecordedByUserId: true,
                utcNow: now);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var agentError = await CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                recordedByUserId,
                AgentEligibilityPurpose,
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

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateActiveLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var interaction = new CustomerInteraction
                {
                    LeadId = leadId,
                    InteractionType = input!.InteractionType,
                    InteractionDate = input.InteractionDate,
                    Subject = input.Subject,
                    Notes = input.Notes,
                    Outcome = input.Outcome,
                    RecordedByUserId = recordedByUserId,
                    CreatedAt = now
                };

                db.CustomerInteractions.Add(interaction);
                await db.SaveChangesAsync(ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CustomerInteractionCreated,
                        AuditEntityTypes.CustomerInteraction,
                        interaction.CustomerInteractionId.ToString(),
                        $"{interaction.InteractionType} — {interaction.Subject}",
                        $"Logged {interaction.InteractionType} interaction for Lead #{leadId}: '{interaction.Subject}'.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["LeadId"] = interaction.LeadId,
                            ["InteractionType"] = interaction.InteractionType,
                            ["InteractionDate"] = interaction.InteractionDate,
                            ["Subject"] = interaction.Subject,
                            ["Notes"] = interaction.Notes,
                            ["Outcome"] = interaction.Outcome,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{leadId}/interactions/{interaction.CustomerInteractionId}",
                    ToResponse(interaction)
                );
            }, SerializableTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List interactions belonging to a specific lead (Admin: read-only all; Agent: own assigned lead only)
        interactions.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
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

            var leadError = await ValidateActiveLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var interactionList = await db.CustomerInteractions
                .AsNoTracking()
                .Where(ci => ci.LeadId == leadId)
                .OrderByDescending(ci => ci.InteractionDate)
                .ThenByDescending(ci => ci.CustomerInteractionId)
                .ToListAsync(cancellationToken);

            return Results.Ok(interactionList.Select(ToResponse));
        });

        // 3. Retrieve a specific interaction by ID (Admin: read-only all; Agent: own assigned lead only)
        interactions.MapGet("/{interactionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int interactionId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || interactionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and interactionId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var leadError = await ValidateActiveLeadAsync(db, leadId, currentUser, forWrite: false, cancellationToken);
            if (leadError is not null)
            {
                return leadError;
            }

            var interaction = await db.CustomerInteractions
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    ci => ci.CustomerInteractionId == interactionId && ci.LeadId == leadId,
                    cancellationToken);

            if (interaction is null)
            {
                return Results.NotFound(new
                {
                    message = $"Customer interaction with ID {interactionId} does not exist for Lead {leadId}."
                });
            }

            return Results.Ok(ToResponse(interaction));
        });

        // 4. Update editable interaction details (Agent only; parent lead must belong to authenticated Agent; RecordedByUserId remains unchanged)
        interactions.MapPut("/{interactionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int interactionId,
            UpdateCustomerInteractionRequest request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyAgentAccess(currentUser, companyId, AgentOnlyForbiddenMessage);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || interactionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and interactionId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var now = DateTime.UtcNow;
            var (input, errors) = ValidateInteractionInput(
                request.InteractionType,
                request.InteractionDate,
                request.Subject,
                request.Notes,
                request.Outcome,
                rawRecordedByUserId: null,
                validateRecordedByUserId: false,
                utcNow: now);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var agentError = await CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                AgentEligibilityPurpose,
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

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateActiveLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var interaction = await db.CustomerInteractions
                    .FirstOrDefaultAsync(
                        ci => ci.CustomerInteractionId == interactionId && ci.LeadId == leadId,
                        ct);

                if (interaction is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Customer interaction with ID {interactionId} does not exist for Lead {leadId}."
                    });
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["InteractionType"] = interaction.InteractionType,
                    ["InteractionDate"] = interaction.InteractionDate,
                    ["Subject"] = interaction.Subject,
                    ["Notes"] = interaction.Notes,
                    ["Outcome"] = interaction.Outcome,
                };

                // CustomerInteractionId, LeadId, RecordedByUserId, and CreatedAt remain unchanged.
                interaction.InteractionType = input!.InteractionType;
                interaction.InteractionDate = input.InteractionDate;
                interaction.Subject = input.Subject;
                interaction.Notes = input.Notes;
                interaction.Outcome = input.Outcome;

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CustomerInteractionUpdated,
                        AuditEntityTypes.CustomerInteraction,
                        interaction.CustomerInteractionId.ToString(),
                        $"{interaction.InteractionType} — {interaction.Subject}",
                        $"Updated customer interaction #{interaction.CustomerInteractionId} for Lead #{leadId}.",
                        OldValues: oldSnapshot,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["InteractionType"] = interaction.InteractionType,
                            ["InteractionDate"] = interaction.InteractionDate,
                            ["Subject"] = interaction.Subject,
                            ["Notes"] = interaction.Notes,
                            ["Outcome"] = interaction.Outcome,
                        }),
                    ct);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(interaction));
            }, SerializableTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Delete a customer interaction (Agent only; parent lead must belong to authenticated Agent)
        interactions.MapDelete("/{interactionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            int interactionId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessError = CompanyAgentAccessHelper.VerifyAgentAccess(currentUser, companyId, AgentOnlyForbiddenMessage);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0 || interactionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, leadId and interactionId must be positive integers."
                });
            }

            var agentError = await CompanyAgentAccessHelper.ValidateAgentEligibilityAsync(
                masterDb,
                companyId,
                currentUser.UserId!,
                AgentEligibilityPurpose,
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

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var leadError = await ValidateActiveLeadAsync(db, leadId, currentUser, forWrite: true, ct);
                if (leadError is not null)
                {
                    await transaction.RollbackAsync(ct);
                    return leadError;
                }

                var interaction = await db.CustomerInteractions
                    .FirstOrDefaultAsync(
                        ci => ci.CustomerInteractionId == interactionId && ci.LeadId == leadId,
                        ct);

                if (interaction is null)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.NotFound(new
                    {
                        message = $"Customer interaction with ID {interactionId} does not exist for Lead {leadId}."
                    });
                }

                var oldSnapshot = new Dictionary<string, object?>
                {
                    ["LeadId"] = interaction.LeadId,
                    ["InteractionType"] = interaction.InteractionType,
                    ["InteractionDate"] = interaction.InteractionDate,
                    ["Subject"] = interaction.Subject,
                    ["Notes"] = interaction.Notes,
                    ["Outcome"] = interaction.Outcome,
                };

                db.CustomerInteractions.Remove(interaction);
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.CustomerInteractionDeleted,
                        AuditEntityTypes.CustomerInteraction,
                        interaction.CustomerInteractionId.ToString(),
                        $"{interaction.InteractionType} — {interaction.Subject}",
                        $"Deleted customer interaction #{interaction.CustomerInteractionId} for Lead #{leadId}.",
                        OldValues: oldSnapshot),
                    ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.NoContent();
            }, SerializableTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        return app;
    }

    // Interactions are allowed for both Buyer and Seller leads as long as the lead exists and is active.
    private static async Task<IResult?> ValidateActiveLeadAsync(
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
            return CompanyAgentAccessHelper.Forbidden("Forbidden: you can only access customer interactions for leads assigned to you.");
        }

        if (forWrite &&
            (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new
            {
                message = $"Cannot modify customer interactions for Lead {leadId} because its status is '{lead.Status}'."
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
            return (null, CompanyAgentAccessHelper.Forbidden("Forbidden: you do not have permission to access resources belonging to another company."));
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

    private static (ValidatedInteractionInput? Input, Dictionary<string, string> Errors) ValidateInteractionInput(
        string? rawInteractionType,
        DateTime? rawInteractionDate,
        string? rawSubject,
        string? rawNotes,
        string? rawOutcome,
        string? rawRecordedByUserId,
        bool validateRecordedByUserId,
        DateTime utcNow)
    {
        var errors = new Dictionary<string, string>();

        var interactionType = rawInteractionType?.Trim() ?? string.Empty;
        var notes = rawNotes?.Trim() ?? string.Empty;
        var subject = TrimOrNull(rawSubject);
        var outcome = TrimOrNull(rawOutcome);
        var recordedByUserId = validateRecordedByUserId ? TrimOrNull(rawRecordedByUserId) : null;

        var matchedType = InteractionTypes.All.FirstOrDefault(t =>
            string.Equals(t, interactionType, StringComparison.OrdinalIgnoreCase));

        if (matchedType is null)
        {
            errors["InteractionType"] = $"InteractionType must be one of: {string.Join(", ", InteractionTypes.All)}.";
        }

        if (notes.Length == 0)
        {
            errors["Notes"] = "Notes is required.";
        }
        else if (notes.Length > 2000)
        {
            errors["Notes"] = "Notes cannot exceed 2000 characters.";
        }

        if (subject is not null && subject.Length > 200)
        {
            errors["Subject"] = "Subject cannot exceed 200 characters.";
        }

        if (outcome is not null && outcome.Length > 200)
        {
            errors["Outcome"] = "Outcome cannot exceed 200 characters.";
        }

        if (validateRecordedByUserId && recordedByUserId is not null && recordedByUserId.Length > 450)
        {
            errors["RecordedByUserId"] = "RecordedByUserId cannot exceed 450 characters.";
        }

        var interactionDateUtc = NormalizeToUtc(rawInteractionDate ?? utcNow);
        if (interactionDateUtc > utcNow)
        {
            errors["InteractionDate"] = "InteractionDate cannot be in the future.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedInteractionInput
        {
            InteractionType = matchedType!,
            InteractionDate = interactionDateUtc,
            Subject = subject,
            Notes = notes,
            Outcome = outcome,
            RecordedByUserId = recordedByUserId
        }, errors);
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

    private static CustomerInteractionResponse ToResponse(CustomerInteraction interaction) => new()
    {
        CustomerInteractionId = interaction.CustomerInteractionId,
        LeadId = interaction.LeadId,
        InteractionType = interaction.InteractionType,
        InteractionDate = SpecifyUtc(interaction.InteractionDate),
        Subject = interaction.Subject,
        Notes = interaction.Notes,
        Outcome = interaction.Outcome,
        RecordedByUserId = interaction.RecordedByUserId,
        CreatedAt = SpecifyUtc(interaction.CreatedAt)
    };

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
}

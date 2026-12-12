using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

// Authorization & Ownership Rules:
// - Every request requires CompanyMember authorization and route companyId matching the authenticated user's company_id claim.
// - Agent users:
//   * Can view (GET list, GET by ID) and manage (POST create, PUT update, PATCH submit/accept/reject/withdraw/expire/archive)
//     offers ONLY when the parent SalesOpportunity.AssignedAgentUserId equals the authenticated Agent's user ID
//     (403 Forbidden otherwise).
// - Admin users:
//   * Have READ-ONLY oversight across all company offers (GET list and GET by ID return 200 OK).
//   * Receive 403 Forbidden on POST, PUT, and all PATCH offer endpoints (cannot create, update, submit,
//     accept, reject, withdraw, expire, or archive offers).
public static class OfferEndpoints
{
    internal static readonly SerializableTransactionOptions SerializableTransactionConfig =
        CustomerLoyaltyEvaluationService.WithLoyaltyOutboxRetry(new()
        {
            MaxRetries = SerializableTransactionExecutor.DefaultMaxRetries,
            IsolationLevel = IsolationLevel.Serializable,
            RetryDelayStepMs = SerializableTransactionExecutor.DefaultRetryDelayStepMs,
            IncludeSqlLockTimeout = false,
            IncludeRecordCodeLockConflicts = false,
            WalkFullExceptionChainForDeadlock = false,
            CloseConnectionOnTransientRetry = true,
            CatchDbUpdateConcurrencyException = true,
            CatchConstraintConflict = true,
            WalkFullExceptionChainForConstraintConflict = false,
            TransientRetriesExhaustedResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: another concurrent transaction modified the same offer, opportunity, or property. Please retry."
            }),
            ConcurrencyConflictResult = static _ => Results.Conflict(new
            {
                message = "Concurrency conflict: the offer or sales opportunity was modified concurrently."
            }),
            ConstraintConflictResult = static ex =>
            {
                var sqlMessage = (ex.InnerException as SqlException)?.Message ?? string.Empty;
                if (sqlMessage.Contains("UX_SalesOpportunities_Property_Won", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        message = "Cannot accept the offer because the property already has an active Won sales opportunity."
                    });
                }

                if (sqlMessage.Contains("UX_Offers_SalesOpportunity_Submitted", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        message = "This sales opportunity already has an active Submitted offer."
                    });
                }

                if (sqlMessage.Contains("UX_Offers_SalesOpportunity_Accepted", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        message = "This sales opportunity already has an active Accepted offer."
                    });
                }

                return Results.Conflict(new
                {
                    message = "Unable to save the offer update due to a database constraint conflict."
                });
            },
            FallbackConflictResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: unable to complete the offer operation due to concurrent updates."
            })
        });

    private sealed class ValidatedOfferInput
    {
        public required decimal OfferAmount { get; init; }
        public string? FinancingType { get; init; }
        public required bool RequiresSourceOfFundsVerification { get; init; }
        public string? RequiredAdditionalDocumentTypes { get; init; }
        public DateOnly? ProposedClosingDate { get; init; }
        public DateOnly? ExpirationDate { get; init; }
        public string? TermsAndConditions { get; init; }
    }

    public static IEndpointRouteBuilder MapOfferEndpoints(this IEndpointRouteBuilder app)
    {
        var offers = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/sales-opportunities/{opportunityId:int}/offers")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Create a new offer in Draft status (Agent only; parent SalesOpportunity must belong to authenticated Agent; Serializable transaction)
        offers.MapPost("/", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            CreateOfferRequest request,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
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

            var (input, errors) = ValidateOfferInput(
                request.OfferAmount,
                request.FinancingType,
                request.RequiresSourceOfFundsVerification,
                request.RequiredAdditionalDocumentTypes,
                request.ProposedClosingDate,
                request.ExpirationDate,
                request.TermsAndConditions,
                request.DeserializationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .AsNoTracking()
                        .Where(so => so.SalesOpportunityId == opportunityId)
                        .Select(so => new
                        {
                            so.SalesOpportunityId,
                            so.LeadId,
                            so.PropertyId,
                            so.AssignedAgentUserId,
                            so.Stage,
                            so.IsActive
                        })
                        .FirstOrDefaultAsync(ct);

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
                        return Forbidden("Forbidden: you can only create an offer on sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot create an offer because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot create an offer while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var contextError = await ValidateLeadAndPropertyForOfferAsync(
                        db,
                        opportunity.LeadId,
                        opportunity.PropertyId,
                        excludeOpportunityId: opportunityId,
                        checkCompetingWonOpportunity: true,
                        actionVerb: "create an offer",
                        ct);

                    if (contextError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return contextError;
                    }

                    var offerCode = await recordCodeGenerator.GenerateNextCodeAsync(
                        db,
                        currentUser.CompanyId!.Value,
                        RecordCodePrefixes.Offer,
                        ct);

                    var now = DateTime.UtcNow;
                    var offer = new Offer
                    {
                        OfferCode = offerCode,
                        SalesOpportunityId = opportunityId,
                        OfferAmount = input!.OfferAmount,
                        Status = OfferStatuses.Draft,
                        FinancingType = input.FinancingType,
                        RequiresSourceOfFundsVerification = input.RequiresSourceOfFundsVerification,
                        RequiredAdditionalDocumentTypes = input.RequiredAdditionalDocumentTypes,
                        ProposedClosingDate = input.ProposedClosingDate,
                        ExpirationDate = input.ExpirationDate,
                        TermsAndConditions = input.TermsAndConditions,
                        SubmittedAt = null,
                        RespondedAt = null,
                        DecisionNotes = null,
                        WithdrawnAt = null,
                        WithdrawalReason = null,
                        IsActive = true,
                        CreatedAt = now,
                        UpdatedAt = null
                    };

                    db.Offers.Add(offer);
                    await db.SaveChangesAsync(ct);

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferCreated,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Created draft offer '{offer.OfferCode}' for sales opportunity #{opportunityId}.",
                            NewValues: new Dictionary<string, object?>
                            {
                                ["OfferCode"] = offer.OfferCode,
                                ["OfferAmount"] = offer.OfferAmount,
                                ["Status"] = offer.Status,
                                ["FinancingType"] = offer.FinancingType,
                                ["RequiresSourceOfFundsVerification"] = offer.RequiresSourceOfFundsVerification,
                                ["RequiredAdditionalDocumentTypes"] = offer.RequiredAdditionalDocumentTypes,
                                ["ProposedClosingDate"] = offer.ProposedClosingDate,
                                ["ExpirationDate"] = offer.ExpirationDate,
                                ["TermsAndConditions"] = offer.TermsAndConditions,
                            }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    var location =
                        $"/companies/{companyId}/databases/{companyDatabaseId}/sales-opportunities/{opportunityId}/offers/{offer.OfferId}";

                    await transaction.CommitAsync(ct);

                    return Results.Created(location, response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 2. List offers for a specific sales opportunity (Admin: read-only all; Agent: own parent opportunity only)
        offers.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            string? status,
            bool? isActive,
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

            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                matchedStatus = MatchOfferStatus(status);
                if (matchedStatus is null)
                {
                    return Results.BadRequest(new
                    {
                        message = "Validation failed.",
                        errors = new Dictionary<string, string>
                        {
                            ["status"] = $"status must be one of: {string.Join(", ", OfferStatuses.All)}."
                        }
                    });
                }
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var opportunity = await db.SalesOpportunities
                .AsNoTracking()
                .Where(so => so.SalesOpportunityId == opportunityId)
                .Select(so => new
                {
                    so.SalesOpportunityId,
                    so.AssignedAgentUserId
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (opportunity is null)
            {
                return Results.NotFound(new
                {
                    message = $"Sales opportunity with ID {opportunityId} does not exist."
                });
            }

            if (currentUser.IsAgent &&
                !string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only view offers for sales opportunities assigned to you.");
            }

            var effectiveIsActive = isActive ?? true;
            var query = db.Offers
                .AsNoTracking()
                .Where(o => o.SalesOpportunityId == opportunityId && o.IsActive == effectiveIsActive);

            if (matchedStatus is not null)
            {
                query = query.Where(o => o.Status == matchedStatus);
            }

            var offerList = await query
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.OfferId)
                .ToListAsync(cancellationToken);

            return Results.Ok(offerList.Select(ToResponse));
        });

        // 3. Get offer details by ID (Admin: read-only all; Agent: own parent opportunity only)
        offers.MapGet("/{offerId:int}", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var opportunity = await db.SalesOpportunities
                .AsNoTracking()
                .Where(so => so.SalesOpportunityId == opportunityId)
                .Select(so => new
                {
                    so.SalesOpportunityId,
                    so.AssignedAgentUserId
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (opportunity is null)
            {
                return Results.NotFound(new
                {
                    message = $"Sales opportunity with ID {opportunityId} does not exist."
                });
            }

            if (currentUser.IsAgent &&
                !string.Equals(opportunity.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only view offers for sales opportunities assigned to you.");
            }

            var offer = await db.Offers
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                    cancellationToken);

            if (offer is null)
            {
                return Results.NotFound(new
                {
                    message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                });
            }

            return Results.Ok(ToResponse(offer));
        });

        // 4. Update editable fields of a Draft offer only (Agent only; own parent opportunity only; Serializable transaction)
        offers.MapPut("/{offerId:int}", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            UpdateOfferRequest request,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = ValidateOfferInput(
                request.OfferAmount,
                request.FinancingType,
                request.RequiresSourceOfFundsVerification,
                request.RequiredAdditionalDocumentTypes,
                request.ProposedClosingDate,
                request.ExpirationDate,
                request.TermsAndConditions,
                request.DeserializationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
                db,
                async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .AsNoTracking()
                        .Where(so => so.SalesOpportunityId == opportunityId)
                        .Select(so => new
                        {
                            so.SalesOpportunityId,
                            so.LeadId,
                            so.PropertyId,
                            so.IsActive,
                            so.Stage,
                            so.AssignedAgentUserId
                        })
                        .FirstOrDefaultAsync(ct);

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
                        return Forbidden("Forbidden: you can only update offers for sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot update offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot update offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be edited."
                        });
                    }

                    if (!string.Equals(offer.Status, OfferStatuses.Draft, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} has status '{offer.Status}' and cannot be edited. Only '{OfferStatuses.Draft}' offers can be updated."
                        });
                    }

                    var contextError = await ValidateLeadAndPropertyForOfferAsync(
                        db,
                        opportunity.LeadId,
                        opportunity.PropertyId,
                        excludeOpportunityId: opportunityId,
                        checkCompetingWonOpportunity: false,
                        actionVerb: $"update offer {offerId}",
                        ct);

                    if (contextError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return contextError;
                    }

                    var oldValues = new Dictionary<string, object?>
                    {
                        ["OfferAmount"] = offer.OfferAmount,
                        ["FinancingType"] = offer.FinancingType,
                        ["RequiresSourceOfFundsVerification"] = offer.RequiresSourceOfFundsVerification,
                        ["RequiredAdditionalDocumentTypes"] = offer.RequiredAdditionalDocumentTypes,
                        ["ProposedClosingDate"] = offer.ProposedClosingDate,
                        ["ExpirationDate"] = offer.ExpirationDate,
                        ["TermsAndConditions"] = offer.TermsAndConditions,
                    };

                    offer.OfferAmount = input!.OfferAmount;
                    offer.FinancingType = input.FinancingType;
                    offer.RequiresSourceOfFundsVerification = input.RequiresSourceOfFundsVerification;
                    offer.RequiredAdditionalDocumentTypes = input.RequiredAdditionalDocumentTypes;
                    offer.ProposedClosingDate = input.ProposedClosingDate;
                    offer.ExpirationDate = input.ExpirationDate;
                    offer.TermsAndConditions = input.TermsAndConditions;
                    offer.UpdatedAt = DateTime.UtcNow;

                    var newValues = new Dictionary<string, object?>
                    {
                        ["OfferAmount"] = offer.OfferAmount,
                        ["FinancingType"] = offer.FinancingType,
                        ["RequiresSourceOfFundsVerification"] = offer.RequiresSourceOfFundsVerification,
                        ["RequiredAdditionalDocumentTypes"] = offer.RequiredAdditionalDocumentTypes,
                        ["ProposedClosingDate"] = offer.ProposedClosingDate,
                        ["ExpirationDate"] = offer.ExpirationDate,
                        ["TermsAndConditions"] = offer.TermsAndConditions,
                    };

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferUpdated,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Updated draft offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: oldValues,
                            NewValues: newValues),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 5. Submit a Draft offer (Agent only; own parent opportunity only; Draft -> Submitted; enforces single active Submitted offer per opportunity)
        offers.MapPatch("/{offerId:int}/submit", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only submit offers for sales opportunities assigned to you.");
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be submitted."
                        });
                    }

                    if (!string.Equals(offer.Status, OfferStatuses.Draft, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot submit offer {offerId} from status '{offer.Status}'. Offer must be in '{OfferStatuses.Draft}' status."
                        });
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot submit offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot submit offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var contextError = await ValidateLeadAndPropertyForOfferAsync(
                        db,
                        opportunity.LeadId,
                        opportunity.PropertyId,
                        excludeOpportunityId: opportunityId,
                        checkCompetingWonOpportunity: true,
                        actionVerb: "submit an offer",
                        ct);

                    if (contextError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return contextError;
                    }

                    var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
                    if (offer.ExpirationDate.HasValue && offer.ExpirationDate.Value < todayUtc)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new
                        {
                            message = "Validation failed.",
                            errors = new Dictionary<string, string>
                            {
                                ["ExpirationDate"] =
                                    $"ExpirationDate ({offer.ExpirationDate.Value:yyyy-MM-dd}) cannot be earlier than the current UTC date ({todayUtc:yyyy-MM-dd}) when submitting an offer."
                            }
                        });
                    }

                    if (offer.ExpirationDate.HasValue &&
                        offer.ProposedClosingDate.HasValue &&
                        offer.ProposedClosingDate.Value < offer.ExpirationDate.Value)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new
                        {
                            message = "Validation failed.",
                            errors = new Dictionary<string, string>
                            {
                                ["ProposedClosingDate"] = "ProposedClosingDate must be on or after ExpirationDate."
                            }
                        });
                    }

                    var activeSubmittedExists = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && o.OfferId != offerId
                              && o.IsActive
                              && o.Status == OfferStatuses.Submitted,
                            ct);

                    if (activeSubmittedExists)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity {opportunityId} already has an active '{OfferStatuses.Submitted}' offer. Resolve or withdraw the existing submitted offer before submitting another."
                        });
                    }

                    var now = DateTime.UtcNow;
                    string oldStatus = offer.Status;
                    string oldOpportunityStage = opportunity.Stage;
                    offer.Status = OfferStatuses.Submitted;
                    offer.SubmittedAt = now;
                    offer.UpdatedAt = now;

                    // Advance parent opportunity to Negotiation if currently in another open stage.
                    if (!string.Equals(opportunity.Stage, SalesOpportunityStages.Negotiation, StringComparison.OrdinalIgnoreCase))
                    {
                        opportunity.Stage = SalesOpportunityStages.Negotiation;
                        opportunity.StageChangedAt = now;
                        opportunity.UpdatedAt = now;
                    }

                    var oldValues = new Dictionary<string, object?> { ["Status"] = oldStatus };
                    var newValues = new Dictionary<string, object?> { ["Status"] = offer.Status };
                    if (!string.Equals(oldOpportunityStage, opportunity.Stage, StringComparison.Ordinal))
                    {
                        oldValues["OpportunityStage"] = oldOpportunityStage;
                        newValues["OpportunityStage"] = opportunity.Stage;
                    }

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferSubmitted,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Submitted offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: oldValues,
                            NewValues: newValues),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 6. Accept a Submitted offer AND atomically transition parent SalesOpportunity to Won (Agent only; own parent opportunity only; Serializable transaction)
        offers.MapPatch("/{offerId:int}/accept", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AcceptOfferRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            var validationErrors = new Dictionary<string, string>();
            var decisionNotes = TrimOrNull(request?.DecisionNotes);
            var outcomeNotes = TrimOrNull(request?.OutcomeNotes);

            if (decisionNotes is not null && decisionNotes.Length > 1000)
            {
                validationErrors["DecisionNotes"] = "DecisionNotes cannot exceed 1000 characters.";
            }

            if (outcomeNotes is not null && outcomeNotes.Length > 1000)
            {
                validationErrors["OutcomeNotes"] = "OutcomeNotes cannot exceed 1000 characters.";
            }

            if (validationErrors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors = validationErrors });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            long? queuedAcceptLoyaltyRequestId = null;
            IResult acceptTxResult;

            await using (var db = tenantDb!)
            {
                acceptTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only accept offers for sales opportunities assigned to you.");
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be accepted."
                        });
                    }

                    if (!string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot accept offer {offerId} from status '{offer.Status}'. Only '{OfferStatuses.Submitted}' offers can be accepted."
                        });
                    }

                    var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
                    if (offer.ExpirationDate.HasValue && offer.ExpirationDate.Value < todayUtc)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot accept offer {offerId} because its ExpirationDate ({offer.ExpirationDate.Value:yyyy-MM-dd}) has passed."
                        });
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot accept offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot accept offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var contextError = await ValidateLeadAndPropertyForOfferAsync(
                        db,
                        opportunity.LeadId,
                        opportunity.PropertyId,
                        excludeOpportunityId: opportunityId,
                        checkCompetingWonOpportunity: true,
                        actionVerb: $"accept offer {offerId}",
                        ct);

                    if (contextError is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return contextError;
                    }

                    var anotherAcceptedOnOpportunity = await db.Offers
                        .AsNoTracking()
                        .AnyAsync(
                            o => o.SalesOpportunityId == opportunityId
                              && o.OfferId != offerId
                              && o.IsActive
                              && o.Status == OfferStatuses.Accepted,
                            ct);

                    if (anotherAcceptedOnOpportunity)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Sales opportunity {opportunityId} already has an '{OfferStatuses.Accepted}' offer."
                        });
                    }

                    var buyerLeadType = await db.Leads
                        .AsNoTracking()
                        .Where(l => l.LeadId == opportunity.LeadId)
                        .Select(l => l.LeadType)
                        .FirstOrDefaultAsync(ct);

                    var buyerLeadDocs = await db.CustomerDocuments
                        .AsNoTracking()
                        .Where(d => d.LeadId == opportunity.LeadId && d.PropertyId == null)
                        .ToListAsync(ct);

                    var buyerDueDiligence = CustomerDocumentRules.EvaluateBuyerOfferAcceptanceGate(
                        buyerLeadType,
                        offer.FinancingType,
                        offer.RequiresSourceOfFundsVerification,
                        offer.RequiredAdditionalDocumentTypes,
                        buyerLeadDocs,
                        todayUtc);

                    if (!buyerDueDiligence.IsSatisfied)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = buyerDueDiligence.BlockingMessage,
                            missingDocuments = buyerDueDiligence.MissingOrUnmetRequirements
                        });
                    }

                    var now = DateTime.UtcNow;
                    string oldOfferStatus = offer.Status;
                    string oldOpportunityStage = opportunity.Stage;

                    // 1-3. Mark target offer Accepted
                    offer.Status = OfferStatuses.Accepted;
                    offer.RespondedAt = now;
                    offer.DecisionNotes = decisionNotes;
                    offer.UpdatedAt = now;

                    // 4. Withdraw any remaining Draft offers on the same opportunity
                    var remainingDrafts = await db.Offers
                        .Where(o => o.SalesOpportunityId == opportunityId
                                 && o.OfferId != offerId
                                 && o.IsActive
                                 && o.Status == OfferStatuses.Draft)
                        .ToListAsync(ct);

                    foreach (var draft in remainingDrafts)
                    {
                        draft.Status = OfferStatuses.Withdrawn;
                        draft.WithdrawnAt = now;
                        draft.WithdrawalReason = "Superseded by accepted offer";
                        draft.UpdatedAt = now;
                    }

                    // 5-10. Transition parent SalesOpportunity to Won (Property.ListingStatus and Lead.Status are untouched)
                    opportunity.Stage = SalesOpportunityStages.Won;
                    opportunity.StageChangedAt = now;
                    opportunity.ClosedAt = now;
                    opportunity.ClosedAmount = offer.OfferAmount;
                    opportunity.LossReason = null;
                    opportunity.OutcomeNotes = outcomeNotes;
                    opportunity.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferAccepted,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Accepted offer '{offer.OfferCode}' for {offer.OfferAmount:C} and closed opportunity #{opportunityId} as Won.",
                            OldValues: new Dictionary<string, object?>
                            {
                                ["Status"] = oldOfferStatus,
                                ["OpportunityStage"] = oldOpportunityStage,
                            },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = offer.Status,
                                ["OpportunityStage"] = opportunity.Stage,
                                ["ClosedAmount"] = opportunity.ClosedAmount,
                                ["DecisionNotes"] = offer.DecisionNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var queuedRequest = await loyaltyService.EnqueueLeadRecalculationAsync(
                        db,
                        opportunity.LeadId,
                        LoyaltyTriggerSources.OfferAccepted,
                        offer.OfferCode,
                        currentUser.UserId,
                        notes: null,
                        ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);
                    queuedAcceptLoyaltyRequestId = queuedRequest?.LoyaltyRecalculationRequestId;

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
            }

            if (queuedAcceptLoyaltyRequestId is > 0)
            {
                await loyaltyService.TryProcessRecalculationRequestPostCommitAsync(
                    companyId,
                    companyDatabaseId,
                    queuedAcceptLoyaltyRequestId.Value,
                    currentUser.UserId,
                    CancellationToken.None);
            }

            return acceptTxResult;
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 7. Reject a Submitted offer (Agent only; own parent opportunity only; Submitted -> Rejected; parent opportunity remains open)
        offers.MapPatch("/{offerId:int}/reject", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            RejectOfferRequest request,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var decisionNotes = TrimOrNull(request.DecisionNotes);
            if (decisionNotes is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["DecisionNotes"] = "DecisionNotes is required when rejecting an offer."
                    }
                });
            }

            if (decisionNotes.Length > 1000)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["DecisionNotes"] = "DecisionNotes cannot exceed 1000 characters."
                    }
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only reject offers for sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot reject offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot reject offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be rejected."
                        });
                    }

                    if (!string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot reject offer {offerId} from status '{offer.Status}'. Only '{OfferStatuses.Submitted}' offers can be rejected."
                        });
                    }

                    var now = DateTime.UtcNow;
                    string oldStatus = offer.Status;
                    offer.Status = OfferStatuses.Rejected;
                    offer.RespondedAt = now;
                    offer.DecisionNotes = decisionNotes;
                    offer.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferRejected,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Rejected offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = offer.Status,
                                ["DecisionNotes"] = offer.DecisionNotes,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 8. Withdraw a Draft or Submitted offer (Agent only; own parent opportunity only; Draft | Submitted -> Withdrawn)
        offers.MapPatch("/{offerId:int}/withdraw", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            WithdrawOfferRequest request,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var withdrawalReason = TrimOrNull(request.WithdrawalReason);
            if (withdrawalReason is null)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["WithdrawalReason"] = "WithdrawalReason is required when withdrawing an offer."
                    }
                });
            }

            if (withdrawalReason.Length > 500)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["WithdrawalReason"] = "WithdrawalReason cannot exceed 500 characters."
                    }
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only withdraw offers for sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot withdraw offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot withdraw offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be withdrawn."
                        });
                    }

                    var canWithdraw =
                        string.Equals(offer.Status, OfferStatuses.Draft, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase);

                    if (!canWithdraw)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot withdraw offer {offerId} from status '{offer.Status}'. Allowed source statuses: {OfferStatuses.Draft}, {OfferStatuses.Submitted}."
                        });
                    }

                    var now = DateTime.UtcNow;
                    string oldStatus = offer.Status;
                    offer.Status = OfferStatuses.Withdrawn;
                    offer.WithdrawnAt = now;
                    offer.WithdrawalReason = withdrawalReason;
                    offer.UpdatedAt = now;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferWithdrawn,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Withdrew offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["Status"] = offer.Status,
                                ["WithdrawalReason"] = offer.WithdrawalReason,
                            }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 9. Mark a Submitted offer Expired (Agent only; own parent opportunity only; Submitted -> Expired)
        offers.MapPatch("/{offerId:int}/expire", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ExpireOfferRequest? request,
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

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            var decisionNotes = TrimOrNull(request?.DecisionNotes);
            if (decisionNotes is not null && decisionNotes.Length > 1000)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["DecisionNotes"] = "DecisionNotes cannot exceed 1000 characters."
                    }
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only expire offers for sales opportunities assigned to you.");
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot expire offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (!IsOpenOpportunityStage(opportunity.Stage))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot expire offer {offerId} while sales opportunity {opportunityId} is in '{opportunity.Stage}' stage."
                        });
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} is archived and cannot be marked as expired."
                        });
                    }

                    if (!string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot expire offer {offerId} from status '{offer.Status}'. Only '{OfferStatuses.Submitted}' offers can expire."
                        });
                    }

                    // An offer remains valid throughout its ExpirationDate and becomes eligible for expiration
                    // only on the following UTC calendar date (todayUtc > ExpirationDate).
                    // If ExpirationDate is null (seller response deadline lapsed), manual expiration is allowed.
                    var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
                    if (offer.ExpirationDate.HasValue && offer.ExpirationDate.Value >= todayUtc)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot expire offer {offerId} because it remains valid through its ExpirationDate ({offer.ExpirationDate.Value:yyyy-MM-dd} UTC) and can only be marked expired starting on the following UTC date. Use the withdraw or reject endpoint instead."
                        });
                    }

                    string oldStatus = offer.Status;
                    offer.Status = OfferStatuses.Expired;
                    if (decisionNotes is not null)
                    {
                        offer.DecisionNotes = decisionNotes;
                    }
                    offer.UpdatedAt = DateTime.UtcNow;

                    var newValues = new Dictionary<string, object?> { ["Status"] = offer.Status };
                    if (decisionNotes is not null)
                    {
                        newValues["DecisionNotes"] = offer.DecisionNotes;
                    }

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferExpired,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Marked offer '{offer.OfferCode}' on sales opportunity #{opportunityId} as expired.",
                            OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                            NewValues: newValues),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 10. Soft-archive an offer (Agent only; own parent opportunity only; blocked for Submitted or Accepted offers, or when parent opportunity is archived or Won; idempotent if already archived)
        offers.MapPatch("/{offerId:int}/archive", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyAgentAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            var agentError = await ValidateAgentEligibilityAsync(
                masterDb, companyId, currentUser.UserId!, cancellationToken);
            if (agentError is not null)
            {
                return agentError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            long? queuedArchiveLoyaltyRequestId = null;
            IResult archiveTxResult;

            await using (var db = tenantDb!)
            {
                archiveTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(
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
                        return Forbidden("Forbidden: you can only archive offers for sales opportunities assigned to you.");
                    }

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    if (offer is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.NotFound(new
                        {
                            message = $"Offer with ID {offerId} does not exist for sales opportunity {opportunityId}."
                        });
                    }

                    if (!offer.IsActive)
                    {
                        var alreadyArchivedResponse = ToResponse(offer);
                        await transaction.RollbackAsync(ct);
                        return Results.Ok(alreadyArchivedResponse);
                    }

                    if (!opportunity.IsActive)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot archive offer {offerId} because sales opportunity {opportunityId} is archived."
                        });
                    }

                    if (string.Equals(opportunity.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Cannot archive offer {offerId} because sales opportunity {opportunityId} is in '{SalesOpportunityStages.Won}' stage."
                        });
                    }

                    if (string.Equals(offer.Status, OfferStatuses.Accepted, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} has status '{OfferStatuses.Accepted}' and cannot be archived."
                        });
                    }

                    if (string.Equals(offer.Status, OfferStatuses.Submitted, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"Offer with ID {offerId} has status '{OfferStatuses.Submitted}' and cannot be archived while pending decision. Withdraw, reject, or expire the offer first."
                        });
                    }

                    offer.IsActive = false;
                    offer.UpdatedAt = DateTime.UtcNow;

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferArchived,
                            AuditEntityTypes.Offer,
                            offer.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Archived offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = true },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = false }),
                        ct);

                    await db.SaveChangesAsync(ct);

                    var queuedRequest = await loyaltyService.EnqueueLeadRecalculationAsync(
                        db,
                        opportunity.LeadId,
                        LoyaltyTriggerSources.OfferArchived,
                        offer.OfferCode,
                        currentUser.UserId,
                        notes: null,
                        ct);

                    var response = ToResponse(offer);
                    await transaction.CommitAsync(ct);
                    queuedArchiveLoyaltyRequestId = queuedRequest?.LoyaltyRecalculationRequestId;

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
            }

            if (queuedArchiveLoyaltyRequestId is > 0)
            {
                await loyaltyService.TryProcessRecalculationRequestPostCommitAsync(
                    companyId,
                    companyDatabaseId,
                    queuedArchiveLoyaltyRequestId.Value,
                    currentUser.UserId,
                    CancellationToken.None);
            }

            return archiveTxResult;
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 11. Restore an archived offer (Admin: any eligible offer; Agent: own eligible parent opportunity only; enforces hierarchy/lifecycle/unique indexes)
        offers.MapPatch("/{offerId:int}/restore", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            int offerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var accessError = VerifyCompanyMemberAccess(currentUser, companyId);
            if (accessError is not null)
            {
                return accessError;
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0 || offerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, opportunityId and offerId must be positive integers."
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

            long? queuedRestoreLoyaltyRequestId = null;
            IResult restoreTxResult;

            await using (var db = tenantDb!)
            {
                restoreTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(
                    db,
                    async (transaction, ct) =>
                {
                    var opportunity = await db.SalesOpportunities
                        .AsNoTracking()
                        .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, ct);

                    var offer = await db.Offers
                        .FirstOrDefaultAsync(
                            o => o.OfferId == offerId && o.SalesOpportunityId == opportunityId,
                            ct);

                    Lead? grandparentLead = null;
                    Property? grandparentProperty = null;
                    bool hasCompetingSubmitted = false;
                    bool hasCompetingAccepted = false;
                    bool hasCompetingWonProperty = false;

                    if (opportunity is not null)
                    {
                        grandparentLead = await db.Leads
                            .AsNoTracking()
                            .FirstOrDefaultAsync(l => l.LeadId == opportunity.LeadId, ct);

                        grandparentProperty = await db.Properties
                            .AsNoTracking()
                            .FirstOrDefaultAsync(p => p.PropertyId == opportunity.PropertyId, ct);

                        hasCompetingSubmitted = await db.Offers
                            .AsNoTracking()
                            .AnyAsync(
                                o => o.SalesOpportunityId == opportunityId
                                  && o.OfferId != offerId
                                  && o.IsActive
                                  && o.Status == OfferStatuses.Submitted,
                                ct);

                        hasCompetingAccepted = await db.Offers
                            .AsNoTracking()
                            .AnyAsync(
                                o => o.SalesOpportunityId == opportunityId
                                  && o.OfferId != offerId
                                  && o.IsActive
                                  && o.Status == OfferStatuses.Accepted,
                                ct);

                        hasCompetingWonProperty = await db.SalesOpportunities
                            .AsNoTracking()
                            .AnyAsync(
                                so => so.PropertyId == opportunity.PropertyId
                                   && so.SalesOpportunityId != opportunityId
                                   && so.IsActive
                                   && so.Stage == SalesOpportunityStages.Won,
                                ct);
                    }

                    var decision = ArchiveRestoreRules.EvaluateOfferRestore(
                        currentUser,
                        companyId,
                        new ArchiveRestoreRules.OfferRestoreContext
                        {
                            ParentOpportunity = opportunity,
                            Offer = offer,
                            GrandparentLead = grandparentLead,
                            GrandparentProperty = grandparentProperty,
                            HasCompetingActiveSubmittedOffer = hasCompetingSubmitted,
                            HasCompetingActiveAcceptedOffer = hasCompetingAccepted,
                            HasCompetingActiveWonForProperty = hasCompetingWonProperty
                        },
                        DateOnly.FromDateTime(DateTime.UtcNow));

                    if (!decision.IsAllowed)
                    {
                        await transaction.RollbackAsync(ct);
                        return ArchiveRestoreRules.ToHttpResult(decision);
                    }

                    ArchiveRestoreRules.ApplyRestore(offer!, DateTime.UtcNow);
                    await db.SaveChangesAsync(ct);

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            AuditActions.OfferRestored,
                            AuditEntityTypes.Offer,
                            offer!.OfferId.ToString(),
                            $"{offer.OfferCode} (Opportunity #{opportunityId})",
                            $"Restored archived offer '{offer.OfferCode}' on sales opportunity #{opportunityId}.",
                            OldValues: new Dictionary<string, object?> { ["IsActive"] = false },
                            NewValues: new Dictionary<string, object?> { ["IsActive"] = true }),
                        ct);
                    await db.SaveChangesAsync(ct);

                    var queuedRequest = await loyaltyService.EnqueueLeadRecalculationAsync(
                        db,
                        opportunity!.LeadId,
                        LoyaltyTriggerSources.OfferRestored,
                        offer!.OfferCode,
                        currentUser.UserId,
                        notes: null,
                        ct);

                    var response = ToResponse(offer!);
                    await transaction.CommitAsync(ct);
                    queuedRestoreLoyaltyRequestId = queuedRequest?.LoyaltyRecalculationRequestId;

                    return Results.Ok(response);
                },
                SerializableTransactionConfig,
                cancellationToken);
            }

            if (queuedRestoreLoyaltyRequestId is > 0)
            {
                await loyaltyService.TryProcessRecalculationRequestPostCommitAsync(
                    companyId,
                    companyDatabaseId,
                    queuedRestoreLoyaltyRequestId.Value,
                    currentUser.UserId,
                    CancellationToken.None);
            }

            return restoreTxResult;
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
            return Forbidden("Forbidden: only Agents can create, update, or transition offers.");
        }

        return null;
    }

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    // Validates the linked Lead (active, Buyer, not Closed/Lost), linked Property (active and
    // Approved/Published without exposing hidden statuses), and optional competing Won SalesOpportunity.
    private static async Task<IResult?> ValidateLeadAndPropertyForOfferAsync(
        TenantCRMdbContext db,
        int leadId,
        int propertyId,
        int? excludeOpportunityId,
        bool checkCompetingWonOpportunity,
        string actionVerb,
        CancellationToken cancellationToken)
    {
        var lead = await db.Leads
            .AsNoTracking()
            .Where(l => l.LeadId == leadId)
            .Select(l => new
            {
                l.LeadId,
                l.IsActive,
                l.LeadType,
                l.Status
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (lead is null || !lead.IsActive)
        {
            return Results.NotFound(new
            {
                message = $"Lead with ID {leadId} does not exist."
            });
        }

        if (!string.Equals(lead.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} because Lead {leadId} is not a '{LeadTypes.Buyer}' lead."
            });
        }

        if (string.Equals(lead.Status, LeadStatuses.Closed, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lead.Status, LeadStatuses.Lost, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new
            {
                message = $"Cannot {actionVerb} because Lead {leadId} has status '{lead.Status}'."
            });
        }

        var property = await db.Properties
            .AsNoTracking()
            .Where(p => p.PropertyId == propertyId)
            .Select(p => new
            {
                p.PropertyId,
                p.IsActive,
                p.ListingStatus
            })
            .FirstOrDefaultAsync(cancellationToken);

        var isEligibleProperty =
            property is not null &&
            property.IsActive &&
            (string.Equals(property.ListingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(property.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase));

        if (!isEligibleProperty)
        {
            return Results.NotFound(new
            {
                message = $"Property with ID {propertyId} does not exist or is not available."
            });
        }

        if (checkCompetingWonOpportunity)
        {
            var propertyAlreadyWon = await db.SalesOpportunities
                .AsNoTracking()
                .AnyAsync(
                    so => so.PropertyId == propertyId
                       && (!excludeOpportunityId.HasValue || so.SalesOpportunityId != excludeOpportunityId.Value)
                       && so.IsActive
                       && so.Stage == SalesOpportunityStages.Won,
                    cancellationToken);

            if (propertyAlreadyWon)
            {
                return Results.Conflict(new
                {
                    message = $"Cannot {actionVerb} because Property {propertyId} already has an active '{SalesOpportunityStages.Won}' sales opportunity."
                });
            }
        }

        return null;
    }

    // Verifies that the authenticated Agent user exists in MasterCRM,
    // belongs to companyId, is active, is not currently locked out, and holds the Agent role.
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
                message = $"Assigned Agent user with ID '{agentUserId}' does not exist."
            });
        }

        if (user.CompanyId != companyId)
        {
            return Results.BadRequest(new
            {
                message = $"Assigned user '{agentUserId}' does not belong to Company {companyId} and is not eligible to manage offers."
            });
        }

        if (!user.IsActive)
        {
            return Results.BadRequest(new
            {
                message = $"Assigned Agent user '{agentUserId}' is inactive and cannot manage offers."
            });
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return Results.BadRequest(new
            {
                message = $"Assigned Agent user '{agentUserId}' is currently locked out and cannot manage offers."
            });
        }

        if (!user.HasAgentRole)
        {
            return Results.BadRequest(new
            {
                message = $"Assigned user '{agentUserId}' does not have the '{AppRoles.Agent}' role and cannot manage offers."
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

    private static (ValidatedOfferInput? Input, Dictionary<string, string> Errors) ValidateOfferInput(
        decimal? rawOfferAmount,
        string? rawFinancingType,
        bool? rawRequiresSourceOfFundsVerification,
        string? rawRequiredAdditionalDocumentTypes,
        DateOnly? rawProposedClosingDate,
        DateOnly? rawExpirationDate,
        string? rawTermsAndConditions,
        Dictionary<string, string>? deserializationErrors)
    {
        var errors = new Dictionary<string, string>();

        if (!rawOfferAmount.HasValue)
        {
            errors["OfferAmount"] = "OfferAmount is required.";
        }
        else if (rawOfferAmount.Value <= 0)
        {
            errors["OfferAmount"] = "OfferAmount must be greater than zero.";
        }
        else if (rawOfferAmount.Value >= 10_000_000_000_000_000m)
        {
            errors["OfferAmount"] = "OfferAmount is too large.";
        }
        else if (decimal.Round(rawOfferAmount.Value, 2) != rawOfferAmount.Value)
        {
            errors["OfferAmount"] = "OfferAmount cannot have more than 2 decimal places.";
        }

        var financingType = TrimOrNull(rawFinancingType);
        if (financingType is not null && financingType.Length > 50)
        {
            errors["FinancingType"] = "FinancingType cannot exceed 50 characters.";
        }

        string? normalizedAdditionalDocTypes = null;
        var parsedAdditional = CustomerDocumentRules.ParseAdditionalDocumentTypes(
            rawRequiredAdditionalDocumentTypes,
            out var additionalErrors);
        foreach (var kv in additionalErrors)
        {
            errors[kv.Key] = kv.Value;
        }

        if (additionalErrors.Count == 0 && parsedAdditional.Count > 0)
        {
            normalizedAdditionalDocTypes = string.Join(",", parsedAdditional);
            if (normalizedAdditionalDocTypes.Length > 200)
            {
                errors["RequiredAdditionalDocumentTypes"] = "RequiredAdditionalDocumentTypes cannot exceed 200 characters.";
            }
        }

        if (deserializationErrors is not null &&
            deserializationErrors.TryGetValue(nameof(CreateOfferRequest.ProposedClosingDate), out var closingDateError))
        {
            errors["ProposedClosingDate"] = closingDateError;
        }

        if (deserializationErrors is not null &&
            deserializationErrors.TryGetValue(nameof(CreateOfferRequest.ExpirationDate), out var expirationDateError))
        {
            errors["ExpirationDate"] = expirationDateError;
        }

        if (!errors.ContainsKey("ProposedClosingDate") &&
            !errors.ContainsKey("ExpirationDate") &&
            rawExpirationDate.HasValue &&
            rawProposedClosingDate.HasValue &&
            rawProposedClosingDate.Value < rawExpirationDate.Value)
        {
            errors["ProposedClosingDate"] = "ProposedClosingDate must be on or after ExpirationDate.";
        }

        var termsAndConditions = TrimOrNull(rawTermsAndConditions);
        if (termsAndConditions is not null && termsAndConditions.Length > 2000)
        {
            errors["TermsAndConditions"] = "TermsAndConditions cannot exceed 2000 characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new ValidatedOfferInput
        {
            OfferAmount = rawOfferAmount!.Value,
            FinancingType = financingType,
            RequiresSourceOfFundsVerification = rawRequiresSourceOfFundsVerification ?? false,
            RequiredAdditionalDocumentTypes = normalizedAdditionalDocTypes,
            ProposedClosingDate = rawProposedClosingDate,
            ExpirationDate = rawExpirationDate,
            TermsAndConditions = termsAndConditions
        }, errors);
    }

    private static bool IsOpenOpportunityStage(string? stage) =>
        SalesOpportunityStages.Open.Any(s => string.Equals(s, stage, StringComparison.OrdinalIgnoreCase));

    private static string? MatchOfferStatus(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return OfferStatuses.All.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;

    private static OfferResponse ToResponse(Offer offer) => new()
    {
        OfferId = offer.OfferId,
        OfferCode = offer.OfferCode,
        SalesOpportunityId = offer.SalesOpportunityId,
        OfferAmount = offer.OfferAmount,
        Status = offer.Status,
        FinancingType = offer.FinancingType,
        RequiresSourceOfFundsVerification = offer.RequiresSourceOfFundsVerification,
        RequiredAdditionalDocumentTypes = offer.RequiredAdditionalDocumentTypes,
        ProposedClosingDate = offer.ProposedClosingDate,
        ExpirationDate = offer.ExpirationDate,
        TermsAndConditions = offer.TermsAndConditions,
        SubmittedAt = SpecifyUtc(offer.SubmittedAt),
        RespondedAt = SpecifyUtc(offer.RespondedAt),
        DecisionNotes = offer.DecisionNotes,
        WithdrawnAt = SpecifyUtc(offer.WithdrawnAt),
        WithdrawalReason = offer.WithdrawalReason,
        IsActive = offer.IsActive,
        CreatedAt = SpecifyUtc(offer.CreatedAt),
        UpdatedAt = SpecifyUtc(offer.UpdatedAt)
    };
}

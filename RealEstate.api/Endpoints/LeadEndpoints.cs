using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Contracts;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class LeadEndpoints
{
    internal static readonly SerializableTransactionOptions SerializableTransactionConfig =
        CustomerLoyaltyEvaluationService.WithLoyaltyOutboxRetry(
            SerializableTransactionOptions.ForHighContention() with
            {
                CatchDbUpdateConcurrencyException = true,
                CatchConstraintConflict = true,
                WalkFullExceptionChainForConstraintConflict = true,
                TransientRetriesExhaustedResult = static () => Results.Conflict(new
                {
                    message = "Concurrency conflict: another concurrent update modified the lead or related records. Please retry."
                }),
                ConcurrencyConflictResult = static _ => Results.Conflict(new
                {
                    message = "Concurrency conflict: the lead was modified concurrently."
                }),
                ConstraintConflictResult = static _ => Results.Conflict(new
                {
                    message = "Unable to save the lead update due to a database constraint conflict."
                }),
                FallbackConflictResult = static () => Results.Conflict(new
                {
                    message = "Concurrency conflict: unable to complete the lead update due to concurrent modifications."
                })
            });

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

            var (referralInput, referralErrors) = LoyaltyBenefitsPromotionsRules.ValidateReferralInput(
                request.ReferredByCustomerId,
                request.ReferralNotes);

            foreach (var kv in referralErrors)
            {
                errors[kv.Key] = kv.Value;
            }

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

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                // Strict lock ordering: acquire sp_getapplock(LEAD) before taking Serializable key-range locks.
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Lead,
                    ct);

                Customer? referrerCustomer = null;
                if (referralInput!.ReferredByCustomerId.HasValue)
                {
                    referrerCustomer = await db.Customers
                        .AsNoTracking()
                        .Include(c => c.Lead)
                        .FirstOrDefaultAsync(c => c.CustomerId == referralInput.ReferredByCustomerId.Value, ct);

                    var referrerDecision = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(
                        targetLeadId: null,
                        referrerCustomer);

                    if (!referrerDecision.IsAllowed)
                    {
                        await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                        return LoyaltyBenefitsPromotionsRules.ToHttpResult(referrerDecision);
                    }
                }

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
                    ReferredByCustomerId = referralInput.ReferredByCustomerId,
                    ReferralNotes = referralInput.ReferralNotes,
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
                            ["ReferredByCustomerId"] = lead.ReferredByCustomerId,
                            ["ReferredByCustomerCode"] = referrerCustomer?.CustomerCode,
                            ["ReferralNotes"] = lead.ReferralNotes,
                            ["AssignedAgentUserId"] = lead.AssignedAgentUserId,
                        }));

                if (lead.ReferredByCustomerId.HasValue)
                {
                    auditRecorder.AddWithActor(
                        db,
                        auditActor,
                        new AuditLogEntry(
                            AuditActions.LeadReferralUpdated,
                            AuditEntityTypes.Lead,
                            lead.LeadId.ToString(),
                            $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                            $"Attributed referral on lead '{lead.LeadCode}' to customer '{referrerCustomer?.CustomerCode}'.",
                            OldValues: new Dictionary<string, object?>
                            {
                                ["ReferredByCustomerId"] = null,
                                ["ReferralNotes"] = null
                            },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["ReferredByCustomerId"] = lead.ReferredByCustomerId,
                                ["ReferredByCustomerCode"] = referrerCustomer?.CustomerCode,
                                ["ReferralNotes"] = lead.ReferralNotes
                            }));
                }

                await db.SaveChangesAsync(ct);

                var response = ToResponse(lead, referredByCustomerCode: referrerCustomer?.CustomerCode);
                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/leads/{lead.LeadId}",
                    response);
            }, SerializableTransactionConfig, cancellationToken);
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
                    ConvertedAt = l.Customer != null ? (DateTime?)l.Customer.ConvertedAt : null,
                    ReferredByCustomerCode = l.ReferredByCustomer != null ? l.ReferredByCustomer.CustomerCode : null
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(leadList.Select(x =>
                ToResponse(x.Lead, x.CustomerId, x.CustomerCode, x.ConvertedAt, x.ReferredByCustomerCode)));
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
                    ConvertedAt = l.Customer != null ? (DateTime?)l.Customer.ConvertedAt : null,
                    ReferredByCustomerCode = l.ReferredByCustomer != null ? l.ReferredByCustomer.CustomerCode : null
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

            return Results.Ok(ToResponse(item.Lead, item.CustomerId, item.CustomerCode, item.ConvertedAt, item.ReferredByCustomerCode));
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

            bool hasExplicitReferralUpdate = request.ClearReferral ||
                                             request.ReferredByCustomerId.HasValue ||
                                             request.ReferralNotes is not null;

            LoyaltyBenefitsPromotionsRules.ValidatedReferralInput? referralInput = null;
            if (request.ClearReferral)
            {
                if (request.ReferredByCustomerId.HasValue || !string.IsNullOrWhiteSpace(request.ReferralNotes))
                {
                    errors["ClearReferral"] = "Cannot specify ReferredByCustomerId or ReferralNotes when ClearReferral is true.";
                }
                else
                {
                    referralInput = new LoyaltyBenefitsPromotionsRules.ValidatedReferralInput(null, null);
                }
            }
            else if (hasExplicitReferralUpdate)
            {
                var (validatedRef, refErrors) = LoyaltyBenefitsPromotionsRules.ValidateReferralInput(
                    request.ReferredByCustomerId,
                    request.ReferralNotes);
                foreach (var kv in refErrors)
                {
                    errors[kv.Key] = kv.Value;
                }
                referralInput = validatedRef;
            }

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

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var lead = await db.Leads
                    .Include(l => l.ReferredByCustomer)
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

                int? oldReferredByCustomerId = lead.ReferredByCustomerId;
                string? oldReferredByCustomerCode = lead.ReferredByCustomer?.CustomerCode;
                string? oldReferralNotes = lead.ReferralNotes;
                string? newReferredByCustomerCode = oldReferredByCustomerCode;

                if (hasExplicitReferralUpdate)
                {
                    if (referralInput!.ReferredByCustomerId.HasValue)
                    {
                        var referrerCustomer = await db.Customers
                            .AsNoTracking()
                            .Include(c => c.Lead)
                            .FirstOrDefaultAsync(c => c.CustomerId == referralInput.ReferredByCustomerId.Value, ct);

                        var referrerDecision = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(
                            targetLeadId: leadId,
                            referrerCustomer);

                        if (!referrerDecision.IsAllowed)
                        {
                            await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                            return LoyaltyBenefitsPromotionsRules.ToHttpResult(referrerDecision);
                        }

                        newReferredByCustomerCode = referrerCustomer!.CustomerCode;
                    }
                    else
                    {
                        newReferredByCustomerCode = null;
                    }
                }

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
                    ["ReferredByCustomerId"] = lead.ReferredByCustomerId,
                    ["ReferralNotes"] = lead.ReferralNotes,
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
                if (hasExplicitReferralUpdate)
                {
                    lead.ReferredByCustomerId = referralInput!.ReferredByCustomerId;
                    lead.ReferralNotes = referralInput.ReferralNotes;
                }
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

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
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
                            ["ReferredByCustomerId"] = lead.ReferredByCustomerId,
                            ["ReferralNotes"] = lead.ReferralNotes,
                        }));

                if (oldReferredByCustomerId != lead.ReferredByCustomerId ||
                    !string.Equals(oldReferralNotes, lead.ReferralNotes, StringComparison.Ordinal))
                {
                    auditRecorder.AddWithActor(
                        db,
                        auditActor,
                        new AuditLogEntry(
                            AuditActions.LeadReferralUpdated,
                            AuditEntityTypes.Lead,
                            lead.LeadId.ToString(),
                            $"{lead.LeadCode} — {PersonNameFormatter.FormatFullName(lead.FirstName, lead.MiddleName, lead.LastName)}",
                            $"Updated referral attribution on lead '{lead.LeadCode}'.",
                            OldValues: new Dictionary<string, object?>
                            {
                                ["ReferredByCustomerId"] = oldReferredByCustomerId,
                                ["ReferredByCustomerCode"] = oldReferredByCustomerCode,
                                ["ReferralNotes"] = oldReferralNotes
                            },
                            NewValues: new Dictionary<string, object?>
                            {
                                ["ReferredByCustomerId"] = lead.ReferredByCustomerId,
                                ["ReferredByCustomerCode"] = newReferredByCustomerCode,
                                ["ReferralNotes"] = lead.ReferralNotes
                            }));
                }

                await db.SaveChangesAsync(ct);

                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(lead, existingCustomer, newReferredByCustomerCode));
            }, SerializableTransactionConfig, cancellationToken);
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
            ICustomerLoyaltyEvaluationService loyaltyService,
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

            long? queuedArchiveLoyaltyRequestId = null;
            IResult archiveTxResult;

            await using (var db = tenantDb!)
            {
                archiveTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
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

                var queuedRequest = await loyaltyService.EnqueueLeadRecalculationAsync(
                    db,
                    lead.LeadId,
                    LoyaltyTriggerSources.LeadArchived,
                    lead.LeadCode,
                    currentUser.UserId,
                    notes: null,
                    ct);

                await transaction.CommitAsync(ct);
                queuedArchiveLoyaltyRequestId = queuedRequest?.LoyaltyRecalculationRequestId;

                return Results.Ok(ToResponse(lead));
            }, SerializableTransactionConfig, cancellationToken);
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

            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var lead = await db.Leads
                    .Include(l => l.ReferredByCustomer)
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
            }, SerializableTransactionConfig, cancellationToken);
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
            ICustomerLoyaltyEvaluationService loyaltyService,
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

            long? queuedRestoreLoyaltyRequestId = null;
            IResult restoreTxResult;

            await using (var db = tenantDb!)
            {
                restoreTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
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

                var queuedRequest = await loyaltyService.EnqueueLeadRecalculationAsync(
                    db,
                    lead.LeadId,
                    LoyaltyTriggerSources.LeadRestored,
                    lead.LeadCode,
                    currentUser.UserId,
                    notes: null,
                    ct);

                await transaction.CommitAsync(ct);
                queuedRestoreLoyaltyRequestId = queuedRequest?.LoyaltyRecalculationRequestId;

                return Results.Ok(ToResponse(lead!, existingCustomer));
            }, SerializableTransactionConfig, cancellationToken);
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
            ICustomerLoyaltyEvaluationService loyaltyService,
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

            long? queuedConvertLoyaltyRequestId = null;
            IResult convertTxResult;

            await using (var db = tenantDb!)
            {
                convertTxResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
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
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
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

                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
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

                var queuedRequest = await loyaltyService.EnqueueCustomerRecalculationAsync(
                    db,
                    customer!.CustomerId,
                    LoyaltyTriggerSources.LeadConverted,
                    customer.CustomerCode,
                    currentUser.UserId,
                    notes: null,
                    ct);

                await transaction.CommitAsync(ct);
                queuedConvertLoyaltyRequestId = queuedRequest.LoyaltyRecalculationRequestId;

                var response = CustomerEndpoints.ToResponse(customer!, lead!);
                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/customers/{customer!.CustomerId}",
                    response);
            }, SerializableTransactionConfig with
            {
                OnRetriesExhaustedAsync = async ct =>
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
                }
            }, cancellationToken);
            }

            if (queuedConvertLoyaltyRequestId is > 0)
            {
                await loyaltyService.TryProcessRecalculationRequestPostCommitAsync(
                    companyId,
                    companyDatabaseId,
                    queuedConvertLoyaltyRequestId.Value,
                    currentUser.UserId,
                    CancellationToken.None);
            }

            return convertTxResult;
        }).RequireAuthorization(AuthPolicies.AgentOnly);

        // 9. Update or clear referral attribution on an active lead (Admin: any company lead; Agent: own assigned lead only)
        leads.MapPatch("/{leadId:int}/referral", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            UpdateLeadReferralRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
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

            var (referralInput, errors) = LoyaltyBenefitsPromotionsRules.ValidateReferralInput(
                request.ReferredByCustomerId,
                request.ReferralNotes);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb,
                companyId,
                currentUser,
                requireAdmin: currentUser.IsAdmin,
                cancellationToken);

            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory,
                companyId,
                companyDatabaseId,
                cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var lead = await db.Leads
                    .Include(l => l.Customer)
                    .Include(l => l.ReferredByCustomer)
                    .FirstOrDefaultAsync(l => l.LeadId == leadId, ct);

                var referralAccess = LoyaltyBenefitsPromotionsRules.EvaluateLeadReferralAccess(
                    currentUser,
                    companyId,
                    lead);

                if (!referralAccess.IsAllowed)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return LoyaltyBenefitsPromotionsRules.ToHttpResult(referralAccess);
                }

                string? newReferrerCode = null;
                if (referralInput!.ReferredByCustomerId.HasValue)
                {
                    var referrerCustomer = await db.Customers
                        .AsNoTracking()
                        .Include(c => c.Lead)
                        .FirstOrDefaultAsync(c => c.CustomerId == referralInput.ReferredByCustomerId.Value, ct);

                    var referrerDecision = LoyaltyBenefitsPromotionsRules.ValidateReferrerEligibility(
                        leadId,
                        referrerCustomer);

                    if (!referrerDecision.IsAllowed)
                    {
                        await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                        return LoyaltyBenefitsPromotionsRules.ToHttpResult(referrerDecision);
                    }

                    newReferrerCode = referrerCustomer!.CustomerCode;
                }

                var entity = lead!;
                int? oldReferrerId = entity.ReferredByCustomerId;
                string? oldReferrerCode = entity.ReferredByCustomer?.CustomerCode;
                string? oldNotes = entity.ReferralNotes;

                if (oldReferrerId == referralInput.ReferredByCustomerId &&
                    string.Equals(oldNotes, referralInput.ReferralNotes, StringComparison.Ordinal))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Ok(ToResponse(entity, entity.Customer, oldReferrerCode));
                }

                entity.ReferredByCustomerId = referralInput.ReferredByCustomerId;
                entity.ReferralNotes = referralInput.ReferralNotes;
                entity.UpdatedAt = DateTime.UtcNow;

                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.LeadReferralUpdated,
                        AuditEntityTypes.Lead,
                        entity.LeadId.ToString(),
                        $"{entity.LeadCode} — {PersonNameFormatter.FormatFullName(entity.FirstName, entity.MiddleName, entity.LastName)}",
                        entity.ReferredByCustomerId.HasValue
                            ? $"Updated referral attribution on lead '{entity.LeadCode}' to customer '{newReferrerCode}'."
                            : $"Cleared referral attribution on lead '{entity.LeadCode}'.",
                        OldValues: new Dictionary<string, object?>
                        {
                            ["ReferredByCustomerId"] = oldReferrerId,
                            ["ReferredByCustomerCode"] = oldReferrerCode,
                            ["ReferralNotes"] = oldNotes
                        },
                        NewValues: new Dictionary<string, object?>
                        {
                            ["ReferredByCustomerId"] = entity.ReferredByCustomerId,
                            ["ReferredByCustomerCode"] = newReferrerCode,
                            ["ReferralNotes"] = entity.ReferralNotes
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(ToResponse(entity, entity.Customer, newReferrerCode));
            }, SerializableTransactionConfig, cancellationToken);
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

    internal static bool IsTransientSerializationConflict(Exception ex) =>
        SerializableTransactionExecutor.IsTransientSerializationConflict(ex);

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
        SerializableTransactionExecutor.ContainsSqlError(
            ex,
            SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
            SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber);

    private static LeadResponse ToResponse(
        Lead lead,
        Customer? customer = null,
        string? referredByCustomerCode = null) =>
        ToResponse(
            lead,
            customer?.CustomerId,
            customer?.CustomerCode,
            customer?.ConvertedAt,
            referredByCustomerCode);

    private static LeadResponse ToResponse(
        Lead lead,
        int? customerId,
        string? customerCode,
        DateTime? convertedAt,
        string? referredByCustomerCode = null) => new()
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
        ReferredByCustomerId = lead.ReferredByCustomerId,
        ReferredByCustomerCode = referredByCustomerCode,
        ReferralNotes = lead.ReferralNotes,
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

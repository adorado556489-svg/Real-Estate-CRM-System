using System.Globalization;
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

public static class CustomerLoyaltyEndpoints
{
    internal static readonly SerializableTransactionOptions SerializableTransactionConfig =
        CustomerLoyaltyEvaluationService.WithLoyaltyOutboxRetry(
            SerializableTransactionOptions.ForEntity("loyalty tier configuration"));

    private sealed record LoyaltyActorInfo(string FullName);

    public static IEndpointRouteBuilder MapCustomerLoyaltyEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var tenant = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Read configurable loyalty tier thresholds (CompanyMember; strictly read-only, zero DB writes)
        tenant.MapGet("/loyalty/tiers", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var tiers = await loyaltyService.GetTierConfigsReadOnlyAsync(db, cancellationToken);

            return Results.Ok(tiers.OrderBy(t => t.TierRank).Select(ToTierDto).ToList());
        });

        // 2. Explicit Admin-only initialization of missing default loyalty tiers (never called by GET; writes audit atomically)
        tenant.MapPost("/loyalty/tiers/initialize", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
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

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var (tiers, insertedCount) = await loyaltyService.EnsureDefaultTiersInitializedAsync(
                db,
                currentUser.UserId,
                companyId,
                writeAuditEntry: true,
                cancellationToken);

            return Results.Ok(new InitializeLoyaltyTiersResponse
            {
                InitializedCount = insertedCount,
                Tiers = tiers.OrderBy(t => t.TierRank).Select(ToTierDto).ToList()
            });
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 3. Update a configurable tier threshold (AdminOnly; enqueues durable TenantAll outbox atomically, recalculates post-commit safely)
        tenant.MapPut("/loyalty/tiers/{tierCode}", async (
            int companyId,
            int companyDatabaseId,
            string tierCode,
            UpdateLoyaltyTierConfigRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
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

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            LoyaltyTierConfigDto? updatedTierDto = null;
            long recalculationRequestId = 0;
            IResult txErrorResult = Results.Ok();

            await using (var db = tenantDb!)
            {
                await loyaltyService.EnsureDefaultTiersInitializedAsync(
                    db,
                    currentUser.UserId,
                    companyId,
                    writeAuditEntry: false,
                    cancellationToken);

                txErrorResult = await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
                {
                    var allTiers = await db.LoyaltyTierConfigs
                        .OrderBy(t => t.TierRank)
                        .ToListAsync(ct);

                    var (validated, errors, conflictOrNotFound) = CustomerLoyaltyRules.ValidateTierUpdate(
                        tierCode,
                        request.TierName,
                        request.MinimumCompletedPurchases,
                        request.MinimumVerifiedTransactionValue,
                        request.IsActive,
                        allTiers);

                    if (conflictOrNotFound is not null)
                    {
                        await transaction.RollbackAsync(ct);
                        return CustomerLoyaltyRules.ToHttpResult(conflictOrNotFound);
                    }

                    if (errors.Count > 0 || validated is null)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new { message = "Validation failed.", errors });
                    }

                    var target = allTiers.First(t =>
                        string.Equals(t.TierCode, validated.TierCode, StringComparison.Ordinal));

                    var oldValues = new Dictionary<string, object?>
                    {
                        ["TierName"] = target.TierName,
                        ["MinimumCompletedPurchases"] = target.MinimumCompletedPurchases,
                        ["MinimumVerifiedTransactionValue"] = target.MinimumVerifiedTransactionValue,
                        ["IsActive"] = target.IsActive
                    };

                    var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                    target.TierName = validated.TierName;
                    target.MinimumCompletedPurchases = validated.MinimumCompletedPurchases;
                    target.MinimumVerifiedTransactionValue = validated.MinimumVerifiedTransactionValue;
                    target.IsActive = validated.IsActive;
                    target.UpdatedAt = utcNow;
                    target.UpdatedByUserId = currentUser.UserId;

                    var newValues = new Dictionary<string, object?>
                    {
                        ["TierName"] = target.TierName,
                        ["MinimumCompletedPurchases"] = target.MinimumCompletedPurchases,
                        ["MinimumVerifiedTransactionValue"] = target.MinimumVerifiedTransactionValue,
                        ["IsActive"] = target.IsActive
                    };

                    await auditRecorder.AddAsync(
                        db,
                        currentUser,
                        new AuditLogEntry(
                            Action: AuditActions.LoyaltyTierConfigUpdated,
                            EntityType: AuditEntityTypes.LoyaltyTierConfig,
                            EntityId: target.LoyaltyTierConfigId.ToString(CultureInfo.InvariantCulture),
                            EntityDisplayLabel: $"{target.TierCode} ({target.TierName})",
                            Description: $"Updated loyalty tier '{target.TierCode}' thresholds to >= {target.MinimumCompletedPurchases} purchase(s) and >= PHP {target.MinimumVerifiedTransactionValue:N2}.",
                            OldValues: oldValues,
                            NewValues: newValues),
                        ct);

                    var queuedRequest = await loyaltyService.EnqueueTenantRecalculationAsync(
                        db,
                        LoyaltyTriggerSources.TierConfigUpdated,
                        target.TierCode,
                        currentUser.UserId,
                        notes: $"Tier configuration '{target.TierCode}' updated.",
                        ct);

                    await transaction.CommitAsync(ct);

                    updatedTierDto = ToTierDto(target);
                    recalculationRequestId = queuedRequest.LoyaltyRecalculationRequestId;
                    return Results.Ok();
                }, SerializableTransactionConfig, cancellationToken);
            }

            if (updatedTierDto is null)
            {
                return txErrorResult;
            }

            // Recalculate AFTER the business DbContext/transaction has closed and never fail or abort an already-committed tier save on client disconnect.
            var postCommitResponse = await loyaltyService.ExecuteTierUpdatePostCommitAsync(
                companyId,
                companyDatabaseId,
                updatedTierDto,
                recalculationRequestId,
                currentUser.UserId,
                CancellationToken.None);

            return Results.Ok(postCommitResponse);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 4. Loyalty summary & tier breakdown (CompanyMember; strictly read-only; Agent scoped by canonical ownership)
        tenant.MapGet("/loyalty/summary", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var tiers = await loyaltyService.GetTierConfigsReadOnlyAsync(db, cancellationToken);
            var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);

            var customerQuery = db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                .AsQueryable();

            if (currentUser.IsAgent)
            {
                var agentUserId = currentUser.UserId!;
                customerQuery = customerQuery.Where(c =>
                    (!string.IsNullOrEmpty(c.Lead.AssignedAgentUserId)
                        ? c.Lead.AssignedAgentUserId
                        : c.AssignedAgentUserId) == agentUserId);
            }

            var rows = await customerQuery.ToListAsync(cancellationToken);

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            int pendingQueueCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                                 r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                                 (r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                  r.LockedUntilUtc != null &&
                                  r.LockedUntilUtc <= utcNow),
                    cancellationToken);

            int eligibleCount = 0;
            int inactiveCount = 0;
            int notApplicableCount = 0;
            int evaluatedProfilesCount = 0;
            int totalPurchases = 0;
            decimal totalValue = 0m;

            var bucketCounts = new Dictionary<string, (int Count, decimal Value)>(StringComparer.Ordinal);
            foreach (var code in LoyaltyTierCodes.AllHistoryCodes)
            {
                bucketCounts[code] = (0, 0m);
            }

            foreach (var c in rows)
            {
                var eligibility = DetermineEligibility(c, c.Lead);
                switch (eligibility)
                {
                    case LoyaltyEligibilityStatuses.Eligible:
                        eligibleCount++;
                        if (c.LoyaltyProfile is not null)
                        {
                            evaluatedProfilesCount++;
                        }
                        break;
                    case LoyaltyEligibilityStatuses.Inactive:
                        inactiveCount++;
                        if (c.LoyaltyProfile is not null)
                        {
                            evaluatedProfilesCount++;
                        }
                        break;
                    default:
                        notApplicableCount++;
                        break;
                }

                int purchases = string.Equals(eligibility, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.Ordinal)
                    ? 0
                    : c.LoyaltyProfile?.CompletedPurchasesCount ?? 0;
                decimal value = string.Equals(eligibility, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.Ordinal)
                    ? 0m
                    : c.LoyaltyProfile?.VerifiedTransactionValue ?? 0m;

                totalPurchases += purchases;
                totalValue += value;

                string code = CustomerLoyaltyRules.ResolveTierDisplayCode(c, c.Lead, c.LoyaltyProfile, tiersById);
                if (!bucketCounts.TryGetValue(code, out var curr))
                {
                    curr = (0, 0m);
                }
                bucketCounts[code] = (curr.Count + 1, curr.Value + value);
            }

            var breakdown = new List<LoyaltyTierCountDto>();
            foreach (var tier in tiers.OrderByDescending(t => t.TierRank))
            {
                var b = bucketCounts[tier.TierCode];
                breakdown.Add(new LoyaltyTierCountDto
                {
                    TierCode = tier.TierCode,
                    TierName = tier.TierName,
                    TierRank = tier.TierRank,
                    IsActive = tier.IsActive,
                    CustomerCount = b.Count,
                    TotalVerifiedTransactionValue = b.Value
                });
            }

            var std = bucketCounts[LoyaltyTierCodes.Standard];
            breakdown.Add(new LoyaltyTierCountDto
            {
                TierCode = LoyaltyTierCodes.Standard,
                TierName = "Standard",
                TierRank = 0,
                IsActive = true,
                CustomerCount = std.Count,
                TotalVerifiedTransactionValue = std.Value
            });

            var na = bucketCounts[LoyaltyTierCodes.NotApplicable];
            breakdown.Add(new LoyaltyTierCountDto
            {
                TierCode = LoyaltyTierCodes.NotApplicable,
                TierName = "Not Applicable (Seller)",
                TierRank = -1,
                IsActive = false,
                CustomerCount = na.Count,
                TotalVerifiedTransactionValue = na.Value
            });

            return Results.Ok(new CustomerLoyaltySummaryResponse
            {
                TotalCustomers = rows.Count,
                EligibleCustomersCount = eligibleCount,
                InactiveCustomersCount = inactiveCount,
                NotApplicableCustomersCount = notApplicableCount,
                EvaluatedProfilesCount = evaluatedProfilesCount,
                PendingRecalculationsCount = pendingQueueCount,
                TotalCompletedPurchases = totalPurchases,
                TotalVerifiedTransactionValue = totalValue,
                TierBreakdown = breakdown
            });
        });

        // 5. Paginated customer loyalty directory (CompanyMember; strictly read-only; canonical Agent scoping & filtering)
        tenant.MapGet("/loyalty/customers", async (
            int companyId,
            int companyDatabaseId,
            string? search,
            string? tierCode,
            string? eligibilityStatus,
            string? assignedAgentUserId,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var agentFilterDecision = CustomerLoyaltyRules.EvaluateDirectoryAgentFilter(
                currentUser, companyId, assignedAgentUserId);
            if (!agentFilterDecision.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(agentFilterDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var (queryFilter, errors) = CustomerLoyaltyRules.ValidateDirectoryQuery(
                page, pageSize, search, tierCode, eligibilityStatus, assignedAgentUserId);
            if (errors.Count > 0 || queryFilter is null)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var tiers = await loyaltyService.GetTierConfigsReadOnlyAsync(db, cancellationToken);
            var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);

            var query = db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                .AsQueryable();

            if (currentUser.IsAgent)
            {
                var agentId = currentUser.UserId!;
                query = query.Where(c =>
                    (!string.IsNullOrEmpty(c.Lead.AssignedAgentUserId)
                        ? c.Lead.AssignedAgentUserId
                        : c.AssignedAgentUserId) == agentId);
            }
            else if (queryFilter.AssignedAgentUserId is not null)
            {
                var filterAgentId = queryFilter.AssignedAgentUserId;
                query = query.Where(c =>
                    (!string.IsNullOrEmpty(c.Lead.AssignedAgentUserId)
                        ? c.Lead.AssignedAgentUserId
                        : c.AssignedAgentUserId) == filterAgentId);
            }

            if (queryFilter.EligibilityStatus is not null)
            {
                query = queryFilter.EligibilityStatus switch
                {
                    LoyaltyEligibilityStatuses.NotApplicable => query.Where(c =>
                        c.CustomerType != CustomerTypes.Buyer || c.Lead.LeadType != LeadTypes.Buyer),
                    LoyaltyEligibilityStatuses.Eligible => query.Where(c =>
                        c.CustomerType == CustomerTypes.Buyer &&
                        c.Lead.LeadType == LeadTypes.Buyer &&
                        c.Status == CustomerStatuses.Active &&
                        c.Lead.IsActive),
                    _ => query.Where(c =>
                        c.CustomerType == CustomerTypes.Buyer &&
                        c.Lead.LeadType == LeadTypes.Buyer &&
                        (c.Status != CustomerStatuses.Active || !c.Lead.IsActive))
                };
            }

            if (queryFilter.TierCode is not null)
            {
                query = queryFilter.TierCode switch
                {
                    LoyaltyTierCodes.NotApplicable => query.Where(c =>
                        c.CustomerType != CustomerTypes.Buyer || c.Lead.LeadType != LeadTypes.Buyer),
                    LoyaltyTierCodes.Standard => query.Where(c =>
                        c.CustomerType == CustomerTypes.Buyer &&
                        c.Lead.LeadType == LeadTypes.Buyer &&
                        (c.LoyaltyProfile == null || c.LoyaltyProfile.CurrentTierConfigId == null)),
                    _ => query.Where(c =>
                        c.CustomerType == CustomerTypes.Buyer &&
                        c.Lead.LeadType == LeadTypes.Buyer &&
                        c.LoyaltyProfile != null &&
                        c.LoyaltyProfile.CurrentTierConfig != null &&
                        c.LoyaltyProfile.CurrentTierConfig.TierCode == queryFilter.TierCode)
                };
            }

            if (queryFilter.Search is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(queryFilter.Search)}%";
                query = query.Where(c =>
                    EF.Functions.Like(c.CustomerCode, pattern, "\\") ||
                    EF.Functions.Like(c.FirstName, pattern, "\\") ||
                    (c.MiddleName != null && EF.Functions.Like(c.MiddleName, pattern, "\\")) ||
                    EF.Functions.Like(c.LastName, pattern, "\\") ||
                    EF.Functions.Like(c.FirstName + " " + c.LastName, pattern, "\\") ||
                    (c.MiddleName != null && EF.Functions.Like(c.FirstName + " " + c.MiddleName + " " + c.LastName, pattern, "\\")) ||
                    EF.Functions.Like(c.Lead.LeadCode, pattern, "\\"));
            }

            int totalCount = await query.CountAsync(cancellationToken);
            int totalPages = totalCount == 0
                ? 0
                : (int)Math.Ceiling(totalCount / (double)queryFilter.PageSize);
            int skipCount = (queryFilter.Page - 1) * queryFilter.PageSize;

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedCustomerLoyaltyResponse
                {
                    Items = Array.Empty<CustomerLoyaltyDirectoryItemDto>(),
                    Page = queryFilter.Page,
                    PageSize = queryFilter.PageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var pageRows = await query
                .OrderByDescending(c => c.LoyaltyProfile != null && c.LoyaltyProfile.CurrentTierConfig != null
                    ? c.LoyaltyProfile.CurrentTierConfig.TierRank
                    : 0)
                .ThenByDescending(c => c.LoyaltyProfile != null ? c.LoyaltyProfile.VerifiedTransactionValue : 0m)
                .ThenByDescending(c => c.LoyaltyProfile != null ? c.LoyaltyProfile.CompletedPurchasesCount : 0)
                .ThenBy(c => c.CustomerId)
                .Skip(skipCount)
                .Take(queryFilter.PageSize)
                .ToListAsync(cancellationToken);

            var agentIds = pageRows
                .Select(c => CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(c, c.Lead))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var actors = await LoadCompanyActorNamesAsync(masterDb, companyId, agentIds, cancellationToken);

            var items = pageRows.Select(c =>
            {
                var eligibility = DetermineEligibility(c, c.Lead);
                var currentTierCode = CustomerLoyaltyRules.ResolveTierDisplayCode(c, c.Lead, c.LoyaltyProfile, tiersById);
                var currentTierName = ResolveTierDisplayName(currentTierCode, c.LoyaltyProfile?.CurrentTierConfigId, tiersById);
                var effectiveAgent = CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(c, c.Lead);
                actors.TryGetValue(effectiveAgent, out var agentInfo);

                return new CustomerLoyaltyDirectoryItemDto
                {
                    CustomerId = c.CustomerId,
                    CustomerCode = c.CustomerCode,
                    LeadId = c.LeadId,
                    FullName = PersonNameFormatter.FormatFullName(c.FirstName, c.MiddleName, c.LastName),
                    CustomerType = c.CustomerType,
                    CustomerStatus = c.Status,
                    LeadIsActive = c.Lead.IsActive,
                    AssignedAgentUserId = effectiveAgent,
                    AssignedAgentFullName = agentInfo?.FullName,
                    CurrentTierCode = currentTierCode,
                    CurrentTierName = currentTierName,
                    EligibilityStatus = eligibility,
                    CanRedeemBenefits = string.Equals(eligibility, LoyaltyEligibilityStatuses.Eligible, StringComparison.Ordinal),
                    CompletedPurchasesCount = c.LoyaltyProfile?.CompletedPurchasesCount ?? 0,
                    VerifiedTransactionValue = c.LoyaltyProfile?.VerifiedTransactionValue ?? 0m,
                    QualifiedAt = CustomerLoyaltyRules.SpecifyUtc(c.LoyaltyProfile?.QualifiedAt),
                    LastEvaluatedAt = CustomerLoyaltyRules.SpecifyUtc(c.LoyaltyProfile?.LastEvaluatedAt),
                    HasProfile = c.LoyaltyProfile is not null
                };
            }).ToList();

            return Results.Ok(new PaginatedCustomerLoyaltyResponse
            {
                Items = items,
                Page = queryFilter.Page,
                PageSize = queryFilter.PageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        });

        // 6. Individual customer loyalty profile + append-only history (CompanyMember; strictly read-only; Agent own assigned customer only)
        tenant.MapGet("/customers/{customerId:int}/loyalty", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and customerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var customer = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

            var readDecision = CustomerLoyaltyRules.EvaluateCustomerLoyaltyReadAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId);

            if (!readDecision.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(readDecision);
            }

            var detail = await BuildCustomerDetailResponseAsync(
                db,
                masterDb,
                loyaltyService,
                companyId,
                customer!,
                cancellationToken);

            return Results.Ok(detail);
        });

        // 7. On-demand manual bulk tenant-wide loyalty recalculation (AdminOnly; writes audit atomically; does NOT process or close queued requests)
        tenant.MapPost("/loyalty/recalculate", async (
            int companyId,
            int companyDatabaseId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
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

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var result = await loyaltyService.RecalculateAllCustomersAsync(
                db,
                LoyaltyTriggerSources.BulkRecalculation,
                triggerReferenceId: null,
                actorUserId: currentUser.UserId,
                notes: "Manual company-wide recalculation triggered by Administrator.",
                companyId: companyId,
                includeManualBulkAudit: true,
                cancellationToken: cancellationToken);

            return Results.Ok(ToRecalcResponse(result));
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 8. Targeted single-customer recalculation (AdminOnly; writes manual audit inside Serializable evaluation tx)
        tenant.MapPost("/customers/{customerId:int}/loyalty/recalculate", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and customerId must be positive integers."
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var evalResult = await loyaltyService.EvaluateCustomerAsync(
                db,
                customerId,
                LoyaltyTriggerSources.ManualRecalculation,
                triggerReferenceId: customerId.ToString(CultureInfo.InvariantCulture),
                actorUserId: currentUser.UserId,
                notes: "Manual customer loyalty recalculation triggered by Administrator.",
                companyId: companyId,
                manualAuditEntry: new AuditLogEntry(
                    Action: AuditActions.LoyaltyCustomerRecalculated,
                    EntityType: AuditEntityTypes.CustomerLoyalty,
                    EntityId: customerId.ToString(CultureInfo.InvariantCulture),
                    EntityDisplayLabel: $"Customer #{customerId}",
                    Description: $"Executed manual loyalty recalculation for customer #{customerId}."),
                cancellationToken: cancellationToken);

            if (evalResult is null)
            {
                return Results.NotFound(new { message = $"Customer with ID {customerId} does not exist." });
            }

            var refreshedCustomer = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                .FirstAsync(c => c.CustomerId == customerId, cancellationToken);

            var detail = await BuildCustomerDetailResponseAsync(
                db,
                masterDb,
                loyaltyService,
                companyId,
                refreshedCustomer,
                cancellationToken);

            return Results.Ok(detail);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 9. List durable loyalty recalculation queue requests (AdminOnly)
        tenant.MapGet("/loyalty/recalculation-requests", async (
            int companyId,
            int companyDatabaseId,
            string? status,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            int effectivePage = page ?? 1;
            int effectivePageSize = pageSize ?? 50;
            if (effectivePage < 1 || effectivePageSize < 1 || effectivePageSize > 100)
            {
                return Results.BadRequest(new { message = "page must be at least 1 and pageSize must be between 1 and 100." });
            }

            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                matchedStatus = LoyaltyRecalculationRequestStatuses.All.FirstOrDefault(s =>
                    string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedStatus is null)
                {
                    return Results.BadRequest(new
                    {
                        message = $"status must be one of: {string.Join(", ", LoyaltyRecalculationRequestStatuses.All)}."
                    });
                }
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var utcNow = timeProvider.GetUtcNow().UtcDateTime;

            int pendingCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Pending, cancellationToken);
            int processingCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Processing, cancellationToken);
            int expiredProcessingCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Processing &&
                                 r.LockedUntilUtc != null &&
                                 r.LockedUntilUtc <= utcNow,
                    cancellationToken);
            int failedCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Failed, cancellationToken);
            int completedCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Completed, cancellationToken);
            int supersededCount = await db.LoyaltyRecalculationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == LoyaltyRecalculationRequestStatuses.Superseded, cancellationToken);

            var query = db.LoyaltyRecalculationRequests.AsNoTracking();
            if (matchedStatus is not null)
            {
                query = query.Where(r => r.Status == matchedStatus);
            }
            else
            {
                query = query.Where(r =>
                    r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                    r.Status == LoyaltyRecalculationRequestStatuses.Failed ||
                    r.Status == LoyaltyRecalculationRequestStatuses.Processing);
            }

            int totalCount = await query.CountAsync(cancellationToken);
            int totalPages = totalCount == 0
                ? 0
                : (int)Math.Ceiling(totalCount / (double)effectivePageSize);

            var items = totalCount == 0 || (effectivePage - 1) * effectivePageSize >= totalCount
                ? new List<LoyaltyRecalculationRequest>()
                : await query
                    .OrderByDescending(r => r.Scope == LoyaltyRecalculationScopes.TenantAll)
                    .ThenBy(r => r.RequestedAt)
                    .ThenBy(r => r.LoyaltyRecalculationRequestId)
                    .Skip((effectivePage - 1) * effectivePageSize)
                    .Take(effectivePageSize)
                    .ToListAsync(cancellationToken);

            return Results.Ok(new LoyaltyRecalculationQueueResponse
            {
                PendingCount = pendingCount,
                ProcessingCount = processingCount,
                ExpiredProcessingCount = expiredProcessingCount,
                FailedCount = failedCount,
                CompletedCount = completedCount,
                SupersededCount = supersededCount,
                TotalOpenCount = pendingCount + failedCount + expiredProcessingCount,
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                Items = items.Select(r => CustomerLoyaltyEvaluationService.ToRequestDto(r, utcNow)).ToList()
            });
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 10. Retry claimable (Pending / Failed / expired Processing) loyalty recalculation requests (AdminOnly)
        tenant.MapPost("/loyalty/recalculation-requests/retry", async (
            int companyId,
            int companyDatabaseId,
            long? requestId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerLoyaltyEvaluationService loyaltyService,
            IAuditLogRecorder auditRecorder,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            var access = CustomerLoyaltyRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return CustomerLoyaltyRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (requestId is <= 0)
            {
                return Results.BadRequest(new { message = "requestId must be a positive integer when supplied." });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var result = await loyaltyService.RetryOpenRecalculationRequestsAsync(
                db,
                companyId,
                requestId,
                currentUser.UserId,
                cancellationToken);

            if (requestId.HasValue &&
                result.ProcessedCount == 0 &&
                result.SkippedActiveLeaseCount == 0)
            {
                var existing = await db.LoyaltyRecalculationRequests
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.LoyaltyRecalculationRequestId == requestId.Value, cancellationToken);
                if (existing is null)
                {
                    return Results.NotFound(new { message = $"Loyalty recalculation request {requestId.Value} was not found." });
                }

                if (string.Equals(existing.Status, LoyaltyRecalculationRequestStatuses.Processing, StringComparison.Ordinal))
                {
                    result = new RetryLoyaltyRecalculationQueueResponse
                    {
                        ProcessedCount = result.ProcessedCount,
                        SucceededCount = result.SucceededCount,
                        FailedCount = result.FailedCount,
                        SupersededCount = result.SupersededCount,
                        SkippedActiveLeaseCount = 1,
                        RemainingOpenCount = result.RemainingOpenCount,
                        ExecutedAtUtc = result.ExecutedAtUtc,
                        Items = result.Items
                    };
                }
            }

            try
            {
                db.ChangeTracker.Clear();
                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        Action: AuditActions.LoyaltyRecalculationQueueRetried,
                        EntityType: AuditEntityTypes.CustomerLoyalty,
                        EntityId: requestId.HasValue ? requestId.Value.ToString(CultureInfo.InvariantCulture) : "queue",
                        EntityDisplayLabel: requestId.HasValue ? $"Request #{requestId.Value}" : "Loyalty Recalculation Queue",
                        Description: $"Retried loyalty recalculation queue: processed {result.ProcessedCount}, succeeded {result.SucceededCount}, failed {result.FailedCount}, superseded {result.SupersededCount}, skipped active leases {result.SkippedActiveLeaseCount}, remaining open {result.RemainingOpenCount}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["ProcessedCount"] = result.ProcessedCount,
                            ["SucceededCount"] = result.SucceededCount,
                            ["FailedCount"] = result.FailedCount,
                            ["SupersededCount"] = result.SupersededCount,
                            ["SkippedActiveLeaseCount"] = result.SkippedActiveLeaseCount,
                            ["RemainingOpenCount"] = result.RemainingOpenCount
                        }),
                    CancellationToken.None);
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                var logger = loggerFactory.CreateLogger("RealEstate.api.Endpoints.CustomerLoyaltyEndpoints");
                logger.LogWarning(
                    ex,
                    "Failed to persist audit entry for loyalty recalculation retry (CompanyId {CompanyId}, DatabaseId {DatabaseId}, RequestId {RequestId}).",
                    companyId,
                    companyDatabaseId,
                    requestId);
            }

            return Results.Ok(result);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        return app;
    }

    private static async Task<CustomerLoyaltyDetailResponse> BuildCustomerDetailResponseAsync(
        TenantCRMdbContext db,
        MasterCRMdbContext masterDb,
        ICustomerLoyaltyEvaluationService loyaltyService,
        int companyId,
        Customer customer,
        CancellationToken cancellationToken)
    {
        var tiers = await loyaltyService.GetTierConfigsReadOnlyAsync(db, cancellationToken);
        var tiersById = tiers.ToDictionary(t => t.LoyaltyTierConfigId);

        var historyRows = await db.CustomerLoyaltyHistories
            .AsNoTracking()
            .Where(h => h.CustomerId == customer.CustomerId)
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.CustomerLoyaltyHistoryId)
            .ToListAsync(cancellationToken);

        var effectiveAgent = CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(customer, customer.Lead);
        var actorIds = historyRows
            .Select(h => h.ChangedByUserId)
            .Append(effectiveAgent)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var actors = await LoadCompanyActorNamesAsync(masterDb, companyId, actorIds, cancellationToken);
        actors.TryGetValue(effectiveAgent, out var agentInfo);

        var eligibility = DetermineEligibility(customer, customer.Lead);
        bool canRedeem = string.Equals(eligibility, LoyaltyEligibilityStatuses.Eligible, StringComparison.Ordinal);

        var currentTierCode = CustomerLoyaltyRules.ResolveTierDisplayCode(
            customer, customer.Lead, customer.LoyaltyProfile, tiersById);
        var currentTierConfig = customer.LoyaltyProfile?.CurrentTierConfigId is int tid && tiersById.TryGetValue(tid, out var cfg)
            ? cfg
            : null;
        var currentTierName = ResolveTierDisplayName(currentTierCode, customer.LoyaltyProfile?.CurrentTierConfigId, tiersById);

        int completedPurchases = customer.LoyaltyProfile?.CompletedPurchasesCount ?? 0;
        decimal verifiedValue = customer.LoyaltyProfile?.VerifiedTransactionValue ?? 0m;

        var nextTierConfig = CustomerLoyaltyRules.FindNextHigherTier(currentTierConfig, tiers, canRedeem);
        NextTierProgressDto? nextTierDto = nextTierConfig is null
            ? null
            : new NextTierProgressDto
            {
                TierCode = nextTierConfig.TierCode,
                TierName = nextTierConfig.TierName,
                MinimumCompletedPurchases = nextTierConfig.MinimumCompletedPurchases,
                MinimumVerifiedTransactionValue = nextTierConfig.MinimumVerifiedTransactionValue,
                RemainingPurchasesNeeded = Math.Max(0, nextTierConfig.MinimumCompletedPurchases - completedPurchases),
                RemainingTransactionValueNeeded = Math.Max(0m, nextTierConfig.MinimumVerifiedTransactionValue - verifiedValue)
            };

        return new CustomerLoyaltyDetailResponse
        {
            CustomerId = customer.CustomerId,
            CustomerCode = customer.CustomerCode,
            LeadId = customer.LeadId,
            LeadCode = customer.Lead.LeadCode,
            FullName = PersonNameFormatter.FormatFullName(customer.FirstName, customer.MiddleName, customer.LastName),
            CustomerType = customer.CustomerType,
            CustomerStatus = customer.Status,
            LeadIsActive = customer.Lead.IsActive,
            AssignedAgentUserId = effectiveAgent,
            AssignedAgentFullName = agentInfo?.FullName,
            CurrentTierCode = currentTierCode,
            CurrentTierName = currentTierName,
            CurrentTierConfigId = customer.LoyaltyProfile?.CurrentTierConfigId,
            EligibilityStatus = eligibility,
            CanRedeemBenefits = canRedeem,
            CompletedPurchasesCount = completedPurchases,
            VerifiedTransactionValue = verifiedValue,
            QualifiedAt = CustomerLoyaltyRules.SpecifyUtc(customer.LoyaltyProfile?.QualifiedAt),
            LastEvaluatedAt = CustomerLoyaltyRules.SpecifyUtc(customer.LoyaltyProfile?.LastEvaluatedAt),
            NextTier = nextTierDto,
            History = historyRows.Select(h =>
            {
                string? changedByName = null;
                if (!string.IsNullOrWhiteSpace(h.ChangedByUserId) &&
                    actors.TryGetValue(h.ChangedByUserId, out var histActor))
                {
                    changedByName = histActor.FullName;
                }

                return new CustomerLoyaltyHistoryDto
                {
                    CustomerLoyaltyHistoryId = h.CustomerLoyaltyHistoryId,
                    FromTierCode = h.FromTierCode,
                    ToTierCode = h.ToTierCode,
                    CompletedPurchasesCount = h.CompletedPurchasesCount,
                    VerifiedTransactionValue = h.VerifiedTransactionValue,
                    TriggerSource = h.TriggerSource,
                    TriggerReferenceId = h.TriggerReferenceId,
                    ChangedAt = CustomerLoyaltyRules.SpecifyUtc(h.ChangedAt),
                    ChangedByUserId = h.ChangedByUserId,
                    ChangedByDisplayName = changedByName,
                    Notes = h.Notes
                };
            }).ToList()
        };
    }

    private static string DetermineEligibility(Customer customer, Lead lead)
    {
        if (CustomerLoyaltyRules.IsSellerCustomer(customer, lead))
        {
            return LoyaltyEligibilityStatuses.NotApplicable;
        }

        return CustomerLoyaltyRules.IsActiveBuyerCustomer(customer, lead)
            ? LoyaltyEligibilityStatuses.Eligible
            : LoyaltyEligibilityStatuses.Inactive;
    }

    private static string ResolveTierDisplayName(
        string tierCode,
        int? tierConfigId,
        IReadOnlyDictionary<int, LoyaltyTierConfig> tiersById)
    {
        if (tierConfigId.HasValue && tiersById.TryGetValue(tierConfigId.Value, out var tier))
        {
            return tier.TierName;
        }

        return tierCode switch
        {
            LoyaltyTierCodes.NotApplicable => "Not Applicable (Seller)",
            LoyaltyTierCodes.Standard => "Standard",
            _ => tierCode
        };
    }

    private static async Task<IReadOnlyDictionary<string, LoyaltyActorInfo>> LoadCompanyActorNamesAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IEnumerable<string> userIds,
        CancellationToken cancellationToken)
    {
        var distinct = userIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinct.Count == 0 || companyId <= 0)
        {
            return new Dictionary<string, LoyaltyActorInfo>(StringComparer.Ordinal);
        }

        var users = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId && distinct.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email
            })
            .ToListAsync(cancellationToken);

        return users.ToDictionary(
            u => u.Id,
            u => new LoyaltyActorInfo(
                AuditLogRules.ResolveActorFallbackName(
                    PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName),
                    u.Email,
                    u.Id)),
            StringComparer.Ordinal);
    }

    private static LoyaltyTierConfigDto ToTierDto(LoyaltyTierConfig tier) => new()
    {
        LoyaltyTierConfigId = tier.LoyaltyTierConfigId,
        TierCode = tier.TierCode,
        TierName = tier.TierName,
        TierRank = tier.TierRank,
        MinimumCompletedPurchases = tier.MinimumCompletedPurchases,
        MinimumVerifiedTransactionValue = tier.MinimumVerifiedTransactionValue,
        IsActive = tier.IsActive,
        CreatedAt = CustomerLoyaltyRules.SpecifyUtc(tier.CreatedAt),
        UpdatedAt = CustomerLoyaltyRules.SpecifyUtc(tier.UpdatedAt)
    };

    private static LoyaltyRecalculationResponse ToRecalcResponse(BulkLoyaltyRecalculationResult result) => new()
    {
        EvaluatedCount = result.EvaluatedCount,
        ProfilesCreatedCount = result.ProfilesCreatedCount,
        ProfilesUpdatedCount = result.ProfilesUpdatedCount,
        TierChangedCount = result.TierChangedCount,
        UpgradedCount = result.UpgradedCount,
        DowngradedCount = result.DowngradedCount,
        UnchangedCount = result.UnchangedCount,
        ExecutedAtUtc = CustomerLoyaltyRules.SpecifyUtc(result.ExecutedAtUtc)
    };
}

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Contracts;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

internal interface ICustomerBenefitRedemptionService
{
    Task<bool> HasPendingLoyaltyRecalculationAsync(
        TenantCRMdbContext db,
        int customerId,
        int leadId,
        CancellationToken cancellationToken = default);

    Task<(CustomerEligibleOffersResponse? Response, IResult? Error)> EvaluateEligibleOffersAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId,
        int customerId,
        CancellationToken cancellationToken = default);

    Task<(RecordCustomerRedemptionResponse? Response, IResult? Error)> RecordRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int customerId,
        LoyaltyBenefitsPromotionsRules.ValidatedRedemptionInput input,
        CancellationToken cancellationToken = default);

    Task<(CustomerBenefitRedemptionDto? Response, IResult? Error)> FulfillRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int redemptionId,
        byte[]? expectedRowVersion,
        string? notes,
        CancellationToken cancellationToken = default);

    Task<(CustomerBenefitRedemptionDto? Response, IResult? Error)> VoidRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int redemptionId,
        byte[]? expectedRowVersion,
        string voidReason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string?>> ResolveUserDisplayNamesAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IEnumerable<string?> userIds,
        CancellationToken cancellationToken = default);
}

internal sealed class CustomerBenefitRedemptionService : ICustomerBenefitRedemptionService
{
    private readonly IRecordCodeGenerator _recordCodeGenerator;
    private readonly IAuditLogRecorder _auditRecorder;
    private readonly TimeProvider _timeProvider;

    internal static readonly SerializableTransactionOptions RedemptionTransactionConfig =
        SerializableTransactionOptions.ForHighContention() with
        {
            CatchDbUpdateConcurrencyException = true,
            CatchConstraintConflict = true,
            WalkFullExceptionChainForConstraintConflict = true,
            TransientRetriesExhaustedResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: another concurrent update modified the promotion or redemption record. Please retry."
            }),
            ConcurrencyConflictResult = static _ => Results.Conflict(new
            {
                message = "Concurrency conflict: the promotion, benefit, or redemption record was modified concurrently."
            }),
            ConstraintConflictResult = static _ => Results.Conflict(new
            {
                message = "Unable to complete the redemption due to a database constraint conflict."
            }),
            FallbackConflictResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: unable to complete the redemption operation due to concurrent modifications."
            })
        };

    public CustomerBenefitRedemptionService(
        IRecordCodeGenerator recordCodeGenerator,
        IAuditLogRecorder auditRecorder,
        TimeProvider timeProvider)
    {
        _recordCodeGenerator = recordCodeGenerator ?? throw new ArgumentNullException(nameof(recordCodeGenerator));
        _auditRecorder = auditRecorder ?? throw new ArgumentNullException(nameof(auditRecorder));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public Task<bool> HasPendingLoyaltyRecalculationAsync(
        TenantCRMdbContext db,
        int customerId,
        int leadId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.LoyaltyRecalculationRequests
            .AsNoTracking()
            .AnyAsync(r =>
                (r.Status == LoyaltyRecalculationRequestStatuses.Pending ||
                 r.Status == LoyaltyRecalculationRequestStatuses.Processing ||
                 r.Status == LoyaltyRecalculationRequestStatuses.Failed) &&
                (r.Scope == LoyaltyRecalculationScopes.TenantAll ||
                 (r.Scope == LoyaltyRecalculationScopes.Customer && r.CustomerId == customerId) ||
                 (r.Scope == LoyaltyRecalculationScopes.Lead && r.LeadId == leadId)),
                cancellationToken);
    }

    public async Task<(CustomerEligibleOffersResponse? Response, IResult? Error)> EvaluateEligibleOffersAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int routeCompanyId,
        int customerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var customer = await db.Customers
            .AsNoTracking()
            .Include(c => c.Lead)
            .Include(c => c.LoyaltyProfile)
                .ThenInclude(p => p!.CurrentTierConfig)
            .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

        var access = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
            currentUser,
            routeCompanyId,
            customer,
            customer?.Lead?.AssignedAgentUserId);

        if (!access.IsAllowed)
        {
            return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(access));
        }

        var entity = customer!;
        var lead = entity.Lead;
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var currentYearStart = new DateTime(utcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var currentYearEnd = currentYearStart.AddYears(1);

        bool isPendingRecalc = await HasPendingLoyaltyRecalculationAsync(
            db,
            entity.CustomerId,
            entity.LeadId,
            cancellationToken);

        var customerTier = entity.LoyaltyProfile?.CurrentTierConfig;
        bool hasLoyaltyProfile = entity.LoyaltyProfile is not null;
        int completedPurchasesCount = entity.LoyaltyProfile?.CompletedPurchasesCount ?? 0;
        decimal verifiedTransactionValue = entity.LoyaltyProfile?.VerifiedTransactionValue ?? 0m;

        string eligibilityStatus = CustomerLoyaltyRules.IsSellerCustomer(entity, lead)
            ? LoyaltyEligibilityStatuses.NotApplicable
            : CustomerLoyaltyRules.IsActiveBuyerCustomer(entity, lead)
                ? LoyaltyEligibilityStatuses.Eligible
                : LoyaltyEligibilityStatuses.Inactive;

        string overallState = LoyaltyBenefitsPromotionsRules.ResolveOverallEligibilityState(
            entity,
            lead,
            hasLoyaltyProfile,
            isPendingRecalc);

        string currentTierCode = CustomerLoyaltyRules.IsSellerCustomer(entity, lead)
            ? LoyaltyTierCodes.NotApplicable
            : customerTier?.TierCode ?? LoyaltyTierCodes.Standard;

        string currentTierName = CustomerLoyaltyRules.IsSellerCustomer(entity, lead)
            ? "Not Applicable"
            : customerTier?.TierName ?? "Standard";

        // Load customer's non-voided redemption history counts in two compact queries.
        var benefitCounts = await db.CustomerBenefitRedemptions
            .AsNoTracking()
            .Where(r => r.CustomerId == entity.CustomerId &&
                        r.LoyaltyTierBenefitId != null &&
                        r.Status != CustomerBenefitRedemptionStatuses.Voided)
            .GroupBy(r => r.LoyaltyTierBenefitId!.Value)
            .Select(g => new
            {
                BenefitId = g.Key,
                TotalCount = g.Count(),
                YearCount = g.Count(x => x.RecordedAtUtc >= currentYearStart && x.RecordedAtUtc < currentYearEnd)
            })
            .ToDictionaryAsync(x => x.BenefitId, cancellationToken);

        var promotionCounts = await db.CustomerBenefitRedemptions
            .AsNoTracking()
            .Where(r => r.CustomerId == entity.CustomerId &&
                        r.PromotionId != null &&
                        r.Status != CustomerBenefitRedemptionStatuses.Voided)
            .GroupBy(r => r.PromotionId!.Value)
            .Select(g => new
            {
                PromotionId = g.Key,
                TotalCount = g.Count()
            })
            .ToDictionaryAsync(x => x.PromotionId, cancellationToken);

        var activeBenefits = await db.LoyaltyTierBenefits
            .AsNoTracking()
            .Include(b => b.LoyaltyTierConfig)
            .Where(b => b.IsActive)
            .OrderBy(b => b.LoyaltyTierConfig.TierRank)
            .ThenBy(b => b.DisplayOrder)
            .ThenBy(b => b.LoyaltyTierBenefitId)
            .ToListAsync(cancellationToken);

        var benefitDtos = new List<EligibleLoyaltyBenefitDto>(activeBenefits.Count);
        foreach (var benefit in activeBenefits)
        {
            benefitCounts.TryGetValue(benefit.LoyaltyTierBenefitId, out var counts);
            int totalUsed = counts?.TotalCount ?? 0;
            int yearUsed = counts?.YearCount ?? 0;

            var outcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
                entity,
                lead,
                customerTier,
                hasLoyaltyProfile,
                isPendingRecalc,
                benefit,
                benefit.LoyaltyTierConfig,
                totalUsed,
                yearUsed,
                utcNow);

            benefitDtos.Add(new EligibleLoyaltyBenefitDto
            {
                LoyaltyTierBenefitId = benefit.LoyaltyTierBenefitId,
                BenefitCode = benefit.BenefitCode,
                TierCode = benefit.LoyaltyTierConfig.TierCode,
                TierName = benefit.LoyaltyTierConfig.TierName,
                TierRank = benefit.LoyaltyTierConfig.TierRank,
                IncludeHigherTiers = benefit.IncludeHigherTiers,
                Title = benefit.Title,
                Description = benefit.Description,
                Category = benefit.Category,
                RedemptionLimitType = benefit.RedemptionLimitType,
                MaxRedemptionsPerCustomer = benefit.MaxRedemptionsPerCustomer,
                CustomerRedemptionCount = totalUsed,
                RemainingCustomerRedemptions = outcome.RemainingCustomerRedemptions,
                ValidFromUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.ValidFromUtc),
                ValidUntilUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.ValidUntilUtc),
                IsEligible = outcome.IsEligible,
                IneligibilityReason = outcome.IneligibilityReason
            });
        }

        var activePromotions = await db.Promotions
            .AsNoTracking()
            .Where(p => p.Status == PromotionStatuses.Active)
            .OrderBy(p => p.EndAtUtc)
            .ThenBy(p => p.PromotionId)
            .ToListAsync(cancellationToken);

        var promotionDtos = new List<EligiblePromotionDto>(activePromotions.Count);
        foreach (var promotion in activePromotions)
        {
            promotionCounts.TryGetValue(promotion.PromotionId, out var counts);
            int totalUsed = counts?.TotalCount ?? 0;

            var outcome = LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
                entity,
                lead,
                customerTier,
                completedPurchasesCount,
                hasLoyaltyProfile,
                isPendingRecalc,
                promotion,
                totalUsed,
                utcNow);

            promotionDtos.Add(new EligiblePromotionDto
            {
                PromotionId = promotion.PromotionId,
                PromotionCode = promotion.PromotionCode,
                Title = promotion.Title,
                Description = promotion.Description,
                Category = promotion.Category,
                TargetAudience = promotion.TargetAudience,
                AllowedTierCodes = LoyaltyBenefitsPromotionsRules.ParseStoredAllowedTierCodes(promotion.AllowedTierCodes),
                StartAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.StartAtUtc),
                EndAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.EndAtUtc),
                GlobalRedemptionLimit = promotion.GlobalRedemptionLimit,
                PerCustomerRedemptionLimit = promotion.PerCustomerRedemptionLimit,
                CurrentRedemptionCount = promotion.CurrentRedemptionCount,
                RemainingGlobalRedemptions = outcome.RemainingGlobalRedemptions,
                CustomerRedemptionCount = totalUsed,
                RemainingCustomerRedemptions = outcome.RemainingCustomerRedemptions,
                TermsAndConditions = promotion.TermsAndConditions,
                IsEligible = outcome.IsEligible,
                IneligibilityReason = outcome.IneligibilityReason
            });
        }

        bool hasAnyEligibleOffer = benefitDtos.Any(b => b.IsEligible) || promotionDtos.Any(p => p.IsEligible);
        bool canEvaluateOrRedeem = LoyaltyBenefitsPromotionsRules.ResolveCanEvaluateOrRedeem(
            overallState,
            hasAnyEligibleOffer);

        return (
            new CustomerEligibleOffersResponse
            {
                CustomerId = entity.CustomerId,
                CustomerCode = entity.CustomerCode,
                FullName = PersonNameFormatter.FormatFullName(entity.FirstName, entity.MiddleName, entity.LastName),
                EligibilityStatus = eligibilityStatus,
                OverallEligibilityState = overallState,
                CanEvaluateOrRedeem = canEvaluateOrRedeem,
                HasLoyaltyProfile = hasLoyaltyProfile,
                IsLoyaltyRecalculationPending = isPendingRecalc,
                CurrentTierCode = currentTierCode,
                CurrentTierName = currentTierName,
                CurrentTierRank = customerTier?.TierRank,
                CompletedPurchasesCount = completedPurchasesCount,
                VerifiedTransactionValue = verifiedTransactionValue,
                IsReferredBuyer = lead.ReferredByCustomerId.HasValue,
                EvaluatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(utcNow),
                Benefits = benefitDtos,
                Promotions = promotionDtos
            },
            null);
    }

    public async Task<(RecordCustomerRedemptionResponse? Response, IResult? Error)> RecordRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int customerId,
        LoyaltyBenefitsPromotionsRules.ValidatedRedemptionInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(masterDb);
        ArgumentNullException.ThrowIfNull(input);

        var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
        if (!access.IsAllowed)
        {
            return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(access));
        }

        // Resolve actor before opening the Serializable tenant transaction (never query MasterCRM inside tx).
        var auditActor = await _auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

        var txResult = await SerializableTransactionExecutor.ExecuteSerializableAsync<RecordCustomerRedemptionResponse>(db, async (transaction, ct) =>
        {
            // Strict global lock order: acquire sp_getapplock before taking Serializable key-range locks.
            await _recordCodeGenerator.AcquireSequenceLockAsync(
                db,
                companyId,
                RecordCodePrefixes.BenefitRedemption,
                ct);

            var customer = await db.Customers
                .Include(c => c.Lead)
                .Include(c => c.LoyaltyProfile)
                    .ThenInclude(p => p!.CurrentTierConfig)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);

            var customerAccess = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId,
                "Forbidden: you can only record redemptions for customers assigned to you.");

            if (!customerAccess.IsAllowed)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(customerAccess));
            }

            if (input.IdempotencyKey is not null)
            {
                var existingReplay = await db.CustomerBenefitRedemptions
                    .AsNoTracking()
                    .Include(r => r.Customer)
                    .Include(r => r.LoyaltyTierBenefit)
                    .Include(r => r.Promotion)
                    .Include(r => r.SalesOpportunity)
                    .FirstOrDefaultAsync(
                        r => r.CustomerId == customerId && r.IdempotencyKey == input.IdempotencyKey,
                        ct);

                if (existingReplay is not null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    if (existingReplay.LoyaltyTierBenefitId != input.LoyaltyTierBenefitId ||
                        existingReplay.PromotionId != input.PromotionId ||
                        existingReplay.SalesOpportunityId != input.SalesOpportunityId)
                    {
                        return (null, Results.Conflict(new
                        {
                            message = "IdempotencyKey has already been used for a different benefit, promotion, or sales opportunity redemption."
                        }));
                    }

                    return (
                        new RecordCustomerRedemptionResponse
                        {
                            IsIdempotentReplay = true,
                            Redemption = ToRedemptionDto(existingReplay)
                        },
                        null);
                }
            }

            var entity = customer!;
            var lead = entity.Lead;

            if (CustomerLoyaltyRules.IsSellerCustomer(entity, lead))
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.Conflict(new
                {
                    message = "Loyalty benefits and buyer promotions are applicable only to Buyer customers."
                }));
            }

            if (!CustomerLoyaltyRules.IsActiveBuyerCustomer(entity, lead))
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.Conflict(new
                {
                    message = "Cannot record a redemption because the Customer or originating Buyer Lead is inactive."
                }));
            }

            string? opportunityCode = null;
            if (input.SalesOpportunityId.HasValue)
            {
                var opportunity = await db.SalesOpportunities
                    .AsNoTracking()
                    .FirstOrDefaultAsync(o => o.SalesOpportunityId == input.SalesOpportunityId.Value, ct);

                if (opportunity is null || opportunity.LeadId != entity.LeadId || !opportunity.IsActive)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.BadRequest(new
                    {
                        message = "SalesOpportunityId does not reference an active sales opportunity belonging to this customer."
                    }));
                }

                opportunityCode = opportunity.OpportunityCode;
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            bool isPendingRecalc = await HasPendingLoyaltyRecalculationAsync(db, entity.CustomerId, entity.LeadId, ct);
            var customerTier = entity.LoyaltyProfile?.CurrentTierConfig;
            bool hasLoyaltyProfile = entity.LoyaltyProfile is not null;
            int completedPurchasesCount = entity.LoyaltyProfile?.CompletedPurchasesCount ?? 0;

            string tierCodeSnapshot = customerTier is not null && customerTier.IsActive
                ? customerTier.TierCode
                : LoyaltyTierCodes.Standard;

            LoyaltyTierBenefit? benefit = null;
            Promotion? promotion = null;
            string titleSnapshot;
            string sourceType;
            string targetCode;

            if (input.LoyaltyTierBenefitId.HasValue)
            {
                benefit = await db.LoyaltyTierBenefits
                    .Include(b => b.LoyaltyTierConfig)
                    .FirstOrDefaultAsync(b => b.LoyaltyTierBenefitId == input.LoyaltyTierBenefitId.Value, ct);

                if (benefit is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.NotFound(new
                    {
                        message = $"Loyalty tier benefit with ID {input.LoyaltyTierBenefitId.Value} does not exist."
                    }));
                }

                var yearStart = new DateTime(utcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var yearEnd = yearStart.AddYears(1);

                var benefitCounts = await db.CustomerBenefitRedemptions
                    .Where(r => r.CustomerId == entity.CustomerId &&
                                r.LoyaltyTierBenefitId == benefit.LoyaltyTierBenefitId &&
                                r.Status != CustomerBenefitRedemptionStatuses.Voided)
                    .GroupBy(_ => 1)
                    .Select(g => new
                    {
                        TotalCount = g.Count(),
                        YearCount = g.Count(x => x.RecordedAtUtc >= yearStart && x.RecordedAtUtc < yearEnd)
                    })
                    .FirstOrDefaultAsync(ct);

                var outcome = LoyaltyBenefitsPromotionsRules.EvaluateBenefitEligibility(
                    entity,
                    lead,
                    customerTier,
                    hasLoyaltyProfile,
                    isPendingRecalc,
                    benefit,
                    benefit.LoyaltyTierConfig,
                    benefitCounts?.TotalCount ?? 0,
                    benefitCounts?.YearCount ?? 0,
                    utcNow);

                if (!outcome.IsEligible)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.Conflict(new
                    {
                        message = outcome.IneligibilityReason ?? "Customer is not eligible for this loyalty tier benefit."
                    }));
                }

                titleSnapshot = benefit.Title;
                sourceType = LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit;
                targetCode = benefit.BenefitCode;
            }
            else
            {
                promotion = await db.Promotions
                    .FirstOrDefaultAsync(p => p.PromotionId == input.PromotionId!.Value, ct);

                if (promotion is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.NotFound(new
                    {
                        message = $"Promotion with ID {input.PromotionId!.Value} does not exist."
                    }));
                }

                int customerPromoCount = await db.CustomerBenefitRedemptions
                    .CountAsync(
                        r => r.CustomerId == entity.CustomerId &&
                             r.PromotionId == promotion.PromotionId &&
                             r.Status != CustomerBenefitRedemptionStatuses.Voided,
                        ct);

                var outcome = LoyaltyBenefitsPromotionsRules.EvaluatePromotionEligibility(
                    entity,
                    lead,
                    customerTier,
                    completedPurchasesCount,
                    hasLoyaltyProfile,
                    isPendingRecalc,
                    promotion,
                    customerPromoCount,
                    utcNow);

                if (!outcome.IsEligible)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.Conflict(new
                    {
                        message = outcome.IneligibilityReason ?? "Customer is not eligible for this promotion."
                    }));
                }

                // Atomically increment tracked CurrentRedemptionCount inside the same Serializable transaction.
                promotion.CurrentRedemptionCount += 1;
                titleSnapshot = promotion.Title;
                sourceType = LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion;
                targetCode = promotion.PromotionCode;
            }

            var redemptionCode = await _recordCodeGenerator.GenerateNextCodeAsync(
                db,
                companyId,
                RecordCodePrefixes.BenefitRedemption,
                ct);

            var redemption = new CustomerBenefitRedemption
            {
                RedemptionCode = redemptionCode,
                CustomerId = entity.CustomerId,
                LoyaltyTierBenefitId = benefit?.LoyaltyTierBenefitId,
                PromotionId = promotion?.PromotionId,
                SalesOpportunityId = input.SalesOpportunityId,
                TierCodeSnapshot = tierCodeSnapshot,
                BenefitOrPromotionTitleSnapshot = titleSnapshot.Length > LoyaltyBenefitsPromotionsRules.PromotionTitleMaxLength
                    ? titleSnapshot[..LoyaltyBenefitsPromotionsRules.PromotionTitleMaxLength]
                    : titleSnapshot,
                Status = CustomerBenefitRedemptionStatuses.Recorded,
                IdempotencyKey = input.IdempotencyKey,
                RecordedAtUtc = utcNow,
                RecordedByUserId = currentUser.UserId!,
                Notes = input.Notes
            };

            db.CustomerBenefitRedemptions.Add(redemption);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (input.IdempotencyKey is not null &&
                                               SerializableTransactionExecutor.ContainsSqlError(
                                                   ex,
                                                   SerializableTransactionExecutor.SqlUniqueIndexViolationErrorNumber,
                                                   SerializableTransactionExecutor.SqlUniqueConstraintViolationErrorNumber))
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                db.ChangeTracker.Clear();

                var raceReplay = await db.CustomerBenefitRedemptions
                    .AsNoTracking()
                    .Include(r => r.Customer)
                    .Include(r => r.LoyaltyTierBenefit)
                    .Include(r => r.Promotion)
                    .Include(r => r.SalesOpportunity)
                    .FirstOrDefaultAsync(
                        r => r.CustomerId == customerId && r.IdempotencyKey == input.IdempotencyKey,
                        ct);

                if (raceReplay is not null)
                {
                    if (raceReplay.LoyaltyTierBenefitId != input.LoyaltyTierBenefitId ||
                        raceReplay.PromotionId != input.PromotionId ||
                        raceReplay.SalesOpportunityId != input.SalesOpportunityId)
                    {
                        return (null, Results.Conflict(new
                        {
                            message = "IdempotencyKey has already been used for a different benefit, promotion, or sales opportunity redemption."
                        }));
                    }

                    return (
                        new RecordCustomerRedemptionResponse
                        {
                            IsIdempotentReplay = true,
                            Redemption = ToRedemptionDto(raceReplay)
                        },
                        null);
                }

                throw;
            }

            _auditRecorder.AddWithActor(
                db,
                auditActor,
                new AuditLogEntry(
                    AuditActions.BenefitRedemptionRecorded,
                    AuditEntityTypes.CustomerBenefitRedemption,
                    redemption.CustomerBenefitRedemptionId.ToString(CultureInfo.InvariantCulture),
                    $"{redemption.RedemptionCode} — {entity.CustomerCode}",
                    $"Recorded {sourceType} redemption '{redemption.RedemptionCode}' ({targetCode}) for customer '{entity.CustomerCode}'.",
                    NewValues: new Dictionary<string, object?>
                    {
                        ["RedemptionCode"] = redemption.RedemptionCode,
                        ["CustomerId"] = redemption.CustomerId,
                        ["CustomerCode"] = entity.CustomerCode,
                        ["SourceType"] = sourceType,
                        ["TargetCode"] = targetCode,
                        ["LoyaltyTierBenefitId"] = redemption.LoyaltyTierBenefitId,
                        ["PromotionId"] = redemption.PromotionId,
                        ["SalesOpportunityId"] = redemption.SalesOpportunityId,
                        ["TierCodeSnapshot"] = redemption.TierCodeSnapshot,
                        ["Status"] = redemption.Status
                    }));

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            var dto = ToRedemptionDto(
                redemption,
                entity,
                benefit?.BenefitCode,
                promotion?.PromotionCode,
                opportunityCode,
                auditActor.DisplayName,
                null,
                null);

            return (
                new RecordCustomerRedemptionResponse
                {
                    IsIdempotentReplay = false,
                    Redemption = dto
                },
                null);
        }, RedemptionTransactionConfig, cancellationToken);

        if (txResult.Result is not null)
        {
            return (null, txResult.Result);
        }

        var response = txResult.Value!;
        if (response.IsIdempotentReplay)
        {
            var r = response.Redemption;
            var actorNames = await ResolveUserDisplayNamesAsync(
                masterDb,
                companyId,
                new[] { r.RecordedByUserId, r.FulfilledByUserId, r.VoidedByUserId },
                cancellationToken);

            response = new RecordCustomerRedemptionResponse
            {
                IsIdempotentReplay = true,
                Redemption = ApplyResolvedActorNames(r, actorNames)
            };
        }

        return (response, null);
    }

    public async Task<(CustomerBenefitRedemptionDto? Response, IResult? Error)> FulfillRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int redemptionId,
        byte[]? expectedRowVersion,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(masterDb);

        var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
        if (!access.IsAllowed)
        {
            return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(access));
        }

        string? normalizedNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (normalizedNotes is not null && normalizedNotes.Length > LoyaltyBenefitsPromotionsRules.NotesMaxLength)
        {
            return (null, Results.BadRequest(new
            {
                message = "Validation failed.",
                errors = new Dictionary<string, string>
                {
                    ["Notes"] = $"Notes cannot exceed {LoyaltyBenefitsPromotionsRules.NotesMaxLength} characters."
                }
            }));
        }

        var auditActor = await _auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

        var txResult = await SerializableTransactionExecutor.ExecuteSerializableAsync<CustomerBenefitRedemptionDto>(db, async (transaction, ct) =>
        {
            var redemption = await db.CustomerBenefitRedemptions
                .Include(r => r.Customer)
                    .ThenInclude(c => c.Lead)
                .Include(r => r.LoyaltyTierBenefit)
                .Include(r => r.Promotion)
                .Include(r => r.SalesOpportunity)
                .FirstOrDefaultAsync(r => r.CustomerBenefitRedemptionId == redemptionId, ct);

            if (redemption is null)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.NotFound(new { message = $"Redemption with ID {redemptionId} does not exist." }));
            }

            var customerAccess = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
                currentUser,
                companyId,
                redemption.Customer,
                redemption.Customer.Lead?.AssignedAgentUserId,
                "Forbidden: you can only fulfill redemptions for customers assigned to you.");

            if (!customerAccess.IsAllowed)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(customerAccess));
            }

            var transition = LoyaltyBenefitsPromotionsRules.ValidateRedemptionFulfillTransition(
                redemption.Status,
                out bool isAlreadyFulfilled);

            if (!transition.IsAllowed)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(transition));
            }

            if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(redemption.RowVersion, expectedRowVersion))
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.Conflict(new
                {
                    message = "Concurrency conflict: the redemption record was modified concurrently."
                }));
            }

            if (isAlreadyFulfilled)
            {
                if (normalizedNotes is not null && !string.Equals(normalizedNotes, redemption.Notes, StringComparison.Ordinal))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return (null, Results.Conflict(new
                    {
                        message = "Redemption has already been fulfilled; fulfillment notes cannot be modified after delivery."
                    }));
                }

                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (ToRedemptionDto(redemption), null);
            }

            var oldStatus = redemption.Status;
            var oldNotes = redemption.Notes;
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            redemption.Status = CustomerBenefitRedemptionStatuses.Fulfilled;
            redemption.FulfilledAtUtc = utcNow;
            redemption.FulfilledByUserId = currentUser.UserId!;
            if (normalizedNotes is not null)
            {
                redemption.Notes = normalizedNotes;
            }

            await db.SaveChangesAsync(ct);

            _auditRecorder.AddWithActor(
                db,
                auditActor,
                new AuditLogEntry(
                    AuditActions.BenefitRedemptionFulfilled,
                    AuditEntityTypes.CustomerBenefitRedemption,
                    redemption.CustomerBenefitRedemptionId.ToString(CultureInfo.InvariantCulture),
                    $"{redemption.RedemptionCode} — {redemption.Customer.CustomerCode}",
                    $"Marked redemption '{redemption.RedemptionCode}' for customer '{redemption.Customer.CustomerCode}' as Fulfilled.",
                    OldValues: new Dictionary<string, object?>
                    {
                        ["Status"] = oldStatus,
                        ["Notes"] = oldNotes
                    },
                    NewValues: new Dictionary<string, object?>
                    {
                        ["Status"] = redemption.Status,
                        ["FulfilledAtUtc"] = redemption.FulfilledAtUtc,
                        ["FulfilledByUserId"] = redemption.FulfilledByUserId,
                        ["Notes"] = redemption.Notes
                    }));

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return (ToRedemptionDto(redemption, fulfilledByFullName: auditActor.DisplayName), null);
        }, RedemptionTransactionConfig, cancellationToken);

        if (txResult.Result is not null)
        {
            return (null, txResult.Result);
        }

        var dto = txResult.Value!;
        if (string.IsNullOrWhiteSpace(dto.RecordedByFullName) ||
            (dto.FulfilledByUserId is not null && string.IsNullOrWhiteSpace(dto.FulfilledByFullName)))
        {
            var actorNames = await ResolveUserDisplayNamesAsync(
                masterDb,
                companyId,
                new[] { dto.RecordedByUserId, dto.FulfilledByUserId, dto.VoidedByUserId },
                cancellationToken);

            dto = ApplyResolvedActorNames(dto, actorNames);
        }

        return (dto, null);
    }

    public async Task<(CustomerBenefitRedemptionDto? Response, IResult? Error)> VoidRedemptionAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        int companyId,
        int redemptionId,
        byte[]? expectedRowVersion,
        string voidReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(masterDb);

        var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(
            currentUser,
            companyId,
            "Forbidden: only Administrators can void customer benefit or promotion redemptions.");
        if (!access.IsAllowed)
        {
            return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(access));
        }

        var auditActor = await _auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

        var txResult = await SerializableTransactionExecutor.ExecuteSerializableAsync<CustomerBenefitRedemptionDto>(db, async (transaction, ct) =>
        {
            var redemption = await db.CustomerBenefitRedemptions
                .Include(r => r.Customer)
                .Include(r => r.LoyaltyTierBenefit)
                .Include(r => r.Promotion)
                .Include(r => r.SalesOpportunity)
                .FirstOrDefaultAsync(r => r.CustomerBenefitRedemptionId == redemptionId, ct);

            if (redemption is null)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.NotFound(new { message = $"Redemption with ID {redemptionId} does not exist." }));
            }

            var transition = LoyaltyBenefitsPromotionsRules.ValidateRedemptionVoidTransition(redemption.Status);
            if (!transition.IsAllowed)
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, LoyaltyBenefitsPromotionsRules.ToHttpResult(transition));
            }

            if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(redemption.RowVersion, expectedRowVersion))
            {
                await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                return (null, Results.Conflict(new
                {
                    message = "Concurrency conflict: the redemption record was modified concurrently."
                }));
            }

            var oldStatus = redemption.Status;
            int? oldPromotionCount = redemption.Promotion?.CurrentRedemptionCount;
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            redemption.Status = CustomerBenefitRedemptionStatuses.Voided;
            redemption.VoidedAtUtc = utcNow;
            redemption.VoidedByUserId = currentUser.UserId!;
            redemption.VoidReason = voidReason;

            // Safely restore global promotion counter only when this Recorded redemption belonged to a promotion.
            if (redemption.Promotion is not null && redemption.Promotion.CurrentRedemptionCount > 0)
            {
                redemption.Promotion.CurrentRedemptionCount -= 1;
            }

            await db.SaveChangesAsync(ct);

            var oldValues = new Dictionary<string, object?>
            {
                ["Status"] = oldStatus
            };
            var newValues = new Dictionary<string, object?>
            {
                ["Status"] = redemption.Status,
                ["VoidedAtUtc"] = redemption.VoidedAtUtc,
                ["VoidedByUserId"] = redemption.VoidedByUserId,
                ["VoidReason"] = redemption.VoidReason
            };

            if (redemption.Promotion is not null)
            {
                oldValues["PromotionCurrentRedemptionCount"] = oldPromotionCount;
                newValues["PromotionCurrentRedemptionCount"] = redemption.Promotion.CurrentRedemptionCount;
            }

            _auditRecorder.AddWithActor(
                db,
                auditActor,
                new AuditLogEntry(
                    AuditActions.BenefitRedemptionVoided,
                    AuditEntityTypes.CustomerBenefitRedemption,
                    redemption.CustomerBenefitRedemptionId.ToString(CultureInfo.InvariantCulture),
                    $"{redemption.RedemptionCode} — {redemption.Customer.CustomerCode}",
                    $"Voided redemption '{redemption.RedemptionCode}' for customer '{redemption.Customer.CustomerCode}'. Reason: {voidReason}",
                    OldValues: oldValues,
                    NewValues: newValues));

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return (ToRedemptionDto(redemption, voidedByFullName: auditActor.DisplayName), null);
        }, RedemptionTransactionConfig, cancellationToken);

        if (txResult.Result is not null)
        {
            return (null, txResult.Result);
        }

        var dto = txResult.Value!;
        if (string.IsNullOrWhiteSpace(dto.RecordedByFullName) ||
            (dto.VoidedByUserId is not null && string.IsNullOrWhiteSpace(dto.VoidedByFullName)))
        {
            var actorNames = await ResolveUserDisplayNamesAsync(
                masterDb,
                companyId,
                new[] { dto.RecordedByUserId, dto.FulfilledByUserId, dto.VoidedByUserId },
                cancellationToken);

            dto = ApplyResolvedActorNames(dto, actorNames);
        }

        return (dto, null);
    }

    private static CustomerBenefitRedemptionDto ApplyResolvedActorNames(
        CustomerBenefitRedemptionDto dto,
        IReadOnlyDictionary<string, string?> actorNames) => new()
    {
        CustomerBenefitRedemptionId = dto.CustomerBenefitRedemptionId,
        RedemptionCode = dto.RedemptionCode,
        CustomerId = dto.CustomerId,
        CustomerCode = dto.CustomerCode,
        CustomerFullName = dto.CustomerFullName,
        SourceType = dto.SourceType,
        LoyaltyTierBenefitId = dto.LoyaltyTierBenefitId,
        BenefitCode = dto.BenefitCode,
        PromotionId = dto.PromotionId,
        PromotionCode = dto.PromotionCode,
        SalesOpportunityId = dto.SalesOpportunityId,
        SalesOpportunityCode = dto.SalesOpportunityCode,
        TierCodeSnapshot = dto.TierCodeSnapshot,
        BenefitOrPromotionTitleSnapshot = dto.BenefitOrPromotionTitleSnapshot,
        Status = dto.Status,
        IdempotencyKey = dto.IdempotencyKey,
        RecordedAtUtc = dto.RecordedAtUtc,
        RecordedByUserId = dto.RecordedByUserId,
        RecordedByFullName = !string.IsNullOrWhiteSpace(dto.RecordedByFullName)
            ? dto.RecordedByFullName
            : actorNames.GetValueOrDefault(dto.RecordedByUserId),
        FulfilledAtUtc = dto.FulfilledAtUtc,
        FulfilledByUserId = dto.FulfilledByUserId,
        FulfilledByFullName = dto.FulfilledByUserId is not null
            ? (!string.IsNullOrWhiteSpace(dto.FulfilledByFullName)
                ? dto.FulfilledByFullName
                : actorNames.GetValueOrDefault(dto.FulfilledByUserId))
            : null,
        VoidedAtUtc = dto.VoidedAtUtc,
        VoidedByUserId = dto.VoidedByUserId,
        VoidedByFullName = dto.VoidedByUserId is not null
            ? (!string.IsNullOrWhiteSpace(dto.VoidedByFullName)
                ? dto.VoidedByFullName
                : actorNames.GetValueOrDefault(dto.VoidedByUserId))
            : null,
        VoidReason = dto.VoidReason,
        Notes = dto.Notes,
        RowVersion = dto.RowVersion
    };

    public async Task<IReadOnlyDictionary<string, string?>> ResolveUserDisplayNamesAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IEnumerable<string?> userIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(masterDb);

        var distinctIds = userIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (distinctIds.Length == 0 || companyId <= 0)
        {
            return new Dictionary<string, string?>(StringComparer.Ordinal);
        }

        var rows = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId && distinctIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.MiddleName, u.LastName })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            x => x.Id,
            x => (string?)PersonNameFormatter.FormatFullName(x.FirstName, x.MiddleName, x.LastName),
            StringComparer.Ordinal);
    }

    internal static LoyaltyTierBenefitDto ToBenefitDto(LoyaltyTierBenefit benefit) => new()
    {
        LoyaltyTierBenefitId = benefit.LoyaltyTierBenefitId,
        BenefitCode = benefit.BenefitCode,
        LoyaltyTierConfigId = benefit.LoyaltyTierConfigId,
        TierCode = benefit.LoyaltyTierConfig.TierCode,
        TierName = benefit.LoyaltyTierConfig.TierName,
        TierRank = benefit.LoyaltyTierConfig.TierRank,
        Title = benefit.Title,
        Description = benefit.Description,
        Category = benefit.Category,
        IncludeHigherTiers = benefit.IncludeHigherTiers,
        RedemptionLimitType = benefit.RedemptionLimitType,
        MaxRedemptionsPerCustomer = benefit.MaxRedemptionsPerCustomer,
        ValidFromUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.ValidFromUtc),
        ValidUntilUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.ValidUntilUtc),
        IsActive = benefit.IsActive,
        DisplayOrder = benefit.DisplayOrder,
        CreatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.CreatedAtUtc),
        UpdatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(benefit.UpdatedAtUtc),
        RowVersion = Convert.ToBase64String(benefit.RowVersion)
    };

    internal static PromotionDto ToPromotionDto(Promotion promotion, DateTime utcNow)
    {
        int? remainingGlobal = promotion.GlobalRedemptionLimit.HasValue
            ? Math.Max(0, promotion.GlobalRedemptionLimit.Value - promotion.CurrentRedemptionCount)
            : null;

        bool withinWindow = string.Equals(promotion.Status, PromotionStatuses.Active, StringComparison.Ordinal) &&
                            utcNow >= promotion.StartAtUtc &&
                            utcNow <= promotion.EndAtUtc;

        return new PromotionDto
        {
            PromotionId = promotion.PromotionId,
            PromotionCode = promotion.PromotionCode,
            Title = promotion.Title,
            Description = promotion.Description,
            Category = promotion.Category,
            TargetAudience = promotion.TargetAudience,
            AllowedTierCodes = LoyaltyBenefitsPromotionsRules.ParseStoredAllowedTierCodes(promotion.AllowedTierCodes),
            StartAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.StartAtUtc),
            EndAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.EndAtUtc),
            Status = promotion.Status,
            GlobalRedemptionLimit = promotion.GlobalRedemptionLimit,
            PerCustomerRedemptionLimit = promotion.PerCustomerRedemptionLimit,
            CurrentRedemptionCount = promotion.CurrentRedemptionCount,
            RemainingGlobalRedemptions = remainingGlobal,
            IsCurrentlyWithinWindow = withinWindow,
            TermsAndConditions = promotion.TermsAndConditions,
            CreatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.CreatedAtUtc),
            UpdatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(promotion.UpdatedAtUtc),
            RowVersion = Convert.ToBase64String(promotion.RowVersion)
        };
    }

    internal static CustomerBenefitRedemptionDto ToRedemptionDto(
        CustomerBenefitRedemption redemption,
        Customer? explicitCustomer = null,
        string? explicitBenefitCode = null,
        string? explicitPromotionCode = null,
        string? explicitOpportunityCode = null,
        string? recordedByFullName = null,
        string? fulfilledByFullName = null,
        string? voidedByFullName = null)
    {
        var cust = explicitCustomer ?? redemption.Customer;
        string sourceType = redemption.LoyaltyTierBenefitId.HasValue
            ? LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit
            : LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion;

        return new CustomerBenefitRedemptionDto
        {
            CustomerBenefitRedemptionId = redemption.CustomerBenefitRedemptionId,
            RedemptionCode = redemption.RedemptionCode,
            CustomerId = redemption.CustomerId,
            CustomerCode = cust?.CustomerCode,
            CustomerFullName = cust is null
                ? null
                : PersonNameFormatter.FormatFullName(cust.FirstName, cust.MiddleName, cust.LastName),
            SourceType = sourceType,
            LoyaltyTierBenefitId = redemption.LoyaltyTierBenefitId,
            BenefitCode = explicitBenefitCode ?? redemption.LoyaltyTierBenefit?.BenefitCode,
            PromotionId = redemption.PromotionId,
            PromotionCode = explicitPromotionCode ?? redemption.Promotion?.PromotionCode,
            SalesOpportunityId = redemption.SalesOpportunityId,
            SalesOpportunityCode = explicitOpportunityCode ?? redemption.SalesOpportunity?.OpportunityCode,
            TierCodeSnapshot = redemption.TierCodeSnapshot,
            BenefitOrPromotionTitleSnapshot = redemption.BenefitOrPromotionTitleSnapshot,
            Status = redemption.Status,
            IdempotencyKey = redemption.IdempotencyKey,
            RecordedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(redemption.RecordedAtUtc),
            RecordedByUserId = redemption.RecordedByUserId,
            RecordedByFullName = recordedByFullName,
            FulfilledAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(redemption.FulfilledAtUtc),
            FulfilledByUserId = redemption.FulfilledByUserId,
            FulfilledByFullName = fulfilledByFullName,
            VoidedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(redemption.VoidedAtUtc),
            VoidedByUserId = redemption.VoidedByUserId,
            VoidedByFullName = voidedByFullName,
            VoidReason = redemption.VoidReason,
            Notes = redemption.Notes,
            RowVersion = Convert.ToBase64String(redemption.RowVersion)
        };
    }
}

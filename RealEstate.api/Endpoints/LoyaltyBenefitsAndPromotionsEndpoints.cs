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

public static class LoyaltyBenefitsAndPromotionsEndpoints
{
    internal static readonly SerializableTransactionOptions CatalogTransactionConfig =
        SerializableTransactionOptions.ForHighContention() with
        {
            CatchDbUpdateConcurrencyException = true,
            CatchConstraintConflict = true,
            WalkFullExceptionChainForConstraintConflict = true,
            TransientRetriesExhaustedResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: another concurrent update modified the loyalty catalog record. Please retry."
            }),
            ConcurrencyConflictResult = static _ => Results.Conflict(new
            {
                message = "Concurrency conflict: the loyalty catalog record was modified concurrently."
            }),
            ConstraintConflictResult = static _ => Results.Conflict(new
            {
                message = "Unable to save the loyalty catalog record due to a database constraint conflict."
            }),
            FallbackConflictResult = static () => Results.Conflict(new
            {
                message = "Concurrency conflict: unable to complete the loyalty catalog update due to concurrent modifications."
            })
        };

    public static IEndpointRouteBuilder MapLoyaltyBenefitsAndPromotionsEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var tenant = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. List loyalty tier benefits (CompanyMember; Agents see active benefits only)
        tenant.MapGet("/loyalty/benefits", async (
            int companyId,
            int companyDatabaseId,
            string? tierCode,
            string? category,
            bool? includeInactive,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (currentUser.IsAgent && includeInactive == true)
            {
                return Forbidden("Forbidden: Agents may only view active loyalty benefits.");
            }

            var errors = new Dictionary<string, string>(StringComparer.Ordinal);
            string? normalizedTierCode = null;
            if (!string.IsNullOrWhiteSpace(tierCode))
            {
                if (!LoyaltyBenefitsPromotionsRules.TryNormalizeTierCode(tierCode, out var canonicalTier))
                {
                    errors["tierCode"] = $"tierCode must be one of: {string.Join(", ", LoyaltyTierCodes.Configurable)}.";
                }
                else
                {
                    normalizedTierCode = canonicalTier;
                }
            }

            string? matchedCategory = null;
            if (!string.IsNullOrWhiteSpace(category))
            {
                matchedCategory = LoyaltyBenefitCategories.All.FirstOrDefault(c =>
                    string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedCategory is null)
                {
                    errors["category"] = $"category must be one of: {string.Join(", ", LoyaltyBenefitCategories.All)}.";
                }
            }

            string? trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > LoyaltyBenefitsPromotionsRules.MaxSearchLength)
            {
                errors["search"] = $"search cannot exceed {LoyaltyBenefitsPromotionsRules.MaxSearchLength} characters.";
            }

            if (errors.Count > 0)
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
            var query = db.LoyaltyTierBenefits
                .AsNoTracking()
                .Include(b => b.LoyaltyTierConfig)
                .AsQueryable();

            bool showInactive = currentUser.IsAdmin && (includeInactive ?? true);
            if (!showInactive)
            {
                query = query.Where(b => b.IsActive);
            }

            if (normalizedTierCode is not null)
            {
                query = query.Where(b => b.LoyaltyTierConfig.TierCode == normalizedTierCode);
            }

            if (matchedCategory is not null)
            {
                query = query.Where(b => b.Category == matchedCategory);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(b =>
                    EF.Functions.Like(b.BenefitCode, pattern, "\\") ||
                    EF.Functions.Like(b.Title, pattern, "\\") ||
                    EF.Functions.Like(b.Description, pattern, "\\"));
            }

            var rows = await query
                .OrderBy(b => b.LoyaltyTierConfig.TierRank)
                .ThenBy(b => b.DisplayOrder)
                .ThenBy(b => b.LoyaltyTierBenefitId)
                .ToListAsync(cancellationToken);

            return Results.Ok(rows.Select(CustomerBenefitRedemptionService.ToBenefitDto).ToList());
        });

        // 2. Create loyalty tier benefit (AdminOnly)
        tenant.MapPost("/loyalty/benefits", async (
            int companyId,
            int companyDatabaseId,
            CreateLoyaltyTierBenefitRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = LoyaltyBenefitsPromotionsRules.ValidateCreateBenefit(
                request.TierCode,
                request.Title,
                request.Description,
                request.Category,
                request.IncludeHigherTiers,
                request.RedemptionLimitType,
                request.MaxRedemptionsPerCustomer,
                request.ValidFromUtc,
                request.ValidUntilUtc,
                request.IsActive,
                request.DisplayOrder);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    db,
                    companyId,
                    RecordCodePrefixes.LoyaltyBenefit,
                    ct);

                var tier = await db.LoyaltyTierConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.TierCode == input!.TierCode, ct);

                if (tier is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new
                    {
                        message = $"Loyalty tier '{input!.TierCode}' was not found. Initialize default loyalty tiers first."
                    });
                }

                var benefitCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    companyId,
                    RecordCodePrefixes.LoyaltyBenefit,
                    ct);

                var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                var benefit = new LoyaltyTierBenefit
                {
                    BenefitCode = benefitCode,
                    LoyaltyTierConfigId = tier.LoyaltyTierConfigId,
                    Title = input!.Title,
                    Description = input.Description,
                    Category = input.Category,
                    IncludeHigherTiers = input.IncludeHigherTiers,
                    RedemptionLimitType = input.RedemptionLimitType,
                    MaxRedemptionsPerCustomer = input.MaxRedemptionsPerCustomer,
                    ValidFromUtc = input.ValidFromUtc,
                    ValidUntilUtc = input.ValidUntilUtc,
                    IsActive = input.IsActive,
                    DisplayOrder = input.DisplayOrder,
                    CreatedAtUtc = utcNow,
                    CreatedByUserId = currentUser.UserId!
                };

                db.LoyaltyTierBenefits.Add(benefit);
                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.LoyaltyBenefitCreated,
                        AuditEntityTypes.LoyaltyTierBenefit,
                        benefit.LoyaltyTierBenefitId.ToString(CultureInfo.InvariantCulture),
                        $"{benefit.BenefitCode} — {benefit.Title}",
                        $"Created loyalty tier benefit '{benefit.BenefitCode}' for tier '{tier.TierName}'.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["BenefitCode"] = benefit.BenefitCode,
                            ["TierCode"] = tier.TierCode,
                            ["Title"] = benefit.Title,
                            ["Category"] = benefit.Category,
                            ["IncludeHigherTiers"] = benefit.IncludeHigherTiers,
                            ["RedemptionLimitType"] = benefit.RedemptionLimitType,
                            ["MaxRedemptionsPerCustomer"] = benefit.MaxRedemptionsPerCustomer,
                            ["IsActive"] = benefit.IsActive
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                benefit.LoyaltyTierConfig = tier;
                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/loyalty/benefits/{benefit.LoyaltyTierBenefitId}",
                    CustomerBenefitRedemptionService.ToBenefitDto(benefit));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 3. Update loyalty tier benefit (AdminOnly)
        tenant.MapPut("/loyalty/benefits/{benefitId:int}", async (
            int companyId,
            int companyDatabaseId,
            int benefitId,
            UpdateLoyaltyTierBenefitRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || benefitId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and benefitId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["RowVersion"] = rowVersionError! }
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var benefit = await db.LoyaltyTierBenefits
                    .Include(b => b.LoyaltyTierConfig)
                    .FirstOrDefaultAsync(b => b.LoyaltyTierBenefitId == benefitId, ct);

                if (benefit is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new { message = $"Loyalty tier benefit with ID {benefitId} does not exist." });
                }

                if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(benefit.RowVersion, expectedRowVersion))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Conflict(new
                    {
                        message = "Concurrency conflict: the loyalty tier benefit was modified concurrently."
                    });
                }

                var oldTierCode = benefit.LoyaltyTierConfig.TierCode;
                var (input, errors) = LoyaltyBenefitsPromotionsRules.ValidateUpdateBenefit(
                    benefit,
                    oldTierCode,
                    request.TierCode,
                    request.Title,
                    request.Description,
                    request.Category,
                    request.IncludeHigherTiers,
                    request.RedemptionLimitType,
                    request.MaxRedemptionsPerCustomer,
                    request.ValidFromUtc,
                    request.ValidUntilUtc,
                    request.DisplayOrder);

                if (errors.Count > 0)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.BadRequest(new { message = "Validation failed.", errors });
                }

                var targetTier = string.Equals(oldTierCode, input!.TierCode, StringComparison.OrdinalIgnoreCase)
                    ? benefit.LoyaltyTierConfig
                    : await db.LoyaltyTierConfigs.FirstOrDefaultAsync(t => t.TierCode == input.TierCode, ct);

                if (targetTier is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new
                    {
                        message = $"Loyalty tier '{input.TierCode}' was not found."
                    });
                }

                var oldValues = new Dictionary<string, object?>
                {
                    ["TierCode"] = oldTierCode,
                    ["Title"] = benefit.Title,
                    ["Description"] = benefit.Description,
                    ["Category"] = benefit.Category,
                    ["IncludeHigherTiers"] = benefit.IncludeHigherTiers,
                    ["RedemptionLimitType"] = benefit.RedemptionLimitType,
                    ["MaxRedemptionsPerCustomer"] = benefit.MaxRedemptionsPerCustomer,
                    ["ValidFromUtc"] = benefit.ValidFromUtc,
                    ["ValidUntilUtc"] = benefit.ValidUntilUtc,
                    ["DisplayOrder"] = benefit.DisplayOrder
                };

                benefit.LoyaltyTierConfigId = targetTier.LoyaltyTierConfigId;
                benefit.LoyaltyTierConfig = targetTier;
                benefit.Title = input.Title;
                benefit.Description = input.Description;
                benefit.Category = input.Category;
                benefit.IncludeHigherTiers = input.IncludeHigherTiers;
                benefit.RedemptionLimitType = input.RedemptionLimitType;
                benefit.MaxRedemptionsPerCustomer = input.MaxRedemptionsPerCustomer;
                benefit.ValidFromUtc = input.ValidFromUtc;
                benefit.ValidUntilUtc = input.ValidUntilUtc;
                benefit.DisplayOrder = input.DisplayOrder;
                benefit.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
                benefit.UpdatedByUserId = currentUser.UserId!;

                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.LoyaltyBenefitUpdated,
                        AuditEntityTypes.LoyaltyTierBenefit,
                        benefit.LoyaltyTierBenefitId.ToString(CultureInfo.InvariantCulture),
                        $"{benefit.BenefitCode} — {benefit.Title}",
                        $"Updated loyalty tier benefit '{benefit.BenefitCode}'.",
                        OldValues: oldValues,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["TierCode"] = targetTier.TierCode,
                            ["Title"] = benefit.Title,
                            ["Description"] = benefit.Description,
                            ["Category"] = benefit.Category,
                            ["IncludeHigherTiers"] = benefit.IncludeHigherTiers,
                            ["RedemptionLimitType"] = benefit.RedemptionLimitType,
                            ["MaxRedemptionsPerCustomer"] = benefit.MaxRedemptionsPerCustomer,
                            ["ValidFromUtc"] = benefit.ValidFromUtc,
                            ["ValidUntilUtc"] = benefit.ValidUntilUtc,
                            ["DisplayOrder"] = benefit.DisplayOrder
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(CustomerBenefitRedemptionService.ToBenefitDto(benefit));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 4. Activate / deactivate loyalty tier benefit (AdminOnly)
        tenant.MapPatch("/loyalty/benefits/{benefitId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            int benefitId,
            UpdateLoyaltyTierBenefitStatusRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || benefitId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and benefitId must be positive integers." });
            }

            if (request is null || !request.IsActive.HasValue)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["IsActive"] = "IsActive is required." }
                });
            }

            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["RowVersion"] = rowVersionError! }
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var benefit = await db.LoyaltyTierBenefits
                    .Include(b => b.LoyaltyTierConfig)
                    .FirstOrDefaultAsync(b => b.LoyaltyTierBenefitId == benefitId, ct);

                if (benefit is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new { message = $"Loyalty tier benefit with ID {benefitId} does not exist." });
                }

                if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(benefit.RowVersion, expectedRowVersion))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Conflict(new
                    {
                        message = "Concurrency conflict: the loyalty tier benefit was modified concurrently."
                    });
                }

                if (benefit.IsActive == request.IsActive.Value)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Ok(CustomerBenefitRedemptionService.ToBenefitDto(benefit));
                }

                bool oldActive = benefit.IsActive;
                benefit.IsActive = request.IsActive.Value;
                benefit.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
                benefit.UpdatedByUserId = currentUser.UserId!;

                await db.SaveChangesAsync(ct);

                string action = benefit.IsActive
                    ? AuditActions.LoyaltyBenefitActivated
                    : AuditActions.LoyaltyBenefitDeactivated;

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        action,
                        AuditEntityTypes.LoyaltyTierBenefit,
                        benefit.LoyaltyTierBenefitId.ToString(CultureInfo.InvariantCulture),
                        $"{benefit.BenefitCode} — {benefit.Title}",
                        $"{(benefit.IsActive ? "Activated" : "Deactivated")} loyalty tier benefit '{benefit.BenefitCode}'.",
                        OldValues: new Dictionary<string, object?> { ["IsActive"] = oldActive },
                        NewValues: new Dictionary<string, object?> { ["IsActive"] = benefit.IsActive }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(CustomerBenefitRedemptionService.ToBenefitDto(benefit));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 5. List promotions (CompanyMember; Agents see Active promotions only)
        tenant.MapGet("/promotions", async (
            int companyId,
            int companyDatabaseId,
            string? status,
            string? category,
            string? targetAudience,
            bool? activeWindowOnly,
            string? search,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var errors = new Dictionary<string, string>(StringComparer.Ordinal);
            string? matchedStatus = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                matchedStatus = PromotionStatuses.All.FirstOrDefault(s =>
                    string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedStatus is null)
                {
                    errors["status"] = $"status must be one of: {string.Join(", ", PromotionStatuses.All)}.";
                }
                else if (currentUser.IsAgent &&
                         !string.Equals(matchedStatus, PromotionStatuses.Active, StringComparison.Ordinal))
                {
                    return Forbidden("Forbidden: Agents may only view active promotions.");
                }
            }

            string? matchedCategory = null;
            if (!string.IsNullOrWhiteSpace(category))
            {
                matchedCategory = PromotionCategories.All.FirstOrDefault(c =>
                    string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedCategory is null)
                {
                    errors["category"] = $"category must be one of: {string.Join(", ", PromotionCategories.All)}.";
                }
            }

            string? matchedAudience = null;
            if (!string.IsNullOrWhiteSpace(targetAudience))
            {
                matchedAudience = PromotionTargetAudiences.All.FirstOrDefault(a =>
                    string.Equals(a, targetAudience.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedAudience is null)
                {
                    errors["targetAudience"] =
                        $"targetAudience must be one of: {string.Join(", ", PromotionTargetAudiences.All)}.";
                }
            }

            string? trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > LoyaltyBenefitsPromotionsRules.MaxSearchLength)
            {
                errors["search"] = $"search cannot exceed {LoyaltyBenefitsPromotionsRules.MaxSearchLength} characters.";
            }

            FollowUpActivityEndpoints.TryValidateAgendaPagination(
                page,
                pageSize,
                out var effectivePage,
                out var effectivePageSize,
                out var skipCount,
                errors);

            if (errors.Count > 0)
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
            var utcNow = timeProvider.GetUtcNow().UtcDateTime;

            var query = db.Promotions.AsNoTracking().AsQueryable();

            if (currentUser.IsAgent)
            {
                query = query.Where(p => p.Status == PromotionStatuses.Active);
            }
            else if (matchedStatus is not null)
            {
                query = query.Where(p => p.Status == matchedStatus);
            }

            if (matchedCategory is not null)
            {
                query = query.Where(p => p.Category == matchedCategory);
            }

            if (matchedAudience is not null)
            {
                query = query.Where(p => p.TargetAudience == matchedAudience);
            }

            if (activeWindowOnly == true)
            {
                query = query.Where(p => p.Status == PromotionStatuses.Active &&
                                         p.StartAtUtc <= utcNow &&
                                         p.EndAtUtc >= utcNow);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(p =>
                    EF.Functions.Like(p.PromotionCode, pattern, "\\") ||
                    EF.Functions.Like(p.Title, pattern, "\\") ||
                    EF.Functions.Like(p.Description, pattern, "\\"));
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalPages = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedPromotionsResponse
                {
                    Items = Array.Empty<PromotionDto>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var rows = await query
                .OrderByDescending(p => p.StartAtUtc)
                .ThenByDescending(p => p.PromotionId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken);

            return Results.Ok(new PaginatedPromotionsResponse
            {
                Items = rows.Select(p => CustomerBenefitRedemptionService.ToPromotionDto(p, utcNow)).ToList(),
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        });

        // 6. Get promotion by ID (CompanyMember; Agents blocked from non-Active promotions)
        tenant.MapGet("/promotions/{promotionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int promotionId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || promotionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and promotionId must be positive integers." });
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var promotion = await db.Promotions
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.PromotionId == promotionId, cancellationToken);

            if (promotion is null)
            {
                return Results.NotFound(new { message = $"Promotion with ID {promotionId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(promotion.Status, PromotionStatuses.Active, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: Agents may only view active promotions.");
            }

            return Results.Ok(CustomerBenefitRedemptionService.ToPromotionDto(promotion, timeProvider.GetUtcNow().UtcDateTime));
        });

        // 7. Create promotion (AdminOnly)
        tenant.MapPost("/promotions", async (
            int companyId,
            int companyDatabaseId,
            CreatePromotionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = LoyaltyBenefitsPromotionsRules.ValidateCreatePromotion(
                request.Title,
                request.Description,
                request.Category,
                request.TargetAudience,
                request.AllowedTierCodes,
                request.StartAtUtc,
                request.EndAtUtc,
                request.Status,
                request.GlobalRedemptionLimit,
                request.PerCustomerRedemptionLimit,
                request.TermsAndConditions);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    db,
                    companyId,
                    RecordCodePrefixes.Promotion,
                    ct);

                var promotionCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    companyId,
                    RecordCodePrefixes.Promotion,
                    ct);

                var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                var promotion = new Promotion
                {
                    PromotionCode = promotionCode,
                    Title = input!.Title,
                    Description = input.Description,
                    Category = input.Category,
                    TargetAudience = input.TargetAudience,
                    AllowedTierCodes = input.AllowedTierCodesCsv,
                    StartAtUtc = input.StartAtUtc,
                    EndAtUtc = input.EndAtUtc,
                    Status = input.Status,
                    GlobalRedemptionLimit = input.GlobalRedemptionLimit,
                    PerCustomerRedemptionLimit = input.PerCustomerRedemptionLimit,
                    CurrentRedemptionCount = 0,
                    TermsAndConditions = input.TermsAndConditions,
                    CreatedAtUtc = utcNow,
                    CreatedByUserId = currentUser.UserId!
                };

                db.Promotions.Add(promotion);
                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.PromotionCreated,
                        AuditEntityTypes.Promotion,
                        promotion.PromotionId.ToString(CultureInfo.InvariantCulture),
                        $"{promotion.PromotionCode} — {promotion.Title}",
                        $"Created promotion '{promotion.PromotionCode}' ({promotion.Status}).",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["PromotionCode"] = promotion.PromotionCode,
                            ["Title"] = promotion.Title,
                            ["Category"] = promotion.Category,
                            ["TargetAudience"] = promotion.TargetAudience,
                            ["AllowedTierCodes"] = promotion.AllowedTierCodes,
                            ["StartAtUtc"] = promotion.StartAtUtc,
                            ["EndAtUtc"] = promotion.EndAtUtc,
                            ["Status"] = promotion.Status,
                            ["GlobalRedemptionLimit"] = promotion.GlobalRedemptionLimit,
                            ["PerCustomerRedemptionLimit"] = promotion.PerCustomerRedemptionLimit
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/promotions/{promotion.PromotionId}",
                    CustomerBenefitRedemptionService.ToPromotionDto(promotion, utcNow));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 8. Update promotion (AdminOnly)
        tenant.MapPut("/promotions/{promotionId:int}", async (
            int companyId,
            int companyDatabaseId,
            int promotionId,
            UpdatePromotionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || promotionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and promotionId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["RowVersion"] = rowVersionError! }
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var promotion = await db.Promotions
                    .FirstOrDefaultAsync(p => p.PromotionId == promotionId, ct);

                if (promotion is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new { message = $"Promotion with ID {promotionId} does not exist." });
                }

                if (string.Equals(promotion.Status, PromotionStatuses.Archived, StringComparison.Ordinal))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Conflict(new { message = "Archived promotions cannot be edited." });
                }

                if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(promotion.RowVersion, expectedRowVersion))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Conflict(new
                    {
                        message = "Concurrency conflict: the promotion was modified concurrently."
                    });
                }

                var (input, errors) = LoyaltyBenefitsPromotionsRules.ValidateUpdatePromotion(
                    promotion,
                    request.Title,
                    request.Description,
                    request.Category,
                    request.TargetAudience,
                    request.AllowedTierCodes,
                    request.StartAtUtc,
                    request.EndAtUtc,
                    request.GlobalRedemptionLimit,
                    request.PerCustomerRedemptionLimit,
                    request.TermsAndConditions);

                if (errors.Count > 0)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.BadRequest(new { message = "Validation failed.", errors });
                }

                var limitDecision = LoyaltyBenefitsPromotionsRules.ValidatePromotionGlobalLimitUpdate(
                    promotion.CurrentRedemptionCount,
                    input!.GlobalRedemptionLimit);

                if (!limitDecision.IsAllowed)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return LoyaltyBenefitsPromotionsRules.ToHttpResult(limitDecision);
                }

                var oldValues = new Dictionary<string, object?>
                {
                    ["Title"] = promotion.Title,
                    ["Description"] = promotion.Description,
                    ["Category"] = promotion.Category,
                    ["TargetAudience"] = promotion.TargetAudience,
                    ["AllowedTierCodes"] = promotion.AllowedTierCodes,
                    ["StartAtUtc"] = promotion.StartAtUtc,
                    ["EndAtUtc"] = promotion.EndAtUtc,
                    ["GlobalRedemptionLimit"] = promotion.GlobalRedemptionLimit,
                    ["PerCustomerRedemptionLimit"] = promotion.PerCustomerRedemptionLimit,
                    ["TermsAndConditions"] = promotion.TermsAndConditions
                };

                var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                promotion.Title = input.Title;
                promotion.Description = input.Description;
                promotion.Category = input.Category;
                promotion.TargetAudience = input.TargetAudience;
                promotion.AllowedTierCodes = input.AllowedTierCodesCsv;
                promotion.StartAtUtc = input.StartAtUtc;
                promotion.EndAtUtc = input.EndAtUtc;
                promotion.GlobalRedemptionLimit = input.GlobalRedemptionLimit;
                promotion.PerCustomerRedemptionLimit = input.PerCustomerRedemptionLimit;
                promotion.TermsAndConditions = input.TermsAndConditions;
                promotion.UpdatedAtUtc = utcNow;
                promotion.UpdatedByUserId = currentUser.UserId!;

                await db.SaveChangesAsync(ct);

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        AuditActions.PromotionUpdated,
                        AuditEntityTypes.Promotion,
                        promotion.PromotionId.ToString(CultureInfo.InvariantCulture),
                        $"{promotion.PromotionCode} — {promotion.Title}",
                        $"Updated promotion '{promotion.PromotionCode}'.",
                        OldValues: oldValues,
                        NewValues: new Dictionary<string, object?>
                        {
                            ["Title"] = promotion.Title,
                            ["Description"] = promotion.Description,
                            ["Category"] = promotion.Category,
                            ["TargetAudience"] = promotion.TargetAudience,
                            ["AllowedTierCodes"] = promotion.AllowedTierCodes,
                            ["StartAtUtc"] = promotion.StartAtUtc,
                            ["EndAtUtc"] = promotion.EndAtUtc,
                            ["GlobalRedemptionLimit"] = promotion.GlobalRedemptionLimit,
                            ["PerCustomerRedemptionLimit"] = promotion.PerCustomerRedemptionLimit,
                            ["TermsAndConditions"] = promotion.TermsAndConditions
                        }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(CustomerBenefitRedemptionService.ToPromotionDto(promotion, utcNow));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 9. Update promotion lifecycle status (AdminOnly: Draft->Active/Archived, Active->Paused/Ended, Paused->Active/Ended, Ended->Archived)
        tenant.MapPatch("/promotions/{promotionId:int}/status", async (
            int companyId,
            int companyDatabaseId,
            int promotionId,
            UpdatePromotionStatusRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || promotionId <= 0)
            {
                return Results.BadRequest(new { message = "companyId, companyDatabaseId, and promotionId must be positive integers." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["RowVersion"] = rowVersionError! }
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
            if (actorError is not null)
            {
                return actorError;
            }

            var auditActor = await auditRecorder.ResolveActorAsync(currentUser, cancellationToken);

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            return await SerializableTransactionExecutor.ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                var promotion = await db.Promotions
                    .FirstOrDefaultAsync(p => p.PromotionId == promotionId, ct);

                if (promotion is null)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.NotFound(new { message = $"Promotion with ID {promotionId} does not exist." });
                }

                var decision = LoyaltyBenefitsPromotionsRules.ValidatePromotionStatusTransition(
                    promotion.Status,
                    request.Status,
                    out var targetStatus);

                if (!decision.IsAllowed)
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return LoyaltyBenefitsPromotionsRules.ToHttpResult(decision);
                }

                if (!LoyaltyBenefitsPromotionsRules.MatchesRowVersion(promotion.RowVersion, expectedRowVersion))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Conflict(new
                    {
                        message = "Concurrency conflict: the promotion was modified concurrently."
                    });
                }

                var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                if (string.Equals(promotion.Status, targetStatus, StringComparison.Ordinal))
                {
                    await SerializableTransactionExecutor.SafeRollbackAsync(transaction);
                    return Results.Ok(CustomerBenefitRedemptionService.ToPromotionDto(promotion, utcNow));
                }

                string oldStatus = promotion.Status;
                promotion.Status = targetStatus;
                promotion.UpdatedAtUtc = utcNow;
                promotion.UpdatedByUserId = currentUser.UserId!;

                await db.SaveChangesAsync(ct);

                string auditAction = targetStatus switch
                {
                    PromotionStatuses.Active => AuditActions.PromotionActivated,
                    PromotionStatuses.Paused => AuditActions.PromotionPaused,
                    PromotionStatuses.Ended => AuditActions.PromotionEnded,
                    PromotionStatuses.Archived => AuditActions.PromotionArchived,
                    _ => AuditActions.PromotionUpdated
                };

                auditRecorder.AddWithActor(
                    db,
                    auditActor,
                    new AuditLogEntry(
                        auditAction,
                        AuditEntityTypes.Promotion,
                        promotion.PromotionId.ToString(CultureInfo.InvariantCulture),
                        $"{promotion.PromotionCode} — {promotion.Title}",
                        $"Transitioned promotion '{promotion.PromotionCode}' status from '{oldStatus}' to '{targetStatus}'.",
                        OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                        NewValues: new Dictionary<string, object?> { ["Status"] = targetStatus }));

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return Results.Ok(CustomerBenefitRedemptionService.ToPromotionDto(promotion, utcNow));
            }, CatalogTransactionConfig, cancellationToken);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 10. Evaluate customer's eligible loyalty benefits & promotions (CompanyMember; Agent own assigned customer only; read-only)
        tenant.MapGet("/customers/{customerId:int}/eligible-offers", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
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
            var (response, error) = await redemptionService.EvaluateEligibleOffersAsync(
                db,
                currentUser,
                companyId,
                customerId,
                cancellationToken);

            return error is not null ? error : Results.Ok(response);
        });

        // 11. Record a customer redemption (CompanyMember; Agent own assigned customer only; Serializable atomic counter + idempotency)
        tenant.MapPost("/customers/{customerId:int}/redemptions", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            RecordCustomerRedemptionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and customerId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (input, errors) = LoyaltyBenefitsPromotionsRules.ValidateRecordRedemptionInput(
                request.LoyaltyTierBenefitId,
                request.PromotionId,
                request.SalesOpportunityId,
                request.IdempotencyKey,
                request.Notes);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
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
            var (response, error) = await redemptionService.RecordRedemptionAsync(
                db,
                currentUser,
                masterDb,
                companyId,
                customerId,
                input!,
                cancellationToken);

            if (error is not null)
            {
                return error;
            }

            return response!.IsIdempotentReplay
                ? Results.Ok(response)
                : Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/customers/{customerId}/redemptions",
                    response);
        });

        // 12. Get customer's redemption history (CompanyMember; Agent own assigned customer only)
        tenant.MapGet("/customers/{customerId:int}/redemptions", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            string? sourceType,
            string? status,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and customerId must be positive integers."
                });
            }

            var (queryParamsOk, matchedSourceType, matchedStatus, effectivePage, effectivePageSize, skipCount, queryError) =
                ValidateRedemptionListFilters(sourceType, status, page, pageSize);
            if (!queryParamsOk)
            {
                return queryError!;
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
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

            var readDecision = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId);

            if (!readDecision.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(readDecision);
            }

            var query = db.CustomerBenefitRedemptions
                .AsNoTracking()
                .Include(r => r.Customer)
                .Include(r => r.LoyaltyTierBenefit)
                .Include(r => r.Promotion)
                .Include(r => r.SalesOpportunity)
                .Where(r => r.CustomerId == customerId);

            if (matchedSourceType == LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit)
            {
                query = query.Where(r => r.LoyaltyTierBenefitId != null);
            }
            else if (matchedSourceType == LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion)
            {
                query = query.Where(r => r.PromotionId != null);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(r => r.Status == matchedStatus);
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalPages = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedRedemptionsResponse
                {
                    Items = Array.Empty<CustomerBenefitRedemptionDto>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var rows = await query
                .OrderByDescending(r => r.RecordedAtUtc)
                .ThenByDescending(r => r.CustomerBenefitRedemptionId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken);

            var actorNames = await redemptionService.ResolveUserDisplayNamesAsync(
                masterDb,
                companyId,
                rows.SelectMany(r => new[] { r.RecordedByUserId, r.FulfilledByUserId, r.VoidedByUserId }),
                cancellationToken);

            var items = rows.Select(r => CustomerBenefitRedemptionService.ToRedemptionDto(
                r,
                recordedByFullName: actorNames.GetValueOrDefault(r.RecordedByUserId),
                fulfilledByFullName: r.FulfilledByUserId is not null ? actorNames.GetValueOrDefault(r.FulfilledByUserId) : null,
                voidedByFullName: r.VoidedByUserId is not null ? actorNames.GetValueOrDefault(r.VoidedByUserId) : null))
                .ToList();

            return Results.Ok(new PaginatedRedemptionsResponse
            {
                Items = items,
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        });

        // 13. Company-wide / agent-scoped redemption ledger (Admin: tenant-wide; Agent: own assigned customers only)
        tenant.MapGet("/loyalty/redemptions", async (
            int companyId,
            int companyDatabaseId,
            int? customerId,
            string? sourceType,
            string? status,
            int? promotionId,
            int? benefitId,
            string? search,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new { message = "companyId and companyDatabaseId must be positive integers." });
            }

            var errors = new Dictionary<string, string>(StringComparer.Ordinal);
            if (customerId.HasValue && customerId.Value <= 0)
            {
                errors["customerId"] = "customerId must be a positive integer.";
            }

            if (promotionId.HasValue && promotionId.Value <= 0)
            {
                errors["promotionId"] = "promotionId must be a positive integer.";
            }

            if (benefitId.HasValue && benefitId.Value <= 0)
            {
                errors["benefitId"] = "benefitId must be a positive integer.";
            }

            string? trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > LoyaltyBenefitsPromotionsRules.MaxSearchLength)
            {
                errors["search"] = $"search cannot exceed {LoyaltyBenefitsPromotionsRules.MaxSearchLength} characters.";
            }

            var (queryParamsOk, matchedSourceType, matchedStatus, effectivePage, effectivePageSize, skipCount, queryError) =
                ValidateRedemptionListFilters(sourceType, status, page, pageSize, errors);
            if (!queryParamsOk)
            {
                return queryError!;
            }

            var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;
            var query = db.CustomerBenefitRedemptions
                .AsNoTracking()
                .Include(r => r.Customer)
                    .ThenInclude(c => c.Lead)
                .Include(r => r.LoyaltyTierBenefit)
                .Include(r => r.Promotion)
                .Include(r => r.SalesOpportunity)
                .AsQueryable();

            if (currentUser.IsAgent)
            {
                string agentUserId = currentUser.UserId!;
                query = query.Where(r =>
                    (r.Customer.Lead.AssignedAgentUserId != null && r.Customer.Lead.AssignedAgentUserId.Trim() != "")
                        ? r.Customer.Lead.AssignedAgentUserId == agentUserId
                        : r.Customer.AssignedAgentUserId == agentUserId);
            }

            if (customerId.HasValue)
            {
                query = query.Where(r => r.CustomerId == customerId.Value);
            }

            if (promotionId.HasValue)
            {
                query = query.Where(r => r.PromotionId == promotionId.Value);
            }

            if (benefitId.HasValue)
            {
                query = query.Where(r => r.LoyaltyTierBenefitId == benefitId.Value);
            }

            if (matchedSourceType == LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit)
            {
                query = query.Where(r => r.LoyaltyTierBenefitId != null);
            }
            else if (matchedSourceType == LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion)
            {
                query = query.Where(r => r.PromotionId != null);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(r => r.Status == matchedStatus);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(r =>
                    EF.Functions.Like(r.RedemptionCode, pattern, "\\") ||
                    EF.Functions.Like(r.BenefitOrPromotionTitleSnapshot, pattern, "\\") ||
                    EF.Functions.Like(r.Customer.CustomerCode, pattern, "\\") ||
                    EF.Functions.Like(r.Customer.FirstName + " " + r.Customer.LastName, pattern, "\\"));
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalPages = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedRedemptionsResponse
                {
                    Items = Array.Empty<CustomerBenefitRedemptionDto>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var rows = await query
                .OrderByDescending(r => r.RecordedAtUtc)
                .ThenByDescending(r => r.CustomerBenefitRedemptionId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken);

            var actorNames = await redemptionService.ResolveUserDisplayNamesAsync(
                masterDb,
                companyId,
                rows.SelectMany(r => new[] { r.RecordedByUserId, r.FulfilledByUserId, r.VoidedByUserId }),
                cancellationToken);

            var items = rows.Select(r => CustomerBenefitRedemptionService.ToRedemptionDto(
                r,
                recordedByFullName: actorNames.GetValueOrDefault(r.RecordedByUserId),
                fulfilledByFullName: r.FulfilledByUserId is not null ? actorNames.GetValueOrDefault(r.FulfilledByUserId) : null,
                voidedByFullName: r.VoidedByUserId is not null ? actorNames.GetValueOrDefault(r.VoidedByUserId) : null))
                .ToList();

            return Results.Ok(new PaginatedRedemptionsResponse
            {
                Items = items,
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        });

        // 14. Mark a redemption as Fulfilled (CompanyMember; Agent own assigned customer only; idempotent if already Fulfilled)
        tenant.MapPatch("/redemptions/{redemptionId:int}/fulfill", async (
            int companyId,
            int companyDatabaseId,
            int redemptionId,
            FulfillRedemptionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || redemptionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and redemptionId must be positive integers."
                });
            }

            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request?.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string> { ["RowVersion"] = rowVersionError! }
                });
            }

            var actorError = await CommissionWorkflowRules.ValidateActorInMasterDbAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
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
            var (response, error) = await redemptionService.FulfillRedemptionAsync(
                db,
                currentUser,
                masterDb,
                companyId,
                redemptionId,
                expectedRowVersion,
                request?.Notes,
                cancellationToken);

            return error is not null ? error : Results.Ok(response);
        });

        // 15. Void a Recorded redemption (AdminOnly; mandatory reason; Fulfilled cannot be voided)
        tenant.MapPatch("/redemptions/{redemptionId:int}/void", async (
            int companyId,
            int companyDatabaseId,
            int redemptionId,
            VoidRedemptionRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            ICustomerBenefitRedemptionService redemptionService,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeAdminOnly(
                currentUser,
                companyId,
                "Forbidden: only Administrators can void customer benefit or promotion redemptions.");
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || redemptionId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId, and redemptionId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var (reason, errors) = LoyaltyBenefitsPromotionsRules.ValidateVoidReason(request.Reason);
            if (!LoyaltyBenefitsPromotionsRules.TryParseRowVersion(request.RowVersion, out var expectedRowVersion, out var rowVersionError))
            {
                errors["RowVersion"] = rowVersionError!;
            }

            if (errors.Count > 0)
            {
                return Results.BadRequest(new { message = "Validation failed.", errors });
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
            var (response, error) = await redemptionService.VoidRedemptionAsync(
                db,
                currentUser,
                masterDb,
                companyId,
                redemptionId,
                expectedRowVersion,
                reason!,
                cancellationToken);

            return error is not null ? error : Results.Ok(response);
        }).RequireAuthorization(AuthPolicies.AdminOnly);

        // 16. Customer referral summary (CompanyMember; Agent own assigned customer only; excludes third-party PII)
        tenant.MapGet("/customers/{customerId:int}/referrals", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var access = LoyaltyBenefitsPromotionsRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!access.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(access);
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
                    .ThenInclude(l => l.ReferredByCustomer)
                        .ThenInclude(rc => rc!.Lead)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

            var readDecision = LoyaltyBenefitsPromotionsRules.EvaluateCustomerAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId,
                "Forbidden: you can only view referral summaries for customers assigned to you.");

            if (!readDecision.IsAllowed)
            {
                return LoyaltyBenefitsPromotionsRules.ToHttpResult(readDecision);
            }

            var entity = customer!;
            var referrer = entity.Lead.ReferredByCustomer;

            string? resolvedReferrerDisplayName = null;
            if (referrer is not null)
            {
                string referrerOwner = CustomerLoyaltyRules.ResolveCanonicalAssignedAgentUserId(referrer, referrer.Lead);
                bool maskCrossAgentName = currentUser.IsAgent &&
                                          !string.Equals(referrerOwner, currentUser.UserId, StringComparison.Ordinal);

                resolvedReferrerDisplayName = maskCrossAgentName
                    ? referrer.CustomerCode
                    : PersonNameFormatter.FormatFullName(referrer.FirstName, referrer.MiddleName, referrer.LastName);
            }

            // Project only non-PII referral attribution codes and lifecycle statuses for referred leads.
            var referredLeads = await db.Leads
                .AsNoTracking()
                .Where(l => l.ReferredByCustomerId == entity.CustomerId)
                .OrderByDescending(l => l.CreatedAt)
                .ThenByDescending(l => l.LeadId)
                .Select(l => new ReferredLeadSummaryDto
                {
                    LeadId = l.LeadId,
                    LeadCode = l.LeadCode,
                    LeadType = l.LeadType,
                    Status = l.Status,
                    IsActive = l.IsActive,
                    IsConverted = l.Customer != null,
                    ConvertedCustomerId = l.Customer != null ? (int?)l.Customer.CustomerId : null,
                    ConvertedCustomerCode = l.Customer != null ? l.Customer.CustomerCode : null,
                    CreatedAtUtc = LoyaltyBenefitsPromotionsRules.SpecifyUtc(l.CreatedAt)
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(new CustomerReferralSummaryResponse
            {
                CustomerId = entity.CustomerId,
                CustomerCode = entity.CustomerCode,
                FullName = PersonNameFormatter.FormatFullName(entity.FirstName, entity.MiddleName, entity.LastName),
                ReferredBy = referrer is null
                    ? null
                    : new CustomerReferralReferrerDto
                    {
                        CustomerId = referrer.CustomerId,
                        CustomerCode = referrer.CustomerCode,
                        FullName = resolvedReferrerDisplayName!,
                        CustomerType = referrer.CustomerType,
                        Status = referrer.Status
                    },
                ReferralNotes = entity.Lead.ReferralNotes,
                TotalReferredLeadsCount = referredLeads.Count,
                ActiveReferredLeadsCount = referredLeads.Count(r => r.IsActive),
                ConvertedReferralsCount = referredLeads.Count(r => r.IsConverted),
                ReferredLeads = referredLeads
            });
        });

        return app;
    }

    private static (
        bool IsValid,
        string? MatchedSourceType,
        string? MatchedStatus,
        int EffectivePage,
        int EffectivePageSize,
        int SkipCount,
        IResult? ErrorResult)
        ValidateRedemptionListFilters(
            string? sourceType,
            string? status,
            int? page,
            int? pageSize,
            Dictionary<string, string>? existingErrors = null)
    {
        var errors = existingErrors ?? new Dictionary<string, string>(StringComparer.Ordinal);

        string? matchedSourceType = null;
        if (!string.IsNullOrWhiteSpace(sourceType))
        {
            string trimmed = sourceType.Trim();
            if (string.Equals(trimmed, LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit, StringComparison.OrdinalIgnoreCase))
            {
                matchedSourceType = LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit;
            }
            else if (string.Equals(trimmed, LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion, StringComparison.OrdinalIgnoreCase))
            {
                matchedSourceType = LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion;
            }
            else
            {
                errors["sourceType"] =
                    $"sourceType must be either {LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.LoyaltyTierBenefit} or {LoyaltyBenefitsPromotionsRules.RedemptionSourceTypes.Promotion}.";
            }
        }

        string? matchedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            matchedStatus = CustomerBenefitRedemptionStatuses.All.FirstOrDefault(s =>
                string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));
            if (matchedStatus is null)
            {
                errors["status"] =
                    $"status must be one of: {string.Join(", ", CustomerBenefitRedemptionStatuses.All)}.";
            }
        }

        FollowUpActivityEndpoints.TryValidateAgendaPagination(
            page,
            pageSize,
            out var effectivePage,
            out var effectivePageSize,
            out var skipCount,
            errors);

        if (errors.Count > 0)
        {
            return (
                false,
                null,
                null,
                effectivePage,
                effectivePageSize,
                skipCount,
                Results.BadRequest(new { message = "Validation failed.", errors }));
        }

        return (true, matchedSourceType, matchedStatus, effectivePage, effectivePageSize, skipCount, null);
    }

    private static IResult Forbidden(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

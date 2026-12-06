using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class ArchivedRecordsEndpoints
{
    private const int MaxSearchLength = 200;

    public sealed class ArchivedRecordItemResponse
    {
        public required string Module { get; init; }
        public required string ModuleLabel { get; init; }
        public required int RecordId { get; init; }
        public int? ParentRecordId { get; init; }
        public required string RecordCode { get; init; }
        public required string Title { get; init; }
        public required string SecondaryContext { get; init; }
        public required string LifecycleStatus { get; init; }
        public required string ArchiveState { get; init; }
        public decimal? Amount { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public required bool CanRestore { get; init; }
        public string? RestoreBlockReason { get; init; }
        public required DateTime CreatedAt { get; init; }
        public DateTime? ArchivedOrUpdatedAt { get; init; }
    }

    public sealed class ArchivedRecordsResponse
    {
        public required IReadOnlyList<string> AvailableModules { get; init; }
        public required int TotalCount { get; init; }
        public required IReadOnlyList<ArchivedRecordItemResponse> Items { get; init; }
    }

    public static IEndpointRouteBuilder MapArchivedRecordsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}/archived-records")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // Retrieve genuinely archived records (IsActive == false) permitted for the current user's role & ownership.
        group.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? module,
            string? search,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            var trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string>
                    {
                        ["search"] = $"search cannot exceed {MaxSearchLength} characters."
                    }
                });
            }

            var authDecision = ArchiveRestoreRules.AuthorizeArchivedListing(
                currentUser,
                companyId,
                module,
                out var normalizedModule);

            if (!authDecision.IsAllowed)
            {
                return ArchiveRestoreRules.ToHttpResult(authDecision);
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var items = new List<ArchivedRecordItemResponse>();
            var allowedModules = ArchiveRestoreRules.ArchiveModules.GetAllowedModules(currentUser.IsAdmin);
            var targetModules = normalizedModule is null
                ? allowedModules
                : [normalizedModule];

            var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);

            foreach (var target in targetModules)
            {
                switch (target)
                {
                    case ArchiveRestoreRules.ArchiveModules.Properties:
                        await AppendArchivedPropertiesAsync(db, currentUser, companyId, items, cancellationToken);
                        break;

                    case ArchiveRestoreRules.ArchiveModules.Leads:
                        await AppendArchivedLeadsAsync(db, currentUser, companyId, items, cancellationToken);
                        break;

                    case ArchiveRestoreRules.ArchiveModules.SalesOpportunities:
                        await AppendArchivedSalesOpportunitiesAsync(db, currentUser, companyId, items, cancellationToken);
                        break;

                    case ArchiveRestoreRules.ArchiveModules.Offers:
                        await AppendArchivedOffersAsync(db, currentUser, companyId, todayUtc, items, cancellationToken);
                        break;
                }
            }

            if (trimmedSearch is not null)
            {
                items = items
                    .Where(item => MatchesSearch(item, trimmedSearch))
                    .ToList();
            }

            var ordered = items
                .OrderByDescending(i => i.ArchivedOrUpdatedAt ?? i.CreatedAt)
                .ThenBy(i => i.Module, StringComparer.Ordinal)
                .ThenBy(i => i.RecordId)
                .ToList();

            return Results.Ok(new ArchivedRecordsResponse
            {
                AvailableModules = allowedModules,
                TotalCount = ordered.Count,
                Items = ordered
            });
        });

        return app;
    }

    private static async Task AppendArchivedPropertiesAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int companyId,
        List<ArchivedRecordItemResponse> target,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin)
        {
            return;
        }

        var archived = await db.Properties
            .AsNoTracking()
            .Where(p => !p.IsActive)
            .OrderBy(p => p.PropertyId)
            .ToListAsync(cancellationToken);

        foreach (var p in archived)
        {
            var decision = ArchiveRestoreRules.EvaluatePropertyRestore(currentUser, companyId, p);
            target.Add(new ArchivedRecordItemResponse
            {
                Module = ArchiveRestoreRules.ArchiveModules.Properties,
                ModuleLabel = "Property",
                RecordId = p.PropertyId,
                ParentRecordId = null,
                RecordCode = p.PropertyCode,
                Title = p.PropertyName,
                SecondaryContext = $"{p.PropertyType} • {p.Address}",
                LifecycleStatus = p.ListingStatus,
                ArchiveState = "Archived",
                Amount = p.Price,
                AssignedAgentUserId = p.AssignedAgentUserId,
                CanRestore = decision.IsAllowed,
                RestoreBlockReason = decision.IsAllowed ? null : decision.ErrorMessage,
                CreatedAt = SpecifyUtc(p.CreatedAt),
                ArchivedOrUpdatedAt = SpecifyUtc(p.UpdatedAt)
            });
        }
    }

    private static async Task AppendArchivedLeadsAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int companyId,
        List<ArchivedRecordItemResponse> target,
        CancellationToken cancellationToken)
    {
        var query = db.Leads
            .AsNoTracking()
            .Where(l => !l.IsActive);

        if (currentUser.IsAgent)
        {
            query = query.Where(l => l.AssignedAgentUserId == currentUser.UserId);
        }

        var archived = await query
            .OrderBy(l => l.LeadId)
            .ToListAsync(cancellationToken);

        foreach (var l in archived)
        {
            var decision = ArchiveRestoreRules.EvaluateLeadRestore(currentUser, companyId, l);
            var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(l.FirstName, l.MiddleName, l.LastName);
            var contact = !string.IsNullOrWhiteSpace(l.Email)
                ? l.Email!
                : (!string.IsNullOrWhiteSpace(l.PhoneNumber) ? l.PhoneNumber! : "No contact details");

            target.Add(new ArchivedRecordItemResponse
            {
                Module = ArchiveRestoreRules.ArchiveModules.Leads,
                ModuleLabel = "Lead",
                RecordId = l.LeadId,
                ParentRecordId = null,
                RecordCode = l.LeadCode,
                Title = fullName,
                SecondaryContext = $"{l.LeadType} Lead • {contact}",
                LifecycleStatus = l.Status,
                ArchiveState = "Archived",
                Amount = null,
                AssignedAgentUserId = l.AssignedAgentUserId,
                CanRestore = decision.IsAllowed,
                RestoreBlockReason = decision.IsAllowed ? null : decision.ErrorMessage,
                CreatedAt = SpecifyUtc(l.CreatedAt),
                ArchivedOrUpdatedAt = SpecifyUtc(l.UpdatedAt)
            });
        }
    }

    private static async Task AppendArchivedSalesOpportunitiesAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int companyId,
        List<ArchivedRecordItemResponse> target,
        CancellationToken cancellationToken)
    {
        var query = db.SalesOpportunities
            .AsNoTracking()
            .Include(so => so.Lead)
            .Include(so => so.Property)
            .Where(so => !so.IsActive);

        if (currentUser.IsAgent)
        {
            query = query.Where(so =>
                so.AssignedAgentUserId == currentUser.UserId &&
                so.Lead.AssignedAgentUserId == currentUser.UserId);
        }

        var archived = await query
            .OrderBy(so => so.SalesOpportunityId)
            .ToListAsync(cancellationToken);

        if (archived.Count == 0)
        {
            return;
        }

        var leadIds = archived.Select(x => x.LeadId).Distinct().ToList();
        var propertyIds = archived.Select(x => x.PropertyId).Distinct().ToList();
        var oppIds = archived.Select(x => x.SalesOpportunityId).ToList();

        var activeOpenPairs = (await db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.IsActive
                      && leadIds.Contains(so.LeadId)
                      && propertyIds.Contains(so.PropertyId)
                      && SalesOpportunityStages.Open.Contains(so.Stage))
            .Select(so => new { so.LeadId, so.PropertyId })
            .ToListAsync(cancellationToken))
            .Select(x => (x.LeadId, x.PropertyId))
            .ToHashSet();

        var activeWonPropertyIds = (await db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.IsActive
                      && propertyIds.Contains(so.PropertyId)
                      && so.Stage == SalesOpportunityStages.Won)
            .Select(so => so.PropertyId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var oppsWithAcceptedOffer = (await db.Offers
            .AsNoTracking()
            .Where(o => oppIds.Contains(o.SalesOpportunityId)
                     && o.IsActive
                     && o.Status == OfferStatuses.Accepted)
            .Select(o => o.SalesOpportunityId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        foreach (var so in archived)
        {
            var decision = ArchiveRestoreRules.EvaluateSalesOpportunityRestore(
                currentUser,
                companyId,
                new ArchiveRestoreRules.SalesOpportunityRestoreContext
                {
                    Opportunity = so,
                    ParentLead = so.Lead,
                    ParentProperty = so.Property,
                    HasCompetingActiveOpenForLeadAndProperty = activeOpenPairs.Contains((so.LeadId, so.PropertyId)),
                    HasCompetingActiveWonForProperty = activeWonPropertyIds.Contains(so.PropertyId),
                    HasActiveAcceptedOfferForOpportunity = oppsWithAcceptedOffer.Contains(so.SalesOpportunityId)
                });

            var leadName = RealEstate.domain.PersonNameFormatter.FormatFullName(so.Lead.FirstName, so.Lead.MiddleName, so.Lead.LastName);
            target.Add(new ArchivedRecordItemResponse
            {
                Module = ArchiveRestoreRules.ArchiveModules.SalesOpportunities,
                ModuleLabel = "Sales Opportunity",
                RecordId = so.SalesOpportunityId,
                ParentRecordId = null,
                RecordCode = so.OpportunityCode,
                Title = so.Title,
                SecondaryContext = $"Lead: {leadName} ({so.Lead.LeadCode}) • Property: {so.Property.PropertyCode}",
                LifecycleStatus = so.Stage,
                ArchiveState = "Archived",
                Amount = so.ClosedAmount ?? so.EstimatedValue,
                AssignedAgentUserId = so.AssignedAgentUserId,
                CanRestore = decision.IsAllowed,
                RestoreBlockReason = decision.IsAllowed ? null : decision.ErrorMessage,
                CreatedAt = SpecifyUtc(so.CreatedAt),
                ArchivedOrUpdatedAt = SpecifyUtc(so.UpdatedAt)
            });
        }
    }

    private static async Task AppendArchivedOffersAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        int companyId,
        DateOnly todayUtc,
        List<ArchivedRecordItemResponse> target,
        CancellationToken cancellationToken)
    {
        var query = db.Offers
            .AsNoTracking()
            .Include(o => o.SalesOpportunity)
                .ThenInclude(so => so.Lead)
            .Include(o => o.SalesOpportunity)
                .ThenInclude(so => so.Property)
            .Where(o => !o.IsActive);

        if (currentUser.IsAgent)
        {
            query = query.Where(o =>
                o.SalesOpportunity.AssignedAgentUserId == currentUser.UserId &&
                o.SalesOpportunity.Lead.AssignedAgentUserId == currentUser.UserId);
        }

        var archived = await query
            .OrderBy(o => o.OfferId)
            .ToListAsync(cancellationToken);

        if (archived.Count == 0)
        {
            return;
        }

        var oppIds = archived.Select(o => o.SalesOpportunityId).Distinct().ToList();
        var propertyIds = archived.Select(o => o.SalesOpportunity.PropertyId).Distinct().ToList();

        var oppsWithActiveSubmitted = (await db.Offers
            .AsNoTracking()
            .Where(o => oppIds.Contains(o.SalesOpportunityId)
                     && o.IsActive
                     && o.Status == OfferStatuses.Submitted)
            .Select(o => o.SalesOpportunityId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var oppsWithActiveAccepted = (await db.Offers
            .AsNoTracking()
            .Where(o => oppIds.Contains(o.SalesOpportunityId)
                     && o.IsActive
                     && o.Status == OfferStatuses.Accepted)
            .Select(o => o.SalesOpportunityId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var activeWonOpportunities = await db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.IsActive
                      && propertyIds.Contains(so.PropertyId)
                      && so.Stage == SalesOpportunityStages.Won)
            .Select(so => new { so.PropertyId, so.SalesOpportunityId })
            .ToListAsync(cancellationToken);

        foreach (var offer in archived)
        {
            var opp = offer.SalesOpportunity;
            bool hasCompetingWonProperty = activeWonOpportunities.Any(
                w => w.PropertyId == opp.PropertyId && w.SalesOpportunityId != opp.SalesOpportunityId);

            var decision = ArchiveRestoreRules.EvaluateOfferRestore(
                currentUser,
                companyId,
                new ArchiveRestoreRules.OfferRestoreContext
                {
                    ParentOpportunity = opp,
                    Offer = offer,
                    GrandparentLead = opp.Lead,
                    GrandparentProperty = opp.Property,
                    HasCompetingActiveSubmittedOffer = oppsWithActiveSubmitted.Contains(opp.SalesOpportunityId),
                    HasCompetingActiveAcceptedOffer = oppsWithActiveAccepted.Contains(opp.SalesOpportunityId),
                    HasCompetingActiveWonForProperty = hasCompetingWonProperty
                },
                todayUtc);

            string financing = string.IsNullOrWhiteSpace(offer.FinancingType)
                ? "Standard terms"
                : offer.FinancingType!;

            target.Add(new ArchivedRecordItemResponse
            {
                Module = ArchiveRestoreRules.ArchiveModules.Offers,
                ModuleLabel = "Offer",
                RecordId = offer.OfferId,
                ParentRecordId = opp.SalesOpportunityId,
                RecordCode = offer.OfferCode,
                Title = $"{opp.OpportunityCode} • {opp.Title}",
                SecondaryContext = $"{financing} • Prop: {opp.Property.PropertyCode} ({opp.Stage})",
                LifecycleStatus = offer.Status,
                ArchiveState = "Archived",
                Amount = offer.OfferAmount,
                AssignedAgentUserId = opp.AssignedAgentUserId,
                CanRestore = decision.IsAllowed,
                RestoreBlockReason = decision.IsAllowed ? null : decision.ErrorMessage,
                CreatedAt = SpecifyUtc(offer.CreatedAt),
                ArchivedOrUpdatedAt = SpecifyUtc(offer.UpdatedAt)
            });
        }
    }

    private static bool MatchesSearch(ArchivedRecordItemResponse item, string query)
    {
        return item.RecordCode.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.SecondaryContext.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ModuleLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Module.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.LifecycleStatus.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.RestoreBlockReason?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            || (item.Amount.HasValue && item.Amount.Value.ToString("N0", CultureInfo.InvariantCulture)
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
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
            return (null, Results.Json(
                new { message = "Forbidden: you do not have permission to access resources belonging to another company." },
                statusCode: StatusCodes.Status403Forbidden));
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
}

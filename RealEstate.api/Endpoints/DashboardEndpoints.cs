using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class DashboardEndpoints
{
    private const int MaxUpcomingAppointments = 5;
    private const int MaxRecentInteractions = 5;

    public sealed class DashboardCategoryCount
    {
        public required string Key { get; init; }
        public required int Count { get; init; }
    }

    public sealed class DashboardPropertiesSummary
    {
        public required int TotalActive { get; init; }
        public required IReadOnlyList<DashboardCategoryCount> ByListingStatus { get; init; }
        public int? PendingApprovalCount { get; init; }
    }

    public sealed class DashboardLeadsSummary
    {
        public required int TotalActive { get; init; }
        public required IReadOnlyList<DashboardCategoryCount> ByStatus { get; init; }
        public required IReadOnlyList<DashboardCategoryCount> ByType { get; init; }
    }

    public sealed class DashboardSalesOpportunitiesSummary
    {
        public required int TotalActive { get; init; }
        public required IReadOnlyList<DashboardCategoryCount> ByStage { get; init; }
        public required int WonCount { get; init; }
        public required int LostCount { get; init; }
        public required decimal WonTotalValue { get; init; }
    }

    public sealed class DashboardUpcomingAppointmentItem
    {
        public required int ViewingAppointmentId { get; init; }
        public required DateTime ScheduledStartAt { get; init; }
        public required DateTime ScheduledEndAt { get; init; }
        public required string Status { get; init; }
        public required int PropertyId { get; init; }
        public required string PropertyCode { get; init; }
        public required string PropertyName { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFullName { get; init; }
        public required string AssignedAgentUserId { get; init; }
    }

    public sealed class DashboardFollowUpSummary
    {
        public required int PendingCount { get; init; }
        public required int OverduePendingCount { get; init; }
        public required int DueTodayCount { get; init; }
    }

    public sealed class DashboardRecentInteractionItem
    {
        public required int CustomerInteractionId { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFullName { get; init; }
        public required DateTime InteractionDate { get; init; }
        public required string InteractionType { get; init; }
        public string? Subject { get; init; }
        public string? Outcome { get; init; }
    }

    public sealed class DashboardAppliedFiltersResponse
    {
        public DateOnly? DateFrom { get; init; }
        public DateOnly? DateTo { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public string? PropertyType { get; init; }
        public required string Scope { get; init; }
    }

    public sealed class DashboardSummaryResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required DashboardPropertiesSummary Properties { get; init; }
        public required DashboardLeadsSummary Leads { get; init; }
        public required DashboardSalesOpportunitiesSummary SalesOpportunities { get; init; }
        public required IReadOnlyList<DashboardUpcomingAppointmentItem> UpcomingAppointments { get; init; }
        public int UpcomingAppointmentsTotalCount { get; init; }
        public required DashboardFollowUpSummary FollowUpSummary { get; init; }
        public required IReadOnlyList<DashboardRecentInteractionItem> RecentInteractions { get; init; }
        public IReadOnlyList<string> AvailablePropertyTypes { get; init; } = Array.Empty<string>();
        public DashboardAppliedFiltersResponse? AppliedFilters { get; init; }
    }

    private sealed class UpcomingAppointmentProjection
    {
        public required int ViewingAppointmentId { get; init; }
        public required DateTime ScheduledStartAt { get; init; }
        public required DateTime ScheduledEndAt { get; init; }
        public required string Status { get; init; }
        public required int PropertyId { get; init; }
        public required string PropertyCode { get; init; }
        public required string PropertyName { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFirstName { get; init; }
        public string? LeadMiddleName { get; init; }
        public required string LeadLastName { get; init; }
        public required string AssignedAgentUserId { get; init; }
    }

    private sealed class RecentInteractionProjection
    {
        public required int CustomerInteractionId { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required string LeadFirstName { get; init; }
        public string? LeadMiddleName { get; init; }
        public required string LeadLastName { get; init; }
        public required DateTime InteractionDate { get; init; }
        public required string InteractionType { get; init; }
        public string? Subject { get; init; }
        public string? Outcome { get; init; }
    }

    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var dashboard = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/dashboard")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // Read-only aggregated CRM summary (Admin: company-wide active records with optional agent filter;
        // Agent: strictly scoped to authorized records only)
        dashboard.MapGet("/summary", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? assignedAgentUserId,
            string? propertyType,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var validation = DashboardFilterRules.ValidateAndResolveFilters(
                currentUser,
                companyId,
                companyDatabaseId,
                dateFrom,
                dateTo,
                assignedAgentUserId,
                propertyType);

            if (!validation.IsValid)
            {
                return DashboardFilterRules.ToErrorHttpResult(validation);
            }

            var criteria = validation.Criteria!;

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var utcNow = DateTime.UtcNow;
            var utcTodayStart = utcNow.Date;
            var utcTomorrowStart = utcTodayStart.AddDays(1);
            var isAgent = currentUser.IsAgent;

            // Distinct active property types visible to the caller (independent of date/type filters)
            var typeDiscoveryQuery = db.Properties
                .AsNoTracking()
                .Where(p => p.IsActive && !string.IsNullOrWhiteSpace(p.PropertyType));

            if (isAgent)
            {
                typeDiscoveryQuery = typeDiscoveryQuery.Where(p =>
                    p.ListingStatus == PropertyListingStatuses.Approved ||
                    p.ListingStatus == PropertyListingStatuses.Published);
            }

            var availablePropertyTypes = await typeDiscoveryQuery
                .Select(p => p.PropertyType)
                .Distinct()
                .OrderBy(t => t)
                .ToListAsync(cancellationToken);

            // 1. Properties summary (responds to Agent assignment [Admin], CreatedAt date range, PropertyType)
            var propertyQuery = DashboardFilterRules.ApplyPropertyFilters(
                db.Properties.AsNoTracking(),
                isAgent,
                criteria);

            var propertyStatusRows = await propertyQuery
                .GroupBy(p => p.ListingStatus)
                .Select(g => new
                {
                    Status = g.Key,
                    Count = g.Count()
                })
                .ToListAsync(cancellationToken);

            var normalizedPropertyStatuses = propertyStatusRows
                .GroupBy(x => x.Status, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Status: g.First().Status, Count: g.Sum(x => x.Count)))
                .ToList();

            var pendingApprovalCount = currentUser.IsAdmin
                ? normalizedPropertyStatuses
                    .Where(x => string.Equals(
                        x.Status, PropertyListingStatuses.PendingReview, StringComparison.OrdinalIgnoreCase))
                    .Sum(x => x.Count)
                : (int?)null;

            var propertiesSummary = new DashboardPropertiesSummary
            {
                TotalActive = normalizedPropertyStatuses.Sum(x => x.Count),
                ByListingStatus = OrderCategoryCounts(
                    normalizedPropertyStatuses,
                    PropertyListingStatuses.All),
                PendingApprovalCount = pendingApprovalCount
            };

            // 2. Leads summary (responds to Agent ownership and CreatedAt date range)
            var leadQuery = DashboardFilterRules.ApplyLeadFilters(
                db.Leads.AsNoTracking(),
                criteria);

            var leadGroupRows = await leadQuery
                .GroupBy(l => new { l.Status, l.LeadType })
                .Select(g => new
                {
                    g.Key.Status,
                    g.Key.LeadType,
                    Count = g.Count()
                })
                .ToListAsync(cancellationToken);

            var leadsSummary = new DashboardLeadsSummary
            {
                TotalActive = leadGroupRows.Sum(x => x.Count),
                ByStatus = OrderCategoryCounts(
                    leadGroupRows
                        .GroupBy(x => x.Status, StringComparer.OrdinalIgnoreCase)
                        .Select(g => (g.First().Status, g.Sum(r => r.Count))),
                    LeadStatuses.All),
                ByType = OrderCategoryCounts(
                    leadGroupRows
                        .GroupBy(x => x.LeadType, StringComparer.OrdinalIgnoreCase)
                        .Select(g => (g.First().LeadType, g.Sum(r => r.Count))),
                    LeadTypes.All)
            };

            // 3. Sales opportunities summary (responds to Agent assignment, business date, linked PropertyType)
            var opportunityQuery = DashboardFilterRules.ApplyOpportunityFilters(
                db.SalesOpportunities.AsNoTracking(),
                criteria);

            var opportunityRows = await opportunityQuery
                .Select(so => new
                {
                    so.Stage,
                    so.ClosedAmount,
                    AcceptedOfferAmount = so.Offers
                        .Where(o => o.IsActive && o.Status == OfferStatuses.Accepted)
                        .OrderByDescending(o => o.RespondedAt ?? o.UpdatedAt ?? o.CreatedAt)
                        .ThenByDescending(o => o.OfferId)
                        .Select(o => (decimal?)o.OfferAmount)
                        .FirstOrDefault()
                })
                .ToListAsync(cancellationToken);

            var stageGroups = opportunityRows
                .GroupBy(x => x.Stage, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    Stage = g.First().Stage,
                    Count = g.Count(),
                    WonAmount = g.Sum(x =>
                        string.Equals(x.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase)
                            ? (x.ClosedAmount ?? x.AcceptedOfferAmount ?? 0m)
                            : 0m)
                })
                .ToList();

            var wonRow = stageGroups.FirstOrDefault(x =>
                string.Equals(x.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase));
            var lostRow = stageGroups.FirstOrDefault(x =>
                string.Equals(x.Stage, SalesOpportunityStages.Lost, StringComparison.OrdinalIgnoreCase));

            var opportunitiesSummary = new DashboardSalesOpportunitiesSummary
            {
                TotalActive = opportunityRows.Count,
                ByStage = OrderCategoryCounts(
                    stageGroups.Select(x => (x.Stage, x.Count)),
                    SalesOpportunityStages.All),
                WonCount = wonRow?.Count ?? 0,
                LostCount = lostRow?.Count ?? 0,
                WonTotalValue = wonRow?.WonAmount ?? 0m
            };

            // 4. Upcoming viewing appointments (uncapped total count + top 5 preview list)
            var upcomingQuery = DashboardFilterRules.ApplyUpcomingAppointmentFilters(
                db.ViewingAppointments.AsNoTracking(),
                criteria,
                utcNow);

            var upcomingAppointmentsTotalCount = await upcomingQuery.CountAsync(cancellationToken);

            var upcomingProjections = await upcomingQuery
                .OrderBy(va => va.ScheduledStartAt)
                .ThenBy(va => va.ViewingAppointmentId)
                .Take(MaxUpcomingAppointments)
                .Select(va => new UpcomingAppointmentProjection
                {
                    ViewingAppointmentId = va.ViewingAppointmentId,
                    ScheduledStartAt = va.ScheduledStartAt,
                    ScheduledEndAt = va.ScheduledEndAt,
                    Status = va.Status,
                    PropertyId = va.PropertyId,
                    PropertyCode = va.Property.PropertyCode,
                    PropertyName = va.Property.PropertyName,
                    LeadId = va.LeadId,
                    LeadCode = va.Lead.LeadCode,
                    LeadFirstName = va.Lead.FirstName,
                    LeadMiddleName = va.Lead.MiddleName,
                    LeadLastName = va.Lead.LastName,
                    AssignedAgentUserId = va.AssignedAgentUserId
                })
                .ToListAsync(cancellationToken);

            var upcomingAppointments = upcomingProjections
                .Select(va => new DashboardUpcomingAppointmentItem
                {
                    ViewingAppointmentId = va.ViewingAppointmentId,
                    ScheduledStartAt = SpecifyUtc(va.ScheduledStartAt),
                    ScheduledEndAt = SpecifyUtc(va.ScheduledEndAt),
                    Status = va.Status,
                    PropertyId = va.PropertyId,
                    PropertyCode = va.PropertyCode,
                    PropertyName = va.PropertyName,
                    LeadId = va.LeadId,
                    LeadCode = va.LeadCode,
                    LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(va.LeadFirstName, va.LeadMiddleName, va.LeadLastName),
                    AssignedAgentUserId = va.AssignedAgentUserId
                })
                .ToList();

            // 5. Follow-up activities summary (responds to Lead Agent assignment and DueDate range)
            var followUpQuery = DashboardFilterRules.ApplyFollowUpFilters(
                db.FollowUpActivities.AsNoTracking(),
                criteria);

            var followUpAgg = await followUpQuery
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    PendingCount = g.Count(fa => fa.Status == FollowUpStatuses.Pending),
                    OverduePendingCount = g.Count(fa => fa.Status == FollowUpStatuses.Pending && fa.DueDate < utcNow),
                    DueTodayCount = g.Count(fa =>
                        fa.Status == FollowUpStatuses.Pending &&
                        fa.DueDate >= utcTodayStart &&
                        fa.DueDate < utcTomorrowStart)
                })
                .FirstOrDefaultAsync(cancellationToken);

            var followUpSummary = new DashboardFollowUpSummary
            {
                PendingCount = followUpAgg?.PendingCount ?? 0,
                OverduePendingCount = followUpAgg?.OverduePendingCount ?? 0,
                DueTodayCount = followUpAgg?.DueTodayCount ?? 0
            };

            // 6. Recent customer interactions (responds to Lead Agent assignment and InteractionDate range)
            var interactionsQuery = DashboardFilterRules.ApplyInteractionFilters(
                db.CustomerInteractions.AsNoTracking(),
                criteria);

            var interactionProjections = await interactionsQuery
                .OrderByDescending(ci => ci.InteractionDate)
                .ThenByDescending(ci => ci.CustomerInteractionId)
                .Take(MaxRecentInteractions)
                .Select(ci => new RecentInteractionProjection
                {
                    CustomerInteractionId = ci.CustomerInteractionId,
                    LeadId = ci.LeadId,
                    LeadCode = ci.Lead.LeadCode,
                    LeadFirstName = ci.Lead.FirstName,
                    LeadMiddleName = ci.Lead.MiddleName,
                    LeadLastName = ci.Lead.LastName,
                    InteractionDate = ci.InteractionDate,
                    InteractionType = ci.InteractionType,
                    Subject = ci.Subject,
                    Outcome = ci.Outcome
                })
                .ToListAsync(cancellationToken);

            var recentInteractions = interactionProjections
                .Select(ci => new DashboardRecentInteractionItem
                {
                    CustomerInteractionId = ci.CustomerInteractionId,
                    LeadId = ci.LeadId,
                    LeadCode = ci.LeadCode,
                    LeadFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(ci.LeadFirstName, ci.LeadMiddleName, ci.LeadLastName),
                    InteractionDate = SpecifyUtc(ci.InteractionDate),
                    InteractionType = ci.InteractionType,
                    Subject = ci.Subject,
                    Outcome = ci.Outcome
                })
                .ToList();

            var response = new DashboardSummaryResponse
            {
                GeneratedAtUtc = SpecifyUtc(utcNow),
                Properties = propertiesSummary,
                Leads = leadsSummary,
                SalesOpportunities = opportunitiesSummary,
                UpcomingAppointments = upcomingAppointments,
                UpcomingAppointmentsTotalCount = upcomingAppointmentsTotalCount,
                FollowUpSummary = followUpSummary,
                RecentInteractions = recentInteractions,
                AvailablePropertyTypes = availablePropertyTypes,
                AppliedFilters = new DashboardAppliedFiltersResponse
                {
                    DateFrom = criteria.DateFrom,
                    DateTo = criteria.DateTo,
                    AssignedAgentUserId = criteria.EffectiveAgentUserId,
                    PropertyType = criteria.PropertyType,
                    Scope = isAgent ? "Agent" : "Company",
                }
            };

            return Results.Ok(response);
        });

        return app;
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

    private static IReadOnlyList<DashboardCategoryCount> OrderCategoryCounts(
        IEnumerable<(string Key, int Count)> rows,
        IReadOnlyList<string> canonicalOrder)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < canonicalOrder.Count; i++)
        {
            rank[canonicalOrder[i]] = i;
        }

        return rows
            .OrderBy(r => rank.TryGetValue(r.Key, out var index) ? index : int.MaxValue)
            .ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .Select(r => new DashboardCategoryCount
            {
                Key = r.Key,
                Count = r.Count
            })
            .ToList();
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
}

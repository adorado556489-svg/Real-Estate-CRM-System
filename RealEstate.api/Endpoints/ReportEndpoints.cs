using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

/// <summary>
/// Read-only Reports &amp; Business Intelligence API backed by live TenantCRM and MasterCRM records.
/// Admin receives company-wide metrics (with optional Agent filtering);
/// Agent receives metrics strictly scoped to their authorized records.
/// </summary>
public static class ReportEndpoints
{
    public sealed class ReportCategoryMetricResponse
    {
        public required string Key { get; init; }
        public required int Count { get; init; }
        public decimal? TotalValue { get; init; }
    }

    public sealed class LeadSourceConversionResponse
    {
        public required string Source { get; init; }
        public required int LeadsCount { get; init; }
        public required int ConvertedCount { get; init; }
        public required decimal ConversionRatePercent { get; init; }
    }

    public sealed class MonthlyLeadTrendResponse
    {
        public required string MonthKey { get; init; }
        public required string Label { get; init; }
        public required int NewLeadsCount { get; init; }
        public required int ConvertedCount { get; init; }
    }

    public sealed class MonthlyWonSalesResponse
    {
        public required string MonthKey { get; init; }
        public required string Label { get; init; }
        public required DateOnly MonthStart { get; init; }
        public required bool IsMonthToDate { get; init; }
        public required int WonCount { get; init; }
        public required decimal WonValue { get; init; }
    }

    public sealed class PropertyInventoryReportResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public required int TotalActiveProperties { get; init; }
        public int? ArchivedPropertiesCount { get; init; }
        public int? PendingReviewCount { get; init; }
        public required int PublishedCount { get; init; }
        public required decimal TotalInventoryValue { get; init; }
        public required decimal PublishedInventoryValue { get; init; }
        public required decimal AveragePropertyPrice { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByListingStatus { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByPropertyType { get; init; }
    }

    public sealed class CustomerRetentionReportResponse
    {
        public required string MetricLabel { get; init; }
        public required string FormulaDescription { get; init; }
        public required DateOnly PeriodStart { get; init; }
        public required DateOnly PeriodEnd { get; init; }
        public required bool IsDefaultPeriod { get; init; }
        public required int CustomersAtPeriodStart { get; init; }
        public required int NewCustomersInPeriod { get; init; }
        public required int RetainedCustomersCount { get; init; }
        public required decimal RetentionRatePercent { get; init; }
        public required bool HasSufficientBaseline { get; init; }
        public required int CustomersWithCompletedBusinessCount { get; init; }
        public required int RepeatCustomersCount { get; init; }
        public required decimal RepeatCustomerRatePercent { get; init; }
    }

    public sealed class LeadsCustomersReportResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public required int TotalActiveLeads { get; init; }
        public required int ConvertedLeadsCount { get; init; }
        public required int UnconvertedLeadsCount { get; init; }
        public required decimal ConversionRatePercent { get; init; }
        public required int BuyerLeadsCount { get; init; }
        public required int SellerLeadsCount { get; init; }
        public required int TotalCustomersCount { get; init; }
        public required int ActiveCustomersCount { get; init; }
        public required int InactiveCustomersCount { get; init; }
        public required int BuyerCustomersCount { get; init; }
        public required int SellerCustomersCount { get; init; }
        public required decimal AverageDaysToConvert { get; init; }
        public required CustomerRetentionReportResponse CustomerRetention { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByLeadStatus { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByLeadType { get; init; }
        public required IReadOnlyList<LeadSourceConversionResponse> ByLeadSource { get; init; }
        public required IReadOnlyList<MonthlyLeadTrendResponse> MonthlyTrend { get; init; }
    }

    public sealed class SalesPerformanceReportResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public required int TotalActiveOpportunities { get; init; }
        public required int OpenOpportunitiesCount { get; init; }
        public required int WonOpportunitiesCount { get; init; }
        public required int LostOpportunitiesCount { get; init; }
        public required int CancelledOpportunitiesCount { get; init; }
        public required decimal WinRatePercent { get; init; }
        public required decimal TotalOpenPipelineValue { get; init; }
        public required decimal TotalWonValue { get; init; }
        public required decimal AverageWonDealValue { get; init; }
        public required int AcceptedOffersCount { get; init; }
        public required decimal AverageAcceptedOfferAmount { get; init; }
        public required decimal TotalCompletedPaymentsCollected { get; init; }
        public required decimal CollectionRatePercent { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByStage { get; init; }
        public required IReadOnlyList<MonthlyWonSalesResponse> MonthlyWonSales { get; init; }
    }

    public sealed class AgentPerformanceRowResponse
    {
        public required string AgentUserId { get; init; }
        public required string AgentFullName { get; init; }
        public required string AgentEmail { get; init; }
        public required bool IsActive { get; init; }
        public required int ActiveLeadsCount { get; init; }
        public required int ConvertedCustomersCount { get; init; }
        public required decimal LeadConversionRatePercent { get; init; }
        public required int OpenOpportunitiesCount { get; init; }
        public required int WonOpportunitiesCount { get; init; }
        public required int LostOpportunitiesCount { get; init; }
        public required decimal WinRatePercent { get; init; }
        public required decimal TotalWonValue { get; init; }
        public required decimal TotalCompletedPaymentsCollected { get; init; }
        public required int CompletedFollowUpsCount { get; init; }
        public required int OverdueFollowUpsCount { get; init; }
        public required int CompletedViewingsCount { get; init; }
    }

    public sealed class AgentPerformanceReportResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public required int AgentCount { get; init; }
        public required decimal TotalWonValue { get; init; }
        public required decimal TotalPaymentsCollected { get; init; }
        public required int TotalConvertedCustomers { get; init; }
        public required IReadOnlyList<AgentPerformanceRowResponse> Agents { get; init; }
    }

    public sealed class ActivityReportResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public required int TotalFollowUps { get; init; }
        public required int PendingFollowUpsCount { get; init; }
        public required int CompletedFollowUpsCount { get; init; }
        public required int CancelledFollowUpsCount { get; init; }
        public required int OverdueFollowUpsCount { get; init; }
        public required decimal FollowUpCompletionRatePercent { get; init; }
        public required int TotalViewingAppointments { get; init; }
        public required int ScheduledViewingsCount { get; init; }
        public required int ConfirmedViewingsCount { get; init; }
        public required int CompletedViewingsCount { get; init; }
        public required int CancelledViewingsCount { get; init; }
        public required int NoShowViewingsCount { get; init; }
        public required decimal ViewingCompletionRatePercent { get; init; }
        public required decimal ViewingNoShowRatePercent { get; init; }
        public required int TotalInteractionsCount { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByFollowUpStatus { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByAppointmentStatus { get; init; }
        public required IReadOnlyList<ReportCategoryMetricResponse> ByInteractionType { get; init; }
    }

    public sealed class ReportsOverviewResponse
    {
        public required DateTime GeneratedAtUtc { get; init; }
        public required string Scope { get; init; }
        public DateOnly? DateFrom { get; init; }
        public DateOnly? DateTo { get; init; }
        public string? AssignedAgentUserId { get; init; }
        public required PropertyInventoryReportResponse PropertyInventory { get; init; }
        public required LeadsCustomersReportResponse LeadsAndCustomers { get; init; }
        public required SalesPerformanceReportResponse SalesPerformance { get; init; }
        public required AgentPerformanceReportResponse AgentPerformance { get; init; }
        public required ActivityReportResponse ActivitySummary { get; init; }
    }

    private sealed record CompanyAgentUser(
        string Id,
        string FullName,
        string Email,
        bool IsActive);

    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup(
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Unified Business Intelligence Overview
        reports.MapGet("/overview", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken,
            DateOnly? retentionDateFrom = null,
            DateOnly? retentionDateTo = null) =>
        {
            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken,
                errors => ReportRules.ValidateRetentionDateRange(
                    retentionDateFrom,
                    retentionDateTo,
                    ReportRules.GetReportingToday(DateTime.UtcNow),
                    errors));
            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var nowUtc = DateTime.UtcNow;

            var propertyReport = await BuildPropertyInventoryAsync(
                db, currentUser, ReportRules.TrimOrNull(assignedAgentUserId), prereq.UtcStart, prereq.UtcEnd,
                matchedListingStatus: null, trimmedType: null, nowUtc, cancellationToken);

            var leadsReport = await BuildLeadsCustomersAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedLeadType: null, matchedLeadStatus: null, trimmedSource: null, nowUtc, cancellationToken,
                retentionDateFrom, retentionDateTo);

            var salesReport = await BuildSalesPerformanceAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedStage: null, nowUtc, cancellationToken);

            var agentReport = await BuildAgentPerformanceAsync(
                db, masterDb, companyId, currentUser, prereq.EffectiveAgentUserId,
                dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd, nowUtc, cancellationToken);

            var activityReport = await BuildActivityReportAsync(
                db, currentUser, prereq.EffectiveAgentUserId, prereq.UtcStart, prereq.UtcEnd,
                matchedFollowUpStatus: null, matchedAppointmentStatus: null, nowUtc, cancellationToken);

            return Results.Ok(new ReportsOverviewResponse
            {
                GeneratedAtUtc = SpecifyUtc(nowUtc),
                Scope = GetScopeLabel(currentUser),
                DateFrom = dateFrom,
                DateTo = dateTo,
                AssignedAgentUserId = prereq.EffectiveAgentUserId,
                PropertyInventory = propertyReport,
                LeadsAndCustomers = leadsReport,
                SalesPerformance = salesReport,
                AgentPerformance = agentReport,
                ActivitySummary = activityReport
            });
        });

        // 2. Property Inventory & Listing Status Report
        reports.MapGet("/properties", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? listingStatus,
            string? propertyType,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var trimmedType = ReportRules.TrimOrNull(propertyType);
            string? matchedListingStatus = null;

            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken,
                errors =>
                {
                    matchedListingStatus = ReportRules.ValidateOptionalEnumFilter(
                        listingStatus, PropertyListingStatuses.All, "listingStatus", errors);

                    if (trimmedType is not null && trimmedType.Length > ReportRules.MaxFilterLength)
                    {
                        errors["propertyType"] = $"propertyType cannot exceed {ReportRules.MaxFilterLength} characters.";
                    }
                },
                () => ReportRules.EvaluateAgentPropertyStatusFilter(currentUser, matchedListingStatus));

            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var report = await BuildPropertyInventoryAsync(
                db, currentUser, ReportRules.TrimOrNull(assignedAgentUserId), prereq.UtcStart, prereq.UtcEnd,
                matchedListingStatus, trimmedType, DateTime.UtcNow, cancellationToken);

            return Results.Ok(report);
        });

        // 3. Lead & Customer Conversion Performance Report
        reports.MapGet("/leads-customers", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? leadType,
            string? leadStatus,
            string? source,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken,
            DateOnly? retentionDateFrom = null,
            DateOnly? retentionDateTo = null) =>
        {
            var trimmedSource = ReportRules.TrimOrNull(source);
            string? matchedLeadType = null;
            string? matchedLeadStatus = null;

            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken,
                errors =>
                {
                    matchedLeadType = ReportRules.ValidateOptionalEnumFilter(
                        leadType, LeadTypes.All, "leadType", errors);
                    matchedLeadStatus = ReportRules.ValidateOptionalEnumFilter(
                        leadStatus, LeadStatuses.All, "leadStatus", errors);

                    if (trimmedSource is not null && trimmedSource.Length > ReportRules.MaxFilterLength)
                    {
                        errors["source"] = $"source cannot exceed {ReportRules.MaxFilterLength} characters.";
                    }

                    ReportRules.ValidateRetentionDateRange(
                        retentionDateFrom,
                        retentionDateTo,
                        ReportRules.GetReportingToday(DateTime.UtcNow),
                        errors);
                });

            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var report = await BuildLeadsCustomersAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedLeadType, matchedLeadStatus, trimmedSource, DateTime.UtcNow, cancellationToken,
                retentionDateFrom, retentionDateTo);

            return Results.Ok(report);
        });

        // 4. Sales Opportunities & Revenue / Payment Collection Report
        reports.MapGet("/sales", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? stage,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            string? matchedStage = null;

            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken,
                errors =>
                {
                    matchedStage = ReportRules.ValidateOptionalEnumFilter(
                        stage, SalesOpportunityStages.All, "stage", errors);
                });

            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var report = await BuildSalesPerformanceAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedStage, DateTime.UtcNow, cancellationToken);

            return Results.Ok(report);
        });

        // 5. Agent Performance Report
        reports.MapGet("/agent-performance", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken);

            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var report = await BuildAgentPerformanceAsync(
                db, masterDb, companyId, currentUser, prereq.EffectiveAgentUserId,
                dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd, DateTime.UtcNow, cancellationToken);

            return Results.Ok(report);
        });

        // 6. Follow-Up & Viewing Appointment Activity Report
        reports.MapGet("/activity", async (
            int companyId,
            int companyDatabaseId,
            DateOnly? dateFrom,
            DateOnly? dateTo,
            string? followUpStatus,
            string? appointmentStatus,
            string? assignedAgentUserId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            string? matchedFollowUpStatus = null;
            string? matchedAppointmentStatus = null;

            var prereq = await ValidateCommonRequestAsync(
                companyId, companyDatabaseId, dateFrom, dateTo, assignedAgentUserId,
                currentUser, tenantDbContextFactory, cancellationToken,
                errors =>
                {
                    matchedFollowUpStatus = ReportRules.ValidateOptionalEnumFilter(
                        followUpStatus, FollowUpStatuses.All, "followUpStatus", errors);
                    matchedAppointmentStatus = ReportRules.ValidateOptionalEnumFilter(
                        appointmentStatus, ViewingAppointmentStatuses.All, "appointmentStatus", errors);
                });

            if (prereq.Error is not null)
            {
                return prereq.Error;
            }

            await using var db = prereq.TenantDb!;
            var report = await BuildActivityReportAsync(
                db, currentUser, prereq.EffectiveAgentUserId, prereq.UtcStart, prereq.UtcEnd,
                matchedFollowUpStatus, matchedAppointmentStatus, DateTime.UtcNow, cancellationToken);

            return Results.Ok(report);
        });

        return app;
    }

    private sealed record RequestPrereq(
        TenantCRMdbContext? TenantDb,
        DateTime? UtcStart,
        DateTime? UtcEnd,
        string? EffectiveAgentUserId,
        IResult? Error);

    private static async Task<RequestPrereq> ValidateCommonRequestAsync(
        int companyId,
        int companyDatabaseId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? assignedAgentUserId,
        IAuthenticatedUserAccessor currentUser,
        ITenantDbContextFactory tenantDbContextFactory,
        CancellationToken cancellationToken,
        Action<Dictionary<string, string>>? extraValidation = null,
        Func<ReportRules.ReportDecision>? extraAuthDecision = null)
    {
        var memberDecision = ReportRules.AuthorizeCompanyMember(currentUser, companyId);
        if (!memberDecision.IsAllowed)
        {
            return new RequestPrereq(null, null, null, null, ReportRules.ToHttpResult(memberDecision));
        }

        if (companyId <= 0 || companyDatabaseId <= 0)
        {
            return new RequestPrereq(null, null, null, null, Results.BadRequest(new
            {
                message = "companyId and companyDatabaseId must be positive integers."
            }));
        }

        var agentFilterDecision = ReportRules.EvaluateAgentFilter(currentUser, companyId, assignedAgentUserId);
        if (!agentFilterDecision.IsAllowed)
        {
            return new RequestPrereq(null, null, null, null, ReportRules.ToHttpResult(agentFilterDecision));
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var (utcStart, utcEnd) = ReportRules.ValidateDateRange(dateFrom, dateTo, errors);

        var trimmedAgentFilter = ReportRules.TrimOrNull(assignedAgentUserId);
        if (trimmedAgentFilter is not null && trimmedAgentFilter.Length > 450)
        {
            errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
        }

        extraValidation?.Invoke(errors);

        if (errors.Count > 0)
        {
            return new RequestPrereq(null, null, null, null, Results.BadRequest(new
            {
                message = "Validation failed.",
                errors
            }));
        }

        if (extraAuthDecision is not null)
        {
            var extraDecision = extraAuthDecision();
            if (!extraDecision.IsAllowed)
            {
                return new RequestPrereq(null, null, null, null, ReportRules.ToHttpResult(extraDecision));
            }
        }

        var (tenantDb, tenantError) = await CreateTenantDbAsync(
            tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
        if (tenantError is not null)
        {
            return new RequestPrereq(null, null, null, null, tenantError);
        }

        var effectiveAgent = currentUser.IsAgent
            ? currentUser.UserId!
            : trimmedAgentFilter;

        return new RequestPrereq(tenantDb, utcStart, utcEnd, effectiveAgent, null);
    }

    private static async Task<PropertyInventoryReportResponse> BuildPropertyInventoryAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        string? effectiveAgentUserId,
        DateTime? utcStart,
        DateTime? utcEnd,
        string? matchedListingStatus,
        string? trimmedType,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var query = db.Properties
            .AsNoTracking()
            .Where(p => p.IsActive);

        if (currentUser.IsAgent)
        {
            query = query.Where(p =>
                p.ListingStatus == PropertyListingStatuses.Approved ||
                p.ListingStatus == PropertyListingStatuses.Published);
        }

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            query = query.Where(p => p.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            query = query.Where(p => p.CreatedAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            query = query.Where(p => p.CreatedAt < utcEnd.Value);
        }

        if (matchedListingStatus is not null)
        {
            query = query.Where(p => p.ListingStatus == matchedListingStatus);
        }

        if (trimmedType is not null)
        {
            var typePattern = $"%{UserEndpoints.EscapeLikePattern(trimmedType)}%";
            query = query.Where(p => EF.Functions.Like(p.PropertyType, typePattern, "\\"));
        }

        var groupedRows = await query
            .GroupBy(p => new { p.ListingStatus, p.PropertyType })
            .Select(g => new
            {
                g.Key.ListingStatus,
                g.Key.PropertyType,
                Count = g.Count(),
                TotalValue = g.Sum(p => p.Price)
            })
            .ToListAsync(cancellationToken);

        var totalCount = groupedRows.Sum(r => r.Count);
        var totalValue = groupedRows.Sum(r => r.TotalValue);
        var publishedRows = groupedRows
            .Where(r => string.Equals(r.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var byStatus = ReportRules.OrderCategoryItems(
            groupedRows
                .GroupBy(r => r.ListingStatus, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ReportCategoryMetricResponse
                {
                    Key = g.First().ListingStatus,
                    Count = g.Sum(x => x.Count),
                    TotalValue = g.Sum(x => x.TotalValue)
                }),
            x => x.Key,
            PropertyListingStatuses.All);

        var byType = groupedRows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.PropertyType) ? "Unspecified" : r.PropertyType.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ReportCategoryMetricResponse
            {
                Key = g.Key,
                Count = g.Sum(x => x.Count),
                TotalValue = g.Sum(x => x.TotalValue)
            })
            .OrderByDescending(x => x.Count)
            .ThenByDescending(x => x.TotalValue ?? 0m)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int? archivedCount = null;
        int? pendingReviewCount = null;
        if (currentUser.IsAdmin)
        {
            var archivedQuery = db.Properties
                .AsNoTracking()
                .Where(p => !p.IsActive);

            if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
            {
                archivedQuery = archivedQuery.Where(p => p.AssignedAgentUserId == effectiveAgentUserId);
            }

            if (utcStart.HasValue)
            {
                archivedQuery = archivedQuery.Where(p => p.CreatedAt >= utcStart.Value);
            }

            if (utcEnd.HasValue)
            {
                archivedQuery = archivedQuery.Where(p => p.CreatedAt < utcEnd.Value);
            }

            if (matchedListingStatus is not null)
            {
                archivedQuery = archivedQuery.Where(p => p.ListingStatus == matchedListingStatus);
            }

            if (trimmedType is not null)
            {
                var typePattern = $"%{UserEndpoints.EscapeLikePattern(trimmedType)}%";
                archivedQuery = archivedQuery.Where(p => EF.Functions.Like(p.PropertyType, typePattern, "\\"));
            }

            archivedCount = await archivedQuery.CountAsync(cancellationToken);
            pendingReviewCount = byStatus
                .FirstOrDefault(x => string.Equals(x.Key, PropertyListingStatuses.PendingReview, StringComparison.OrdinalIgnoreCase))
                ?.Count ?? 0;
        }

        return new PropertyInventoryReportResponse
        {
            GeneratedAtUtc = SpecifyUtc(nowUtc),
            Scope = GetScopeLabel(currentUser),
            TotalActiveProperties = totalCount,
            ArchivedPropertiesCount = archivedCount,
            PendingReviewCount = pendingReviewCount,
            PublishedCount = publishedRows.Sum(r => r.Count),
            TotalInventoryValue = totalValue,
            PublishedInventoryValue = publishedRows.Sum(r => r.TotalValue),
            AveragePropertyPrice = ReportRules.CalculateAverage(totalValue, totalCount),
            ByListingStatus = byStatus,
            ByPropertyType = byType
        };
    }

    private static async Task<LeadsCustomersReportResponse> BuildLeadsCustomersAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        string? effectiveAgentUserId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        DateTime? utcStart,
        DateTime? utcEnd,
        string? matchedLeadType,
        string? matchedLeadStatus,
        string? trimmedSource,
        DateTime nowUtc,
        CancellationToken cancellationToken,
        DateOnly? retentionDateFrom = null,
        DateOnly? retentionDateTo = null)
    {
        var leadQuery = db.Leads
            .AsNoTracking()
            .Where(l => l.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            leadQuery = leadQuery.Where(l => l.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            leadQuery = leadQuery.Where(l => l.CreatedAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            leadQuery = leadQuery.Where(l => l.CreatedAt < utcEnd.Value);
        }

        if (matchedLeadType is not null)
        {
            leadQuery = leadQuery.Where(l => l.LeadType == matchedLeadType);
        }

        if (matchedLeadStatus is not null)
        {
            leadQuery = leadQuery.Where(l => l.Status == matchedLeadStatus);
        }

        if (trimmedSource is not null)
        {
            var sourcePattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSource)}%";
            leadQuery = leadQuery.Where(l => l.Source != null && EF.Functions.Like(l.Source, sourcePattern, "\\"));
        }

        var leads = await leadQuery
            .Select(l => new
            {
                l.LeadId,
                l.Status,
                l.LeadType,
                l.Source,
                l.CreatedAt,
                HasCustomer = l.Customer != null,
                ConvertedAt = l.Customer != null ? (DateTime?)l.Customer.ConvertedAt : null
            })
            .ToListAsync(cancellationToken);

        var customerQuery = db.Customers
            .AsNoTracking()
            .Where(c => c.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            customerQuery = customerQuery.Where(c => c.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            customerQuery = customerQuery.Where(c => c.ConvertedAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            customerQuery = customerQuery.Where(c => c.ConvertedAt < utcEnd.Value);
        }

        if (matchedLeadType is not null)
        {
            customerQuery = customerQuery.Where(c => c.CustomerType == matchedLeadType);
        }

        if (matchedLeadStatus is not null)
        {
            customerQuery = customerQuery.Where(c => c.Lead.Status == matchedLeadStatus);
        }

        if (trimmedSource is not null)
        {
            var sourcePattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSource)}%";
            customerQuery = customerQuery.Where(c => c.Lead.Source != null && EF.Functions.Like(c.Lead.Source, sourcePattern, "\\"));
        }

        var customers = await customerQuery
            .Select(c => new
            {
                c.CustomerId,
                c.Status,
                c.CustomerType,
                c.ConvertedAt
            })
            .ToListAsync(cancellationToken);

        var totalLeads = leads.Count;
        var convertedLeads = leads.Where(l => l.HasCustomer).ToList();
        var convertedCount = convertedLeads.Count;
        var unconvertedCount = totalLeads - convertedCount;

        var conversionDurations = convertedLeads
            .Where(l => l.ConvertedAt.HasValue)
            .Select(l => Math.Max(0d, (l.ConvertedAt!.Value - l.CreatedAt).TotalDays))
            .ToList();

        var avgDaysToConvert = conversionDurations.Count > 0
            ? decimal.Round((decimal)conversionDurations.Average(), 2, MidpointRounding.AwayFromZero)
            : 0m;

        var byLeadStatus = ReportRules.OrderCategoryItems(
            leads.GroupBy(l => l.Status, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ReportCategoryMetricResponse
                {
                    Key = g.First().Status,
                    Count = g.Count()
                }),
            x => x.Key,
            LeadStatuses.All);

        var byLeadType = ReportRules.OrderCategoryItems(
            leads.GroupBy(l => l.LeadType, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ReportCategoryMetricResponse
                {
                    Key = g.First().LeadType,
                    Count = g.Count()
                }),
            x => x.Key,
            LeadTypes.All);

        var byLeadSource = leads
            .GroupBy(l => string.IsNullOrWhiteSpace(l.Source) ? "Unspecified" : l.Source.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var srcCount = g.Count();
                var srcConverted = g.Count(x => x.HasCustomer);
                return new LeadSourceConversionResponse
                {
                    Source = g.Key,
                    LeadsCount = srcCount,
                    ConvertedCount = srcConverted,
                    ConversionRatePercent = ReportRules.CalculateRatePercent(srcConverted, srcCount)
                };
            })
            .OrderByDescending(x => x.LeadsCount)
            .ThenByDescending(x => x.ConversionRatePercent)
            .ThenBy(x => x.Source, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var buckets = ReportRules.BuildMonthlyTrendBuckets(
            dateFrom, dateTo, DateOnly.FromDateTime(nowUtc));

        var leadsByMonth = leads
            .GroupBy(l => (l.CreatedAt.Year, l.CreatedAt.Month))
            .ToDictionary(g => g.Key, g => g.Count());

        var conversionsByMonth = customers
            .GroupBy(c => (c.ConvertedAt.Year, c.ConvertedAt.Month))
            .ToDictionary(g => g.Key, g => g.Count());

        var monthlyTrend = buckets
            .Select(b =>
            {
                var key = (b.Year, b.Month);
                return new MonthlyLeadTrendResponse
                {
                    MonthKey = b.MonthKey,
                    Label = b.Label,
                    NewLeadsCount = leadsByMonth.GetValueOrDefault(key),
                    ConvertedCount = conversionsByMonth.GetValueOrDefault(key)
                };
            })
            .ToList();

        var customerRetention = await BuildCustomerRetentionAsync(
            db,
            effectiveAgentUserId,
            retentionDateFrom ?? dateFrom,
            retentionDateTo ?? dateTo,
            matchedLeadType,
            matchedLeadStatus,
            trimmedSource,
            nowUtc,
            cancellationToken);

        return new LeadsCustomersReportResponse
        {
            GeneratedAtUtc = SpecifyUtc(nowUtc),
            Scope = GetScopeLabel(currentUser),
            TotalActiveLeads = totalLeads,
            ConvertedLeadsCount = convertedCount,
            UnconvertedLeadsCount = unconvertedCount,
            ConversionRatePercent = ReportRules.CalculateRatePercent(convertedCount, totalLeads),
            BuyerLeadsCount = leads.Count(l => string.Equals(l.LeadType, LeadTypes.Buyer, StringComparison.OrdinalIgnoreCase)),
            SellerLeadsCount = leads.Count(l => string.Equals(l.LeadType, LeadTypes.Seller, StringComparison.OrdinalIgnoreCase)),
            TotalCustomersCount = customers.Count,
            ActiveCustomersCount = customers.Count(c => string.Equals(c.Status, CustomerStatuses.Active, StringComparison.OrdinalIgnoreCase)),
            InactiveCustomersCount = customers.Count(c => string.Equals(c.Status, CustomerStatuses.Inactive, StringComparison.OrdinalIgnoreCase)),
            BuyerCustomersCount = customers.Count(c => string.Equals(c.CustomerType, CustomerTypes.Buyer, StringComparison.OrdinalIgnoreCase)),
            SellerCustomersCount = customers.Count(c => string.Equals(c.CustomerType, CustomerTypes.Seller, StringComparison.OrdinalIgnoreCase)),
            AverageDaysToConvert = avgDaysToConvert,
            CustomerRetention = customerRetention,
            ByLeadStatus = byLeadStatus,
            ByLeadType = byLeadType,
            ByLeadSource = byLeadSource,
            MonthlyTrend = monthlyTrend
        };
    }

    private static async Task<CustomerRetentionReportResponse> BuildCustomerRetentionAsync(
        TenantCRMdbContext db,
        string? effectiveAgentUserId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? matchedLeadType,
        string? matchedLeadStatus,
        string? trimmedSource,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var period = ReportRules.ResolveRetentionPeriod(
            dateFrom,
            dateTo,
            ReportRules.GetReportingToday(nowUtc));

        var baseCustomerQuery = db.Customers
            .AsNoTracking()
            .Where(c => c.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            baseCustomerQuery = baseCustomerQuery.Where(c => c.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (matchedLeadType is not null)
        {
            baseCustomerQuery = baseCustomerQuery.Where(c => c.CustomerType == matchedLeadType);
        }

        if (matchedLeadStatus is not null)
        {
            baseCustomerQuery = baseCustomerQuery.Where(c => c.Lead.Status == matchedLeadStatus);
        }

        if (trimmedSource is not null)
        {
            var sourcePattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSource)}%";
            baseCustomerQuery = baseCustomerQuery.Where(c =>
                c.Lead.Source != null && EF.Functions.Like(c.Lead.Source, sourcePattern, "\\"));
        }

        var customersAtPeriodStart = await baseCustomerQuery
            .CountAsync(c => c.ConvertedAt < period.PeriodStartUtc, cancellationToken);

        var newCustomersInPeriod = await baseCustomerQuery
            .CountAsync(
                c => c.ConvertedAt >= period.PeriodStartUtc &&
                     c.ConvertedAt < period.PeriodEndUtcExclusive,
                cancellationToken);

        var retainedCustomersCount = 0;
        if (customersAtPeriodStart > 0)
        {
            retainedCustomersCount = await baseCustomerQuery
                .Where(c => c.ConvertedAt < period.PeriodStartUtc)
                .Where(c =>
                    db.SalesOpportunities.Any(so =>
                        so.LeadId == c.LeadId &&
                        so.IsActive &&
                        so.Stage == SalesOpportunityStages.Won &&
                        so.ClosedAt.HasValue &&
                        so.ClosedAt.Value >= period.PeriodStartUtc &&
                        so.ClosedAt.Value < period.PeriodEndUtcExclusive) ||
                    db.CustomerPayments.Any(p =>
                        p.CustomerId == c.CustomerId &&
                        p.Status == CustomerPaymentStatuses.Completed &&
                        p.PaymentDate >= period.PeriodStart &&
                        p.PaymentDate <= period.PeriodEnd &&
                        p.SalesOpportunity.IsActive &&
                        p.SalesOpportunity.Stage == SalesOpportunityStages.Won &&
                        p.Offer.IsActive &&
                        p.Offer.Status == OfferStatuses.Accepted) ||
                    db.PropertySubmissions.Any(ps =>
                        ps.LeadId == c.LeadId &&
                        c.CustomerType == CustomerTypes.Seller &&
                        ps.Status == PropertySubmissionStatuses.Accepted &&
                        ps.SubmittedAt >= period.PeriodStartUtc &&
                        ps.SubmittedAt < period.PeriodEndUtcExclusive))
                .CountAsync(cancellationToken);
        }

        var customersWithCompletedBusinessCount = await baseCustomerQuery
            .Where(c => c.ConvertedAt < period.PeriodEndUtcExclusive)
            .Where(c =>
                db.SalesOpportunities.Any(so =>
                    so.LeadId == c.LeadId &&
                    so.IsActive &&
                    so.Stage == SalesOpportunityStages.Won &&
                    so.ClosedAt.HasValue &&
                    so.ClosedAt.Value < period.PeriodEndUtcExclusive) ||
                db.PropertySubmissions.Any(ps =>
                    ps.LeadId == c.LeadId &&
                    c.CustomerType == CustomerTypes.Seller &&
                    ps.Status == PropertySubmissionStatuses.Accepted &&
                    ps.SubmittedAt < period.PeriodEndUtcExclusive))
            .CountAsync(cancellationToken);

        var repeatCustomersCount = 0;
        if (customersWithCompletedBusinessCount > 0)
        {
            repeatCustomersCount = await baseCustomerQuery
                .Where(c => c.ConvertedAt < period.PeriodEndUtcExclusive)
                .Where(c =>
                    (db.SalesOpportunities.Count(so =>
                        so.LeadId == c.LeadId &&
                        so.IsActive &&
                        so.Stage == SalesOpportunityStages.Won &&
                        so.ClosedAt.HasValue &&
                        so.ClosedAt.Value < period.PeriodEndUtcExclusive) +
                     db.PropertySubmissions.Count(ps =>
                        ps.LeadId == c.LeadId &&
                        c.CustomerType == CustomerTypes.Seller &&
                        ps.Status == PropertySubmissionStatuses.Accepted &&
                        ps.SubmittedAt < period.PeriodEndUtcExclusive)) >= 2)
                .CountAsync(cancellationToken);
        }

        var summary = ReportRules.ComputeCustomerRetention(
            period,
            customersAtPeriodStart,
            newCustomersInPeriod,
            retainedCustomersCount,
            customersWithCompletedBusinessCount,
            repeatCustomersCount);

        return new CustomerRetentionReportResponse
        {
            MetricLabel = summary.MetricLabel,
            FormulaDescription = summary.FormulaDescription,
            PeriodStart = summary.PeriodStart,
            PeriodEnd = summary.PeriodEnd,
            IsDefaultPeriod = summary.IsDefaultPeriod,
            CustomersAtPeriodStart = summary.CustomersAtPeriodStart,
            NewCustomersInPeriod = summary.NewCustomersInPeriod,
            RetainedCustomersCount = summary.RetainedCustomersCount,
            RetentionRatePercent = summary.RetentionRatePercent,
            HasSufficientBaseline = summary.HasSufficientBaseline,
            CustomersWithCompletedBusinessCount = summary.CustomersWithCompletedBusinessCount,
            RepeatCustomersCount = summary.RepeatCustomersCount,
            RepeatCustomerRatePercent = summary.RepeatCustomerRatePercent
        };
    }

    private static async Task<SalesPerformanceReportResponse> BuildSalesPerformanceAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        string? effectiveAgentUserId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        DateTime? utcStart,
        DateTime? utcEnd,
        string? matchedStage,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var oppQuery = db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            oppQuery = oppQuery.Where(so => so.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (matchedStage is not null)
        {
            oppQuery = oppQuery.Where(so => so.Stage == matchedStage);
        }

        if (utcStart.HasValue)
        {
            oppQuery = oppQuery.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            oppQuery = oppQuery.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) < utcEnd.Value);
        }

        var opportunities = await oppQuery
            .Select(so => new
            {
                so.SalesOpportunityId,
                so.Stage,
                so.EstimatedValue,
                so.ClosedAmount,
                so.ClosedAt,
                so.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var openStages = new HashSet<string>(SalesOpportunityStages.Open, StringComparer.OrdinalIgnoreCase);

        var openOpps = opportunities.Where(o => openStages.Contains(o.Stage)).ToList();
        var wonOpps = opportunities.Where(o => string.Equals(o.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase)).ToList();
        var lostOpps = opportunities.Where(o => string.Equals(o.Stage, SalesOpportunityStages.Lost, StringComparison.OrdinalIgnoreCase)).ToList();
        var cancelledOpps = opportunities.Where(o => string.Equals(o.Stage, SalesOpportunityStages.Cancelled, StringComparison.OrdinalIgnoreCase)).ToList();

        var totalOpenPipelineValue = openOpps.Sum(o => o.EstimatedValue ?? 0m);
        var totalWonValue = wonOpps.Sum(o => o.ClosedAmount ?? o.EstimatedValue ?? 0m);

        var offerQuery = db.Offers
            .AsNoTracking()
            .Where(o => o.IsActive &&
                        o.Status == OfferStatuses.Accepted &&
                        o.SalesOpportunity.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            offerQuery = offerQuery.Where(o => o.SalesOpportunity.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (matchedStage is not null)
        {
            offerQuery = offerQuery.Where(o => o.SalesOpportunity.Stage == matchedStage);
        }

        if (utcStart.HasValue)
        {
            offerQuery = offerQuery.Where(o => (o.RespondedAt ?? o.CreatedAt) >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            offerQuery = offerQuery.Where(o => (o.RespondedAt ?? o.CreatedAt) < utcEnd.Value);
        }

        var acceptedOfferAmounts = await offerQuery
            .Select(o => o.OfferAmount)
            .ToListAsync(cancellationToken);

        var acceptedOffersCount = acceptedOfferAmounts.Count;
        var acceptedOfferTotal = acceptedOfferAmounts.Sum();

        var paymentQuery = db.CustomerPayments
            .AsNoTracking()
            .Where(p => p.Status == CustomerPaymentStatuses.Completed &&
                        p.SalesOpportunity.IsActive &&
                        p.Customer.Lead.AssignedAgentUserId != null);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            paymentQuery = paymentQuery.Where(p =>
                p.Customer.Lead.AssignedAgentUserId == effectiveAgentUserId ||
                p.SalesOpportunity.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (matchedStage is not null)
        {
            paymentQuery = paymentQuery.Where(p => p.SalesOpportunity.Stage == matchedStage);
        }

        if (dateFrom.HasValue)
        {
            paymentQuery = paymentQuery.Where(p => p.PaymentDate >= dateFrom.Value);
        }

        if (dateTo.HasValue)
        {
            paymentQuery = paymentQuery.Where(p => p.PaymentDate <= dateTo.Value);
        }

        var totalPaymentsCollected = await paymentQuery
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;

        var byStage = ReportRules.OrderCategoryItems(
            opportunities
                .GroupBy(o => o.Stage, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var stageKey = g.First().Stage;
                    var isWonStage = string.Equals(stageKey, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase);
                    return new ReportCategoryMetricResponse
                    {
                        Key = stageKey,
                        Count = g.Count(),
                        TotalValue = g.Sum(x => isWonStage
                            ? (x.ClosedAmount ?? x.EstimatedValue ?? 0m)
                            : (x.EstimatedValue ?? x.ClosedAmount ?? 0m))
                    };
                }),
            x => x.Key,
            SalesOpportunityStages.All);

        var buckets = ReportRules.BuildMonthlyTrendBuckets(
            dateFrom, dateTo, DateOnly.FromDateTime(nowUtc));

        var wonByMonth = wonOpps
            .Select(o => new
            {
                EffectiveDate = o.ClosedAt ?? o.CreatedAt,
                Value = o.ClosedAmount ?? o.EstimatedValue ?? 0m
            })
            .GroupBy(x => (x.EffectiveDate.Year, x.EffectiveDate.Month))
            .ToDictionary(
                g => g.Key,
                g => (Count: g.Count(), Value: g.Sum(x => x.Value)));

        var monthlyWonSales = buckets
            .Select(b =>
            {
                var found = wonByMonth.TryGetValue((b.Year, b.Month), out var agg);
                return new MonthlyWonSalesResponse
                {
                    MonthKey = b.MonthKey,
                    Label = b.Label,
                    MonthStart = b.MonthStart,
                    IsMonthToDate = b.IsMonthToDate,
                    WonCount = found ? agg.Count : 0,
                    WonValue = found ? agg.Value : 0m
                };
            })
            .ToList();

        return new SalesPerformanceReportResponse
        {
            GeneratedAtUtc = SpecifyUtc(nowUtc),
            Scope = GetScopeLabel(currentUser),
            TotalActiveOpportunities = opportunities.Count,
            OpenOpportunitiesCount = openOpps.Count,
            WonOpportunitiesCount = wonOpps.Count,
            LostOpportunitiesCount = lostOpps.Count,
            CancelledOpportunitiesCount = cancelledOpps.Count,
            WinRatePercent = ReportRules.CalculateRatePercent(wonOpps.Count, wonOpps.Count + lostOpps.Count),
            TotalOpenPipelineValue = totalOpenPipelineValue,
            TotalWonValue = totalWonValue,
            AverageWonDealValue = ReportRules.CalculateAverage(totalWonValue, wonOpps.Count),
            AcceptedOffersCount = acceptedOffersCount,
            AverageAcceptedOfferAmount = ReportRules.CalculateAverage(acceptedOfferTotal, acceptedOffersCount),
            TotalCompletedPaymentsCollected = totalPaymentsCollected,
            CollectionRatePercent = ReportRules.CalculateRatioPercent(totalPaymentsCollected, totalWonValue),
            ByStage = byStage,
            MonthlyWonSales = monthlyWonSales
        };
    }

    private static async Task<AgentPerformanceReportResponse> BuildAgentPerformanceAsync(
        TenantCRMdbContext db,
        MasterCRMdbContext masterDb,
        int companyId,
        IAuthenticatedUserAccessor currentUser,
        string? effectiveAgentUserId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        DateTime? utcStart,
        DateTime? utcEnd,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var normalizedAgentRole = AppRoles.Agent.ToUpperInvariant();
        var agentsQuery =
            from u in masterDb.Users.AsNoTracking()
            where u.CompanyId == companyId
            where masterDb.UserRoles.Any(ur =>
                ur.UserId == u.Id &&
                masterDb.Roles.Any(r =>
                    r.Id == ur.RoleId &&
                    (r.NormalizedName == normalizedAgentRole || r.Name == AppRoles.Agent)))
            select new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email,
                u.IsActive
            };

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            agentsQuery = agentsQuery.Where(u => u.Id == effectiveAgentUserId);
        }

        var agentUsers = (await agentsQuery.ToListAsync(cancellationToken))
            .Select(u =>
            {
                var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(u.FirstName, u.MiddleName, u.LastName);
                if (string.IsNullOrEmpty(fullName))
                {
                    fullName = u.Email ?? u.Id;
                }

                return new CompanyAgentUser(u.Id, fullName, u.Email ?? string.Empty, u.IsActive);
            })
            .ToList();

        // If an Admin specifically requested metrics for an Admin/non-Agent user belonging to the same company,
        // still resolve them cleanly from MasterCRM scoped strictly to CompanyId.
        if (agentUsers.Count == 0 && !string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            var specificUser = await masterDb.Users
                .AsNoTracking()
                .Where(u => u.CompanyId == companyId && u.Id == effectiveAgentUserId)
                .Select(u => new
                {
                    u.Id,
                    u.FirstName,
                    u.MiddleName,
                    u.LastName,
                    u.Email,
                    u.IsActive
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (specificUser is not null)
            {
                var fullName = RealEstate.domain.PersonNameFormatter.FormatFullName(specificUser.FirstName, specificUser.MiddleName, specificUser.LastName);
                if (string.IsNullOrEmpty(fullName))
                {
                    fullName = specificUser.Email ?? specificUser.Id;
                }

                agentUsers.Add(new CompanyAgentUser(specificUser.Id, fullName, specificUser.Email ?? string.Empty, specificUser.IsActive));
            }
        }

        var leadQuery = db.Leads
            .AsNoTracking()
            .Where(l => l.IsActive && l.AssignedAgentUserId != null);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            leadQuery = leadQuery.Where(l => l.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            leadQuery = leadQuery.Where(l => l.CreatedAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            leadQuery = leadQuery.Where(l => l.CreatedAt < utcEnd.Value);
        }

        var leadCountsByAgent = await leadQuery
            .GroupBy(l => l.AssignedAgentUserId!)
            .Select(g => new
            {
                AgentId = g.Key,
                ActiveLeads = g.Count(),
                ConvertedLeads = g.Count(l => l.Customer != null)
            })
            .ToDictionaryAsync(x => x.AgentId, StringComparer.Ordinal, cancellationToken);

        var customerQuery = db.Customers
            .AsNoTracking()
            .Where(c => c.Lead.IsActive && c.Lead.AssignedAgentUserId != null);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            customerQuery = customerQuery.Where(c => c.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            customerQuery = customerQuery.Where(c => c.ConvertedAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            customerQuery = customerQuery.Where(c => c.ConvertedAt < utcEnd.Value);
        }

        var customerCountsByAgent = await customerQuery
            .GroupBy(c => c.Lead.AssignedAgentUserId!)
            .Select(g => new
            {
                AgentId = g.Key,
                ConvertedCustomers = g.Count()
            })
            .ToDictionaryAsync(x => x.AgentId, x => x.ConvertedCustomers, StringComparer.Ordinal, cancellationToken);

        var oppQuery = db.SalesOpportunities
            .AsNoTracking()
            .Where(so => so.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            oppQuery = oppQuery.Where(so => so.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            oppQuery = oppQuery.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            oppQuery = oppQuery.Where(so =>
                (so.Stage == SalesOpportunityStages.Won && so.ClosedAt != null ? so.ClosedAt.Value : so.CreatedAt) < utcEnd.Value);
        }

        var oppRows = await oppQuery
            .Select(so => new
            {
                so.AssignedAgentUserId,
                so.Stage,
                EffectiveWonValue = so.ClosedAmount ?? so.EstimatedValue ?? 0m
            })
            .ToListAsync(cancellationToken);

        var openStages = new HashSet<string>(SalesOpportunityStages.Open, StringComparer.OrdinalIgnoreCase);
        var oppsByAgent = oppRows
            .GroupBy(o => o.AssignedAgentUserId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    OpenCount = g.Count(x => openStages.Contains(x.Stage)),
                    WonCount = g.Count(x => string.Equals(x.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase)),
                    LostCount = g.Count(x => string.Equals(x.Stage, SalesOpportunityStages.Lost, StringComparison.OrdinalIgnoreCase)),
                    WonValue = g.Where(x => string.Equals(x.Stage, SalesOpportunityStages.Won, StringComparison.OrdinalIgnoreCase))
                        .Sum(x => x.EffectiveWonValue)
                },
                StringComparer.Ordinal);

        var paymentQuery = db.CustomerPayments
            .AsNoTracking()
            .Where(p => p.Status == CustomerPaymentStatuses.Completed &&
                        p.SalesOpportunity.IsActive &&
                        p.Customer.Lead.AssignedAgentUserId != null);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            paymentQuery = paymentQuery.Where(p => p.Customer.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (dateFrom.HasValue)
        {
            paymentQuery = paymentQuery.Where(p => p.PaymentDate >= dateFrom.Value);
        }

        if (dateTo.HasValue)
        {
            paymentQuery = paymentQuery.Where(p => p.PaymentDate <= dateTo.Value);
        }

        var paymentsByAgent = await paymentQuery
            .GroupBy(p => p.Customer.Lead.AssignedAgentUserId!)
            .Select(g => new
            {
                AgentId = g.Key,
                TotalCollected = g.Sum(p => p.Amount)
            })
            .ToDictionaryAsync(x => x.AgentId, x => x.TotalCollected, StringComparer.Ordinal, cancellationToken);

        var followUpQuery = db.FollowUpActivities
            .AsNoTracking()
            .Where(fa => fa.Lead.IsActive && fa.Lead.AssignedAgentUserId != null);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            followUpQuery = followUpQuery.Where(fa => fa.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            followUpQuery = followUpQuery.Where(fa => fa.DueDate >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            followUpQuery = followUpQuery.Where(fa => fa.DueDate < utcEnd.Value);
        }

        var followUpsByAgent = await followUpQuery
            .GroupBy(fa => fa.Lead.AssignedAgentUserId!)
            .Select(g => new
            {
                AgentId = g.Key,
                Completed = g.Count(fa => fa.Status == FollowUpStatuses.Completed),
                Overdue = g.Count(fa => fa.Status == FollowUpStatuses.Pending && fa.DueDate < nowUtc)
            })
            .ToDictionaryAsync(x => x.AgentId, StringComparer.Ordinal, cancellationToken);

        var viewingQuery = db.ViewingAppointments
            .AsNoTracking()
            .Where(va => va.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            viewingQuery = viewingQuery.Where(va => va.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            viewingQuery = viewingQuery.Where(va => va.ScheduledStartAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            viewingQuery = viewingQuery.Where(va => va.ScheduledStartAt < utcEnd.Value);
        }

        var completedViewingsByAgent = await viewingQuery
            .Where(va => va.Status == ViewingAppointmentStatuses.Completed)
            .GroupBy(va => va.AssignedAgentUserId)
            .Select(g => new
            {
                AgentId = g.Key,
                Completed = g.Count()
            })
            .ToDictionaryAsync(x => x.AgentId, x => x.Completed, StringComparer.Ordinal, cancellationToken);

        var rows = agentUsers
            .Select(agent =>
            {
                leadCountsByAgent.TryGetValue(agent.Id, out var leadAgg);
                customerCountsByAgent.TryGetValue(agent.Id, out var custCount);
                oppsByAgent.TryGetValue(agent.Id, out var oppAgg);
                paymentsByAgent.TryGetValue(agent.Id, out var collected);
                followUpsByAgent.TryGetValue(agent.Id, out var fuAgg);
                completedViewingsByAgent.TryGetValue(agent.Id, out var viewingsCompleted);

                var activeLeads = leadAgg?.ActiveLeads ?? 0;
                var convertedInLeadSet = leadAgg?.ConvertedLeads ?? 0;
                var openCount = oppAgg?.OpenCount ?? 0;
                var wonCount = oppAgg?.WonCount ?? 0;
                var lostCount = oppAgg?.LostCount ?? 0;

                return new AgentPerformanceRowResponse
                {
                    AgentUserId = agent.Id,
                    AgentFullName = agent.FullName,
                    AgentEmail = agent.Email,
                    IsActive = agent.IsActive,
                    ActiveLeadsCount = activeLeads,
                    ConvertedCustomersCount = custCount,
                    LeadConversionRatePercent = ReportRules.CalculateRatePercent(convertedInLeadSet, activeLeads),
                    OpenOpportunitiesCount = openCount,
                    WonOpportunitiesCount = wonCount,
                    LostOpportunitiesCount = lostCount,
                    WinRatePercent = ReportRules.CalculateRatePercent(wonCount, wonCount + lostCount),
                    TotalWonValue = oppAgg?.WonValue ?? 0m,
                    TotalCompletedPaymentsCollected = collected,
                    CompletedFollowUpsCount = fuAgg?.Completed ?? 0,
                    OverdueFollowUpsCount = fuAgg?.Overdue ?? 0,
                    CompletedViewingsCount = viewingsCompleted
                };
            })
            .OrderByDescending(r => r.TotalWonValue)
            .ThenByDescending(r => r.WonOpportunitiesCount)
            .ThenByDescending(r => r.TotalCompletedPaymentsCollected)
            .ThenByDescending(r => r.ConvertedCustomersCount)
            .ThenBy(r => r.AgentFullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AgentPerformanceReportResponse
        {
            GeneratedAtUtc = SpecifyUtc(nowUtc),
            Scope = GetScopeLabel(currentUser),
            AgentCount = rows.Count,
            TotalWonValue = rows.Sum(r => r.TotalWonValue),
            TotalPaymentsCollected = rows.Sum(r => r.TotalCompletedPaymentsCollected),
            TotalConvertedCustomers = rows.Sum(r => r.ConvertedCustomersCount),
            Agents = rows
        };
    }

    private static async Task<ActivityReportResponse> BuildActivityReportAsync(
        TenantCRMdbContext db,
        IAuthenticatedUserAccessor currentUser,
        string? effectiveAgentUserId,
        DateTime? utcStart,
        DateTime? utcEnd,
        string? matchedFollowUpStatus,
        string? matchedAppointmentStatus,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var followUpQuery = db.FollowUpActivities
            .AsNoTracking()
            .Where(fa => fa.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            followUpQuery = followUpQuery.Where(fa => fa.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            followUpQuery = followUpQuery.Where(fa => fa.DueDate >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            followUpQuery = followUpQuery.Where(fa => fa.DueDate < utcEnd.Value);
        }

        if (matchedFollowUpStatus is not null)
        {
            followUpQuery = followUpQuery.Where(fa => fa.Status == matchedFollowUpStatus);
        }

        var followUpRows = await followUpQuery
            .GroupBy(fa => fa.Status)
            .Select(g => new
            {
                Status = g.Key,
                Count = g.Count(),
                OverduePending = g.Count(fa => fa.Status == FollowUpStatuses.Pending && fa.DueDate < nowUtc)
            })
            .ToListAsync(cancellationToken);

        var totalFollowUps = followUpRows.Sum(r => r.Count);
        var pendingFollowUps = followUpRows.FirstOrDefault(r => string.Equals(r.Status, FollowUpStatuses.Pending, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var completedFollowUps = followUpRows.FirstOrDefault(r => string.Equals(r.Status, FollowUpStatuses.Completed, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var cancelledFollowUps = followUpRows.FirstOrDefault(r => string.Equals(r.Status, FollowUpStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var overdueFollowUps = followUpRows.Sum(r => r.OverduePending);

        var viewingQuery = db.ViewingAppointments
            .AsNoTracking()
            .Where(va => va.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            viewingQuery = viewingQuery.Where(va => va.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            viewingQuery = viewingQuery.Where(va => va.ScheduledStartAt >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            viewingQuery = viewingQuery.Where(va => va.ScheduledStartAt < utcEnd.Value);
        }

        if (matchedAppointmentStatus is not null)
        {
            viewingQuery = viewingQuery.Where(va => va.Status == matchedAppointmentStatus);
        }

        var viewingRows = await viewingQuery
            .GroupBy(va => va.Status)
            .Select(g => new
            {
                Status = g.Key,
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        var totalViewings = viewingRows.Sum(r => r.Count);
        var scheduledViewings = viewingRows.FirstOrDefault(r => string.Equals(r.Status, ViewingAppointmentStatuses.Scheduled, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var confirmedViewings = viewingRows.FirstOrDefault(r => string.Equals(r.Status, ViewingAppointmentStatuses.Confirmed, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var completedViewings = viewingRows.FirstOrDefault(r => string.Equals(r.Status, ViewingAppointmentStatuses.Completed, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var cancelledViewings = viewingRows.FirstOrDefault(r => string.Equals(r.Status, ViewingAppointmentStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;
        var noShowViewings = viewingRows.FirstOrDefault(r => string.Equals(r.Status, ViewingAppointmentStatuses.NoShow, StringComparison.OrdinalIgnoreCase))?.Count ?? 0;

        var interactionQuery = db.CustomerInteractions
            .AsNoTracking()
            .Where(ci => ci.Lead.IsActive);

        if (!string.IsNullOrWhiteSpace(effectiveAgentUserId))
        {
            interactionQuery = interactionQuery.Where(ci => ci.Lead.AssignedAgentUserId == effectiveAgentUserId);
        }

        if (utcStart.HasValue)
        {
            interactionQuery = interactionQuery.Where(ci => ci.InteractionDate >= utcStart.Value);
        }

        if (utcEnd.HasValue)
        {
            interactionQuery = interactionQuery.Where(ci => ci.InteractionDate < utcEnd.Value);
        }

        var interactionRows = await interactionQuery
            .GroupBy(ci => ci.InteractionType)
            .Select(g => new
            {
                Type = g.Key,
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        return new ActivityReportResponse
        {
            GeneratedAtUtc = SpecifyUtc(nowUtc),
            Scope = GetScopeLabel(currentUser),
            TotalFollowUps = totalFollowUps,
            PendingFollowUpsCount = pendingFollowUps,
            CompletedFollowUpsCount = completedFollowUps,
            CancelledFollowUpsCount = cancelledFollowUps,
            OverdueFollowUpsCount = overdueFollowUps,
            FollowUpCompletionRatePercent = ReportRules.CalculateRatePercent(completedFollowUps, totalFollowUps),
            TotalViewingAppointments = totalViewings,
            ScheduledViewingsCount = scheduledViewings,
            ConfirmedViewingsCount = confirmedViewings,
            CompletedViewingsCount = completedViewings,
            CancelledViewingsCount = cancelledViewings,
            NoShowViewingsCount = noShowViewings,
            ViewingCompletionRatePercent = ReportRules.CalculateRatePercent(completedViewings, totalViewings),
            ViewingNoShowRatePercent = ReportRules.CalculateRatePercent(noShowViewings, totalViewings),
            TotalInteractionsCount = interactionRows.Sum(r => r.Count),
            ByFollowUpStatus = ReportRules.OrderCategoryItems(
                followUpRows.Select(r => new ReportCategoryMetricResponse { Key = r.Status, Count = r.Count }),
                x => x.Key,
                FollowUpStatuses.All),
            ByAppointmentStatus = ReportRules.OrderCategoryItems(
                viewingRows.Select(r => new ReportCategoryMetricResponse { Key = r.Status, Count = r.Count }),
                x => x.Key,
                ViewingAppointmentStatuses.All),
            ByInteractionType = ReportRules.OrderCategoryItems(
                interactionRows.Select(r => new ReportCategoryMetricResponse { Key = r.Type, Count = r.Count }),
                x => x.Key,
                InteractionTypes.All)
        };
    }

    private static string GetScopeLabel(IAuthenticatedUserAccessor currentUser) =>
        currentUser.IsAdmin ? "Company" : "Agent";

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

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

using RealEstate.api.Auth;
using RealEstate.api.Contracts;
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
            ReportQueryService reportQueryService,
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

            var propertyReport = await reportQueryService.BuildPropertyInventoryAsync(
                db, currentUser, ReportRules.TrimOrNull(assignedAgentUserId), prereq.UtcStart, prereq.UtcEnd,
                matchedListingStatus: null, trimmedType: null, nowUtc, cancellationToken);

            var leadsReport = await reportQueryService.BuildLeadsCustomersAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedLeadType: null, matchedLeadStatus: null, trimmedSource: null, nowUtc, cancellationToken,
                retentionDateFrom, retentionDateTo);

            var salesReport = await reportQueryService.BuildSalesPerformanceAsync(
                db, currentUser, prereq.EffectiveAgentUserId, dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd,
                matchedStage: null, nowUtc, cancellationToken);

            var agentReport = await reportQueryService.BuildAgentPerformanceAsync(
                db, masterDb, companyId, currentUser, prereq.EffectiveAgentUserId,
                dateFrom, dateTo, prereq.UtcStart, prereq.UtcEnd, nowUtc, cancellationToken);

            var activityReport = await reportQueryService.BuildActivityReportAsync(
                db, currentUser, prereq.EffectiveAgentUserId, prereq.UtcStart, prereq.UtcEnd,
                matchedFollowUpStatus: null, matchedAppointmentStatus: null, nowUtc, cancellationToken);

            return Results.Ok(new ReportsOverviewResponse
            {
                GeneratedAtUtc = ReportQueryService.SpecifyUtc(nowUtc),
                Scope = ReportQueryService.GetScopeLabel(currentUser),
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
            ReportQueryService reportQueryService,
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
            var report = await reportQueryService.BuildPropertyInventoryAsync(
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
            ReportQueryService reportQueryService,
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
            var report = await reportQueryService.BuildLeadsCustomersAsync(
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
            ReportQueryService reportQueryService,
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
            var report = await reportQueryService.BuildSalesPerformanceAsync(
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
            ReportQueryService reportQueryService,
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
            var report = await reportQueryService.BuildAgentPerformanceAsync(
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
            ReportQueryService reportQueryService,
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
            var report = await reportQueryService.BuildActivityReportAsync(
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

        var (tenantDb, tenantError) = await TenantEndpointHelper.CreateTenantDbAsync(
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
}

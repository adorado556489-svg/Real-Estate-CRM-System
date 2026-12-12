using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class ReportTests
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 99;
    private const string AdminUserId = "admin-01";
    private const string Agent1UserId = "agent-01";
    private const string Agent2UserId = "agent-02";

    private sealed class StubUserAccessor : IAuthenticatedUserAccessor
    {
        public bool IsAuthenticated { get; init; } = true;
        public string? UserId { get; init; }
        public int? CompanyId { get; init; } = ReportTests.CompanyId;
        public string? Email { get; init; } = "user@test.local";
        public string? Role { get; init; }
        public bool IsAdmin => string.Equals(Role, AppRoles.Admin, StringComparison.Ordinal);
        public bool IsAgent => string.Equals(Role, AppRoles.Agent, StringComparison.Ordinal);
    }

    private static StubUserAccessor AdminUser(int companyId = CompanyId) => new()
    {
        UserId = AdminUserId,
        CompanyId = companyId,
        Role = AppRoles.Admin
    };

    private static StubUserAccessor AgentUser(string userId = Agent1UserId, int companyId = CompanyId) => new()
    {
        UserId = userId,
        CompanyId = companyId,
        Role = AppRoles.Agent
    };

    [Fact]
    public void AuthorizeCompanyMember_EnforcesAuthenticationRoleAndCompanyMatch()
    {
        var unauthDecision = ReportRules.AuthorizeCompanyMember(
            new StubUserAccessor { IsAuthenticated = false }, CompanyId);
        Assert.False(unauthDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauthDecision.StatusCode);

        var crossCompanyDecision = ReportRules.AuthorizeCompanyMember(
            AdminUser(OtherCompanyId), CompanyId);
        Assert.False(crossCompanyDecision.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, crossCompanyDecision.StatusCode);

        var okAdmin = ReportRules.AuthorizeCompanyMember(AdminUser(), CompanyId);
        var okAgent = ReportRules.AuthorizeCompanyMember(AgentUser(), CompanyId);
        Assert.True(okAdmin.IsAllowed);
        Assert.True(okAgent.IsAllowed);
    }

    [Fact]
    public void EvaluateAgentFilter_BlocksAgentFilteringAnotherAgent_AllowsSelfAndAdminAny()
    {
        var blocked = ReportRules.EvaluateAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent2UserId);
        Assert.False(blocked.IsAllowed);
        Assert.Equal(StatusCodes.Status403Forbidden, blocked.StatusCode);

        var selfAllowed = ReportRules.EvaluateAgentFilter(AgentUser(Agent1UserId), CompanyId, Agent1UserId);
        Assert.True(selfAllowed.IsAllowed);

        var adminAllowed = ReportRules.EvaluateAgentFilter(AdminUser(), CompanyId, Agent2UserId);
        Assert.True(adminAllowed.IsAllowed);
    }

    [Theory]
    [InlineData(PropertyListingStatuses.Draft, false)]
    [InlineData(PropertyListingStatuses.PendingReview, false)]
    [InlineData(PropertyListingStatuses.Rejected, false)]
    [InlineData(PropertyListingStatuses.Unpublished, false)]
    [InlineData(PropertyListingStatuses.Approved, true)]
    [InlineData(PropertyListingStatuses.Published, true)]
    public void EvaluateAgentPropertyStatusFilter_RestrictsAgentsToApprovedOrPublished(
        string status,
        bool expectedAllowed)
    {
        var decision = ReportRules.EvaluateAgentPropertyStatusFilter(AgentUser(), status);
        Assert.Equal(expectedAllowed, decision.IsAllowed);
        if (!expectedAllowed)
        {
            Assert.Equal(StatusCodes.Status403Forbidden, decision.StatusCode);
        }

        var adminDecision = ReportRules.EvaluateAgentPropertyStatusFilter(AdminUser(), status);
        Assert.True(adminDecision.IsAllowed);
    }

    [Fact]
    public void ValidateDateRange_ComputesInclusiveHalfOpenUtcBounds_AndRejectsInvertedRange()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var from = new DateOnly(2026, 10, 1);
        var to = new DateOnly(2026, 11, 27);

        var (start, end) = ReportRules.ValidateDateRange(from, to, errors);
        Assert.Empty(errors);
        Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc), end);

        var badErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        var (badStart, badEnd) = ReportRules.ValidateDateRange(to, from, badErrors);
        Assert.Null(badStart);
        Assert.Null(badEnd);
        Assert.True(badErrors.ContainsKey("dateTo"));
    }

    [Fact]
    public void ValidateOptionalEnumFilter_NormalizesCaseAndRejectsUnknownValues()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var valid = ReportRules.ValidateOptionalEnumFilter(" published ", PropertyListingStatuses.All, "listingStatus", errors);
        Assert.Empty(errors);
        Assert.Equal(PropertyListingStatuses.Published, valid);

        var invalid = ReportRules.ValidateOptionalEnumFilter("UnknownStage", SalesOpportunityStages.All, "stage", errors);
        Assert.Null(invalid);
        Assert.True(errors.ContainsKey("stage"));
    }

    [Fact]
    public void ArithmeticHelpers_HandleZeroDenominatorsAndRoundingAccurately()
    {
        Assert.Equal(0m, ReportRules.CalculateRatePercent(5, 0));
        Assert.Equal(33.33m, ReportRules.CalculateRatePercent(1, 3));
        Assert.Equal(66.67m, ReportRules.CalculateRatePercent(2, 3));

        Assert.Equal(0m, ReportRules.CalculateRatioPercent(100m, 0m));
        Assert.Equal(45.50m, ReportRules.CalculateRatioPercent(455_000m, 1_000_000m));

        Assert.Equal(0m, ReportRules.CalculateAverage(500_000m, 0));
        Assert.Equal(333_333.33m, ReportRules.CalculateAverage(1_000_000m, 3));
    }

    [Fact]
    public void BuildMonthlyTrendBuckets_ReturnsContiguousBucketsWithMtdFlag()
    {
        var today = new DateOnly(2026, 11, 27);

        var defaultBuckets = ReportRules.BuildMonthlyTrendBuckets(null, null, today);
        Assert.Equal(6, defaultBuckets.Count);
        Assert.Equal("2026-06", defaultBuckets[0].MonthKey);
        Assert.Equal("2026-11", defaultBuckets[^1].MonthKey);
        Assert.True(defaultBuckets[^1].IsMonthToDate);
        Assert.False(defaultBuckets[0].IsMonthToDate);

        var customBuckets = ReportRules.BuildMonthlyTrendBuckets(
            new DateOnly(2026, 8, 15),
            new DateOnly(2026, 10, 5),
            today);
        Assert.Equal(["2026-08", "2026-09", "2026-10"], customBuckets.Select(b => b.MonthKey).ToArray());
        Assert.All(customBuckets, b => Assert.False(b.IsMonthToDate));

        var clampedBuckets = ReportRules.BuildMonthlyTrendBuckets(
            new DateOnly(2020, 1, 1),
            today,
            today);
        Assert.Equal(ReportRules.MaxTrendMonths, clampedBuckets.Count);
        Assert.Equal("2026-11", clampedBuckets[^1].MonthKey);
    }

    [Fact]
    public void OrderCategoryItems_RespectsCanonicalDomainOrder()
    {
        var unordered = new[]
        {
            ("Won", 2),
            ("Draft", 5),
            ("Prospecting", 3),
            ("Negotiation", 1)
        };

        var ordered = ReportRules.OrderCategoryItems(
            unordered,
            x => x.Item1,
            SalesOpportunityStages.All);

        Assert.Equal(["Prospecting", "Negotiation", "Won", "Draft"], ordered.Select(x => x.Item1).ToArray());
    }

    [Fact]
    public async Task MapReportEndpoints_RegistersAllSixTenantScopedReportRoutesWithCompanyMemberAuth()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<IAuthenticatedUserAccessor>(AdminUser());
        builder.Services.AddScoped<MasterCRMdbContext>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ITenantDbContextFactory>(_ => throw new NotSupportedException("Metadata inspection only."));
        builder.Services.AddScoped<ReportQueryService>();
        var app = builder.Build();
        try
        {
            app.MapReportEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToList();

            string[] expectedRoutes =
            [
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/overview",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/properties",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/leads-customers",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/sales",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/agent-performance",
                "/companies/{companyId:int}/databases/{companyDatabaseId:int}/reports/activity",
            ];

            foreach (var expectedRoute in expectedRoutes)
            {
                var endpoint = endpoints.SingleOrDefault(e =>
                    string.Equals(e.RoutePattern.RawText, expectedRoute, StringComparison.Ordinal));
                Assert.NotNull(endpoint);

                var httpMethodMetadata = endpoint!.Metadata.GetMetadata<HttpMethodMetadata>();
                Assert.NotNull(httpMethodMetadata);
                Assert.Contains("GET", httpMethodMetadata!.HttpMethods);

                var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(authorizeData, a => string.Equals(a.Policy, AuthPolicies.CompanyMember, StringComparison.Ordinal));
            }
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void ResolveRetentionPeriod_HandlesExplicitPartialAndDefaultWindowsAndRejectsInvertedRange()
    {
        var today = new DateOnly(2026, 12, 3);

        var defaultWindow = ReportRules.ResolveRetentionPeriod(null, null, today);
        Assert.True(defaultWindow.IsDefaultPeriod);
        Assert.Equal(today.AddDays(-(ReportRules.DefaultRetentionPeriodDays - 1)), defaultWindow.PeriodStart);
        Assert.Equal(today, defaultWindow.PeriodEnd);
        Assert.Equal(ReportRules.ConvertReportingDateStartToUtc(defaultWindow.PeriodStart), defaultWindow.PeriodStartUtc);
        Assert.Equal(ReportRules.ConvertReportingDateStartToUtc(today.AddDays(1)), defaultWindow.PeriodEndUtcExclusive);

        var explicitWindow = ReportRules.ResolveRetentionPeriod(new DateOnly(2026, 4, 1), new DateOnly(2026, 6, 30), today);
        Assert.False(explicitWindow.IsDefaultPeriod);
        Assert.Equal(new DateOnly(2026, 4, 1), explicitWindow.PeriodStart);
        Assert.Equal(new DateOnly(2026, 6, 30), explicitWindow.PeriodEnd);
        Assert.Equal(new DateTime(2026, 3, 31, 16, 0, 0, DateTimeKind.Utc), explicitWindow.PeriodStartUtc);
        Assert.Equal(new DateTime(2026, 6, 30, 16, 0, 0, DateTimeKind.Utc), explicitWindow.PeriodEndUtcExclusive);

        var fromOnlyWindow = ReportRules.ResolveRetentionPeriod(new DateOnly(2026, 10, 15), null, today);
        Assert.False(fromOnlyWindow.IsDefaultPeriod);
        Assert.Equal(new DateOnly(2026, 10, 15), fromOnlyWindow.PeriodStart);
        Assert.Equal(today, fromOnlyWindow.PeriodEnd);

        var toOnlyWindow = ReportRules.ResolveRetentionPeriod(null, new DateOnly(2026, 6, 30), today);
        Assert.True(toOnlyWindow.IsDefaultPeriod);
        Assert.Equal(new DateOnly(2026, 6, 30).AddDays(-(ReportRules.DefaultRetentionPeriodDays - 1)), toOnlyWindow.PeriodStart);
        Assert.Equal(new DateOnly(2026, 6, 30), toOnlyWindow.PeriodEnd);

        Assert.Throws<ArgumentException>(() =>
            ReportRules.ResolveRetentionPeriod(new DateOnly(2026, 6, 30), new DateOnly(2026, 4, 1), today));
    }

    [Fact]
    public void ComputeCustomerRetention_HandlesCohortRatesZeroDenominatorsAndClamping()
    {
        var period = ReportRules.ResolveRetentionPeriod(
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 6, 30),
            new DateOnly(2026, 12, 3));

        var normal = ReportRules.ComputeCustomerRetention(
            period,
            customersAtPeriodStart: 4,
            newCustomersInPeriod: 2,
            retainedCustomersCount: 3,
            customersWithCompletedBusinessCount: 5,
            repeatCustomersCount: 2);

        Assert.Equal(ReportRules.CustomerRetentionMetricLabel, normal.MetricLabel);
        Assert.Equal(4, normal.CustomersAtPeriodStart);
        Assert.Equal(2, normal.NewCustomersInPeriod);
        Assert.Equal(3, normal.RetainedCustomersCount);
        Assert.Equal(75.00m, normal.RetentionRatePercent);
        Assert.True(normal.HasSufficientBaseline);
        Assert.Equal(5, normal.CustomersWithCompletedBusinessCount);
        Assert.Equal(2, normal.RepeatCustomersCount);
        Assert.Equal(40.00m, normal.RepeatCustomerRatePercent);

        var zeroCohort = ReportRules.ComputeCustomerRetention(
            period,
            customersAtPeriodStart: 0,
            newCustomersInPeriod: 3,
            retainedCustomersCount: 2,
            customersWithCompletedBusinessCount: 0,
            repeatCustomersCount: 1);

        Assert.Equal(0, zeroCohort.CustomersAtPeriodStart);
        Assert.Equal(3, zeroCohort.NewCustomersInPeriod);
        Assert.Equal(0, zeroCohort.RetainedCustomersCount);
        Assert.Equal(0m, zeroCohort.RetentionRatePercent);
        Assert.False(zeroCohort.HasSufficientBaseline);
        Assert.Equal(0, zeroCohort.RepeatCustomersCount);
        Assert.Equal(0m, zeroCohort.RepeatCustomerRatePercent);

        var negativeAndOverflow = ReportRules.ComputeCustomerRetention(
            period,
            customersAtPeriodStart: 3,
            newCustomersInPeriod: -4,
            retainedCustomersCount: 9,
            customersWithCompletedBusinessCount: 2,
            repeatCustomersCount: 5);

        Assert.Equal(0, negativeAndOverflow.NewCustomersInPeriod);
        Assert.Equal(3, negativeAndOverflow.RetainedCustomersCount);
        Assert.Equal(100.00m, negativeAndOverflow.RetentionRatePercent);
        Assert.Equal(2, negativeAndOverflow.RepeatCustomersCount);
        Assert.Equal(100.00m, negativeAndOverflow.RepeatCustomerRatePercent);
    }

    [Fact]
    public void ReportCsvExporter_IncludesCustomerRetentionMetricsInLeadsAndOverviewCsv()
    {
        var context = new RealEstate.desktop.Services.ReportFilterContext(
            IsAdmin: true,
            ScopeLabel: "Company CRM",
            DateRangeLabel: "2026-04-01 to 2026-06-30",
            AgentFilterLabel: "All Agents",
            SectionFilters: Array.Empty<string>(),
            GeneratedAtUtc: new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
            CompanyLabel: "Test Company");

        var retentionInput = new RealEstate.desktop.Services.CustomerRetentionCsvInput(
            MetricLabel: ReportRules.CustomerRetentionMetricLabel,
            FormulaDescription: ReportRules.CustomerRetentionFormulaDescription,
            PeriodStart: "2026-04-01",
            PeriodEnd: "2026-06-30",
            IsDefaultPeriod: false,
            CustomersAtPeriodStart: 4,
            NewCustomersInPeriod: 1,
            RetainedCustomersCount: 3,
            RetentionRatePercent: 75.00m,
            HasSufficientBaseline: true,
            CustomersWithCompletedBusinessCount: 3,
            RepeatCustomersCount: 1,
            RepeatCustomerRatePercent: 33.33m);

        var leadsInput = new RealEstate.desktop.Services.LeadsCustomersCsvInput(
            TotalActiveLeads: 5,
            ConvertedLeadsCount: 5,
            UnconvertedLeadsCount: 0,
            ConversionRatePercent: 100.00m,
            BuyerLeadsCount: 4,
            SellerLeadsCount: 1,
            TotalCustomersCount: 5,
            ActiveCustomersCount: 5,
            InactiveCustomersCount: 0,
            BuyerCustomersCount: 4,
            SellerCustomersCount: 1,
            AverageDaysToConvert: 6.50m,
            ByLeadStatus: [new RealEstate.desktop.Services.GraphCategoryPoint("Qualified", 5)],
            ByLeadType: [new RealEstate.desktop.Services.GraphCategoryPoint("Buyer", 4)],
            ByLeadSource: [new RealEstate.desktop.Services.GraphLeadSourcePoint("Referral", 5, 5, 100.00m)],
            MonthlyTrend: [],
            CustomerRetention: retentionInput);

        var leadsCsv = RealEstate.desktop.Services.ReportCsvExporter.BuildLeadsCustomersCsv(
            leadsInput, context, "Test Company", new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Contains("Customer Retention Period", leadsCsv.Content);
        Assert.Contains("2026-04-01 to 2026-06-30", leadsCsv.Content);
        Assert.Contains("Customers at Period Start (Cohort)", leadsCsv.Content);
        Assert.Contains("Retained Existing Customers", leadsCsv.Content);
        Assert.Contains("75.00%", leadsCsv.Content);
        Assert.Contains("33.33%", leadsCsv.Content);
    }

    [Fact]
    public void ResolveRetentionPeriod_DistinctPresetsProduceDistinctWindowBoundaries()
    {
        var today = new DateOnly(2026, 12, 3);

        var last30 = ReportRules.ResolveRetentionPeriod(today.AddDays(-29), today, today);
        var last90 = ReportRules.ResolveRetentionPeriod(null, null, today);
        var ytd = ReportRules.ResolveRetentionPeriod(new DateOnly(2026, 1, 1), today, today);

        Assert.Equal(new DateOnly(2026, 11, 4), last30.PeriodStart);
        Assert.Equal(new DateOnly(2026, 9, 5), last90.PeriodStart);
        Assert.Equal(new DateOnly(2026, 1, 1), ytd.PeriodStart);
        Assert.Equal(today, ytd.PeriodEnd);
        Assert.False(last30.IsDefaultPeriod);
        Assert.True(last90.IsDefaultPeriod);
    }

    [Fact]
    public void RetentionCohortSeeder_EvaluateBatchState_AndCliValidation_EnforceIdempotencyAndSafety()
    {
        var notSeeded = RealEstate.api.Seeding.RetentionCohortSeederService.EvaluateBatchState(
            new RealEstate.api.Seeding.RealisticTenantSeederService.BatchMarkerSnapshot(0, 0, 0));
        Assert.Equal(RealEstate.api.Seeding.RealisticTenantSeederService.BatchSeedState.NotSeeded, notSeeded.State);

        var alreadySeeded = RealEstate.api.Seeding.RetentionCohortSeederService.EvaluateBatchState(
            new RealEstate.api.Seeding.RealisticTenantSeederService.BatchMarkerSnapshot(
                RealEstate.api.Seeding.RetentionCohortSeederService.ExpectedPaymentMarkerCount,
                RealEstate.api.Seeding.RetentionCohortSeederService.ExpectedCommissionMarkerCount,
                RealEstate.api.Seeding.RetentionCohortSeederService.ExpectedLeadMarkerCount));
        Assert.Equal(RealEstate.api.Seeding.RealisticTenantSeederService.BatchSeedState.AlreadySeeded, alreadySeeded.State);

        var partial = RealEstate.api.Seeding.RetentionCohortSeederService.EvaluateBatchState(
            new RealEstate.api.Seeding.RealisticTenantSeederService.BatchMarkerSnapshot(2, 0, 24));
        Assert.Equal(RealEstate.api.Seeding.RealisticTenantSeederService.BatchSeedState.IncompleteOrInconsistent, partial.State);
        Assert.NotEmpty(partial.Diagnostics);

        Assert.True(RealEstate.api.Seeding.RetentionCohortSeederCli.TryParseAndValidateArguments(
            [
                RealEstate.api.Seeding.RetentionCohortSeederCli.SeedFlag,
                "--company-code", "COMP-TEST-002",
                "--database-name", "TenantCRM_A",
                "--dry-run"
            ],
            out var validOptions,
            out var validErrors));
        Assert.Empty(validErrors);
        Assert.True(validOptions!.DryRun);

        Assert.False(RealEstate.api.Seeding.RetentionCohortSeederCli.TryParseAndValidateArguments(
            [
                RealEstate.api.Seeding.RetentionCohortSeederCli.SeedFlag,
                "--company-code", "OTHER-CO",
                "--database-name", "TenantCRM_A"
            ],
            out _,
            out _));
    }

    [Fact]
    public void ValidateRetentionDateRange_RejectsInvertedAndFutureDates_AllowsPastAndToday()
    {
        var today = new DateOnly(2026, 12, 6);

        var okErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(today.AddMonths(-6), today, today, okErrors);
        Assert.Empty(okErrors);

        var futureStartErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(today.AddDays(1), today, today, futureStartErrors);
        Assert.True(futureStartErrors.ContainsKey("retentionDateFrom"));

        var futureEndErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(today.AddDays(-10), today.AddDays(1), today, futureEndErrors);
        Assert.True(futureEndErrors.ContainsKey("retentionDateTo"));

        var invertedErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(today, today.AddDays(-5), today, invertedErrors);
        Assert.True(invertedErrors.ContainsKey("retentionDateTo"));
    }

    [Fact]
    public void RetentionPeriodHelper_ResolvesAllPresetsValidatesCustomAndFormatsZeroBaseline()
    {
        var today = new DateOnly(2026, 12, 6);

        var last30 = RealEstate.desktop.Models.RetentionPeriodHelper.ResolvePresetRange(
            RealEstate.desktop.Models.RetentionPeriodPreset.Last30Days, today);
        var last90 = RealEstate.desktop.Models.RetentionPeriodHelper.ResolvePresetRange(
            RealEstate.desktop.Models.RetentionPeriodPreset.Last90Days, today);
        var last6m = RealEstate.desktop.Models.RetentionPeriodHelper.ResolvePresetRange(
            RealEstate.desktop.Models.RetentionPeriodPreset.Last6Months, today);
        var last1y = RealEstate.desktop.Models.RetentionPeriodHelper.ResolvePresetRange(
            RealEstate.desktop.Models.RetentionPeriodPreset.Last1Year, today);

        Assert.Equal(today.AddDays(-29), last30.DateFrom);
        Assert.Equal(today, last30.DateTo);
        Assert.False(last30.IsDefault90Days);

        Assert.Equal(today.AddDays(-89), last90.DateFrom);
        Assert.True(last90.IsDefault90Days);

        Assert.Equal(new DateOnly(2026, 6, 6), last6m.DateFrom);
        Assert.Equal(new DateOnly(2025, 12, 6), last1y.DateFrom);

        Assert.True(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), today).IsValid);
        Assert.False(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 7, 1), new DateOnly(2026, 6, 30), today).IsValid);
        Assert.False(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 1, 1), today.AddDays(1), today).IsValid);

        Assert.Equal("65%", RealEstate.desktop.Models.RetentionPeriodHelper.FormatRateHeadline(true, 65.00m));
        Assert.Equal("N/A", RealEstate.desktop.Models.RetentionPeriodHelper.FormatRateHeadline(false, 0m));
        Assert.Equal("13 of 20 existing customers returned.",
            RealEstate.desktop.Models.RetentionPeriodHelper.FormatRetainedSubtitle(true, 13, 20));
        Assert.Contains("No eligible existing customers",
            RealEstate.desktop.Models.RetentionPeriodHelper.FormatRetainedSubtitle(false, 0, 0),
            StringComparison.Ordinal);

        Assert.Equal(5, RealEstate.desktop.Models.RetentionPeriodHelper.GetCalculationExplanationPoints().Count);
        Assert.Equal("Jun 6, 2026 – Dec 6, 2026",
            RealEstate.desktop.Models.RetentionPeriodHelper.FormatReportingPeriod("2026-06-06", "2026-12-06"));
    }

    [Fact]
    public void ReportingTimezone_AcceptsPhilippineLocalTodayDuringUtcPrevDayWindow_AndRejectsTomorrow()
    {
        // 2026-12-06 16:30:00 UTC is 2026-12-07 00:30:00 in Asia/Manila (UTC+8).
        var utcEarlyMorningPht = new DateTime(2026, 12, 6, 16, 30, 0, DateTimeKind.Utc);
        var phtTodayFromApi = ReportRules.GetReportingToday(utcEarlyMorningPht);
        var phtTodayFromDesktop = RealEstate.desktop.Models.RetentionPeriodHelper.GetReportingToday(utcEarlyMorningPht);

        Assert.Equal(new DateOnly(2026, 12, 7), phtTodayFromApi);
        Assert.Equal(new DateOnly(2026, 12, 7), phtTodayFromDesktop);

        var apiErrorsOk = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(new DateOnly(2026, 11, 1), phtTodayFromApi, phtTodayFromApi, apiErrorsOk);
        Assert.Empty(apiErrorsOk);
        Assert.True(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 11, 1), phtTodayFromDesktop, phtTodayFromDesktop).IsValid);

        var apiErrorsTomorrow = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 8), phtTodayFromApi, apiErrorsTomorrow);
        Assert.True(apiErrorsTomorrow.ContainsKey("retentionDateTo"));
        Assert.False(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 8), phtTodayFromDesktop).IsValid);

        // 2026-12-06 15:59:59 UTC is 2026-12-06 23:59:59 in Asia/Manila (UTC+8).
        var utcBeforeMidnightPht = new DateTime(2026, 12, 6, 15, 59, 59, DateTimeKind.Utc);
        var phtBeforeMidnightApi = ReportRules.GetReportingToday(utcBeforeMidnightPht);
        var phtBeforeMidnightDesktop = RealEstate.desktop.Models.RetentionPeriodHelper.GetReportingToday(utcBeforeMidnightPht);

        Assert.Equal(new DateOnly(2026, 12, 6), phtBeforeMidnightApi);
        Assert.Equal(new DateOnly(2026, 12, 6), phtBeforeMidnightDesktop);

        var apiErrorsNextDay = new Dictionary<string, string>(StringComparer.Ordinal);
        ReportRules.ValidateRetentionDateRange(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 7), phtBeforeMidnightApi, apiErrorsNextDay);
        Assert.True(apiErrorsNextDay.ContainsKey("retentionDateTo"));
        Assert.False(RealEstate.desktop.Models.RetentionPeriodHelper.ValidateCustomRange(
            new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 7), phtBeforeMidnightDesktop).IsValid);
    }

    [Fact]
    public void ResolveRetentionPeriod_ConvertsPhilippineCalendarBoundariesToExactUtcAndEvaluatesTransactions()
    {
        var phtOffset = TimeSpan.FromHours(8);
        var dec7 = new DateOnly(2026, 12, 7);

        // 1. Single-day custom range: Dec 7, 2026 PHT -> [2026-12-06 16:00Z, 2026-12-07 16:00Z)
        var singleDay = ReportRules.ResolveRetentionPeriod(dec7, dec7, dec7);
        Assert.False(singleDay.IsDefaultPeriod);
        Assert.Equal(dec7, singleDay.PeriodStart);
        Assert.Equal(dec7, singleDay.PeriodEnd);
        Assert.Equal(DateTimeKind.Utc, singleDay.PeriodStartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, singleDay.PeriodEndUtcExclusive.Kind);

        var expectedStartDto = new DateTimeOffset(2026, 12, 7, 0, 0, 0, phtOffset);
        var expectedEndDto = new DateTimeOffset(2026, 12, 8, 0, 0, 0, phtOffset);
        Assert.Equal(expectedStartDto.UtcDateTime, singleDay.PeriodStartUtc);
        Assert.Equal(expectedEndDto.UtcDateTime, singleDay.PeriodEndUtcExclusive);
        Assert.Equal(new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc), singleDay.PeriodStartUtc);
        Assert.Equal(new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), singleDay.PeriodEndUtcExclusive);

        static bool IsInPeriod(DateTime timestampUtc, ReportRules.RetentionPeriodWindow window) =>
            timestampUtc >= window.PeriodStartUtc && timestampUtc < window.PeriodEndUtcExclusive;

        // 2. Immediately before Philippine midnight start (Dec 6 23:59:59.999 PHT = Dec 6 15:59:59.999 UTC)
        var justBeforeStartUtc = new DateTimeOffset(2026, 12, 6, 23, 59, 59, 999, phtOffset).UtcDateTime;
        Assert.True(justBeforeStartUtc < singleDay.PeriodStartUtc);
        Assert.False(IsInPeriod(justBeforeStartUtc, singleDay));

        // 3. Exactly at Philippine midnight start (Dec 7 00:00:00.000 PHT = Dec 6 16:00:00.000 UTC)
        var exactStartUtc = new DateTimeOffset(2026, 12, 7, 0, 0, 0, 0, phtOffset).UtcDateTime;
        Assert.False(exactStartUtc < singleDay.PeriodStartUtc);
        Assert.True(IsInPeriod(exactStartUtc, singleDay));

        // 4. UTC previous-day window inside Philippine day (Dec 7 00:30:00 PHT = Dec 6 16:30:00 UTC)
        var utcPrevDayMorningPhtUtc = new DateTime(2026, 12, 6, 16, 30, 0, DateTimeKind.Utc);
        Assert.True(IsInPeriod(utcPrevDayMorningPhtUtc, singleDay));

        // 5. End of Philippine calendar day / immediately before exclusive end (Dec 7 23:59:59.999 PHT = Dec 7 15:59:59.999 UTC)
        var justBeforeEndUtc = new DateTimeOffset(2026, 12, 7, 23, 59, 59, 999, phtOffset).UtcDateTime;
        Assert.True(IsInPeriod(justBeforeEndUtc, singleDay));

        // 6. Exactly at exclusive end (Dec 8 00:00:00.000 PHT = Dec 7 16:00:00.000 UTC)
        var exactExclusiveEndUtc = new DateTimeOffset(2026, 12, 8, 0, 0, 0, 0, phtOffset).UtcDateTime;
        Assert.False(IsInPeriod(exactExclusiveEndUtc, singleDay));

        // 7. 30-day period ending Dec 7, 2026 PHT -> Nov 8 .. Dec 7 PHT ([2026-11-07 16:00Z, 2026-12-07 16:00Z))
        var preset30 = RealEstate.desktop.Models.RetentionPeriodHelper.ResolvePresetRange(
            RealEstate.desktop.Models.RetentionPeriodPreset.Last30Days, dec7);
        var window30 = ReportRules.ResolveRetentionPeriod(preset30.DateFrom, preset30.DateTo, dec7);
        Assert.False(window30.IsDefaultPeriod);
        Assert.Equal(new DateOnly(2026, 11, 8), window30.PeriodStart);
        Assert.Equal(dec7, window30.PeriodEnd);
        Assert.Equal(new DateTime(2026, 11, 7, 16, 0, 0, DateTimeKind.Utc), window30.PeriodStartUtc);
        Assert.Equal(new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), window30.PeriodEndUtcExclusive);

        // 8. Default 90-day period ending Dec 7, 2026 PHT -> Sep 9 .. Dec 7 PHT ([2026-09-08 16:00Z, 2026-12-07 16:00Z))
        var window90 = ReportRules.ResolveRetentionPeriod(null, null, dec7);
        Assert.True(window90.IsDefaultPeriod);
        Assert.Equal(new DateOnly(2026, 9, 9), window90.PeriodStart);
        Assert.Equal(dec7, window90.PeriodEnd);
        Assert.Equal(new DateTime(2026, 9, 8, 16, 0, 0, DateTimeKind.Utc), window90.PeriodStartUtc);
        Assert.Equal(new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), window90.PeriodEndUtcExclusive);
    }
}

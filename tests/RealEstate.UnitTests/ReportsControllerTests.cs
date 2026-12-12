using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class ReportsControllerTests
{
    private sealed class FakeReportsApiGateway : IReportsApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; }
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 1, CompanyName = "TenantCRM_A" };
        public int? ActiveCompanyDatabaseId { get; set; } = 1;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 1, CompanyName = "TenantCRM_A" },
        ];

        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<ReportsOverviewDto>>? OnGetOverviewAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<PropertyInventoryReportDto>>? OnGetPropertiesAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<LeadsCustomersReportDto>>? OnGetLeadsAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<SalesPerformanceReportDto>>? OnGetSalesAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<AgentPerformanceReportDto>>? OnGetAgentPerfAsync { get; set; }
        public Func<ReportQuery?, CancellationToken, Task<ActivityReportDto>>? OnGetActivityAsync { get; set; }

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
            bool includeInactive,
            string? search,
            CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<ReportsOverviewDto> GetReportsOverviewAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetOverviewAsync is not null
                ? OnGetOverviewAsync(query, cancellationToken)
                : Task.FromResult(new ReportsOverviewDto { Scope = "Company-wide" });

        public Task<PropertyInventoryReportDto> GetPropertyInventoryReportAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetPropertiesAsync is not null
                ? OnGetPropertiesAsync(query, cancellationToken)
                : Task.FromResult(new PropertyInventoryReportDto { Scope = "Company-wide" });

        public Task<LeadsCustomersReportDto> GetLeadsCustomersReportAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetLeadsAsync is not null
                ? OnGetLeadsAsync(query, cancellationToken)
                : Task.FromResult(new LeadsCustomersReportDto { Scope = "Company-wide" });

        public Task<SalesPerformanceReportDto> GetSalesPerformanceReportAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetSalesAsync is not null
                ? OnGetSalesAsync(query, cancellationToken)
                : Task.FromResult(new SalesPerformanceReportDto { Scope = "Company-wide" });

        public Task<AgentPerformanceReportDto> GetAgentPerformanceReportAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetAgentPerfAsync is not null
                ? OnGetAgentPerfAsync(query, cancellationToken)
                : Task.FromResult(new AgentPerformanceReportDto { Scope = "Company-wide" });

        public Task<ActivityReportDto> GetActivityReportAsync(
            ReportQuery? query,
            CancellationToken cancellationToken) =>
            OnGetActivityAsync is not null
                ? OnGetActivityAsync(query, cancellationToken)
                : Task.FromResult(new ActivityReportDto { Scope = "Company-wide" });
    }

    private static AppliedReportFilterSnapshot MakeSnapshot(string dateRange = "All Time") =>
        new(dateRange, null, Array.Empty<string>(), "TenantCRM_A");

    [Fact]
    public void HeaderSubtitleAndExportCompanyLabel_ReflectRoleCompanyAndDatabase()
    {
        var adminController = new ReportsController(new FakeReportsApiGateway
        {
            IsAdmin = true,
            Company = new AuthenticatedCompanyDto { CompanyId = 2, CompanyName = "Acme Group" },
            ActiveCompanyDatabaseId = 5,
            TenantDatabases = [new TenantDatabaseSummaryDto { CompanyDatabaseId = 5, CompanyName = "TenantDB_5" }],
        });

        Assert.Equal("Acme Group • TenantDB_5 — Company-wide BI analytics & agent scorecards", adminController.BuildHeaderSubtitle());
        Assert.Equal("Acme Group (TenantDB_5)", adminController.BuildExportCompanyLabel());

        var agentController = new ReportsController(new FakeReportsApiGateway { IsAdmin = false });
        Assert.Equal("TenantCRM_A • TenantCRM_A — Personal portfolio analytics & performance metrics", agentController.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_A", agentController.BuildExportCompanyLabel());
    }

    [Fact]
    public async Task LoadAgentDirectoryAsync_AdminPopulatesActiveAndInactiveAgents()
    {
        var gateway = new FakeReportsApiGateway
        {
            IsAdmin = true,
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                Assert.True(includeInactive);
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Ava", LastName = "Reyes", FullName = "Ava Reyes", Email = "ava@crm.test", IsActive = true },
                    new() { Id = "ag-2", FirstName = "Ben", LastName = "Cruz", FullName = "Ben Cruz", Email = "ben@crm.test", IsActive = false },
                });
            },
        };

        var controller = new ReportsController(gateway);
        var result = await controller.LoadAgentDirectoryAsync();

        Assert.True(result.Succeeded);
        var options = controller.GetAgentFilterOptions();
        Assert.Equal(3, options.Count);
        Assert.Equal("All Company Agents", options[0].Label);
        Assert.Null(options[0].Value);
        Assert.Equal("ag-1", options[1].Value);
        Assert.EndsWith("(Inactive)", options[2].Label);
    }

    [Fact]
    public async Task LoadSectionAsync_DispatchesAllSixSectionsWithExactQueryParameters()
    {
        ReportQuery? propertiesQuery = null;
        ReportQuery? leadsQuery = null;
        ReportQuery? salesQuery = null;
        ReportQuery? agentsQuery = null;
        ReportQuery? activityQuery = null;
        ReportQuery? overviewQuery = null;

        var gateway = new FakeReportsApiGateway
        {
            IsAdmin = true,
            OnGetPropertiesAsync = (q, _) =>
            {
                propertiesQuery = q;
                return Task.FromResult(new PropertyInventoryReportDto
                {
                    ByPropertyType = [new ReportCategoryMetricDto { Key = "Unspecified", Count = 1 }, new ReportCategoryMetricDto { Key = "Villa", Count = 3 }],
                });
            },
            OnGetLeadsAsync = (q, _) =>
            {
                leadsQuery = q;
                return Task.FromResult(new LeadsCustomersReportDto());
            },
            OnGetSalesAsync = (q, _) =>
            {
                salesQuery = q;
                return Task.FromResult(new SalesPerformanceReportDto());
            },
            OnGetAgentPerfAsync = (q, _) =>
            {
                agentsQuery = q;
                return Task.FromResult(new AgentPerformanceReportDto());
            },
            OnGetActivityAsync = (q, _) =>
            {
                activityQuery = q;
                return Task.FromResult(new ActivityReportDto());
            },
            OnGetOverviewAsync = (q, _) =>
            {
                overviewQuery = q;
                return Task.FromResult(new ReportsOverviewDto
                {
                    PropertyInventory = new PropertyInventoryReportDto
                    {
                        ByPropertyType = [new ReportCategoryMetricDto { Key = "Warehouse", Count = 2 }],
                    },
                });
            },
        };

        var controller = new ReportsController(gateway);
        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2026, 1, 31);

        var rOverview = await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Overview, from, to, RetentionPeriodPreset.Last30Days, "ag-1", null, null, MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.True(rOverview.Succeeded);
        Assert.True(rOverview.PropertyTypesChanged);
        Assert.NotNull(controller.Overview);
        Assert.Equal("ag-1", overviewQuery!.AssignedAgentUserId);

        var rProps = await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Properties, from, to, RetentionPeriodPreset.Last90Days, "ag-1", "Published", "Villa", MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.True(rProps.Succeeded);
        Assert.True(rProps.PropertyTypesChanged);
        Assert.Equal("Published", propertiesQuery!.ListingStatus);
        Assert.Equal("Villa", propertiesQuery.PropertyType);

        var propertyTypes = controller.GetPropertyTypeFilterOptions(["Condominium"]);
        Assert.Contains(propertyTypes, o => o.Value == "Villa");
        Assert.Contains(propertyTypes, o => o.Value == "Warehouse");
        Assert.DoesNotContain(propertyTypes, o => string.Equals(o.Value, "Unspecified", StringComparison.OrdinalIgnoreCase));

        await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.LeadsCustomers, from, to, RetentionPeriodPreset.Last90Days, "ag-1", "Buyer", "Qualified", MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.Equal("Buyer", leadsQuery!.LeadType);
        Assert.Equal("Qualified", leadsQuery.LeadStatus);

        await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Sales, from, to, RetentionPeriodPreset.Last90Days, "ag-1", "Proposal", null, MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.Equal("Proposal", salesQuery!.Stage);

        await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.AgentPerformance, from, to, RetentionPeriodPreset.Last90Days, "ag-1", null, null, MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.NotNull(agentsQuery);

        await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Activity, from, to, RetentionPeriodPreset.Last90Days, "ag-1", "Pending", "Completed", MakeSnapshot(), new DateOnly(2026, 2, 1)));
        Assert.Equal("Pending", activityQuery!.FollowUpStatus);
        Assert.Equal("Completed", activityQuery.AppointmentStatus);
    }

    [Fact]
    public async Task LoadSectionAsync_ValidatesMissingDatabaseDateOrderUnauthorizedAndErrors()
    {
        var noDbGateway = new FakeReportsApiGateway { ActiveCompanyDatabaseId = null };
        var noDbController = new ReportsController(noDbGateway);
        var noDbResult = await noDbController.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Overview, null, null, RetentionPeriodPreset.Last90Days, null, null, null, MakeSnapshot()));
        Assert.True(noDbResult.MissingActiveDatabase);
        Assert.True(noDbController.HasLoadError);

        var controller = new ReportsController(new FakeReportsApiGateway());
        var invalidDates = await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Sales,
            new DateOnly(2026, 4, 15),
            new DateOnly(2026, 4, 1),
            RetentionPeriodPreset.Last90Days,
            null, null, null, MakeSnapshot()));
        Assert.True(invalidDates.IsValidationError);

        var expiredGateway = new FakeReportsApiGateway
        {
            IsAuthenticated = false,
        };
        var expiredResult = await new ReportsController(expiredGateway).LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Overview, null, null, RetentionPeriodPreset.Last90Days, null, null, null, MakeSnapshot()));
        Assert.True(expiredResult.SessionExpired);

        var errGateway = new FakeReportsApiGateway
        {
            OnGetSalesAsync = (_, _) => throw new ApiClientException("Sales report failed", 500),
        };
        var errController = new ReportsController(errGateway);
        var errResult = await errController.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Sales, null, null, RetentionPeriodPreset.Last90Days, null, null, null, MakeSnapshot()));
        Assert.False(errResult.Succeeded);
        Assert.True(errController.HasLoadError);
        Assert.Equal("Sales report failed", errResult.ErrorMessage);
    }

    [Fact]
    public async Task RetentionWorkflow_ResolvesValidatesAndUpdatesCachedReports()
    {
        ReportQuery? capturedQuery = null;
        var updatedRetention = new CustomerRetentionReportDto
        {
            RetentionRatePercent = 82.5m,
            RetainedCustomersCount = 33,
            CustomersAtPeriodStart = 40,
        };

        var gateway = new FakeReportsApiGateway
        {
            OnGetOverviewAsync = (_, _) => Task.FromResult(new ReportsOverviewDto()),
            OnGetLeadsAsync = (q, _) =>
            {
                capturedQuery = q;
                return Task.FromResult(new LeadsCustomersReportDto
                {
                    CustomerRetention = updatedRetention,
                });
            },
        };

        var controller = new ReportsController(gateway);
        Assert.Equal((null, null), controller.ResolveEffectiveRetentionDateRange(RetentionPeriodPreset.Last90Days, null, null, new DateOnly(2026, 5, 1)));

        var badCustom = controller.ApplyCustomRetentionRange(
            new DateOnly(2026, 5, 10),
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 15));
        Assert.False(badCustom.IsValid);
        Assert.Null(controller.AppliedCustomRetentionStart);

        var goodCustom = controller.ApplyCustomRetentionRange(
            new DateOnly(2026, 3, 1),
            new DateOnly(2026, 4, 30),
            new DateOnly(2026, 5, 1));
        Assert.True(goodCustom.IsValid);
        Assert.Equal((new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 30)),
            controller.ResolveEffectiveRetentionDateRange(RetentionPeriodPreset.Custom, null, null, new DateOnly(2026, 5, 1)));

        await controller.LoadSectionAsync(new ReportSectionLoadRequest(
            ReportSection.Overview, null, null, RetentionPeriodPreset.Custom, null, null, null, MakeSnapshot(), new DateOnly(2026, 5, 1)));

        var refresh = await controller.RefreshRetentionAsync(new RetentionRefreshRequest(
            ActiveSection: ReportSection.LeadsCustomers,
            GlobalDateFrom: new DateOnly(2026, 1, 1),
            GlobalDateTo: new DateOnly(2026, 5, 1),
            RetentionPreset: RetentionPeriodPreset.Custom,
            AssignedAgentUserId: "ag-7",
            LeadType: "Buyer",
            LeadStatus: "New",
            ReportingToday: new DateOnly(2026, 5, 1)));

        Assert.True(refresh.Succeeded);
        Assert.Equal(82.5m, controller.Overview!.LeadsAndCustomers.CustomerRetention.RetentionRatePercent);
        Assert.NotNull(capturedQuery);
        Assert.Equal(new DateOnly(2026, 3, 1), capturedQuery!.RetentionDateFrom);
        Assert.Equal(new DateOnly(2026, 4, 30), capturedQuery.RetentionDateTo);
        Assert.Equal("Buyer", capturedQuery.LeadType);
        Assert.Equal("New", capturedQuery.LeadStatus);

        controller.ClearCustomRetentionRange();
        Assert.Null(controller.AppliedCustomRetentionStart);
        Assert.Null(controller.AppliedCustomRetentionEnd);
    }
}

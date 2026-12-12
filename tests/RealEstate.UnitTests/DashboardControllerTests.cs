using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class DashboardControllerTests
{
    private sealed class FakeDashboardApiGateway : IDashboardApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "user-1",
            FirstName = "Alex",
            LastName = "Santos",
            Email = "alex@tenant.test",
            Role = AppRoles.Admin,
        };
        public AuthenticatedCompanyDto? Company { get; set; } = new()
        {
            CompanyId = 1,
            CompanyName = "Acme Realty",
        };

        public Func<DashboardFilterQuery?, CancellationToken, Task<DashboardSummaryDto>>? OnGetDashboardSummaryAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }

        public Task<DashboardSummaryDto> GetDashboardSummaryAsync(
            DashboardFilterQuery? query,
            CancellationToken cancellationToken) =>
            OnGetDashboardSummaryAsync is not null
                ? OnGetDashboardSummaryAsync(query, cancellationToken)
                : Task.FromResult(new DashboardSummaryDto());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
            bool includeInactive,
            string? search,
            CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());
    }

    [Fact]
    public void UserAndCompanyDisplayHelpers_HandleFallbacks()
    {
        var withFirst = new DashboardController(new FakeDashboardApiGateway());
        Assert.Equal("Alex", withFirst.GetUserDisplayFirstName());
        Assert.Equal("Acme Realty", withFirst.GetCompanyDisplayName());

        var withLastNameOnly = new DashboardController(new FakeDashboardApiGateway
        {
            CurrentUser = new AuthenticatedUserDto { LastName = "Clara", Email = "maria@test.local" },
            Company = null,
        });
        Assert.Equal("Clara", withLastNameOnly.GetUserDisplayFirstName());
        Assert.Equal("Company Workspace", withLastNameOnly.GetCompanyDisplayName());

        var withEmailOnly = new DashboardController(new FakeDashboardApiGateway
        {
            CurrentUser = new AuthenticatedUserDto { Email = "fallback@test.local" },
        });
        Assert.Equal("fallback@test.local", withEmailOnly.GetUserDisplayFirstName());
    }

    [Fact]
    public void GetDatePresetOptions_ReturnsAllEightPresetsInOrder()
    {
        var controller = new DashboardController(new FakeDashboardApiGateway());
        var options = controller.GetDatePresetOptions();

        Assert.Equal(8, options.Count);
        Assert.Equal(DashboardDatePreset.AllTime, options[0].Value);
        Assert.Equal("All Time", options[0].Label);
        Assert.Equal(DashboardDatePreset.Custom, options[7].Value);
        Assert.Equal("Custom Date Range", options[7].Label);
    }

    [Fact]
    public async Task LoadAgentDirectoryAsync_SkipsApiForNonAdminAndFormatsInactiveAgentsForAdmin()
    {
        int calls = 0;
        var agentGateway = new FakeDashboardApiGateway
        {
            IsAdmin = false,
            OnGetAgentsAsync = (_, _, _) =>
            {
                calls++;
                return Task.FromResult(new List<AgentDirectoryItemDto>());
            },
        };
        var agentController = new DashboardController(agentGateway);
        var skipped = await agentController.LoadAgentDirectoryAsync();
        Assert.True(skipped.Succeeded);
        Assert.Equal(0, calls);

        var adminGateway = new FakeDashboardApiGateway
        {
            IsAdmin = true,
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                Assert.True(includeInactive);
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Jane", LastName = "Doe", FullName = "Jane Doe", Email = "jane@co.test", IsActive = true },
                    new() { Id = "ag-2", FirstName = "Old", LastName = "Rep", FullName = "Old Rep", Email = "old@co.test", IsActive = false },
                });
            },
        };
        var adminController = new DashboardController(adminGateway);
        var loaded = await adminController.LoadAgentDirectoryAsync();

        Assert.True(loaded.Succeeded);
        Assert.Equal(2, adminController.Agents.Count);

        var options = adminController.GetAgentFilterOptions();
        Assert.Equal(3, options.Count);
        Assert.Null(options[0].Value);
        Assert.Equal("All Agents", options[0].Label);
        Assert.Equal("ag-1", options[1].Value);
        Assert.DoesNotContain("(Inactive)", options[1].Label);
        Assert.Equal("ag-2", options[2].Value);
        Assert.EndsWith("(Inactive)", options[2].Label);
    }

    [Fact]
    public async Task LoadDashboardAsync_AdminForwardsFiltersMergesPropertyTypesAndCachesSummary()
    {
        DashboardFilterQuery? capturedQuery = null;
        var gateway = new FakeDashboardApiGateway
        {
            IsAdmin = true,
            OnGetDashboardSummaryAsync = (query, _) =>
            {
                capturedQuery = query;
                return Task.FromResult(new DashboardSummaryDto
                {
                    AvailablePropertyTypes = ["Penthouse", " ", "Townhouse"],
                    Properties = new DashboardPropertiesSummaryDto { TotalActive = 12 },
                });
            },
        };

        var controller = new DashboardController(gateway);
        var result = await controller.LoadDashboardAsync(new DashboardLoadRequest(
            DatePreset: DashboardDatePreset.Custom,
            CustomFrom: new DateOnly(2026, 1, 1),
            CustomTo: new DateOnly(2026, 1, 31),
            AssignedAgentUserId: "ag-1",
            PropertyType: "Condominium",
            UtcToday: new DateOnly(2026, 2, 1)));

        Assert.True(result.Succeeded);
        Assert.True(result.PropertyTypesChanged);
        Assert.False(controller.HasLoadError);
        Assert.NotNull(controller.LastSummary);
        Assert.Equal(12, controller.LastSummary!.Properties.TotalActive);

        Assert.NotNull(capturedQuery);
        Assert.Equal(new DateOnly(2026, 1, 1), capturedQuery!.DateFrom);
        Assert.Equal(new DateOnly(2026, 1, 31), capturedQuery.DateTo);
        Assert.Equal("ag-1", capturedQuery.AssignedAgentUserId);
        Assert.Equal("Condominium", capturedQuery.PropertyType);

        var typeOptions = controller.GetPropertyTypeFilterOptions(["Condominium"]);
        Assert.Equal("All Types", typeOptions[0].Label);
        Assert.Null(typeOptions[0].Value);
        Assert.Contains(typeOptions, o => o.Value == "Penthouse");
        Assert.Contains(typeOptions, o => o.Value == "Townhouse");
        Assert.Contains(typeOptions, o => o.Value == "Condominium");
    }

    [Fact]
    public async Task LoadDashboardAsync_NonAdminOmitsAssignedAgentUserIdFromQuery()
    {
        DashboardFilterQuery? capturedQuery = null;
        var gateway = new FakeDashboardApiGateway
        {
            IsAdmin = false,
            OnGetDashboardSummaryAsync = (query, _) =>
            {
                capturedQuery = query;
                return Task.FromResult(new DashboardSummaryDto());
            },
        };

        var controller = new DashboardController(gateway);
        var result = await controller.LoadDashboardAsync(new DashboardLoadRequest(
            DatePreset: DashboardDatePreset.AllTime,
            CustomFrom: null,
            CustomTo: null,
            AssignedAgentUserId: "ag-1",
            PropertyType: null));

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedQuery);
        Assert.Null(capturedQuery!.AssignedAgentUserId);
    }

    [Fact]
    public async Task LoadDashboardAsync_HandlesValidationNullUnauthorizedApiAndUnexpectedErrors()
    {
        var controller = new DashboardController(new FakeDashboardApiGateway());
        var invalid = await controller.LoadDashboardAsync(new DashboardLoadRequest(
            DatePreset: DashboardDatePreset.Custom,
            CustomFrom: new DateOnly(2026, 3, 10),
            CustomTo: new DateOnly(2026, 3, 1),
            AssignedAgentUserId: null,
            PropertyType: null));
        Assert.False(invalid.Succeeded);
        Assert.True(invalid.IsValidationError);
        Assert.False(string.IsNullOrWhiteSpace(invalid.ErrorMessage));

        var nullGateway = new FakeDashboardApiGateway
        {
            OnGetDashboardSummaryAsync = (_, _) => Task.FromResult<DashboardSummaryDto>(null!),
        };
        var nullController = new DashboardController(nullGateway);
        var nullResult = await nullController.LoadDashboardAsync(new DashboardLoadRequest(
            DashboardDatePreset.AllTime, null, null, null, null));
        Assert.False(nullResult.Succeeded);
        Assert.True(nullController.HasLoadError);
        Assert.Contains("empty response", nullResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var expiredGateway = new FakeDashboardApiGateway
        {
            IsAuthenticated = false,
        };
        var expiredResult = await new DashboardController(expiredGateway).LoadDashboardAsync(
            new DashboardLoadRequest(DashboardDatePreset.AllTime, null, null, null, null));
        Assert.True(expiredResult.SessionExpired);

        var apiErrorGateway = new FakeDashboardApiGateway
        {
            OnGetDashboardSummaryAsync = (_, _) => throw new ApiClientException("Gateway timeout", 504),
        };
        var apiErrorController = new DashboardController(apiErrorGateway);
        var apiErrorResult = await apiErrorController.LoadDashboardAsync(
            new DashboardLoadRequest(DashboardDatePreset.AllTime, null, null, null, null));
        Assert.False(apiErrorResult.Succeeded);
        Assert.True(apiErrorController.HasLoadError);
        Assert.Equal("Gateway timeout", apiErrorResult.ErrorMessage);

        var unexpectedGateway = new FakeDashboardApiGateway
        {
            OnGetDashboardSummaryAsync = (_, _) => throw new InvalidOperationException("boom"),
        };
        var unexpectedResult = await new DashboardController(unexpectedGateway).LoadDashboardAsync(
            new DashboardLoadRequest(DashboardDatePreset.AllTime, null, null, null, null));
        Assert.False(unexpectedResult.Succeeded);
        Assert.Contains("unexpected error", unexpectedResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadDashboardAsync_DiscardsStaleSupersededResponse()
    {
        var firstTcs = new TaskCompletionSource<DashboardSummaryDto>();
        int callCount = 0;

        var gateway = new FakeDashboardApiGateway
        {
            OnGetDashboardSummaryAsync = (_, _) =>
            {
                callCount++;
                if (callCount == 1)
                {
                    return firstTcs.Task;
                }

                return Task.FromResult(new DashboardSummaryDto
                {
                    Properties = new DashboardPropertiesSummaryDto { TotalActive = 99 },
                });
            },
        };

        var controller = new DashboardController(gateway);
        var firstTask = controller.LoadDashboardAsync(new DashboardLoadRequest(
            DashboardDatePreset.AllTime, null, null, null, null));
        var secondTask = controller.LoadDashboardAsync(new DashboardLoadRequest(
            DashboardDatePreset.AllTime, null, null, null, "House"));

        var secondResult = await secondTask;
        Assert.True(secondResult.Succeeded);
        Assert.Equal(99, controller.LastSummary!.Properties.TotalActive);

        firstTcs.SetResult(new DashboardSummaryDto
        {
            Properties = new DashboardPropertiesSummaryDto { TotalActive = 1 },
        });
        var firstResult = await firstTask;
        Assert.True(firstResult.WasCanceled);
        Assert.Equal(99, controller.LastSummary!.Properties.TotalActive);
    }
}

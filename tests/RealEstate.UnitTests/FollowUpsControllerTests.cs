using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class FollowUpsControllerTests
{
    private sealed class FakeFollowUpsApiGateway : IFollowUpsApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAgent { get; set; }
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "ag-1",
            FirstName = "Jordan",
            LastName = "Reyes",
            Email = "jordan@crm.test",
            Role = AppRoles.Agent,
        };
        public AuthenticatedCompanyDto? Company { get; set; } = new()
        {
            CompanyId = 1,
            CompanyName = "TenantCRM_A",
        };
        public int? ActiveCompanyDatabaseId { get; set; } = 1;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 1, CompanyName = "TenantCRM_A" },
        ];

        public Func<FollowUpAgendaQuery?, CancellationToken, Task<PaginatedFollowUpAgendaDto>>? OnGetAgendaAsync { get; set; }
        public Func<int, int, CancellationToken, Task<FollowUpActivityDto>>? OnGetFollowUpAsync { get; set; }
        public Func<int, SaveFollowUpActivityDto, CancellationToken, Task<FollowUpActivityDto>>? OnCreateFollowUpAsync { get; set; }
        public Func<int, int, SaveFollowUpActivityDto, CancellationToken, Task<FollowUpActivityDto>>? OnUpdateFollowUpAsync { get; set; }
        public Func<int, int, string, CancellationToken, Task<FollowUpActivityDto>>? OnUpdateStatusAsync { get; set; }
        public Func<int, int, CancellationToken, Task>? OnDeleteFollowUpAsync { get; set; }
        public Func<CancellationToken, Task<List<LeadDto>>>? OnGetLeadsAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }

        public Task<PaginatedFollowUpAgendaDto> GetFollowUpAgendaAsync(
            FollowUpAgendaQuery? query,
            CancellationToken cancellationToken) =>
            OnGetAgendaAsync is not null
                ? OnGetAgendaAsync(query, cancellationToken)
                : Task.FromResult(new PaginatedFollowUpAgendaDto());

        public Task<FollowUpActivityDto> GetFollowUpAsync(
            int leadId,
            int followUpId,
            CancellationToken cancellationToken) =>
            OnGetFollowUpAsync is not null
                ? OnGetFollowUpAsync(leadId, followUpId, cancellationToken)
                : Task.FromResult(new FollowUpActivityDto { FollowUpActivityId = followUpId, LeadId = leadId });

        public Task<FollowUpActivityDto> CreateFollowUpAsync(
            int leadId,
            SaveFollowUpActivityDto request,
            CancellationToken cancellationToken) =>
            OnCreateFollowUpAsync is not null
                ? OnCreateFollowUpAsync(leadId, request, cancellationToken)
                : Task.FromResult(new FollowUpActivityDto { FollowUpActivityId = 99, LeadId = leadId, Title = request.Title ?? "New", Status = request.Status ?? FollowUpStatuses.Pending });

        public Task<FollowUpActivityDto> UpdateFollowUpAsync(
            int leadId,
            int followUpId,
            SaveFollowUpActivityDto request,
            CancellationToken cancellationToken) =>
            OnUpdateFollowUpAsync is not null
                ? OnUpdateFollowUpAsync(leadId, followUpId, request, cancellationToken)
                : Task.FromResult(new FollowUpActivityDto { FollowUpActivityId = followUpId, LeadId = leadId, Title = request.Title ?? "Updated", Status = request.Status ?? FollowUpStatuses.Pending });

        public Task<FollowUpActivityDto> UpdateFollowUpStatusAsync(
            int leadId,
            int followUpId,
            string status,
            CancellationToken cancellationToken) =>
            OnUpdateStatusAsync is not null
                ? OnUpdateStatusAsync(leadId, followUpId, status, cancellationToken)
                : Task.FromResult(new FollowUpActivityDto { FollowUpActivityId = followUpId, LeadId = leadId, Title = "Follow-Up", Status = status });

        public Task DeleteFollowUpAsync(
            int leadId,
            int followUpId,
            CancellationToken cancellationToken) =>
            OnDeleteFollowUpAsync is not null
                ? OnDeleteFollowUpAsync(leadId, followUpId, cancellationToken)
                : Task.CompletedTask;

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
            OnGetLeadsAsync is not null
                ? OnGetLeadsAsync(cancellationToken)
                : Task.FromResult(new List<LeadDto>());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
            bool includeInactive,
            string? search,
            CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());
    }

    private static FollowUpAgendaItemDto MakeItem(
        int id,
        int leadId = 10,
        string title = "Call buyer",
        string status = FollowUpStatuses.Pending,
        string leadStatus = LeadStatuses.Contacted,
        string? agentId = "ag-1",
        string? description = null) =>
        new()
        {
            FollowUpActivityId = id,
            LeadId = leadId,
            Title = title,
            Description = description,
            Status = status,
            DueDate = new DateTime(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc),
            AssignedAgentUserId = agentId,
            LeadCode = $"LEAD-{leadId:000}",
            LeadFullName = "Chris Morgan",
            LeadType = LeadTypes.Buyer,
            LeadStatus = leadStatus,
        };

    [Fact]
    public void BuildHeaderSubtitleAndScheduleIndicator_WorkCorrectly()
    {
        var adminController = new FollowUpsController(new FakeFollowUpsApiGateway { IsAdmin = true, IsAgent = false });
        var agentController = new FollowUpsController(new FakeFollowUpsApiGateway { IsAdmin = false, IsAgent = true });

        Assert.Equal("TenantCRM_A • TenantCRM_A — Company-wide cross-lead follow-up agenda", adminController.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_A • TenantCRM_A — Follow-up agenda for your assigned active leads", agentController.BuildHeaderSubtitle());

        var nowUtc = new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("—", FollowUpsController.GetScheduleIndicator(FollowUpStatuses.Completed, nowUtc.AddDays(-1), nowUtc, nowUtc.Date));
        Assert.Equal("Overdue", FollowUpsController.GetScheduleIndicator(FollowUpStatuses.Pending, nowUtc.AddHours(-1), nowUtc, nowUtc.Date));
        Assert.Equal("Due Today", FollowUpsController.GetScheduleIndicator(FollowUpStatuses.Pending, nowUtc.AddHours(1).ToLocalTime().Date.AddHours(23), nowUtc, nowUtc.AddHours(1).ToLocalTime().Date));
    }

    [Fact]
    public async Task LoadSupportingLookupsAsync_PopulatesLeadsAgentsAndOptions()
    {
        bool? capturedIncludeInactive = null;
        var gateway = new FakeFollowUpsApiGateway
        {
            IsAdmin = true,
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto>
            {
                new() { LeadId = 5, LeadCode = "LEAD-005", FirstName = "Pat", LastName = "Lee", Status = LeadStatuses.Qualified },
            }),
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Jordan", LastName = "Reyes", FullName = "Jordan Reyes", Email = "jordan@crm.test", IsActive = true },
                    new() { Id = "ag-2", FirstName = "Ex", LastName = "Rep", FullName = "Ex Rep", Email = "ex@crm.test", IsActive = false },
                });
            },
        };

        var controller = new FollowUpsController(gateway);
        var result = await controller.LoadSupportingLookupsAsync();

        Assert.True(result.LeadsLoaded);
        Assert.True(result.AgentsUpdated);
        Assert.True(capturedIncludeInactive);
        Assert.True(controller.LeadsLoaded);
        Assert.Equal(2, controller.GetLeadFilterOptions().Count);
        Assert.Equal(3, controller.GetAgentFilterOptions().Count);
        Assert.EndsWith("(Inactive)", controller.GetAgentFilterOptions()[2].Label);
        Assert.EndsWith("(You)", controller.ResolveAgentDisplay("ag-1"));
    }

    [Fact]
    public async Task LoadAgendaAsync_ValidatesDatesScopesNonAdminFiltersSearchAndUpdatesCache()
    {
        FollowUpAgendaQuery? capturedQuery = null;
        var gateway = new FakeFollowUpsApiGateway
        {
            IsAdmin = false,
            IsAgent = true,
            OnGetAgentsAsync = (_, _, _) => Task.FromResult(new List<AgentDirectoryItemDto>
            {
                new() { Id = "ag-1", FirstName = "Jordan", LastName = "Reyes", FullName = "Jordan Reyes", Email = "jordan@crm.test", IsActive = true },
            }),
            OnGetAgendaAsync = (q, _) =>
            {
                capturedQuery = q;
                return Task.FromResult(new PaginatedFollowUpAgendaDto
                {
                    Page = 2,
                    PageSize = 50,
                    TotalCount = 2,
                    TotalPages = 2,
                    Items =
                    [
                        MakeItem(101, 10, "Send brochure", FollowUpStatuses.Pending, LeadStatuses.Contacted, "ag-1", "Include pricing"),
                        MakeItem(102, 11, "Schedule tour", FollowUpStatuses.Completed, LeadStatuses.Qualified, "ag-1"),
                    ],
                });
            },
        };

        var controller = new FollowUpsController(gateway);
        await controller.LoadSupportingLookupsAsync();

        var invalid = await controller.LoadAgendaAsync(new FollowUpAgendaQuery
        {
            DueFromUtc = new DateTime(2026, 7, 10, 0, 0, 0, DateTimeKind.Utc),
            DueToUtc = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        Assert.True(invalid.IsValidationError);

        var loaded = await controller.LoadAgendaAsync(new FollowUpAgendaQuery
        {
            Status = FollowUpStatuses.Pending,
            OverdueOnly = true,
            LeadId = 10,
            AssignedAgentUserId = "should-be-cleared",
            Page = 2,
            PageSize = 50,
        });

        Assert.True(loaded.Succeeded);
        Assert.NotNull(capturedQuery);
        Assert.Null(capturedQuery!.AssignedAgentUserId);
        Assert.Equal(FollowUpStatuses.Pending, capturedQuery.Status);
        Assert.True(capturedQuery.OverdueOnly);
        Assert.Equal(10, capturedQuery.LeadId);
        Assert.Equal(2, controller.CurrentPage);
        Assert.Equal(50, controller.PageSize);

        Assert.Single(controller.FilterPageItems("brochure"));
        Assert.Equal(2, controller.FilterPageItems(string.Empty).Count);

        var updatedItem = MakeItem(101, 10, "Send revised brochure", FollowUpStatuses.Completed);
        Assert.True(controller.TryUpdateCachedItem(updatedItem));
        Assert.Equal("Send revised brochure", controller.PageItems[0].Title);
    }

    [Fact]
    public async Task MutationsAndActionState_EnforceRoleLeadStatusAndPageDecrement()
    {
        var adminController = new FollowUpsController(new FakeFollowUpsApiGateway { IsAdmin = true, IsAgent = false });
        var adminState = adminController.EvaluateActionState(MakeItem(1), isBusy: false);
        Assert.True(adminState.CanViewDetails);
        Assert.False(adminState.CanAdd);
        Assert.False(adminState.CanEdit);
        Assert.False(adminState.CanDelete);

        var blockedSave = await adminController.SaveFollowUpAsync(10, null, new SaveFollowUpActivityDto { Title = "Blocked" });
        Assert.False(blockedSave.Succeeded);

        var deletedCalls = new List<(int LeadId, int FollowUpId)>();
        var gateway = new FakeFollowUpsApiGateway
        {
            IsAdmin = false,
            IsAgent = true,
            OnGetAgendaAsync = (_, _) => Task.FromResult(new PaginatedFollowUpAgendaDto
            {
                Page = 2,
                PageSize = 25,
                TotalCount = 26,
                TotalPages = 2,
                Items = [MakeItem(201, 20, "Final item")],
            }),
            OnUpdateStatusAsync = (leadId, fuId, status, _) =>
                Task.FromResult(new FollowUpActivityDto { FollowUpActivityId = fuId, LeadId = leadId, Title = "Final item", Status = status }),
            OnDeleteFollowUpAsync = (leadId, fuId, _) =>
            {
                deletedCalls.Add((leadId, fuId));
                return Task.CompletedTask;
            },
        };

        var agentController = new FollowUpsController(gateway);
        await agentController.LoadAgendaAsync(new FollowUpAgendaQuery { Page = 2, PageSize = 25 });

        var openItem = agentController.PageItems[0];
        var openState = agentController.EvaluateActionState(openItem, isBusy: false);
        Assert.True(openState.CanAdd);
        Assert.True(openState.CanEdit);
        Assert.True(openState.CanMarkCompleted);
        Assert.False(openState.CanMarkPending);
        Assert.True(openState.CanMarkCancelled);
        Assert.True(openState.CanDelete);

        var statusRes = await agentController.UpdateFollowUpStatusAsync(openItem, FollowUpStatuses.Completed);
        Assert.True(statusRes.Succeeded);
        Assert.Equal(FollowUpStatuses.Completed, statusRes.FollowUp!.Status);

        var closedLeadItem = MakeItem(202, 21, "Locked", FollowUpStatuses.Pending, LeadStatuses.Lost);
        var closedState = agentController.EvaluateActionState(closedLeadItem, isBusy: false);
        Assert.False(closedState.CanEdit);
        Assert.False(closedState.CanDelete);

        var deleteClosed = await agentController.DeleteFollowUpAsync(closedLeadItem);
        Assert.False(deleteClosed.Succeeded);

        var deleteOpen = await agentController.DeleteFollowUpAsync(openItem);
        Assert.True(deleteOpen.Succeeded);
        Assert.Single(deletedCalls);
        Assert.Equal((20, 201), deletedCalls[0]);
        Assert.Equal(1, agentController.CurrentPage);
    }

    [Fact]
    public async Task LoadFollowUpDetailAndSaveFollowUp_Handle401AndApiValidationErrors()
    {
        var apiError = new ApiClientException("Validation failed", 400);
        var gateway = new FakeFollowUpsApiGateway
        {
            IsAdmin = false,
            IsAgent = true,
            OnCreateFollowUpAsync = (_, _, _) => throw apiError,
            OnGetFollowUpAsync = (_, _, _) => throw new ApiClientException("Expired", 401),
        };

        var controller = new FollowUpsController(gateway);
        var saveErr = await controller.SaveFollowUpAsync(10, null, new SaveFollowUpActivityDto { Title = "Bad" });
        Assert.False(saveErr.Succeeded);
        Assert.Same(apiError, saveErr.ApiError);

        gateway.IsAuthenticated = false;
        var detailExpired = await controller.LoadFollowUpDetailAsync(10, 5);
        Assert.True(detailExpired.SessionExpired);
    }
}

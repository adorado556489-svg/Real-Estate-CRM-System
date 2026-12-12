using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class ArchivedRecordsControllerTests
{
    private sealed class FakeArchivedRecordsApiGateway : IArchivedRecordsApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new()
        {
            Id = "ag-1",
            FirstName = "Devon",
            LastName = "Go",
            Email = "devon@crm.test",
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

        public Func<ArchivedRecordsQuery?, CancellationToken, Task<ArchivedRecordsResponseDto>>? OnGetArchivedRecordsAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnRestorePropertyAsync { get; set; }
        public Func<int, CancellationToken, Task<LeadDto>>? OnRestoreLeadAsync { get; set; }
        public Func<int, CancellationToken, Task<SalesOpportunityDto>>? OnRestoreOpportunityAsync { get; set; }
        public Func<int, int, CancellationToken, Task<OfferDto>>? OnRestoreOfferAsync { get; set; }

        public Task<ArchivedRecordsResponseDto> GetArchivedRecordsAsync(
            ArchivedRecordsQuery? query,
            CancellationToken cancellationToken) =>
            OnGetArchivedRecordsAsync is not null
                ? OnGetArchivedRecordsAsync(query, cancellationToken)
                : Task.FromResult(new ArchivedRecordsResponseDto());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
            bool includeInactive,
            string? search,
            CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<PropertyDto> RestorePropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            OnRestorePropertyAsync is not null
                ? OnRestorePropertyAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId });

        public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken) =>
            OnRestoreLeadAsync is not null
                ? OnRestoreLeadAsync(leadId, cancellationToken)
                : Task.FromResult(new LeadDto { LeadId = leadId });

        public Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken) =>
            OnRestoreOpportunityAsync is not null
                ? OnRestoreOpportunityAsync(opportunityId, cancellationToken)
                : Task.FromResult(new SalesOpportunityDto { SalesOpportunityId = opportunityId });

        public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
            OnRestoreOfferAsync is not null
                ? OnRestoreOfferAsync(opportunityId, offerId, cancellationToken)
                : Task.FromResult(new OfferDto { OfferId = offerId, SalesOpportunityId = opportunityId });
    }

    private static ArchivedRecordItemDto MakeItem(
        string module,
        int id,
        string code,
        string title = "Archived Item",
        bool canRestore = true,
        string? blockReason = null,
        int? parentId = null,
        string? agentId = "ag-1") =>
        new()
        {
            Module = module,
            ModuleLabel = ArchivedModules.ToDisplayLabel(module),
            RecordId = id,
            ParentRecordId = parentId,
            RecordCode = code,
            Title = title,
            LifecycleStatus = "Draft",
            CanRestore = canRestore,
            RestoreBlockReason = blockReason,
            AssignedAgentUserId = agentId,
        };

    [Fact]
    public void BuildHeaderSubtitleAndModuleOptions_VaryByRole()
    {
        var adminController = new ArchivedRecordsController(new FakeArchivedRecordsApiGateway { IsAdmin = true });
        var agentController = new ArchivedRecordsController(new FakeArchivedRecordsApiGateway { IsAdmin = false });

        Assert.Equal(
            "TenantCRM_A • TenantCRM_A — Administrator archive recovery across Properties, Leads, Sales Opportunities & Offers",
            adminController.BuildHeaderSubtitle());
        Assert.Equal(
            "TenantCRM_A • TenantCRM_A — Agent archive recovery for your Leads, Sales Opportunities & Offers",
            agentController.BuildHeaderSubtitle());

        var adminModules = adminController.GetModuleFilterOptions();
        Assert.Equal(5, adminModules.Count);
        Assert.Contains(adminModules, m => m.ApiValue == ArchivedModules.Properties);

        var agentModules = agentController.GetModuleFilterOptions();
        Assert.Equal(4, agentModules.Count);
        Assert.DoesNotContain(agentModules, m => m.ApiValue == ArchivedModules.Properties);
    }

    [Fact]
    public async Task LoadArchivedRecordsAsync_LoadsItemsAgentsFiltersAndActionState()
    {
        string? capturedModule = "sentinel";
        bool? capturedIncludeInactive = null;

        var gateway = new FakeArchivedRecordsApiGateway
        {
            IsAdmin = true,
            OnGetArchivedRecordsAsync = (q, _) =>
            {
                capturedModule = q!.Module;
                return Task.FromResult(new ArchivedRecordsResponseDto
                {
                    Items =
                    [
                        MakeItem(ArchivedModules.Properties, 1, "PROP-001", "Sunset Loft", canRestore: true),
                        MakeItem(ArchivedModules.Offers, 2, "OFF-002", "Draft Offer", canRestore: false, blockReason: "Opportunity is archived", parentId: 10),
                    ],
                });
            },
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Devon", LastName = "Go", FullName = "Devon Go", Email = "devon@crm.test", IsActive = true },
                });
            },
        };

        var controller = new ArchivedRecordsController(gateway);
        var result = await controller.LoadArchivedRecordsAsync(ArchivedModules.Properties);

        Assert.True(result.Succeeded);
        Assert.Equal(ArchivedModules.Properties, capturedModule);
        Assert.True(capturedIncludeInactive);
        Assert.Equal(2, controller.AllItems.Count);
        Assert.EndsWith("(You)", controller.ResolveAgentDisplay("ag-1"));

        Assert.Single(controller.FilterItems("Opportunity is archived"));
        Assert.Equal(2, controller.FilterItems(string.Empty).Count);

        var blockedState = controller.EvaluateActionState(controller.AllItems[1], isBusy: false);
        Assert.True(blockedState.CanViewDetails);
        Assert.False(blockedState.CanRestore);
        Assert.Contains("Opportunity is archived", blockedState.ActionHint);
    }

    [Fact]
    public async Task RestoreRecordAsync_DispatchesAllSupportedModulesAndValidatesOfferParentId()
    {
        var restoredCalls = new List<string>();
        var gateway = new FakeArchivedRecordsApiGateway
        {
            OnRestorePropertyAsync = (id, _) => { restoredCalls.Add($"prop:{id}"); return Task.FromResult(new PropertyDto()); },
            OnRestoreLeadAsync = (id, _) => { restoredCalls.Add($"lead:{id}"); return Task.FromResult(new LeadDto()); },
            OnRestoreOpportunityAsync = (id, _) => { restoredCalls.Add($"opp:{id}"); return Task.FromResult(new SalesOpportunityDto()); },
            OnRestoreOfferAsync = (oppId, id, _) => { restoredCalls.Add($"offer:{oppId}:{id}"); return Task.FromResult(new OfferDto()); },
        };

        var controller = new ArchivedRecordsController(gateway);

        Assert.True((await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Properties, 1, "PROP-001"))).Succeeded);
        Assert.True((await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Leads, 2, "LEAD-002"))).Succeeded);
        Assert.True((await controller.RestoreRecordAsync(MakeItem(ArchivedModules.SalesOpportunities, 3, "OPP-003"))).Succeeded);
        Assert.True((await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Offers, 4, "OFF-004", parentId: 99))).Succeeded);

        Assert.Equal(["prop:1", "lead:2", "opp:3", "offer:99:4"], restoredCalls);

        var missingParentOffer = await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Offers, 5, "OFF-005", parentId: null));
        Assert.False(missingParentOffer.Succeeded);
        Assert.Contains("Parent", missingParentOffer.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var blockedItem = await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Properties, 6, "PROP-006", canRestore: false, blockReason: "Blocked"));
        Assert.False(blockedItem.Succeeded);
        Assert.Equal("Blocked", blockedItem.ErrorMessage);
    }

    [Fact]
    public async Task LoadAndRestore_HandleApiErrorsAndSessionExpiry()
    {
        var gateway = new FakeArchivedRecordsApiGateway
        {
            OnGetArchivedRecordsAsync = (_, _) => throw new ApiClientException("Archive offline", 503),
            OnRestoreLeadAsync = (_, _) => throw new ApiClientException("Unauthorized", 401),
        };

        var controller = new ArchivedRecordsController(gateway);
        var loadFail = await controller.LoadArchivedRecordsAsync(null);
        Assert.False(loadFail.Succeeded);
        Assert.True(controller.HasLoadError);
        Assert.Equal("Archive offline", loadFail.ErrorMessage);

        gateway.IsAuthenticated = false;
        var expired = await controller.RestoreRecordAsync(MakeItem(ArchivedModules.Leads, 2, "LEAD-002"));
        Assert.True(expired.SessionExpired);
    }
}

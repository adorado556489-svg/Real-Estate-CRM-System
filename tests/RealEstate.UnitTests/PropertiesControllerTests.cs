using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class PropertiesControllerTests
{
    private sealed class FakePropertiesApiGateway : IPropertiesApiGateway
    {
        public bool IsAdmin { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; }
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 2, CompanyName = "TenantCRM_B" };
        public int? ActiveCompanyDatabaseId { get; set; } = 2;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 2, CompanyName = "TenantCRM_B" },
        ];

        public Func<string?, string?, CancellationToken, Task<List<PropertyDto>>>? OnGetPropertiesAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnGetPropertyAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }
        public Func<SavePropertyDto, CancellationToken, Task<PropertyDto>>? OnCreatePropertyAsync { get; set; }
        public Func<int, SavePropertyDto, CancellationToken, Task<PropertyDto>>? OnUpdatePropertyAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnSubmitForReviewAsync { get; set; }
        public Func<int, ApprovePropertyDto?, CancellationToken, Task<PropertyDto>>? OnApproveAsync { get; set; }
        public Func<int, RejectPropertyDto, CancellationToken, Task<PropertyDto>>? OnRejectAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnPublishAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnUnpublishAsync { get; set; }
        public Func<int, CancellationToken, Task<PropertyDto>>? OnArchiveAsync { get; set; }

        public Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken cancellationToken) =>
            OnGetPropertiesAsync is not null
                ? OnGetPropertiesAsync(listingStatus, propertyType, cancellationToken)
                : Task.FromResult(new List<PropertyDto>());

        public Task<PropertyDto> GetPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            OnGetPropertyAsync is not null
                ? OnGetPropertyAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}" });

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null
                ? OnGetAgentsAsync(includeInactive, search, cancellationToken)
                : Task.FromResult(new List<AgentDirectoryItemDto>());

        public Task<PropertyDto> CreatePropertyAsync(SavePropertyDto request, CancellationToken cancellationToken) =>
            OnCreatePropertyAsync is not null
                ? OnCreatePropertyAsync(request, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = 100, PropertyCode = "PROP-100", PropertyName = request.PropertyName, ListingStatus = PropertyListingStatuses.Draft });

        public Task<PropertyDto> UpdatePropertyAsync(int propertyId, SavePropertyDto request, CancellationToken cancellationToken) =>
            OnUpdatePropertyAsync is not null
                ? OnUpdatePropertyAsync(propertyId, request, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = request.PropertyCode ?? "PROP-001", PropertyName = request.PropertyName, ListingStatus = PropertyListingStatuses.Draft });

        public Task<PropertyDto> SubmitPropertyForReviewAsync(int propertyId, CancellationToken cancellationToken) =>
            OnSubmitForReviewAsync is not null
                ? OnSubmitForReviewAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", ListingStatus = PropertyListingStatuses.PendingReview });

        public Task<PropertyDto> ApprovePropertyAsync(int propertyId, ApprovePropertyDto? request, CancellationToken cancellationToken) =>
            OnApproveAsync is not null
                ? OnApproveAsync(propertyId, request, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", ListingStatus = PropertyListingStatuses.Approved });

        public Task<PropertyDto> RejectPropertyAsync(int propertyId, RejectPropertyDto request, CancellationToken cancellationToken) =>
            OnRejectAsync is not null
                ? OnRejectAsync(propertyId, request, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", ListingStatus = PropertyListingStatuses.Rejected, RejectionReason = request.RejectionReason });

        public Task<PropertyDto> PublishPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            OnPublishAsync is not null
                ? OnPublishAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", ListingStatus = PropertyListingStatuses.Published });

        public Task<PropertyDto> UnpublishPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            OnUnpublishAsync is not null
                ? OnUnpublishAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", ListingStatus = PropertyListingStatuses.Unpublished });

        public Task<PropertyDto> ArchivePropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            OnArchiveAsync is not null
                ? OnArchiveAsync(propertyId, cancellationToken)
                : Task.FromResult(new PropertyDto { PropertyId = propertyId, PropertyCode = $"PROP-{propertyId:000}", IsActive = false });
    }

    private static PropertyDto MakeProperty(
        int id,
        string code,
        string name,
        string status = PropertyListingStatuses.Draft,
        string type = "Condominium",
        string address = "Makati City",
        string? agentId = null,
        string? description = null) =>
        new()
        {
            PropertyId = id,
            PropertyCode = code,
            PropertyName = name,
            PropertyType = type,
            Address = address,
            Price = 5_000_000m,
            ListingStatus = status,
            AssignedAgentUserId = agentId,
            Description = description,
        };

    [Fact]
    public void GetStatusFilterOptions_ReturnsExpectedOptionsByRole()
    {
        var adminController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = true });
        var agentController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = false });

        var adminOptions = adminController.GetStatusFilterOptions();
        var agentOptions = agentController.GetStatusFilterOptions();

        Assert.Equal(7, adminOptions.Count);
        Assert.Null(adminOptions[0].ApiValue);
        Assert.Equal("All Statuses", adminOptions[0].Label);

        Assert.Equal(3, agentOptions.Count);
        Assert.Null(agentOptions[0].ApiValue);
        Assert.Equal("All Available", agentOptions[0].Label);
    }

    [Fact]
    public void BuildHeaderSubtitle_IncludesCompanyDatabaseAndRoleScope()
    {
        var adminController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = true });
        var agentController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = false });

        Assert.Equal("TenantCRM_B • TenantCRM_B — Administrator portfolio & listing workflow", adminController.BuildHeaderSubtitle());
        Assert.Equal("TenantCRM_B • TenantCRM_B — Approved & published property listings", agentController.BuildHeaderSubtitle());
    }

    [Fact]
    public async Task LoadPropertiesAsync_PopulatesPropertiesAgentsAndFilterQueries()
    {
        string? capturedStatus = "sentinel";
        bool? capturedIncludeInactive = null;

        var gateway = new FakePropertiesApiGateway
        {
            IsAdmin = true,
            OnGetPropertiesAsync = (status, _, _) =>
            {
                capturedStatus = status;
                return Task.FromResult(new List<PropertyDto>
                {
                    MakeProperty(1, "PROP-001", "Azure Tower", PropertyListingStatuses.Draft, agentId: "ag-1", description: "Corner unit"),
                    MakeProperty(2, "PROP-002", "Cedar House", PropertyListingStatuses.Published, type: "House & Lot", address: "Quezon City", agentId: "ag-2"),
                });
            },
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "ag-1", FirstName = "Alex", LastName = "Santos", FullName = "Alex Santos", Email = "agent1@tenantb.test", IsActive = true },
                    new() { Id = "ag-2", FirstName = "Former", LastName = "Rep", FullName = "Former Rep", Email = "former@tenantb.test", IsActive = false },
                });
            },
        };

        var controller = new PropertiesController(gateway);
        var result = await controller.LoadPropertiesAsync(PropertyListingStatuses.Draft);

        Assert.True(result.Succeeded);
        Assert.False(controller.HasLoadError);
        Assert.Equal(PropertyListingStatuses.Draft, capturedStatus);
        Assert.True(capturedIncludeInactive);
        Assert.Equal(2, controller.AllProperties.Count);
        Assert.Equal("Alex Santos", controller.ResolveAgentGridDisplay("ag-1"));
        Assert.Equal("Former Rep (Inactive)", controller.ResolveAgentGridDisplay("ag-2"));
        Assert.Equal("Unassigned", controller.ResolveAgentGridDisplay(null));
        Assert.Equal("Assigned Agent", controller.ResolveAgentGridDisplay("missing-id"));
        Assert.Equal("Alex Santos (agent1@tenantb.test)", controller.ResolveAgentEditorLabel("ag-1"));
        Assert.Equal("Former Rep (former@tenantb.test) (Inactive)", controller.ResolveAgentEditorLabel("ag-2"));

        Assert.Single(controller.FilterProperties("alex"));
        Assert.Single(controller.FilterProperties("corner"));
        Assert.Single(controller.FilterProperties("quezon"));
        Assert.Equal(2, controller.FilterProperties(null).Count);
    }

    [Fact]
    public async Task LoadPropertiesAsync_IgnoresAgentLookupFailureAndHandlesPropertyErrors()
    {
        var gateway = new FakePropertiesApiGateway
        {
            OnGetPropertiesAsync = (_, _, _) => Task.FromResult(new List<PropertyDto>
            {
                MakeProperty(1, "PROP-001", "Azure Tower"),
            }),
            OnGetAgentsAsync = (_, _, _) => Task.FromException<List<AgentDirectoryItemDto>>(new InvalidOperationException("Agents down")),
        };

        var controller = new PropertiesController(gateway);
        var okWithFallback = await controller.LoadPropertiesAsync(null);
        Assert.True(okWithFallback.Succeeded);
        Assert.Single(controller.AllProperties);

        gateway.OnGetPropertiesAsync = (_, _, _) => Task.FromException<List<PropertyDto>>(new ApiClientException("Forbidden", statusCode: 403));
        var apiError = await controller.LoadPropertiesAsync(null);
        Assert.False(apiError.Succeeded);
        Assert.True(controller.HasLoadError);
        Assert.Empty(controller.AllProperties);
        Assert.Equal("Forbidden", apiError.ErrorMessage);
        Assert.Contains("Retry", controller.BuildEmptyStateMessage(isLoading: false, hasStatusFilter: false), StringComparison.OrdinalIgnoreCase);

        gateway.IsAuthenticated = false;
        gateway.OnGetPropertiesAsync = (_, _, _) => Task.FromException<List<PropertyDto>>(new ApiClientException("Unauthorized", statusCode: 401));
        var expired = await controller.LoadPropertiesAsync(null);
        Assert.False(expired.Succeeded);
        Assert.True(expired.SessionExpired);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.IsAuthenticated = true;
        gateway.OnGetPropertiesAsync = (_, _, ct) => Task.FromCanceled<List<PropertyDto>>(ct);
        var canceled = await controller.LoadPropertiesAsync(null, cts.Token);
        Assert.False(canceled.Succeeded);
        Assert.True(canceled.WasCanceled);
    }

    [Theory]
    [InlineData(PropertyListingStatuses.Draft, true, true, false, false, false, true)]
    [InlineData(PropertyListingStatuses.PendingReview, false, false, true, false, false, true)]
    [InlineData(PropertyListingStatuses.Approved, true, false, false, true, false, true)]
    [InlineData(PropertyListingStatuses.Rejected, true, true, false, false, false, true)]
    [InlineData(PropertyListingStatuses.Published, false, false, false, false, true, true)]
    [InlineData(PropertyListingStatuses.Unpublished, true, false, false, true, false, true)]
    public void EvaluateActionState_EnforcesAdminWorkflowMatrix(
        string status,
        bool canEdit,
        bool canSubmit,
        bool canReview,
        bool canPublish,
        bool canUnpublish,
        bool canArchive)
    {
        var controller = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = true });
        var property = MakeProperty(1, "PROP-001", "Test Property", status);

        var state = controller.EvaluateActionState(property, isBusy: false);

        Assert.True(state.CanAdd);
        Assert.True(state.CanViewDetails);
        Assert.Equal(canEdit, state.CanEdit);
        Assert.Equal(canSubmit, state.CanSubmitForReview);
        Assert.Equal(canReview, state.CanApprove);
        Assert.Equal(canReview, state.CanReject);
        Assert.Equal(canPublish, state.CanPublish);
        Assert.Equal(canUnpublish, state.CanUnpublish);
        Assert.Equal(canArchive, state.CanArchive);
    }

    [Fact]
    public void EvaluateActionState_DisablesAdminActionsForAgentAndWhenBusy()
    {
        var agentController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = false });
        var prop = MakeProperty(1, "PROP-001", "Test Property", PropertyListingStatuses.Draft);

        var agentState = agentController.EvaluateActionState(prop, isBusy: false);
        Assert.True(agentState.CanViewDetails);
        Assert.False(agentState.CanAdd);
        Assert.False(agentState.CanEdit);
        Assert.False(agentState.CanSubmitForReview);
        Assert.False(agentState.CanArchive);

        var adminController = new PropertiesController(new FakePropertiesApiGateway { IsAdmin = true });
        var busyState = adminController.EvaluateActionState(prop, isBusy: true);
        Assert.False(busyState.CanRefresh);
        Assert.False(busyState.CanViewDetails);
        Assert.False(busyState.CanAdd);
        Assert.False(busyState.CanEdit);
    }

    [Fact]
    public async Task ExecuteWorkflowActionAsync_ValidatesTransitionsAndDelegatesToGateway()
    {
        var gateway = new FakePropertiesApiGateway { IsAdmin = true };
        var controller = new PropertiesController(gateway);

        var draft = MakeProperty(5, "PROP-005", "Vista", PropertyListingStatuses.Draft);
        var submitResult = await controller.ExecuteWorkflowActionAsync(draft, PropertyWorkflowAction.SubmitForReview);
        Assert.True(submitResult.Succeeded);
        Assert.Equal("Submitted 'PROP-005' for review.", submitResult.SuccessMessage);

        var invalidPublish = await controller.ExecuteWorkflowActionAsync(draft, PropertyWorkflowAction.Publish);
        Assert.False(invalidPublish.Succeeded);
        Assert.Contains("not eligible", invalidPublish.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var approved = MakeProperty(5, "PROP-005", "Vista", PropertyListingStatuses.Approved);
        var publishResult = await controller.ExecuteWorkflowActionAsync(approved, PropertyWorkflowAction.Publish);
        Assert.True(publishResult.Succeeded);
        Assert.Equal("Published property 'PROP-005'.", publishResult.SuccessMessage);

        var published = MakeProperty(5, "PROP-005", "Vista", PropertyListingStatuses.Published);
        var unpublishResult = await controller.ExecuteWorkflowActionAsync(published, PropertyWorkflowAction.Unpublish);
        Assert.True(unpublishResult.Succeeded);
        Assert.Equal("Unpublished property 'PROP-005'.", unpublishResult.SuccessMessage);

        var archiveResult = await controller.ExecuteWorkflowActionAsync(draft, PropertyWorkflowAction.Archive);
        Assert.True(archiveResult.Succeeded);
        Assert.Equal("Archived property 'PROP-005'.", archiveResult.SuccessMessage);

        gateway.IsAdmin = false;
        var nonAdminResult = await controller.ExecuteWorkflowActionAsync(draft, PropertyWorkflowAction.Archive);
        Assert.False(nonAdminResult.Succeeded);
        Assert.Contains("Only Administrators", nonAdminResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AdminMutationsAndDetailsRefresh_EnforceAdminAndSyncCache()
    {
        var gateway = new FakePropertiesApiGateway
        {
            IsAdmin = true,
            OnGetPropertiesAsync = (_, _, _) => Task.FromResult(new List<PropertyDto>
            {
                MakeProperty(7, "PROP-007", "Old Name", PropertyListingStatuses.Draft),
            }),
            OnGetPropertyAsync = (id, _) => Task.FromResult(MakeProperty(id, "PROP-007", "Refreshed Name", PropertyListingStatuses.Approved)),
        };

        var controller = new PropertiesController(gateway);
        await controller.LoadPropertiesAsync(null);

        var fresh = await controller.LoadPropertyDetailsAsync(7);
        Assert.Equal("Refreshed Name", fresh.PropertyName);
        Assert.Equal("Refreshed Name", controller.AllProperties[0].PropertyName);

        var created = await controller.CreatePropertyAsync(new SavePropertyDto { PropertyName = "New Prop", PropertyType = "Condominium", Address = "BGC", Price = 1_000_000m });
        Assert.Equal("PROP-100", created.PropertyCode);

        var updated = await controller.UpdatePropertyAsync(7, new SavePropertyDto { PropertyCode = "PROP-007", PropertyName = "Edited Prop", PropertyType = "Condominium", Address = "BGC", Price = 2_000_000m });
        Assert.Equal("Edited Prop", updated.PropertyName);

        var approved = await controller.ApprovePropertyAsync(7, new ApprovePropertyDto { ReviewNotes = "OK" });
        Assert.Equal(PropertyListingStatuses.Approved, approved.ListingStatus);

        var rejected = await controller.RejectPropertyAsync(7, new RejectPropertyDto { RejectionReason = "Incomplete docs" });
        Assert.Equal(PropertyListingStatuses.Rejected, rejected.ListingStatus);

        gateway.IsAdmin = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.CreatePropertyAsync(new SavePropertyDto { PropertyName = "Blocked" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.UpdatePropertyAsync(7, new SavePropertyDto { PropertyName = "Blocked" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.ApprovePropertyAsync(7, new ApprovePropertyDto()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.RejectPropertyAsync(7, new RejectPropertyDto { RejectionReason = "No" }));
    }

    [Fact]
    public void BuildFooterMessage_CoversErrorFilterAndSubsetStates()
    {
        var gateway = new FakePropertiesApiGateway();
        var controller = new PropertiesController(gateway);

        Assert.Equal("Showing 0 active property record(s).", controller.BuildFooterMessage(0, null));
        Assert.Equal("Showing 0 active property record(s) in 'Draft'.", controller.BuildFooterMessage(0, "Draft"));
    }

    [Fact]
    public async Task BuildFooterMessage_AndEmptyStateMessage_CoverLoadedFilteredAndErrorStates()
    {
        var gateway = new FakePropertiesApiGateway
        {
            IsAdmin = true,
            OnGetPropertiesAsync = (_, _, _) => Task.FromResult(new List<PropertyDto>
            {
                MakeProperty(1, "PROP-001", "Alpha"),
                MakeProperty(2, "PROP-002", "Beta"),
            }),
        };

        var controller = new PropertiesController(gateway);

        Assert.Equal("Loading properties...", controller.BuildEmptyStateMessage(isLoading: true, hasStatusFilter: false));
        Assert.Contains("Add Property", controller.BuildEmptyStateMessage(isLoading: false, hasStatusFilter: false));
        Assert.Equal("No active properties match the selected listing status filter.", controller.BuildEmptyStateMessage(isLoading: false, hasStatusFilter: true));

        gateway.IsAdmin = false;
        Assert.Equal("No Approved or Published property listings are currently available.", controller.BuildEmptyStateMessage(isLoading: false, hasStatusFilter: false));

        gateway.IsAdmin = true;
        await controller.LoadPropertiesAsync(null);
        Assert.Equal("Showing 2 active property record(s).", controller.BuildFooterMessage(2, null));
        Assert.Equal("Showing 2 active property record(s) in 'Draft'.", controller.BuildFooterMessage(2, "Draft"));
        Assert.Equal("Showing 1 of 2 loaded property record(s).", controller.BuildFooterMessage(1, null));
        Assert.Equal("No properties match your search criteria.", controller.BuildEmptyStateMessage(isLoading: false, hasStatusFilter: false));

        gateway.OnGetPropertiesAsync = (_, _, _) => Task.FromException<List<PropertyDto>>(new InvalidOperationException("Boom"));
        var failed = await controller.LoadPropertiesAsync(null);
        Assert.False(failed.Succeeded);
        Assert.True(controller.HasLoadError);
        Assert.Contains("Unexpected error", failed.ErrorMessage);
        Assert.Equal("Unable to load properties.", controller.BuildFooterMessage(0, null));
    }

    [Fact]
    public void BuildWorkflowHint_CoversAllStatusesAndNullAndUnknown()
    {
        Assert.Contains("Select a listing", PropertiesController.BuildWorkflowHint(null));
        Assert.Contains("(Draft)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.Draft)));
        Assert.Contains("(Rejected)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.Rejected)));
        Assert.Contains("(Pending Review)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.PendingReview)));
        Assert.Contains("(Approved)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.Approved)));
        Assert.Contains("(Published)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.Published)));
        Assert.Contains("(Unpublished)", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", PropertyListingStatuses.Unpublished)));
        Assert.Contains("CustomStatus", PropertiesController.BuildWorkflowHint(MakeProperty(1, "P-1", "A", "CustomStatus")));
    }

    [Fact]
    public async Task ExecuteWorkflowActionAsync_HandlesApiErrorSessionExpiredCancellationAndUnexpectedException()
    {
        var gateway = new FakePropertiesApiGateway { IsAdmin = true };
        var controller = new PropertiesController(gateway);
        var approved = MakeProperty(10, "PROP-010", "Skyline", PropertyListingStatuses.Approved);

        gateway.OnPublishAsync = (_, _) => Task.FromException<PropertyDto>(new ApiClientException("Conflict", statusCode: 409));
        var conflict = await controller.ExecuteWorkflowActionAsync(approved, PropertyWorkflowAction.Publish);
        Assert.False(conflict.Succeeded);
        Assert.False(conflict.SessionExpired);
        Assert.False(conflict.WasCanceled);
        Assert.Equal("Conflict", conflict.ErrorMessage);

        gateway.IsAuthenticated = false;
        gateway.OnPublishAsync = (_, _) => Task.FromException<PropertyDto>(new ApiClientException("Expired", statusCode: 401));
        var expired = await controller.ExecuteWorkflowActionAsync(approved, PropertyWorkflowAction.Publish);
        Assert.False(expired.Succeeded);
        Assert.True(expired.SessionExpired);

        gateway.IsAuthenticated = true;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        gateway.OnPublishAsync = (_, ct) => Task.FromCanceled<PropertyDto>(ct);
        var canceled = await controller.ExecuteWorkflowActionAsync(approved, PropertyWorkflowAction.Publish, cts.Token);
        Assert.False(canceled.Succeeded);
        Assert.True(canceled.WasCanceled);

        gateway.OnPublishAsync = (_, _) => Task.FromException<PropertyDto>(new InvalidOperationException("Socket dropped"));
        var unexpected = await controller.ExecuteWorkflowActionAsync(approved, PropertyWorkflowAction.Publish);
        Assert.False(unexpected.Succeeded);
        Assert.Contains("Socket dropped", unexpected.ErrorMessage);
    }

    [Fact]
    public async Task CacheSyncAndAgentLookupEdgeCases_WorkAsExpected()
    {
        bool? capturedIncludeInactive = null;
        var gateway = new FakePropertiesApiGateway
        {
            IsAdmin = false,
            OnGetPropertiesAsync = (_, _, _) => Task.FromResult(new List<PropertyDto>
            {
                MakeProperty(1, "PROP-001", "Alpha", PropertyListingStatuses.Published),
            }),
            OnGetAgentsAsync = (includeInactive, _, _) =>
            {
                capturedIncludeInactive = includeInactive;
                return Task.FromResult(new List<AgentDirectoryItemDto>
                {
                    new() { Id = "email-only", FullName = string.Empty, Email = "only@test.invalid", IsActive = true },
                    new() { Id = "name-only", FullName = "Name Only", Email = string.Empty, IsActive = false },
                });
            },
        };

        var controller = new PropertiesController(gateway);
        await controller.LoadPropertiesAsync(null);

        Assert.False(capturedIncludeInactive);
        Assert.Null(controller.ResolveAgentEditorLabel(null));
        Assert.Null(controller.ResolveAgentEditorLabel("   "));
        Assert.Null(controller.ResolveAgentEditorLabel("unknown-id"));
        Assert.Equal("only@test.invalid", controller.ResolveAgentEditorLabel("email-only"));
        Assert.Equal("Name Only (Inactive)", controller.ResolveAgentEditorLabel("name-only"));

        Assert.True(controller.ReplaceCachedProperty(MakeProperty(1, "PROP-001", "Alpha Updated", PropertyListingStatuses.Published)));
        Assert.Equal("Alpha Updated", controller.AllProperties[0].PropertyName);
        Assert.False(controller.ReplaceCachedProperty(MakeProperty(999, "PROP-999", "Missing", PropertyListingStatuses.Draft)));
    }
}

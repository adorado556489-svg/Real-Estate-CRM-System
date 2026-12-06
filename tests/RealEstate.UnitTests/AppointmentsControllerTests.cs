using RealEstate.desktop.Controllers;
using RealEstate.desktop.Services;
using Xunit;

namespace RealEstate.UnitTests;

public sealed class AppointmentsControllerTests
{
    private sealed class FakeAppointmentsApiGateway : IAppointmentsApiGateway
    {
        public bool IsAdmin { get; set; }
        public bool IsAgent { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public AuthenticatedUserDto? CurrentUser { get; set; } = new() { Id = "ag-1", FirstName = "Alex", LastName = "Santos", Email = "agent1@tenant.test" };
        public AuthenticatedCompanyDto? Company { get; set; } = new() { CompanyId = 2, CompanyName = "TenantCRM_B" };
        public int? ActiveCompanyDatabaseId { get; set; } = 2;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } =
        [
            new TenantDatabaseSummaryDto { CompanyDatabaseId = 2, CompanyName = "TenantCRM_B" },
        ];

        public Func<ViewingAppointmentQuery?, CancellationToken, Task<List<ViewingAppointmentDto>>>? OnGetViewingAppointmentsAsync { get; set; }
        public Func<int, CancellationToken, Task<ViewingAppointmentDto>>? OnGetViewingAppointmentAsync { get; set; }
        public Func<SaveViewingAppointmentDto, CancellationToken, Task<ViewingAppointmentDto>>? OnCreateViewingAppointmentAsync { get; set; }
        public Func<int, SaveViewingAppointmentDto, CancellationToken, Task<ViewingAppointmentDto>>? OnUpdateViewingAppointmentAsync { get; set; }
        public Func<int, CancellationToken, Task<ViewingAppointmentDto>>? OnConfirmViewingAppointmentAsync { get; set; }
        public Func<int, CompleteViewingAppointmentDto?, CancellationToken, Task<ViewingAppointmentDto>>? OnCompleteViewingAppointmentAsync { get; set; }
        public Func<int, CancelViewingAppointmentDto, CancellationToken, Task<ViewingAppointmentDto>>? OnCancelViewingAppointmentAsync { get; set; }
        public Func<int, NoShowViewingAppointmentDto?, CancellationToken, Task<ViewingAppointmentDto>>? OnMarkViewingAppointmentNoShowAsync { get; set; }
        public Func<CancellationToken, Task<List<LeadDto>>>? OnGetLeadsAsync { get; set; }
        public Func<CancellationToken, Task<List<PropertyDto>>>? OnGetPropertiesAsync { get; set; }
        public Func<bool, string?, CancellationToken, Task<List<AgentDirectoryItemDto>>>? OnGetAgentsAsync { get; set; }

        public Task<List<ViewingAppointmentDto>> GetViewingAppointmentsAsync(ViewingAppointmentQuery? query, CancellationToken cancellationToken) =>
            OnGetViewingAppointmentsAsync is not null ? OnGetViewingAppointmentsAsync(query, cancellationToken) : Task.FromResult(new List<ViewingAppointmentDto>());

        public Task<ViewingAppointmentDto> GetViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken) =>
            OnGetViewingAppointmentAsync is not null
                ? OnGetViewingAppointmentAsync(appointmentId, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId));

        public Task<ViewingAppointmentDto> CreateViewingAppointmentAsync(SaveViewingAppointmentDto request, CancellationToken cancellationToken) =>
            OnCreateViewingAppointmentAsync is not null
                ? OnCreateViewingAppointmentAsync(request, cancellationToken)
                : Task.FromResult(MakeAppointment(55, request.LeadId, request.PropertyId));

        public Task<ViewingAppointmentDto> UpdateViewingAppointmentAsync(int appointmentId, SaveViewingAppointmentDto request, CancellationToken cancellationToken) =>
            OnUpdateViewingAppointmentAsync is not null
                ? OnUpdateViewingAppointmentAsync(appointmentId, request, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId, request.LeadId, request.PropertyId));

        public Task<ViewingAppointmentDto> ConfirmViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken) =>
            OnConfirmViewingAppointmentAsync is not null
                ? OnConfirmViewingAppointmentAsync(appointmentId, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId, status: ViewingAppointmentStatuses.Confirmed));

        public Task<ViewingAppointmentDto> CompleteViewingAppointmentAsync(int appointmentId, CompleteViewingAppointmentDto? request, CancellationToken cancellationToken) =>
            OnCompleteViewingAppointmentAsync is not null
                ? OnCompleteViewingAppointmentAsync(appointmentId, request, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId, status: ViewingAppointmentStatuses.Completed));

        public Task<ViewingAppointmentDto> CancelViewingAppointmentAsync(int appointmentId, CancelViewingAppointmentDto request, CancellationToken cancellationToken) =>
            OnCancelViewingAppointmentAsync is not null
                ? OnCancelViewingAppointmentAsync(appointmentId, request, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId, status: ViewingAppointmentStatuses.Cancelled));

        public Task<ViewingAppointmentDto> MarkViewingAppointmentNoShowAsync(int appointmentId, NoShowViewingAppointmentDto? request, CancellationToken cancellationToken) =>
            OnMarkViewingAppointmentNoShowAsync is not null
                ? OnMarkViewingAppointmentNoShowAsync(appointmentId, request, cancellationToken)
                : Task.FromResult(MakeAppointment(appointmentId, status: ViewingAppointmentStatuses.NoShow));

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
            OnGetLeadsAsync is not null ? OnGetLeadsAsync(cancellationToken) : Task.FromResult(new List<LeadDto>());

        public Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken) =>
            OnGetPropertiesAsync is not null ? OnGetPropertiesAsync(cancellationToken) : Task.FromResult(new List<PropertyDto>());

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            OnGetAgentsAsync is not null ? OnGetAgentsAsync(includeInactive, search, cancellationToken) : Task.FromResult(new List<AgentDirectoryItemDto>());
    }

    private static ViewingAppointmentDto MakeAppointment(
        int id,
        int leadId = 1,
        int propertyId = 10,
        string status = ViewingAppointmentStatuses.Scheduled,
        string? agentId = "ag-1",
        string? appointmentCode = null,
        string? notes = null) =>
        new()
        {
            ViewingAppointmentId = id,
            AppointmentCode = appointmentCode ?? $"APT-{id:000}",
            LeadId = leadId,
            PropertyId = propertyId,
            AssignedAgentUserId = agentId ?? string.Empty,
            Status = status,
            Notes = notes,
            ScheduledStartAt = new DateTime(2026, 6, 15, 2, 0, 0, DateTimeKind.Utc),
            ScheduledEndAt = new DateTime(2026, 6, 15, 3, 0, 0, DateTimeKind.Utc),
        };

    [Fact]
    public async Task LoadAppointmentsAndFilter_MatchesLeadPropertyAndCode()
    {
        var gateway = new FakeAppointmentsApiGateway
        {
            OnGetPropertiesAsync = _ => Task.FromResult(new List<PropertyDto>
            {
                new() { PropertyId = 10, PropertyCode = "PROP-010", PropertyName = "Cedar Villa" },
                new() { PropertyId = 11, PropertyCode = "PROP-011", PropertyName = "Skyline Loft" },
            }),
            OnGetViewingAppointmentsAsync = (_, _) => Task.FromResult(new List<ViewingAppointmentDto>
            {
                MakeAppointment(1, leadId: 1, propertyId: 10, appointmentCode: "APT-001"),
                MakeAppointment(2, leadId: 2, propertyId: 11, appointmentCode: "APT-002"),
            }),
        };
        var controller = new AppointmentsController(gateway);

        await controller.LoadSupportingLookupsAsync();
        var loadResult = await controller.LoadAppointmentsAsync(new ViewingAppointmentQuery());
        Assert.True(loadResult.Succeeded);
        Assert.Equal(2, controller.Appointments.Count);

        var byProperty = controller.FilterAppointments("skyline");
        Assert.Single(byProperty);
        Assert.Equal(2, byProperty[0].ViewingAppointmentId);

        var byCode = controller.FilterAppointments("APT-001");
        Assert.Single(byCode);
        Assert.Equal(1, byCode[0].ViewingAppointmentId);
    }

    [Fact]
    public async Task LoadAppointments_SessionExpired401_ReturnsSessionExpired()
    {
        var gateway = new FakeAppointmentsApiGateway
        {
            IsAuthenticated = false,
            OnGetViewingAppointmentsAsync = (_, _) => throw new ApiClientException("Unauthorized", statusCode: 401),
        };
        var controller = new AppointmentsController(gateway);

        var result = await controller.LoadAppointmentsAsync(new ViewingAppointmentQuery());

        Assert.False(result.Succeeded);
        Assert.True(result.SessionExpired);
        Assert.False(controller.HasLoadError);
    }

    [Fact]
    public async Task LoadAppointments_Canceled_ReturnsWasCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var gateway = new FakeAppointmentsApiGateway
        {
            OnGetViewingAppointmentsAsync = (_, ct) => Task.FromCanceled<List<ViewingAppointmentDto>>(ct),
        };
        var controller = new AppointmentsController(gateway);

        var result = await controller.LoadAppointmentsAsync(new ViewingAppointmentQuery(), cts.Token);

        Assert.False(result.Succeeded);
        Assert.True(result.WasCanceled);
        Assert.False(result.SessionExpired);
    }

    [Fact]
    public async Task EvaluateActionState_EnforcesAdminReadOnlyAndClosedLeadConfirmBlock()
    {
        var closedLead = new LeadDto
        {
            LeadId = 5,
            LeadCode = "LD-005",
            FirstName = "Closed",
            LastName = "Buyer",
            LeadType = LeadTypes.Buyer,
            Status = LeadStatuses.Lost,
            IsActive = true,
        };
        var openLead = new LeadDto
        {
            LeadId = 6,
            LeadCode = "LD-006",
            FirstName = "Open",
            LastName = "Buyer",
            LeadType = LeadTypes.Buyer,
            Status = LeadStatuses.Qualified,
            IsActive = true,
        };

        var adminGateway = new FakeAppointmentsApiGateway
        {
            IsAdmin = true,
            IsAgent = false,
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto> { closedLead, openLead }),
        };
        var adminController = new AppointmentsController(adminGateway);
        await adminController.LoadSupportingLookupsAsync();
        var adminState = adminController.EvaluateActionState(MakeAppointment(1, leadId: 6), isBusy: false);

        Assert.True(adminState.CanViewDetails);
        Assert.False(adminState.CanAdd);
        Assert.False(adminState.CanEdit);
        Assert.False(adminState.CanConfirm);
        Assert.False(adminState.CanComplete);
        Assert.False(adminState.CanCancel);

        var agentGateway = new FakeAppointmentsApiGateway
        {
            IsAdmin = false,
            IsAgent = true,
            OnGetLeadsAsync = _ => Task.FromResult(new List<LeadDto> { closedLead, openLead }),
        };
        var agentController = new AppointmentsController(agentGateway);
        await agentController.LoadSupportingLookupsAsync();

        var blockedState = agentController.EvaluateActionState(MakeAppointment(10, leadId: 5, status: ViewingAppointmentStatuses.Scheduled), isBusy: false);
        Assert.False(blockedState.CanConfirm);
        Assert.True(blockedState.CanEdit);
        Assert.Contains("Closed/Lost", blockedState.ActionHint);

        var scheduledOpenState = agentController.EvaluateActionState(MakeAppointment(11, leadId: 6, status: ViewingAppointmentStatuses.Scheduled), isBusy: false);
        Assert.True(scheduledOpenState.CanConfirm);
        Assert.True(scheduledOpenState.CanComplete);

        var completedState = agentController.EvaluateActionState(MakeAppointment(12, leadId: 6, status: ViewingAppointmentStatuses.Completed), isBusy: false);
        Assert.True(completedState.CanViewDetails);
        Assert.False(completedState.CanEdit);
        Assert.False(completedState.CanConfirm);
        Assert.False(completedState.CanCancel);
    }

    [Fact]
    public async Task ConfirmAppointment_ValidatesRoleStatusAndSyncsCache()
    {
        var initial = MakeAppointment(7, status: ViewingAppointmentStatuses.Scheduled);
        var confirmed = MakeAppointment(7, status: ViewingAppointmentStatuses.Confirmed);

        var gateway = new FakeAppointmentsApiGateway
        {
            OnGetViewingAppointmentsAsync = (_, _) => Task.FromResult(new List<ViewingAppointmentDto> { initial }),
            OnConfirmViewingAppointmentAsync = (id, _) =>
            {
                Assert.Equal(7, id);
                return Task.FromResult(confirmed);
            },
        };
        var controller = new AppointmentsController(gateway);
        await controller.LoadAppointmentsAsync(new ViewingAppointmentQuery());

        var result = await controller.ConfirmAppointmentAsync(initial);
        Assert.True(result.Succeeded);
        Assert.Equal(ViewingAppointmentStatuses.Confirmed, result.UpdatedAppointment?.Status);
        Assert.Equal(ViewingAppointmentStatuses.Confirmed, controller.Appointments[0].Status);

        var alreadyConfirmedResult = await controller.ConfirmAppointmentAsync(confirmed);
        Assert.False(alreadyConfirmedResult.Succeeded);
        Assert.Contains("Only Scheduled appointments", alreadyConfirmedResult.ErrorMessage);

        gateway.IsAgent = false;
        gateway.IsAdmin = true;
        var adminAttempt = await controller.ConfirmAppointmentAsync(initial);
        Assert.False(adminAttempt.Succeeded);
        Assert.Contains("Only Agents", adminAttempt.ErrorMessage);
    }

    [Fact]
    public async Task CancelAppointment_RequiresNonEmptyReason()
    {
        var controller = new AppointmentsController(new FakeAppointmentsApiGateway());
        await Assert.ThrowsAsync<ArgumentException>(() => controller.CancelAppointmentAsync(1, "   "));
    }

    [Fact]
    public async Task LoadEditorLookups_ThrowsOnMissingSupportingData()
    {
        var gateway = new FakeAppointmentsApiGateway
        {
            OnGetLeadsAsync = _ => Task.FromException<List<LeadDto>>(new InvalidOperationException("Leads endpoint down")),
        };
        var controller = new AppointmentsController(gateway);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.LoadEditorLookupsAsync(loadLeads: true, loadProperties: true));
    }
}

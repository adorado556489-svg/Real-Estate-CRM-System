using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record AppointmentLeadFilterOption(string Label, int? LeadId)
{
    public override string ToString() => Label;
}

public sealed record AppointmentPropertyFilterOption(string Label, int? PropertyId)
{
    public override string ToString() => Label;
}

public sealed record AppointmentAgentFilterOption(string Label, string? AgentUserId)
{
    public override string ToString() => Label;
}

public sealed record AppointmentActionState(
    bool CanFilter,
    bool CanResetFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanApplyRange,
    bool CanViewDetails,
    bool CanAdd,
    bool CanEdit,
    bool CanConfirm,
    bool CanComplete,
    bool CanNoShow,
    bool CanCancel,
    string ActionHint);

public sealed record AppointmentLookupsResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool AnyUpdated);

public sealed record AppointmentsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<ViewingAppointmentDto> Appointments,
    string? ErrorMessage);

public sealed record AppointmentEditorLookupsResult(
    IReadOnlyList<LeadDto>? Leads,
    IReadOnlyList<PropertyDto>? Properties);

public sealed record AppointmentActionResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    ViewingAppointmentDto? UpdatedAppointment,
    string? SuccessMessage,
    string? ErrorMessage);

internal interface IAppointmentsApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<ViewingAppointmentDto>> GetViewingAppointmentsAsync(ViewingAppointmentQuery? query, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> GetViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> CreateViewingAppointmentAsync(SaveViewingAppointmentDto request, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> UpdateViewingAppointmentAsync(int appointmentId, SaveViewingAppointmentDto request, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> ConfirmViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> CompleteViewingAppointmentAsync(int appointmentId, CompleteViewingAppointmentDto? request, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> CancelViewingAppointmentAsync(int appointmentId, CancelViewingAppointmentDto request, CancellationToken cancellationToken);
    Task<ViewingAppointmentDto> MarkViewingAppointmentNoShowAsync(int appointmentId, NoShowViewingAppointmentDto? request, CancellationToken cancellationToken);

    Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken);
    Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken);
    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Viewing Appointments loading, filtering,
/// lookup synchronization, status transitions, and presentation state.
/// </summary>
public sealed class AppointmentsController
{
    private sealed class CrmApiClientAppointmentsGateway : IAppointmentsApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientAppointmentsGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAdmin => _api.Session.IsAdmin;
        public bool IsAgent => _api.Session.IsAgent;
        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public AuthenticatedUserDto? CurrentUser => _api.Session.User;
        public AuthenticatedCompanyDto? Company => _api.Session.Company;
        public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

        public Task<List<ViewingAppointmentDto>> GetViewingAppointmentsAsync(ViewingAppointmentQuery? query, CancellationToken cancellationToken) =>
            _api.GetViewingAppointmentsAsync(query, cancellationToken);

        public Task<ViewingAppointmentDto> GetViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken) =>
            _api.GetViewingAppointmentAsync(appointmentId, cancellationToken);

        public Task<ViewingAppointmentDto> CreateViewingAppointmentAsync(SaveViewingAppointmentDto request, CancellationToken cancellationToken) =>
            _api.CreateViewingAppointmentAsync(request, cancellationToken);

        public Task<ViewingAppointmentDto> UpdateViewingAppointmentAsync(int appointmentId, SaveViewingAppointmentDto request, CancellationToken cancellationToken) =>
            _api.UpdateViewingAppointmentAsync(appointmentId, request, cancellationToken);

        public Task<ViewingAppointmentDto> ConfirmViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken) =>
            _api.ConfirmViewingAppointmentAsync(appointmentId, cancellationToken);

        public Task<ViewingAppointmentDto> CompleteViewingAppointmentAsync(int appointmentId, CompleteViewingAppointmentDto? request, CancellationToken cancellationToken) =>
            _api.CompleteViewingAppointmentAsync(appointmentId, request, cancellationToken);

        public Task<ViewingAppointmentDto> CancelViewingAppointmentAsync(int appointmentId, CancelViewingAppointmentDto request, CancellationToken cancellationToken) =>
            _api.CancelViewingAppointmentAsync(appointmentId, request, cancellationToken);

        public Task<ViewingAppointmentDto> MarkViewingAppointmentNoShowAsync(int appointmentId, NoShowViewingAppointmentDto? request, CancellationToken cancellationToken) =>
            _api.MarkViewingAppointmentNoShowAsync(appointmentId, request, cancellationToken);

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
            _api.GetLeadsAsync(cancellationToken);

        public Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken) =>
            _api.GetPropertiesAsync(cancellationToken: cancellationToken);

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);
    }

    private readonly IAppointmentsApiGateway _gateway;
    private List<ViewingAppointmentDto> _appointments = [];
    private List<LeadDto> _leads = [];
    private List<PropertyDto> _properties = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<int, LeadDto> _leadLookup = [];
    private Dictionary<int, PropertyDto> _propertyLookup = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public AppointmentsController(CrmApiClient api)
        : this(new CrmApiClientAppointmentsGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal AppointmentsController(IAppointmentsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;
    public bool IsAgent => _gateway.IsAgent;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public IReadOnlyList<ViewingAppointmentDto> Appointments => _appointments;
    public IReadOnlyList<LeadDto> Leads => _leads;
    public IReadOnlyList<PropertyDto> Properties => _properties;
    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyDictionary<int, LeadDto> LeadLookup => _leadLookup;
    public IReadOnlyDictionary<int, PropertyDto> PropertyLookup => _propertyLookup;
    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;

    public bool LeadsLoaded { get; private set; }
    public bool PropertiesLoaded { get; private set; }
    public bool AgentsLoaded { get; private set; }
    public bool HasLoadError { get; private set; }

    public string BuildHeaderSubtitle()
    {
        var company = _gateway.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _gateway.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _gateway.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;

        string dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : dbId.HasValue
                ? $"Database {dbId.Value}"
                : "Tenant Database";

        string scope = IsAdmin
            ? "Company-wide viewing appointments (read-only)"
            : "Viewing appointments assigned to you";

        return $"{companyText} • {dbText} — {scope}";
    }

    public IReadOnlyList<AppointmentLeadFilterOption> BuildLeadFilterOptions()
    {
        var options = new List<AppointmentLeadFilterOption>
        {
            new("All Buyer Leads", null),
        };

        foreach (var lead in _leads.Where(l => LeadTypes.IsBuyer(l.LeadType)))
        {
            options.Add(new AppointmentLeadFilterOption(
                $"{lead.LeadCode} — {lead.FullName} ({lead.Status})",
                lead.LeadId));
        }

        return options;
    }

    public IReadOnlyList<AppointmentPropertyFilterOption> BuildPropertyFilterOptions()
    {
        var options = new List<AppointmentPropertyFilterOption>
        {
            new("All Properties", null),
        };

        foreach (var prop in _properties)
        {
            options.Add(new AppointmentPropertyFilterOption(
                $"{prop.PropertyCode} — {prop.PropertyName}",
                prop.PropertyId));
        }

        return options;
    }

    public IReadOnlyList<AppointmentAgentFilterOption> BuildAgentFilterOptions()
    {
        var options = new List<AppointmentAgentFilterOption>
        {
            new("All Agents", null),
        };

        foreach (var agent in _agents)
        {
            string label = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                label = $"{label} (Inactive)";
            }

            options.Add(new AppointmentAgentFilterOption(label, agent.Id));
        }

        return options;
    }

    public async Task<AppointmentLookupsResult> LoadSupportingLookupsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var leadsTask = TryLoadSafeAsync(() => _gateway.GetLeadsAsync(cancellationToken), cancellationToken);
            var propsTask = TryLoadSafeAsync(() => _gateway.GetPropertiesAsync(cancellationToken), cancellationToken);
            var agentsTask = TryLoadSafeAsync(() => _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken), cancellationToken);
            await Task.WhenAll(leadsTask, propsTask, agentsTask);

            bool anyUpdated = false;

            if (leadsTask.Result is { } leads)
            {
                _leads = leads;
                _leadLookup = leads.ToDictionary(l => l.LeadId);
                LeadsLoaded = true;
                anyUpdated = true;
            }

            if (propsTask.Result is { } props)
            {
                _properties = props;
                _propertyLookup = props.ToDictionary(p => p.PropertyId);
                PropertiesLoaded = true;
                anyUpdated = true;
            }

            if (agentsTask.Result is { } agents)
            {
                _agents = agents;
                _agentLookup = agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                AgentsLoaded = true;
                anyUpdated = true;
            }

            return new AppointmentLookupsResult(true, false, false, anyUpdated);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AppointmentLookupsResult(false, true, false, false);
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            return new AppointmentLookupsResult(false, false, true, false);
        }
    }

    public async Task<AppointmentsLoadResult> LoadAppointmentsAsync(
        ViewingAppointmentQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        HasLoadError = false;

        try
        {
            var items = await _gateway.GetViewingAppointmentsAsync(query, cancellationToken);
            _appointments = items ?? [];
            HasLoadError = false;
            return new AppointmentsLoadResult(true, false, false, _appointments, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AppointmentsLoadResult(false, true, false, _appointments, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new AppointmentsLoadResult(false, false, true, _appointments, null);
            }

            _appointments = [];
            HasLoadError = true;
            return new AppointmentsLoadResult(false, false, false, _appointments, ex.Message);
        }
        catch (Exception ex)
        {
            _appointments = [];
            HasLoadError = true;
            return new AppointmentsLoadResult(
                false,
                false,
                false,
                _appointments,
                $"Unexpected error while loading viewing appointments: {ex.Message}");
        }
    }

    public IReadOnlyList<ViewingAppointmentDto> FilterAppointments(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _appointments.ToList();
        }

        return _appointments
            .Where(item => MatchesSearch(item, query))
            .ToList();
    }

    public string FormatCompactLeadDisplay(int leadId)
    {
        if (_leadLookup.TryGetValue(leadId, out var lead))
        {
            return $"{lead.LeadCode} — {lead.FullName} ({lead.Status})";
        }

        return LeadsLoaded
            ? $"Lead #{leadId} (Reassigned / Archived)"
            : $"Lead #{leadId}";
    }

    public string FormatCompactPropertyDisplay(int propertyId)
    {
        if (_propertyLookup.TryGetValue(propertyId, out var prop))
        {
            return $"{prop.PropertyCode} — {prop.PropertyName}";
        }

        return PropertiesLoaded
            ? $"Property #{propertyId} (Unavailable)"
            : $"Property #{propertyId}";
    }

    public string ResolveAgentDisplay(
        string? assignedAgentUserId,
        string unassignedText = "Unassigned",
        string fallbackText = "Company Agent")
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return unassignedText;
        }

        string trimmedId = assignedAgentUserId.Trim();
        var currentUser = _gateway.CurrentUser;
        if (_agentLookup.TryGetValue(trimmedId, out var agent))
        {
            string baseLabel = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                baseLabel = $"{baseLabel} (Inactive)";
            }

            if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
            {
                return $"{baseLabel} (You)";
            }

            return baseLabel;
        }

        if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(currentUser.FullName)
                ? "You"
                : $"{currentUser.FullName} (You)";
        }

        return fallbackText;
    }

    public string BuildFooterMessage(int visibleCount, bool isLoading)
    {
        if (isLoading)
        {
            return "Loading viewing appointments from API...";
        }

        if (HasLoadError)
        {
            return "Unable to load viewing appointments.";
        }

        if (_appointments.Count == 0)
        {
            return "0 viewing appointments";
        }

        string searchNote = visibleCount != _appointments.Count
            ? $" ({visibleCount} matching page search)"
            : string.Empty;
        string lookupNote = (!LeadsLoaded || !PropertiesLoaded)
            ? " • Waiting for Lead/Property lookups..."
            : string.Empty;

        return $"Showing {_appointments.Count} viewing appointment(s){searchNote}{lookupNote}";
    }

    public string BuildEmptyStateMessage(bool isLoading, bool hasFilters)
    {
        if (isLoading)
        {
            return "Loading viewing appointments...";
        }

        if (HasLoadError)
        {
            return "Unable to load viewing appointments. Use Retry above to try again.";
        }

        if (_appointments.Count == 0)
        {
            if (hasFilters)
            {
                return "No viewing appointments match the selected filters.";
            }

            return IsAgent
                ? "No viewing appointments assigned to you yet. Click 'Schedule Appointment' to book one."
                : "No viewing appointments found in this tenant database.";
        }

        return "No loaded viewing appointments match your search text.";
    }

    public AppointmentActionState EvaluateActionState(ViewingAppointmentDto? selected, bool isBusy)
    {
        bool hasSelection = selected is not null;
        bool isActive = IsAgent && selected is not null && ViewingAppointmentStatuses.IsActiveSchedulingStatus(selected.Status);
        bool isScheduled = IsAgent && selected is not null && ViewingAppointmentStatuses.IsScheduled(selected.Status);
        bool leadKnownClosedOrLost = selected is not null &&
                                     _leadLookup.TryGetValue(selected.LeadId, out var lead) &&
                                     LeadStatuses.IsClosedOrLost(lead.Status);

        return new AppointmentActionState(
            CanFilter: !isBusy,
            CanResetFilters: !isBusy,
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanApplyRange: !isBusy,
            CanViewDetails: !isBusy && hasSelection,
            CanAdd: !isBusy && IsAgent,
            CanEdit: !isBusy && isActive,
            CanConfirm: !isBusy && isScheduled && !leadKnownClosedOrLost,
            CanComplete: !isBusy && isActive,
            CanNoShow: !isBusy && isActive,
            CanCancel: !isBusy && isActive,
            ActionHint: BuildActionHint(selected));
    }

    public string BuildActionHint(ViewingAppointmentDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Administrator view is read-only. Select a viewing appointment to inspect details."
                : "Select a viewing appointment to inspect details, edit, confirm, or record an outcome.";
        }

        if (!IsAgent)
        {
            return "Administrator view is read-only for viewing appointments. Double-click any row or click View Details to inspect.";
        }

        string statusLabel = ViewingAppointmentStatuses.ToDisplayLabel(selected.Status);
        if (ViewingAppointmentStatuses.IsTerminal(selected.Status))
        {
            return $"Appointment #{selected.ViewingAppointmentId} is {statusLabel}. Completed, Cancelled, and No-Show appointments are read-only.";
        }

        if (_leadLookup.TryGetValue(selected.LeadId, out var lead) && LeadStatuses.IsClosedOrLost(lead.Status))
        {
            return $"Lead '{lead.LeadCode}' is '{lead.Status}'. Confirm is blocked while Closed/Lost; Edit requires choosing another open Buyer lead, or Complete/Cancel/No-Show.";
        }

        if (ViewingAppointmentStatuses.IsScheduled(selected.Status))
        {
            return $"Appointment #{selected.ViewingAppointmentId} is Scheduled — edit details, Confirm booking, or mark Complete / No-Show / Cancel.";
        }

        return $"Appointment #{selected.ViewingAppointmentId} is Confirmed — reschedule via Edit, or mark Complete / No-Show / Cancel.";
    }

    public bool ReplaceCachedAppointment(ViewingAppointmentDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _appointments.FindIndex(x => x.ViewingAppointmentId == updated.ViewingAppointmentId);
        if (idx < 0)
        {
            return false;
        }

        _appointments[idx] = updated;
        return true;
    }

    public async Task<ViewingAppointmentDto> LoadAppointmentDetailsAsync(
        int appointmentId,
        CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetViewingAppointmentAsync(appointmentId, cancellationToken);
        ReplaceCachedAppointment(fresh);
        return fresh;
    }

    public async Task<AppointmentEditorLookupsResult> LoadEditorLookupsAsync(
        bool loadLeads,
        bool loadProperties,
        CancellationToken cancellationToken = default)
    {
        Task<List<LeadDto>>? leadsTask = loadLeads ? _gateway.GetLeadsAsync(cancellationToken) : null;
        Task<List<PropertyDto>>? propertiesTask = loadProperties ? _gateway.GetPropertiesAsync(cancellationToken) : null;

        if (leadsTask is not null && propertiesTask is not null)
        {
            await Task.WhenAll(leadsTask, propertiesTask);
        }
        else if (leadsTask is not null)
        {
            await leadsTask;
        }
        else if (propertiesTask is not null)
        {
            await propertiesTask;
        }

        IReadOnlyList<LeadDto>? loadedLeads = null;
        if (leadsTask is not null)
        {
            _leads = leadsTask.Result ?? [];
            _leadLookup = _leads.ToDictionary(l => l.LeadId);
            LeadsLoaded = true;
            loadedLeads = _leads;
        }

        IReadOnlyList<PropertyDto>? loadedProps = null;
        if (propertiesTask is not null)
        {
            _properties = propertiesTask.Result ?? [];
            _propertyLookup = _properties.ToDictionary(p => p.PropertyId);
            PropertiesLoaded = true;
            loadedProps = _properties;
        }

        return new AppointmentEditorLookupsResult(loadedLeads, loadedProps);
    }

    public Task<ViewingAppointmentDto> CreateAppointmentAsync(
        SaveViewingAppointmentDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can schedule or modify viewing appointments.");
        return _gateway.CreateViewingAppointmentAsync(request, cancellationToken);
    }

    public Task<ViewingAppointmentDto> UpdateAppointmentAsync(
        int appointmentId,
        SaveViewingAppointmentDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can schedule or modify viewing appointments.");
        return _gateway.UpdateViewingAppointmentAsync(appointmentId, request, cancellationToken);
    }

    public async Task<AppointmentActionResult> ConfirmAppointmentAsync(
        ViewingAppointmentDto appointment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        if (!IsAgent)
        {
            return new AppointmentActionResult(false, false, false, null, null, "Only Agents can confirm viewing appointments.");
        }

        if (!ViewingAppointmentStatuses.IsScheduled(appointment.Status))
        {
            return new AppointmentActionResult(
                false,
                false,
                false,
                null,
                null,
                $"Only Scheduled appointments can be confirmed. Current status: '{ViewingAppointmentStatuses.ToDisplayLabel(appointment.Status)}'.");
        }

        try
        {
            var updated = await _gateway.ConfirmViewingAppointmentAsync(appointment.ViewingAppointmentId, cancellationToken);
            ReplaceCachedAppointment(updated);
            return new AppointmentActionResult(
                true,
                false,
                false,
                updated,
                $"Confirmed viewing appointment #{updated.ViewingAppointmentId}.",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AppointmentActionResult(false, true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new AppointmentActionResult(false, false, true, null, null, null);
            }

            return new AppointmentActionResult(false, false, false, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new AppointmentActionResult(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    public Task<ViewingAppointmentDto> CompleteAppointmentAsync(
        int appointmentId,
        string? outcomeNotes,
        CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can transition viewing appointment statuses.");
        return _gateway.CompleteViewingAppointmentAsync(
            appointmentId,
            new CompleteViewingAppointmentDto { OutcomeNotes = outcomeNotes },
            cancellationToken);
    }

    public Task<ViewingAppointmentDto> CancelAppointmentAsync(
        int appointmentId,
        string cancellationReason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cancellationReason))
        {
            throw new ArgumentException("Cancellation reason is required.", nameof(cancellationReason));
        }

        EnsureAgent("Only Agents can transition viewing appointment statuses.");
        return _gateway.CancelViewingAppointmentAsync(
            appointmentId,
            new CancelViewingAppointmentDto { CancellationReason = cancellationReason.Trim() },
            cancellationToken);
    }

    public Task<ViewingAppointmentDto> MarkNoShowAsync(
        int appointmentId,
        string? outcomeNotes,
        CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can transition viewing appointment statuses.");
        return _gateway.MarkViewingAppointmentNoShowAsync(
            appointmentId,
            new NoShowViewingAppointmentDto { OutcomeNotes = outcomeNotes },
            cancellationToken);
    }

    private bool MatchesSearch(ViewingAppointmentDto item, string query)
    {
        string leadText = FormatCompactLeadDisplay(item.LeadId);
        string propText = FormatCompactPropertyDisplay(item.PropertyId);
        string agentText = ResolveAgentDisplay(item.AssignedAgentUserId);

        return (!string.IsNullOrWhiteSpace(item.AppointmentCode) && item.AppointmentCode.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               leadText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               propText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               agentText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               ViewingAppointmentStatuses.ToDisplayLabel(item.Status).Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(item.Notes) && item.Notes.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(item.OutcomeNotes) && item.OutcomeNotes.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(item.CancellationReason) && item.CancellationReason.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void EnsureAgent(string message)
    {
        if (!IsAgent)
        {
            throw new InvalidOperationException(message);
        }
    }

    private async Task<T?> TryLoadSafeAsync<T>(Func<Task<T>> loader, CancellationToken ct) where T : class
    {
        try
        {
            return await loader();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}

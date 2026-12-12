using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record FollowUpLeadFilterOption(string Label, int? LeadId)
{
    public override string ToString() => Label;
}

public sealed record FollowUpAgentFilterOption(string Label, string? AgentUserId)
{
    public override string ToString() => Label;
}

public sealed record FollowUpAgendaLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsValidationError,
    PaginatedFollowUpAgendaDto? Agenda,
    IReadOnlyList<FollowUpAgendaItemDto> PageItems,
    string? ErrorMessage);

public sealed record FollowUpLookupsLoadResult(
    bool LeadsLoaded,
    bool AgentsUpdated,
    bool WasCanceled,
    bool SessionExpired);

public sealed record FollowUpDetailLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    FollowUpActivityDto? FollowUp,
    string? ErrorMessage);

public sealed record FollowUpLeadsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<LeadDto> Leads,
    string? ErrorMessage);

public sealed record FollowUpMutationResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    FollowUpActivityDto? FollowUp,
    string? SuccessMessage,
    string? ErrorMessage,
    ApiClientException? ApiError = null);

public sealed record FollowUpActionState(
    bool CanRefresh,
    bool CanRetry,
    bool CanEditFilters,
    bool CanViewDetails,
    bool CanAdd,
    bool CanEdit,
    bool CanMarkCompleted,
    bool CanMarkPending,
    bool CanMarkCancelled,
    bool CanDelete,
    string ActionHint);

internal interface IFollowUpsApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<PaginatedFollowUpAgendaDto> GetFollowUpAgendaAsync(
        FollowUpAgendaQuery? query,
        CancellationToken cancellationToken);

    Task<FollowUpActivityDto> GetFollowUpAsync(
        int leadId,
        int followUpId,
        CancellationToken cancellationToken);

    Task<FollowUpActivityDto> CreateFollowUpAsync(
        int leadId,
        SaveFollowUpActivityDto request,
        CancellationToken cancellationToken);

    Task<FollowUpActivityDto> UpdateFollowUpAsync(
        int leadId,
        int followUpId,
        SaveFollowUpActivityDto request,
        CancellationToken cancellationToken);

    Task<FollowUpActivityDto> UpdateFollowUpStatusAsync(
        int leadId,
        int followUpId,
        string status,
        CancellationToken cancellationToken);

    Task DeleteFollowUpAsync(
        int leadId,
        int followUpId,
        CancellationToken cancellationToken);

    Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken);

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken);
}

internal sealed class FollowUpsApiGateway : IFollowUpsApiGateway
{
    private readonly CrmApiClient _api;

    public FollowUpsApiGateway(CrmApiClient api)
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

    public Task<PaginatedFollowUpAgendaDto> GetFollowUpAgendaAsync(
        FollowUpAgendaQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetFollowUpAgendaAsync(query, cancellationToken);

    public Task<FollowUpActivityDto> GetFollowUpAsync(
        int leadId,
        int followUpId,
        CancellationToken cancellationToken) =>
        _api.GetFollowUpAsync(leadId, followUpId, cancellationToken);

    public Task<FollowUpActivityDto> CreateFollowUpAsync(
        int leadId,
        SaveFollowUpActivityDto request,
        CancellationToken cancellationToken) =>
        _api.CreateFollowUpAsync(leadId, request, cancellationToken);

    public Task<FollowUpActivityDto> UpdateFollowUpAsync(
        int leadId,
        int followUpId,
        SaveFollowUpActivityDto request,
        CancellationToken cancellationToken) =>
        _api.UpdateFollowUpAsync(leadId, followUpId, request, cancellationToken);

    public Task<FollowUpActivityDto> UpdateFollowUpStatusAsync(
        int leadId,
        int followUpId,
        string status,
        CancellationToken cancellationToken) =>
        _api.UpdateFollowUpStatusAsync(leadId, followUpId, status, cancellationToken);

    public Task DeleteFollowUpAsync(
        int leadId,
        int followUpId,
        CancellationToken cancellationToken) =>
        _api.DeleteFollowUpAsync(leadId, followUpId, cancellationToken);

    public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
        _api.GetLeadsAsync(cancellationToken);

    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken) =>
        _api.GetAgentsAsync(includeInactive, search, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating cross-Lead follow-up agenda loading, filtering,
/// supporting lookups, status/CRUD mutations, and presentation state between
/// <see cref="IFollowUpsApiGateway"/> and <see cref="Views.FollowUpsView"/>.
/// </summary>
public sealed class FollowUpsController
{
    private readonly IFollowUpsApiGateway _gateway;
    private List<FollowUpAgendaItemDto> _pageItems = [];
    private List<LeadDto> _leads = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public FollowUpsController(CrmApiClient api)
        : this(new FollowUpsApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal FollowUpsController(IFollowUpsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAgent => _gateway.IsAgent;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public PaginatedFollowUpAgendaDto? LastAgenda { get; private set; }

    public IReadOnlyList<FollowUpAgendaItemDto> PageItems => _pageItems;

    public IReadOnlyList<LeadDto> Leads => _leads;

    public bool LeadsLoaded { get; private set; }

    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;

    public int CurrentPage { get; set; } = FollowUpAgendaQuery.DefaultPage;

    public int PageSize { get; set; } = FollowUpAgendaQuery.DefaultPageSize;

    public bool HasLoadError { get; private set; }

    public static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

    public static string GetScheduleIndicator(
        string? status,
        DateTime dueDateUtc,
        DateTime? utcNow = null,
        DateTime? localToday = null)
    {
        if (!FollowUpStatuses.IsPending(status))
        {
            return "—";
        }

        DateTime utc = NormalizeUtc(dueDateUtc);
        if (utc < (utcNow ?? DateTime.UtcNow))
        {
            return "Overdue";
        }

        DateTime today = (localToday ?? DateTime.Now).Date;
        return utc.ToLocalTime().Date == today ? "Due Today" : "Upcoming";
    }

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
            ? "Company-wide cross-lead follow-up agenda"
            : "Follow-up agenda for your assigned active leads";

        return $"{companyText} • {dbText} — {scope}";
    }

    public IReadOnlyList<FollowUpLeadFilterOption> GetLeadFilterOptions()
    {
        var options = new List<FollowUpLeadFilterOption>(_leads.Count + 1)
        {
            new("All Leads", null),
        };

        foreach (var lead in _leads)
        {
            options.Add(new FollowUpLeadFilterOption(
                $"{lead.LeadCode} — {lead.FullName} ({lead.Status})",
                lead.LeadId));
        }

        return options;
    }

    public IReadOnlyList<FollowUpAgentFilterOption> GetAgentFilterOptions()
    {
        var options = new List<FollowUpAgentFilterOption>(_agents.Count + 1)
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

            options.Add(new FollowUpAgentFilterOption(label, agent.Id));
        }

        return options;
    }

    public string ResolveAgentDisplay(
        string? agentUserId,
        string unassignedText = "Unassigned",
        string fallbackText = "Company Agent")
    {
        if (string.IsNullOrWhiteSpace(agentUserId))
        {
            return unassignedText;
        }

        string trimmedId = agentUserId.Trim();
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

    public IReadOnlyList<FollowUpAgendaItemDto> FilterPageItems(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _pageItems.ToList();
        }

        return _pageItems
            .Where(item =>
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.Description) && item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                item.LeadCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LeadFullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LeadType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LeadStatus.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                ResolveAgentDisplay(item.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public bool TryUpdateCachedItem(FollowUpAgendaItemDto updatedItem)
    {
        ArgumentNullException.ThrowIfNull(updatedItem);

        int idx = _pageItems.FindIndex(x => x.FollowUpActivityId == updatedItem.FollowUpActivityId);
        if (idx < 0)
        {
            return false;
        }

        _pageItems[idx] = updatedItem;
        return true;
    }

    public FollowUpActionState EvaluateActionState(FollowUpAgendaItemDto? selected, bool isBusy)
    {
        bool hasSelection = selected is not null;
        bool parentClosedOrLost = selected is not null && LeadStatuses.IsClosedOrLost(selected.LeadStatus);
        bool canWrite = IsAgent && hasSelection && !parentClosedOrLost && !isBusy;

        return new FollowUpActionState(
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanEditFilters: !isBusy,
            CanViewDetails: !isBusy && hasSelection,
            CanAdd: !isBusy && IsAgent,
            CanEdit: canWrite,
            CanMarkCompleted: canWrite && !FollowUpStatuses.IsCompleted(selected!.Status),
            CanMarkPending: canWrite && !FollowUpStatuses.IsPending(selected!.Status),
            CanMarkCancelled: canWrite && !FollowUpStatuses.IsCancelled(selected!.Status),
            CanDelete: canWrite,
            ActionHint: BuildActionHint(selected));
    }

    public string BuildActionHint(FollowUpAgendaItemDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Administrator view is read-only. Select a follow-up activity to inspect details."
                : "Select a follow-up activity to inspect details, edit, update status, or delete.";
        }

        if (!IsAgent)
        {
            return "Administrator view is read-only for follow-up activities. Double-click any row or click View Details to inspect.";
        }

        if (LeadStatuses.IsClosedOrLost(selected.LeadStatus))
        {
            return $"Related Lead '{selected.LeadCode}' has status '{selected.LeadStatus}'. Follow-up modifications are blocked while Closed or Lost.";
        }

        string urgency = GetScheduleIndicator(selected.Status, selected.DueDate);
        string urgencySuffix = urgency is "Overdue" or "Due Today" ? $" ({urgency})" : string.Empty;
        return $"{selected.Title} — {selected.Status}{urgencySuffix} • Lead {selected.LeadCode}.";
    }

    public async Task<FollowUpLookupsLoadResult> LoadSupportingLookupsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var leadsTask = TryLoadLeadsSafeAsync(cancellationToken);
            var agentsTask = TryLoadAgentsSafeAsync(cancellationToken);
            await Task.WhenAll(leadsTask, agentsTask);

            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpLookupsLoadResult(
                    LeadsLoaded: false,
                    AgentsUpdated: false,
                    WasCanceled: true,
                    SessionExpired: false);
            }

            bool agentsUpdated = false;
            if (agentsTask.Result is not null)
            {
                _agents = agentsTask.Result;
                _agentLookup = _agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                agentsUpdated = true;
            }

            bool leadsLoaded = false;
            if (leadsTask.Result is not null)
            {
                _leads = leadsTask.Result;
                LeadsLoaded = true;
                leadsLoaded = true;
            }

            return new FollowUpLookupsLoadResult(
                LeadsLoaded: leadsLoaded,
                AgentsUpdated: agentsUpdated,
                WasCanceled: false,
                SessionExpired: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpLookupsLoadResult(false, false, WasCanceled: true, SessionExpired: false);
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            return new FollowUpLookupsLoadResult(false, false, WasCanceled: false, SessionExpired: true);
        }
    }

    public async Task<FollowUpAgendaLoadResult> LoadAgendaAsync(
        FollowUpAgendaQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.DueFromUtc.HasValue && query.DueToUtc.HasValue && query.DueFromUtc.Value > query.DueToUtc.Value)
        {
            return new FollowUpAgendaLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: true,
                Agenda: LastAgenda,
                PageItems: _pageItems,
                ErrorMessage: "Due 'From' date cannot be later than 'To' date.");
        }

        HasLoadError = false;

        try
        {
            var effectiveQuery = new FollowUpAgendaQuery
            {
                Status = query.Status,
                OverdueOnly = query.OverdueOnly,
                TodayOnly = query.TodayOnly,
                DueFromUtc = query.DueFromUtc,
                DueToUtc = query.DueToUtc,
                LeadId = query.LeadId,
                AssignedAgentUserId = IsAdmin ? query.AssignedAgentUserId : null,
                Page = query.Page <= 0 ? FollowUpAgendaQuery.DefaultPage : query.Page,
                PageSize = Math.Clamp(
                    query.PageSize <= 0 ? FollowUpAgendaQuery.DefaultPageSize : query.PageSize,
                    1,
                    FollowUpAgendaQuery.MaxPageSize),
            };

            var result = await _gateway.GetFollowUpAgendaAsync(effectiveQuery, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpAgendaLoadResult(false, WasCanceled: true, false, false, LastAgenda, _pageItems, null);
            }

            LastAgenda = result;
            CurrentPage = Math.Max(1, result.Page);
            PageSize = Math.Clamp(result.PageSize, 1, FollowUpAgendaQuery.MaxPageSize);
            _pageItems = result.Items.ToList();
            HasLoadError = false;

            return new FollowUpAgendaLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                Agenda: result,
                PageItems: _pageItems,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpAgendaLoadResult(false, WasCanceled: true, false, false, LastAgenda, _pageItems, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpAgendaLoadResult(false, false, SessionExpired: true, false, LastAgenda, _pageItems, null);
            }

            _pageItems = [];
            HasLoadError = true;
            return new FollowUpAgendaLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                Agenda: LastAgenda,
                PageItems: _pageItems,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            _pageItems = [];
            HasLoadError = true;
            return new FollowUpAgendaLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                Agenda: LastAgenda,
                PageItems: _pageItems,
                ErrorMessage: $"Unexpected error while loading follow-ups: {ex.Message}");
        }
    }

    public async Task<FollowUpDetailLoadResult> LoadFollowUpDetailAsync(
        int leadId,
        int followUpId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var fresh = await _gateway.GetFollowUpAsync(leadId, followUpId, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpDetailLoadResult(false, WasCanceled: true, false, null, null);
            }

            return new FollowUpDetailLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: fresh,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpDetailLoadResult(false, WasCanceled: true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpDetailLoadResult(false, false, SessionExpired: true, null, null);
            }

            return new FollowUpDetailLoadResult(false, false, false, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new FollowUpDetailLoadResult(
                false,
                false,
                false,
                null,
                $"Unexpected error while loading follow-up details: {ex.Message}");
        }
    }

    public async Task<FollowUpLeadsLoadResult> LoadLeadsForEditorAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var leads = await _gateway.GetLeadsAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpLeadsLoadResult(false, WasCanceled: true, false, _leads, null);
            }

            _leads = leads ?? [];
            LeadsLoaded = true;
            return new FollowUpLeadsLoadResult(true, false, false, _leads, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpLeadsLoadResult(false, WasCanceled: true, false, _leads, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpLeadsLoadResult(false, false, SessionExpired: true, _leads, null);
            }

            return new FollowUpLeadsLoadResult(false, false, false, _leads, ex.Message);
        }
        catch (Exception)
        {
            return new FollowUpLeadsLoadResult(
                false,
                false,
                false,
                _leads,
                InputValidation.FriendlyUnexpectedLoadError("assigned leads"));
        }
    }

    public async Task<FollowUpMutationResult> SaveFollowUpAsync(
        int leadId,
        int? existingFollowUpId,
        SaveFollowUpActivityDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAgent)
        {
            return new FollowUpMutationResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: null,
                SuccessMessage: null,
                ErrorMessage: "Only Agents can create or modify follow-up activities.");
        }

        try
        {
            var saved = existingFollowUpId.HasValue
                ? await _gateway.UpdateFollowUpAsync(leadId, existingFollowUpId.Value, request, cancellationToken)
                : await _gateway.CreateFollowUpAsync(leadId, request, cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            string message = existingFollowUpId.HasValue
                ? $"Updated follow-up '{saved.Title}' ({saved.Status})."
                : $"Scheduled follow-up '{saved.Title}'.";

            return new FollowUpMutationResult(true, false, false, saved, message, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new FollowUpMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception)
        {
            return new FollowUpMutationResult(
                false,
                false,
                false,
                null,
                null,
                InputValidation.FriendlyUnexpectedSaveError("saving this follow-up activity"));
        }
    }

    public async Task<FollowUpMutationResult> UpdateFollowUpStatusAsync(
        FollowUpAgendaItemDto item,
        string targetStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!IsAgent ||
            LeadStatuses.IsClosedOrLost(item.LeadStatus) ||
            string.Equals(item.Status, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            return new FollowUpMutationResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: null,
                SuccessMessage: null,
                ErrorMessage: "This follow-up status transition is not permitted.");
        }

        try
        {
            var updated = await _gateway.UpdateFollowUpStatusAsync(
                item.LeadId,
                item.FollowUpActivityId,
                targetStatus,
                cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            return new FollowUpMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: updated,
                SuccessMessage: $"Marked '{updated.Title}' as {updated.Status}.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new FollowUpMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception ex)
        {
            return new FollowUpMutationResult(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    public async Task<FollowUpMutationResult> DeleteFollowUpAsync(
        FollowUpAgendaItemDto item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!ActionConfirmationPolicy.CanExecutePermanentDelete(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(item.LeadStatus),
                requiresPendingStatus: false,
                recordStatus: item.Status,
                out string? blockedReason))
        {
            return new FollowUpMutationResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: null,
                SuccessMessage: null,
                ErrorMessage: blockedReason ?? "This follow-up activity cannot be deleted.");
        }

        try
        {
            await _gateway.DeleteFollowUpAsync(item.LeadId, item.FollowUpActivityId, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            if (_pageItems.Count <= 1 && CurrentPage > 1)
            {
                CurrentPage--;
            }

            return new FollowUpMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                FollowUp: null,
                SuccessMessage: $"Deleted follow-up '{item.Title}'.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new FollowUpMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new FollowUpMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new FollowUpMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception ex)
        {
            return new FollowUpMutationResult(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    private async Task<List<LeadDto>?> TryLoadLeadsSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _gateway.GetLeadsAsync(ct);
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

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentsSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, ct);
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

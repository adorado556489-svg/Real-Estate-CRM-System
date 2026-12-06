using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record PropertyStatusFilterOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public enum PropertyWorkflowAction
{
    SubmitForReview,
    Publish,
    Unpublish,
    Archive,
}

public sealed record PropertyActionState(
    bool CanRefresh,
    bool CanRetry,
    bool CanChangeStatusFilter,
    bool CanViewDetails,
    bool CanAdd,
    bool CanEdit,
    bool CanSubmitForReview,
    bool CanApprove,
    bool CanReject,
    bool CanPublish,
    bool CanUnpublish,
    bool CanArchive,
    string WorkflowHint);

public sealed record PropertyLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<PropertyDto> Properties,
    IReadOnlyList<AgentDirectoryItemDto> Agents,
    IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup,
    string? ErrorMessage);

public sealed record PropertyWorkflowResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PropertyDto? UpdatedProperty,
    string? SuccessMessage,
    string? ErrorMessage);

internal interface IPropertiesApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken cancellationToken);
    Task<PropertyDto> GetPropertyAsync(int propertyId, CancellationToken cancellationToken);
    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);
    Task<PropertyDto> CreatePropertyAsync(SavePropertyDto request, CancellationToken cancellationToken);
    Task<PropertyDto> UpdatePropertyAsync(int propertyId, SavePropertyDto request, CancellationToken cancellationToken);
    Task<PropertyDto> SubmitPropertyForReviewAsync(int propertyId, CancellationToken cancellationToken);
    Task<PropertyDto> ApprovePropertyAsync(int propertyId, ApprovePropertyDto? request, CancellationToken cancellationToken);
    Task<PropertyDto> RejectPropertyAsync(int propertyId, RejectPropertyDto request, CancellationToken cancellationToken);
    Task<PropertyDto> PublishPropertyAsync(int propertyId, CancellationToken cancellationToken);
    Task<PropertyDto> UnpublishPropertyAsync(int propertyId, CancellationToken cancellationToken);
    Task<PropertyDto> ArchivePropertyAsync(int propertyId, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Properties loading, filtering, workflow transitions,
/// dialog mutations, and presentation state between <see cref="CrmApiClient"/> and <see cref="Views.PropertiesView"/>.
/// </summary>
public sealed class PropertiesController
{
    private sealed class CrmApiClientPropertiesGateway : IPropertiesApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientPropertiesGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAdmin => _api.Session.IsAdmin;
        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public AuthenticatedUserDto? CurrentUser => _api.Session.User;
        public AuthenticatedCompanyDto? Company => _api.Session.Company;
        public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

        public Task<List<PropertyDto>> GetPropertiesAsync(string? listingStatus, string? propertyType, CancellationToken cancellationToken) =>
            _api.GetPropertiesAsync(listingStatus, propertyType, cancellationToken);

        public Task<PropertyDto> GetPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            _api.GetPropertyAsync(propertyId, cancellationToken);

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);

        public Task<PropertyDto> CreatePropertyAsync(SavePropertyDto request, CancellationToken cancellationToken) =>
            _api.CreatePropertyAsync(request, cancellationToken);

        public Task<PropertyDto> UpdatePropertyAsync(int propertyId, SavePropertyDto request, CancellationToken cancellationToken) =>
            _api.UpdatePropertyAsync(propertyId, request, cancellationToken);

        public Task<PropertyDto> SubmitPropertyForReviewAsync(int propertyId, CancellationToken cancellationToken) =>
            _api.SubmitPropertyForReviewAsync(propertyId, cancellationToken);

        public Task<PropertyDto> ApprovePropertyAsync(int propertyId, ApprovePropertyDto? request, CancellationToken cancellationToken) =>
            _api.ApprovePropertyAsync(propertyId, request, cancellationToken);

        public Task<PropertyDto> RejectPropertyAsync(int propertyId, RejectPropertyDto request, CancellationToken cancellationToken) =>
            _api.RejectPropertyAsync(propertyId, request, cancellationToken);

        public Task<PropertyDto> PublishPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            _api.PublishPropertyAsync(propertyId, cancellationToken);

        public Task<PropertyDto> UnpublishPropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            _api.UnpublishPropertyAsync(propertyId, cancellationToken);

        public Task<PropertyDto> ArchivePropertyAsync(int propertyId, CancellationToken cancellationToken) =>
            _api.ArchivePropertyAsync(propertyId, cancellationToken);
    }

    private readonly IPropertiesApiGateway _gateway;
    private List<PropertyDto> _allProperties = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public PropertiesController(CrmApiClient api)
        : this(new CrmApiClientPropertiesGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal PropertiesController(IPropertiesApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public IReadOnlyList<PropertyDto> AllProperties => _allProperties;

    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;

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

        string scopeText = IsAdmin
            ? "Administrator portfolio & listing workflow"
            : "Approved & published property listings";

        return $"{companyText} • {dbText} — {scopeText}";
    }

    public IReadOnlyList<PropertyStatusFilterOption> GetStatusFilterOptions()
    {
        if (IsAdmin)
        {
            return
            [
                new PropertyStatusFilterOption("All Statuses", null),
                new PropertyStatusFilterOption("Draft", PropertyListingStatuses.Draft),
                new PropertyStatusFilterOption("Pending Review", PropertyListingStatuses.PendingReview),
                new PropertyStatusFilterOption("Approved", PropertyListingStatuses.Approved),
                new PropertyStatusFilterOption("Rejected", PropertyListingStatuses.Rejected),
                new PropertyStatusFilterOption("Published", PropertyListingStatuses.Published),
                new PropertyStatusFilterOption("Unpublished", PropertyListingStatuses.Unpublished),
            ];
        }

        return
        [
            new PropertyStatusFilterOption("All Available", null),
            new PropertyStatusFilterOption("Approved", PropertyListingStatuses.Approved),
            new PropertyStatusFilterOption("Published", PropertyListingStatuses.Published),
        ];
    }

    public async Task<PropertyLoadResult> LoadPropertiesAsync(
        string? listingStatus,
        CancellationToken cancellationToken = default)
    {
        HasLoadError = false;

        try
        {
            var propertiesTask = _gateway.GetPropertiesAsync(listingStatus, propertyType: null, cancellationToken);
            var agentsTask = TryLoadAgentDirectorySafeAsync(cancellationToken);

            await Task.WhenAll(propertiesTask, agentsTask);

            _allProperties = propertiesTask.Result ?? [];
            var loadedAgents = agentsTask.Result;
            if (loadedAgents is not null)
            {
                _agents = loadedAgents;
                _agentLookup = loadedAgents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            HasLoadError = false;
            return new PropertyLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Properties: _allProperties,
                Agents: _agents,
                AgentLookup: _agentLookup,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PropertyLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                Properties: _allProperties,
                Agents: _agents,
                AgentLookup: _agentLookup,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new PropertyLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    Properties: _allProperties,
                    Agents: _agents,
                    AgentLookup: _agentLookup,
                    ErrorMessage: null);
            }

            _allProperties = [];
            HasLoadError = true;
            return new PropertyLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Properties: _allProperties,
                Agents: _agents,
                AgentLookup: _agentLookup,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            _allProperties = [];
            HasLoadError = true;
            return new PropertyLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Properties: _allProperties,
                Agents: _agents,
                AgentLookup: _agentLookup,
                ErrorMessage: $"Unexpected error while loading properties: {ex.Message}");
        }
    }

    public IReadOnlyList<PropertyDto> FilterProperties(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _allProperties.ToList();
        }

        return _allProperties
            .Where(p =>
                p.PropertyCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.PropertyName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.PropertyType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Address.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(p.Description) && p.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                ResolveAgentGridDisplay(p.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public string ResolveAgentGridDisplay(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return "Unassigned";
        }

        if (_agentLookup.TryGetValue(assignedAgentUserId.Trim(), out var agent))
        {
            string name = string.IsNullOrWhiteSpace(agent.FullName) ? agent.Email : agent.FullName;
            return agent.IsActive ? name : $"{name} (Inactive)";
        }

        return "Assigned Agent";
    }

    public string? ResolveAgentEditorLabel(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return null;
        }

        if (_agentLookup.TryGetValue(assignedAgentUserId.Trim(), out var agent))
        {
            string baseLabel = string.IsNullOrWhiteSpace(agent.FullName)
                ? agent.Email
                : string.IsNullOrWhiteSpace(agent.Email)
                    ? agent.FullName
                    : $"{agent.FullName} ({agent.Email})";

            return agent.IsActive ? baseLabel : $"{baseLabel} (Inactive)";
        }

        return null;
    }

    public PropertyActionState EvaluateActionState(PropertyDto? selected, bool isBusy)
    {
        bool hasSelection = selected is not null;
        string? status = selected?.ListingStatus;
        bool canAdminAct = IsAdmin && !isBusy;

        return new PropertyActionState(
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanChangeStatusFilter: !isBusy,
            CanViewDetails: !isBusy && hasSelection,
            CanAdd: canAdminAct,
            CanEdit: canAdminAct && hasSelection && PropertyListingStatuses.CanEdit(status),
            CanSubmitForReview: canAdminAct && hasSelection && PropertyListingStatuses.CanSubmitForReview(status),
            CanApprove: canAdminAct && hasSelection && PropertyListingStatuses.CanReview(status),
            CanReject: canAdminAct && hasSelection && PropertyListingStatuses.CanReview(status),
            CanPublish: canAdminAct && hasSelection && PropertyListingStatuses.CanPublish(status),
            CanUnpublish: canAdminAct && hasSelection && PropertyListingStatuses.CanUnpublish(status),
            CanArchive: canAdminAct && hasSelection,
            WorkflowHint: BuildWorkflowHint(selected));
    }

    public static string BuildWorkflowHint(PropertyDto? selected)
    {
        if (selected is null)
        {
            return "Select a listing to manage review, approval, publication, or archival.";
        }

        if (PropertyListingStatuses.CanSubmitForReview(selected.ListingStatus))
        {
            return string.Equals(selected.ListingStatus, PropertyListingStatuses.Rejected, StringComparison.OrdinalIgnoreCase)
                ? $"{selected.PropertyCode} (Rejected) — update listing details, resubmit for review, or archive."
                : $"{selected.PropertyCode} (Draft) — edit details, submit for review, or archive.";
        }

        if (PropertyListingStatuses.CanReview(selected.ListingStatus))
        {
            return $"{selected.PropertyCode} (Pending Review) — approve or reject this listing. Editing is locked during review.";
        }

        if (PropertyListingStatuses.CanUnpublish(selected.ListingStatus))
        {
            return $"{selected.PropertyCode} (Published) — live to agents; unpublish before editing, or archive.";
        }

        if (string.Equals(selected.ListingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase))
        {
            return $"{selected.PropertyCode} (Approved) — publish to make visible to company agents, edit (resets to Draft), or archive.";
        }

        if (string.Equals(selected.ListingStatus, PropertyListingStatuses.Unpublished, StringComparison.OrdinalIgnoreCase))
        {
            return $"{selected.PropertyCode} (Unpublished) — re-publish directly, edit (resets to Draft), or archive.";
        }

        return $"{selected.PropertyCode} ({PropertyListingStatuses.ToDisplayLabel(selected.ListingStatus)}) — select a permitted action.";
    }

    public string BuildEmptyStateMessage(bool isLoading, bool hasStatusFilter)
    {
        if (isLoading)
        {
            return "Loading properties...";
        }

        if (HasLoadError)
        {
            return "Unable to load properties. Use Retry above to try again.";
        }

        if (_allProperties.Count == 0)
        {
            if (hasStatusFilter)
            {
                return "No active properties match the selected listing status filter.";
            }

            return IsAdmin
                ? "No active properties found in this tenant database. Click 'Add Property' to create your first listing."
                : "No Approved or Published property listings are currently available.";
        }

        return "No properties match your search criteria.";
    }

    public string BuildFooterMessage(int visibleCount, string? activeStatusFilterLabel)
    {
        if (HasLoadError)
        {
            return "Unable to load properties.";
        }

        if (_allProperties.Count == visibleCount)
        {
            return string.IsNullOrWhiteSpace(activeStatusFilterLabel)
                ? $"Showing {visibleCount} active property record(s)."
                : $"Showing {visibleCount} active property record(s) in '{activeStatusFilterLabel}'.";
        }

        return $"Showing {visibleCount} of {_allProperties.Count} loaded property record(s).";
    }

    public bool ReplaceCachedProperty(PropertyDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _allProperties.FindIndex(p => p.PropertyId == updated.PropertyId);
        if (idx < 0)
        {
            return false;
        }

        _allProperties[idx] = updated;
        return true;
    }

    public bool CanExecuteWorkflowAction(PropertyDto? property, PropertyWorkflowAction action)
    {
        if (!IsAdmin || property is null)
        {
            return false;
        }

        return action switch
        {
            PropertyWorkflowAction.SubmitForReview => PropertyListingStatuses.CanSubmitForReview(property.ListingStatus),
            PropertyWorkflowAction.Publish => PropertyListingStatuses.CanPublish(property.ListingStatus),
            PropertyWorkflowAction.Unpublish => PropertyListingStatuses.CanUnpublish(property.ListingStatus),
            PropertyWorkflowAction.Archive => true,
            _ => false,
        };
    }

    public async Task<PropertyDto> LoadPropertyDetailsAsync(
        int propertyId,
        CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetPropertyAsync(propertyId, cancellationToken);
        ReplaceCachedProperty(fresh);
        return fresh;
    }

    public Task<PropertyDto> CreatePropertyAsync(
        SavePropertyDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAdmin("Only Administrators can create or modify property listings.");
        return _gateway.CreatePropertyAsync(request, cancellationToken);
    }

    public Task<PropertyDto> UpdatePropertyAsync(
        int propertyId,
        SavePropertyDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAdmin("Only Administrators can create or modify property listings.");
        return _gateway.UpdatePropertyAsync(propertyId, request, cancellationToken);
    }

    public Task<PropertyDto> ApprovePropertyAsync(
        int propertyId,
        ApprovePropertyDto? request = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAdmin("Only Administrators can approve or reject property listings.");
        return _gateway.ApprovePropertyAsync(propertyId, request, cancellationToken);
    }

    public Task<PropertyDto> RejectPropertyAsync(
        int propertyId,
        RejectPropertyDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAdmin("Only Administrators can approve or reject property listings.");
        return _gateway.RejectPropertyAsync(propertyId, request, cancellationToken);
    }

    public async Task<PropertyWorkflowResult> ExecuteWorkflowActionAsync(
        PropertyDto property,
        PropertyWorkflowAction action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(property);

        if (!CanExecuteWorkflowAction(property, action))
        {
            string message = !IsAdmin
                ? "Only Administrators can perform property workflow actions."
                : $"Property '{property.PropertyCode}' ({PropertyListingStatuses.ToDisplayLabel(property.ListingStatus)}) is not eligible for this action.";

            return new PropertyWorkflowResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                UpdatedProperty: null,
                SuccessMessage: null,
                ErrorMessage: message);
        }

        try
        {
            PropertyDto updated = action switch
            {
                PropertyWorkflowAction.SubmitForReview => await _gateway.SubmitPropertyForReviewAsync(property.PropertyId, cancellationToken),
                PropertyWorkflowAction.Publish => await _gateway.PublishPropertyAsync(property.PropertyId, cancellationToken),
                PropertyWorkflowAction.Unpublish => await _gateway.UnpublishPropertyAsync(property.PropertyId, cancellationToken),
                PropertyWorkflowAction.Archive => await _gateway.ArchivePropertyAsync(property.PropertyId, cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported property workflow action."),
            };

            string successMessage = action switch
            {
                PropertyWorkflowAction.SubmitForReview => $"Submitted '{updated.PropertyCode}' for review.",
                PropertyWorkflowAction.Publish => $"Published property '{updated.PropertyCode}'.",
                PropertyWorkflowAction.Unpublish => $"Unpublished property '{updated.PropertyCode}'.",
                PropertyWorkflowAction.Archive => $"Archived property '{updated.PropertyCode}'.",
                _ => $"Updated '{updated.PropertyCode}'.",
            };

            return new PropertyWorkflowResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                UpdatedProperty: updated,
                SuccessMessage: successMessage,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PropertyWorkflowResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                UpdatedProperty: null,
                SuccessMessage: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new PropertyWorkflowResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    UpdatedProperty: null,
                    SuccessMessage: null,
                    ErrorMessage: null);
            }

            return new PropertyWorkflowResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                UpdatedProperty: null,
                SuccessMessage: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            return new PropertyWorkflowResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                UpdatedProperty: null,
                SuccessMessage: null,
                ErrorMessage: $"Unexpected error: {ex.Message}");
        }
    }

    private void EnsureAdmin(string message)
    {
        if (!IsAdmin)
        {
            throw new InvalidOperationException(message);
        }
    }

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentDirectorySafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            // Agent directory enrichment is best-effort and must not block viewing properties.
            return null;
        }
    }
}

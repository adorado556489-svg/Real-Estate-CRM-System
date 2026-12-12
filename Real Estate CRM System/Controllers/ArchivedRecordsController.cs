using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record ArchivedModuleFilterOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public sealed record ArchivedRecordsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<ArchivedRecordItemDto> Items,
    IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup,
    string? ErrorMessage);

public sealed record ArchivedRecordRestoreResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    string? SuccessMessage,
    string? ErrorMessage);

public sealed record ArchivedRecordsActionState(
    bool CanEditFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanViewDetails,
    bool CanRestore,
    string ActionHint);

internal interface IArchivedRecordsApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<ArchivedRecordsResponseDto> GetArchivedRecordsAsync(
        ArchivedRecordsQuery? query,
        CancellationToken cancellationToken);

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken);

    Task<PropertyDto> RestorePropertyAsync(int propertyId, CancellationToken cancellationToken);

    Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken);

    Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken);

    Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken);
}

internal sealed class ArchivedRecordsApiGateway : IArchivedRecordsApiGateway
{
    private readonly CrmApiClient _api;

    public ArchivedRecordsApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;
    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public Task<ArchivedRecordsResponseDto> GetArchivedRecordsAsync(
        ArchivedRecordsQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetArchivedRecordsAsync(query, cancellationToken);

    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken) =>
        _api.GetAgentsAsync(includeInactive, search, cancellationToken);

    public Task<PropertyDto> RestorePropertyAsync(int propertyId, CancellationToken cancellationToken) =>
        _api.RestorePropertyAsync(propertyId, cancellationToken);

    public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken) =>
        _api.RestoreLeadAsync(leadId, cancellationToken);

    public Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken) =>
        _api.RestoreSalesOpportunityAsync(opportunityId, cancellationToken);

    public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
        _api.RestoreOfferAsync(opportunityId, offerId, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating archived record retrieval, role-based module scoping,
/// client-side search filtering, agent display resolution, and safe restoration workflows
/// between <see cref="IArchivedRecordsApiGateway"/> and <see cref="Views.ArchivedRecordsView"/>.
/// </summary>
public sealed class ArchivedRecordsController
{
    private readonly IArchivedRecordsApiGateway _gateway;
    private List<ArchivedRecordItemDto> _allItems = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public ArchivedRecordsController(CrmApiClient api)
        : this(new ArchivedRecordsApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal ArchivedRecordsController(IArchivedRecordsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public IReadOnlyList<ArchivedRecordItemDto> AllItems => _allItems;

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
            ? "Administrator archive recovery across Properties, Leads, Sales Opportunities & Offers"
            : "Agent archive recovery for your Leads, Sales Opportunities & Offers";

        return $"{companyText} • {dbText} — {scopeText}";
    }

    public IReadOnlyList<ArchivedModuleFilterOption> GetModuleFilterOptions()
    {
        var options = new List<ArchivedModuleFilterOption>
        {
            new(IsAdmin ? "All Supported Modules" : "All Permitted Modules", null),
        };

        if (IsAdmin)
        {
            options.Add(new ArchivedModuleFilterOption("Properties", ArchivedModules.Properties));
        }

        options.Add(new ArchivedModuleFilterOption("Leads", ArchivedModules.Leads));
        options.Add(new ArchivedModuleFilterOption("Sales Opportunities", ArchivedModules.SalesOpportunities));
        options.Add(new ArchivedModuleFilterOption("Offers", ArchivedModules.Offers));
        return options;
    }

    public string ResolveAgentDisplay(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return "Unassigned";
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

        return "Assigned Agent";
    }

    public static string FormatLifecycleStatus(ArchivedRecordItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return item.Module switch
        {
            ArchivedModules.Properties => PropertyListingStatuses.ToDisplayLabel(item.LifecycleStatus),
            ArchivedModules.SalesOpportunities => SalesOpportunityStages.ToDisplayLabel(item.LifecycleStatus),
            _ => item.LifecycleStatus,
        };
    }

    public IReadOnlyList<ArchivedRecordItemDto> FilterItems(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _allItems.ToList();
        }

        return _allItems
            .Where(item =>
                item.RecordCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.SecondaryContext.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.ModuleLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Module.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LifecycleStatus.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.RestoreBlockReason) && item.RestoreBlockReason.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                ResolveAgentDisplay(item.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public ArchivedRecordsActionState EvaluateActionState(ArchivedRecordItemDto? selected, bool isBusy)
    {
        bool hasSelection = selected is not null;

        return new ArchivedRecordsActionState(
            CanEditFilters: !isBusy,
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanViewDetails: !isBusy && hasSelection,
            CanRestore: !isBusy && selected is { CanRestore: true },
            ActionHint: BuildActionHint(selected));
    }

    public string BuildActionHint(ArchivedRecordItemDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Select an archived Property, Lead, Sales Opportunity, or Offer to inspect details or restore."
                : "Select one of your archived Leads, Sales Opportunities, or Offers to inspect details or restore.";
        }

        if (!selected.CanRestore)
        {
            return string.IsNullOrWhiteSpace(selected.RestoreBlockReason)
                ? $"{selected.RecordCode} cannot currently be restored due to parent or lifecycle constraints."
                : $"Restore blocked: {selected.RestoreBlockReason}";
        }

        return $"Eligible to restore {selected.ModuleLabel} '{selected.RecordCode}' — preserves '{FormatLifecycleStatus(selected)}' status, dates, financial values, and ownership.";
    }

    public async Task<ArchivedRecordsLoadResult> LoadArchivedRecordsAsync(
        string? moduleFilter,
        CancellationToken cancellationToken = default)
    {
        HasLoadError = false;

        try
        {
            var archivedTask = _gateway.GetArchivedRecordsAsync(
                new ArchivedRecordsQuery
                {
                    Module = moduleFilter,
                },
                cancellationToken);

            var agentsTask = TryLoadAgentDirectorySafeAsync(cancellationToken);
            await Task.WhenAll(archivedTask, agentsTask);

            if (cancellationToken.IsCancellationRequested)
            {
                return new ArchivedRecordsLoadResult(false, WasCanceled: true, false, _allItems, _agentLookup, null);
            }

            _allItems = archivedTask.Result.Items.ToList();
            var loadedAgents = agentsTask.Result;
            if (loadedAgents is not null)
            {
                _agentLookup = loadedAgents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            HasLoadError = false;
            return new ArchivedRecordsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Items: _allItems,
                AgentLookup: _agentLookup,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ArchivedRecordsLoadResult(false, WasCanceled: true, false, _allItems, _agentLookup, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new ArchivedRecordsLoadResult(false, false, SessionExpired: true, _allItems, _agentLookup, null);
            }

            _allItems = [];
            HasLoadError = true;
            return new ArchivedRecordsLoadResult(false, false, false, _allItems, _agentLookup, ex.Message);
        }
        catch (Exception ex)
        {
            _allItems = [];
            HasLoadError = true;
            return new ArchivedRecordsLoadResult(
                false,
                false,
                false,
                _allItems,
                _agentLookup,
                $"Unexpected error while loading archived records: {ex.Message}");
        }
    }

    public async Task<ArchivedRecordRestoreResult> RestoreRecordAsync(
        ArchivedRecordItemDto item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!item.CanRestore)
        {
            return new ArchivedRecordRestoreResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                SuccessMessage: null,
                ErrorMessage: string.IsNullOrWhiteSpace(item.RestoreBlockReason)
                    ? $"{item.RecordCode} cannot currently be restored."
                    : item.RestoreBlockReason);
        }

        try
        {
            switch (item.Module)
            {
                case ArchivedModules.Properties:
                    await _gateway.RestorePropertyAsync(item.RecordId, cancellationToken);
                    break;

                case ArchivedModules.Leads:
                    await _gateway.RestoreLeadAsync(item.RecordId, cancellationToken);
                    break;

                case ArchivedModules.SalesOpportunities:
                    await _gateway.RestoreSalesOpportunityAsync(item.RecordId, cancellationToken);
                    break;

                case ArchivedModules.Offers:
                    if (!item.ParentRecordId.HasValue || item.ParentRecordId.Value <= 0)
                    {
                        throw new ApiClientException("Offer parent Sales Opportunity ID is missing.");
                    }

                    await _gateway.RestoreOfferAsync(item.ParentRecordId.Value, item.RecordId, cancellationToken);
                    break;

                default:
                    throw new ApiClientException($"Module '{item.Module}' does not support restoration.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new ArchivedRecordRestoreResult(false, WasCanceled: true, false, null, null);
            }

            return new ArchivedRecordRestoreResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                SuccessMessage: $"Restored {item.ModuleLabel} '{item.RecordCode} — {item.Title}' back to active {ArchivedModules.ToDisplayLabel(item.Module)}.",
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ArchivedRecordRestoreResult(false, WasCanceled: true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new ArchivedRecordRestoreResult(false, false, SessionExpired: true, null, null);
            }

            return new ArchivedRecordRestoreResult(false, false, false, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new ArchivedRecordRestoreResult(
                false,
                false,
                false,
                null,
                $"Unexpected error while restoring record: {ex.Message}");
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
            return null;
        }
    }
}

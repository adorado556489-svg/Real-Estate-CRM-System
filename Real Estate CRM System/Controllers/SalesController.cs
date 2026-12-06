using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record SalesLeadFilterOption(string Label, int? LeadId)
{
    public override string ToString() => Label;
}

public sealed record SalesPropertyFilterOption(string Label, int? PropertyId)
{
    public override string ToString() => Label;
}

public sealed record SalesAgentFilterOption(string Label, string? AgentUserId)
{
    public override string ToString() => Label;
}

public sealed record OpportunityActionState(
    bool CanFilter,
    bool CanResetFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanViewDetails,
    bool CanViewPayments,
    bool CanAdd,
    bool CanEdit,
    bool CanChangeStage,
    bool CanLose,
    bool CanCancel,
    bool CanArchive,
    string ActionHint);

public sealed record OfferActionState(
    bool CanFilter,
    bool CanRefresh,
    bool CanRetry,
    bool CanViewDetails,
    bool CanAdd,
    bool CanEdit,
    bool CanSubmit,
    bool CanAccept,
    bool CanReject,
    bool CanWithdraw,
    bool CanExpire,
    bool CanArchive,
    string ActionHint);

public sealed record SalesLookupsResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool AgentsUpdated);

public sealed record SalesOpportunitiesLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<SalesOpportunityDto> Opportunities,
    string? ErrorMessage);

public sealed record OffersLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    int OpportunityId,
    IReadOnlyList<OfferDto> Offers,
    string? ErrorMessage);

public sealed record SalesEditorLookupsResult(
    IReadOnlyList<LeadDto>? Leads,
    IReadOnlyList<PropertyDto>? Properties);

public sealed record SalesOperationResult<T>(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    T? Data,
    string? SuccessMessage,
    string? ErrorMessage);

internal interface ISalesApiGateway
{
    bool IsAdmin { get; }
    bool IsAgent { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken);
    Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken);
    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);

    Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> GetSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> CreateSalesOpportunityAsync(CreateSalesOpportunityDto request, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> UpdateSalesOpportunityAsync(int opportunityId, UpdateSalesOpportunityDto request, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> ChangeSalesOpportunityStageAsync(int opportunityId, string stage, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> LoseSalesOpportunityAsync(int opportunityId, LoseSalesOpportunityDto request, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> CancelSalesOpportunityAsync(int opportunityId, CancelSalesOpportunityDto request, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> ArchiveSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken);
    Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken);

    Task<List<OfferDto>> GetOffersAsync(int opportunityId, OfferQuery? query, CancellationToken cancellationToken);
    Task<OfferDto> GetOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken);
    Task<OfferDto> CreateOfferAsync(int opportunityId, SaveOfferDto request, CancellationToken cancellationToken);
    Task<OfferDto> UpdateOfferAsync(int opportunityId, int offerId, SaveOfferDto request, CancellationToken cancellationToken);
    Task<OfferDto> SubmitOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken);
    Task<OfferDto> AcceptOfferAsync(int opportunityId, int offerId, AcceptOfferDto? request, CancellationToken cancellationToken);
    Task<OfferDto> RejectOfferAsync(int opportunityId, int offerId, RejectOfferDto request, CancellationToken cancellationToken);
    Task<OfferDto> WithdrawOfferAsync(int opportunityId, int offerId, WithdrawOfferDto request, CancellationToken cancellationToken);
    Task<OfferDto> ExpireOfferAsync(int opportunityId, int offerId, ExpireOfferDto? request, CancellationToken cancellationToken);
    Task<OfferDto> ArchiveOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken);
    Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Sales Opportunities and Offers loading, filtering,
/// pipeline/offer state transitions, lookup synchronization, and presentation state.
/// </summary>
public sealed class SalesController
{
    private sealed class CrmApiClientSalesGateway : ISalesApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientSalesGateway(CrmApiClient api)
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

        public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken) =>
            _api.GetLeadsAsync(cancellationToken);

        public Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken) =>
            _api.GetPropertiesAsync(cancellationToken: cancellationToken);

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);

        public Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken cancellationToken) =>
            _api.GetSalesOpportunitiesAsync(query, cancellationToken);

        public Task<SalesOpportunityDto> GetSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken) =>
            _api.GetSalesOpportunityAsync(opportunityId, cancellationToken);

        public Task<SalesOpportunityDto> CreateSalesOpportunityAsync(CreateSalesOpportunityDto request, CancellationToken cancellationToken) =>
            _api.CreateSalesOpportunityAsync(request, cancellationToken);

        public Task<SalesOpportunityDto> UpdateSalesOpportunityAsync(int opportunityId, UpdateSalesOpportunityDto request, CancellationToken cancellationToken) =>
            _api.UpdateSalesOpportunityAsync(opportunityId, request, cancellationToken);

        public Task<SalesOpportunityDto> ChangeSalesOpportunityStageAsync(int opportunityId, string stage, CancellationToken cancellationToken) =>
            _api.ChangeSalesOpportunityStageAsync(opportunityId, stage, cancellationToken);

        public Task<SalesOpportunityDto> LoseSalesOpportunityAsync(int opportunityId, LoseSalesOpportunityDto request, CancellationToken cancellationToken) =>
            _api.LoseSalesOpportunityAsync(opportunityId, request, cancellationToken);

        public Task<SalesOpportunityDto> CancelSalesOpportunityAsync(int opportunityId, CancelSalesOpportunityDto request, CancellationToken cancellationToken) =>
            _api.CancelSalesOpportunityAsync(opportunityId, request, cancellationToken);

        public Task<SalesOpportunityDto> ArchiveSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken) =>
            _api.ArchiveSalesOpportunityAsync(opportunityId, cancellationToken);

        public Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken) =>
            _api.RestoreSalesOpportunityAsync(opportunityId, cancellationToken);

        public Task<List<OfferDto>> GetOffersAsync(int opportunityId, OfferQuery? query, CancellationToken cancellationToken) =>
            _api.GetOffersAsync(opportunityId, query, cancellationToken);

        public Task<OfferDto> GetOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
            _api.GetOfferAsync(opportunityId, offerId, cancellationToken);

        public Task<OfferDto> CreateOfferAsync(int opportunityId, SaveOfferDto request, CancellationToken cancellationToken) =>
            _api.CreateOfferAsync(opportunityId, request, cancellationToken);

        public Task<OfferDto> UpdateOfferAsync(int opportunityId, int offerId, SaveOfferDto request, CancellationToken cancellationToken) =>
            _api.UpdateOfferAsync(opportunityId, offerId, request, cancellationToken);

        public Task<OfferDto> SubmitOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
            _api.SubmitOfferAsync(opportunityId, offerId, cancellationToken);

        public Task<OfferDto> AcceptOfferAsync(int opportunityId, int offerId, AcceptOfferDto? request, CancellationToken cancellationToken) =>
            _api.AcceptOfferAsync(opportunityId, offerId, request, cancellationToken);

        public Task<OfferDto> RejectOfferAsync(int opportunityId, int offerId, RejectOfferDto request, CancellationToken cancellationToken) =>
            _api.RejectOfferAsync(opportunityId, offerId, request, cancellationToken);

        public Task<OfferDto> WithdrawOfferAsync(int opportunityId, int offerId, WithdrawOfferDto request, CancellationToken cancellationToken) =>
            _api.WithdrawOfferAsync(opportunityId, offerId, request, cancellationToken);

        public Task<OfferDto> ExpireOfferAsync(int opportunityId, int offerId, ExpireOfferDto? request, CancellationToken cancellationToken) =>
            _api.ExpireOfferAsync(opportunityId, offerId, request, cancellationToken);

        public Task<OfferDto> ArchiveOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
            _api.ArchiveOfferAsync(opportunityId, offerId, cancellationToken);

        public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken) =>
            _api.RestoreOfferAsync(opportunityId, offerId, cancellationToken);
    }

    private readonly ISalesApiGateway _gateway;
    private List<SalesOpportunityDto> _opportunities = [];
    private List<OfferDto> _offers = [];
    private List<LeadDto> _leads = [];
    private List<PropertyDto> _properties = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public SalesController(CrmApiClient api)
        : this(new CrmApiClientSalesGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal SalesController(ISalesApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;
    public bool IsAgent => _gateway.IsAgent;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public IReadOnlyList<SalesOpportunityDto> Opportunities => _opportunities;
    public IReadOnlyList<OfferDto> Offers => _offers;
    public IReadOnlyList<LeadDto> Leads => _leads;
    public IReadOnlyList<PropertyDto> Properties => _properties;
    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;
    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;

    public bool LeadsLoaded { get; private set; }
    public bool PropertiesLoaded { get; private set; }
    public bool AgentsLoaded { get; private set; }
    public int? LoadedOffersForOppId { get; private set; }
    public bool HasOppLoadError { get; private set; }
    public bool HasOfferLoadError { get; private set; }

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
            ? "Company-wide sales pipeline and offer oversight (read-only)"
            : "Manage your Buyer sales opportunities and deal offers";

        return $"{companyText} • {dbText} — {scope}";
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

    public IReadOnlyList<SalesLeadFilterOption> BuildLeadFilterOptions()
    {
        var options = new List<SalesLeadFilterOption> { new("All Buyer Leads", null) };
        foreach (var lead in _leads.Where(l => LeadTypes.IsBuyer(l.LeadType)))
        {
            options.Add(new SalesLeadFilterOption($"{lead.LeadCode} — {lead.FullName} ({lead.Status})", lead.LeadId));
        }

        return options;
    }

    public IReadOnlyList<SalesPropertyFilterOption> BuildPropertyFilterOptions()
    {
        var options = new List<SalesPropertyFilterOption> { new("All Properties", null) };
        foreach (var prop in _properties)
        {
            options.Add(new SalesPropertyFilterOption($"{prop.PropertyCode} — {prop.PropertyName}", prop.PropertyId));
        }

        return options;
    }

    public IReadOnlyList<SalesAgentFilterOption> BuildAgentFilterOptions()
    {
        var options = new List<SalesAgentFilterOption> { new("All Agents", null) };
        foreach (var agent in _agents)
        {
            string label = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                label = $"{label} (Inactive)";
            }

            options.Add(new SalesAgentFilterOption(label, agent.Id));
        }

        return options;
    }

    public async Task<SalesLookupsResult> LoadSupportingLookupsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var leadsTask = TryLoadSafeAsync(() => _gateway.GetLeadsAsync(cancellationToken), cancellationToken);
            var propsTask = TryLoadSafeAsync(() => _gateway.GetPropertiesAsync(cancellationToken), cancellationToken);
            var agentsTask = TryLoadSafeAsync(() => _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken), cancellationToken);
            await Task.WhenAll(leadsTask, propsTask, agentsTask);

            if (leadsTask.Result is { } leads)
            {
                _leads = leads;
                LeadsLoaded = true;
            }

            if (propsTask.Result is { } props)
            {
                _properties = props;
                PropertiesLoaded = true;
            }

            bool agentsUpdated = false;
            if (agentsTask.Result is { } agents)
            {
                _agents = agents;
                _agentLookup = agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                AgentsLoaded = true;
                agentsUpdated = true;
            }

            return new SalesLookupsResult(true, false, false, agentsUpdated);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SalesLookupsResult(false, true, false, false);
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            return new SalesLookupsResult(false, false, true, false);
        }
    }

    public async Task<SalesOpportunitiesLoadResult> LoadOpportunitiesAsync(
        SalesOpportunityQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        HasOppLoadError = false;

        try
        {
            var items = await _gateway.GetSalesOpportunitiesAsync(query, cancellationToken);
            _opportunities = items ?? [];
            HasOppLoadError = false;
            return new SalesOpportunitiesLoadResult(true, false, false, _opportunities, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SalesOpportunitiesLoadResult(false, true, false, _opportunities, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new SalesOpportunitiesLoadResult(false, false, true, _opportunities, null);
            }

            _opportunities = [];
            HasOppLoadError = true;
            return new SalesOpportunitiesLoadResult(false, false, false, _opportunities, ex.Message);
        }
        catch (Exception ex)
        {
            _opportunities = [];
            HasOppLoadError = true;
            return new SalesOpportunitiesLoadResult(false, false, false, _opportunities, $"Unexpected error loading sales opportunities: {ex.Message}");
        }
    }

    public IReadOnlyList<SalesOpportunityDto> FilterOpportunities(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _opportunities.ToList();
        }

        return _opportunities.Where(item => MatchesOpportunitySearch(item, query)).ToList();
    }

    public async Task<OffersLoadResult> LoadOffersAsync(
        int opportunityId,
        OfferQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        HasOfferLoadError = false;

        try
        {
            var offers = await _gateway.GetOffersAsync(opportunityId, query, cancellationToken);
            LoadedOffersForOppId = opportunityId;
            _offers = offers ?? [];
            HasOfferLoadError = false;
            return new OffersLoadResult(true, false, false, opportunityId, _offers, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new OffersLoadResult(false, true, false, opportunityId, _offers, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new OffersLoadResult(false, false, true, opportunityId, _offers, null);
            }

            LoadedOffersForOppId = opportunityId;
            _offers = [];
            HasOfferLoadError = true;
            return new OffersLoadResult(false, false, false, opportunityId, _offers, ex.Message);
        }
        catch (Exception ex)
        {
            LoadedOffersForOppId = opportunityId;
            _offers = [];
            HasOfferLoadError = true;
            return new OffersLoadResult(false, false, false, opportunityId, _offers, $"Unexpected error loading offers: {ex.Message}");
        }
    }

    public void ClearOffers()
    {
        LoadedOffersForOppId = null;
        _offers = [];
        HasOfferLoadError = false;
    }

    public string BuildOppFooterMessage(int visibleCount, bool isLoading)
    {
        if (isLoading) return "Loading sales opportunities from API...";
        if (HasOppLoadError) return "Unable to load sales opportunities.";

        string searchNote = visibleCount != _opportunities.Count ? $" ({visibleCount} matching search)" : string.Empty;
        return $"Showing {_opportunities.Count} sales opportunity(ies){searchNote}";
    }

    public string BuildOppEmptyMessage(bool isLoading, bool hasFilters)
    {
        if (isLoading) return "Loading sales opportunities...";
        if (HasOppLoadError) return "Unable to load sales opportunities. Use Retry above to try again.";

        if (_opportunities.Count == 0)
        {
            return hasFilters
                ? "No sales opportunities match the selected filters."
                : IsAgent
                    ? "No sales opportunities assigned to you yet. Click 'New Opportunity' to create one."
                    : "No sales opportunities found in this tenant database.";
        }

        return "No loaded sales opportunities match your search text.";
    }

    public string BuildOfferFooterMessage(SalesOpportunityDto? selectedOpp, int visibleCount, bool isLoading)
    {
        if (selectedOpp is null) return "No sales opportunity selected";
        if (isLoading) return $"Loading offers for {selectedOpp.OpportunityCode}...";
        if (HasOfferLoadError) return $"Unable to load offers for {selectedOpp.OpportunityCode}.";
        return $"{visibleCount} offer(s) loaded for {selectedOpp.OpportunityCode}";
    }

    public string BuildOfferEmptyMessage(SalesOpportunityDto? selectedOpp, bool isLoading, bool hasFilters)
    {
        if (selectedOpp is null) return "Select a Sales Opportunity above to view its offers.";
        if (isLoading) return "Loading offers...";
        if (HasOfferLoadError) return "Unable to load offers. Use Retry above to try again.";

        return hasFilters
            ? $"No offers match the selected offer filters for {selectedOpp.OpportunityCode}."
            : IsAgent && selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage)
                ? $"No offers recorded yet for {selectedOpp.OpportunityCode}. Click 'New Offer' to draft an offer."
                : $"No offers found for {selectedOpp.OpportunityCode}.";
    }

    public OpportunityActionState EvaluateOpportunityActionState(SalesOpportunityDto? selected, bool isBusy)
    {
        bool hasSelection = selected is not null;
        bool isOpenActive = IsAgent && selected is not null && selected.IsActive && SalesOpportunityStages.IsOpen(selected.Stage);
        bool canArchive = IsAgent && selected is not null && selected.IsActive && !SalesOpportunityStages.IsWon(selected.Stage);

        return new OpportunityActionState(
            CanFilter: !isBusy,
            CanResetFilters: !isBusy,
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanViewDetails: !isBusy && hasSelection,
            CanViewPayments: !isBusy && selected is not null && selected.IsActive && SalesOpportunityStages.IsWon(selected.Stage),
            CanAdd: !isBusy && IsAgent,
            CanEdit: !isBusy && isOpenActive,
            CanChangeStage: !isBusy && isOpenActive,
            CanLose: !isBusy && isOpenActive,
            CanCancel: !isBusy && isOpenActive,
            CanArchive: !isBusy && canArchive,
            ActionHint: BuildOpportunityActionHint(selected));
    }

    public string BuildOpportunityActionHint(SalesOpportunityDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Administrator view is read-only. Select an opportunity to inspect details and offers."
                : "Select a sales opportunity to inspect details, update stages, or manage offers.";
        }

        if (!IsAgent)
        {
            return $"Administrator read-only view • {selected.OpportunityCode} ({SalesOpportunityStages.ToDisplayLabel(selected.Stage)}).";
        }

        if (!selected.IsActive)
        {
            return $"Opportunity '{selected.OpportunityCode}' is archived and read-only.";
        }

        if (SalesOpportunityStages.IsWon(selected.Stage))
        {
            return $"Opportunity '{selected.OpportunityCode}' is Won ({FormatCurrencyValue(selected.ClosedAmount)}). Terminal Won opportunities are read-only.";
        }

        if (SalesOpportunityStages.IsTerminal(selected.Stage))
        {
            return $"Opportunity '{selected.OpportunityCode}' is {SalesOpportunityStages.ToDisplayLabel(selected.Stage)}. Edits/stage changes are locked; Archive remains allowed unless an Accepted/Submitted offer blocks it.";
        }

        if (LoadedOffersForOppId == selected.SalesOpportunityId && _offers.Any(o => o.IsActive && OfferStatuses.IsSubmitted(o.Status)))
        {
            return $"{selected.OpportunityCode} ({SalesOpportunityStages.ToDisplayLabel(selected.Stage)}) has a pending Submitted offer — resolve the offer below before Lost/Archive.";
        }

        return $"{selected.OpportunityCode} — {SalesOpportunityStages.ToDisplayLabel(selected.Stage)} • Buyer: {selected.LeadName}.";
    }

    public OfferActionState EvaluateOfferActionState(
        SalesOpportunityDto? selectedOpp,
        OfferDto? selectedOffer,
        bool isBusy,
        DateOnly? utcToday = null)
    {
        bool hasOpp = selectedOpp is not null;
        bool hasOffer = selectedOffer is not null;
        bool parentOpenActive = selectedOpp is not null && selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage);
        bool offerActive = selectedOffer is not null && selectedOffer.IsActive;
        bool isDraft = IsAgent && offerActive && OfferStatuses.IsDraft(selectedOffer!.Status);
        bool isSubmitted = IsAgent && offerActive && OfferStatuses.IsSubmitted(selectedOffer!.Status);

        var todayUtc = utcToday ?? DateOnly.FromDateTime(DateTime.UtcNow);
        bool pastUtcExpiration = hasOffer && selectedOffer!.ExpirationDate.HasValue && selectedOffer.ExpirationDate.Value < todayUtc;
        bool canExpireSubmitted = isSubmitted && (!selectedOffer!.ExpirationDate.HasValue || pastUtcExpiration);
        bool canArchiveOffer = IsAgent &&
                               selectedOpp is not null &&
                               selectedOpp.IsActive &&
                               !SalesOpportunityStages.IsWon(selectedOpp.Stage) &&
                               offerActive &&
                               OfferStatuses.CanArchive(selectedOffer!.Status);

        return new OfferActionState(
            CanFilter: hasOpp && !isBusy,
            CanRefresh: hasOpp && !isBusy,
            CanRetry: hasOpp && !isBusy,
            CanViewDetails: hasOpp && hasOffer && !isBusy,
            CanAdd: !isBusy && IsAgent && parentOpenActive,
            CanEdit: !isBusy && parentOpenActive && isDraft,
            CanSubmit: !isBusy && parentOpenActive && isDraft,
            CanAccept: !isBusy && parentOpenActive && isSubmitted && !pastUtcExpiration,
            CanReject: !isBusy && parentOpenActive && isSubmitted,
            CanWithdraw: !isBusy && parentOpenActive && IsAgent && offerActive && OfferStatuses.CanWithdraw(selectedOffer!.Status),
            CanExpire: !isBusy && parentOpenActive && canExpireSubmitted,
            CanArchive: !isBusy && canArchiveOffer,
            ActionHint: BuildOfferActionHint(selectedOpp, selectedOffer, todayUtc));
    }

    public string BuildOfferActionHint(SalesOpportunityDto? selectedOpp, OfferDto? selectedOffer, DateOnly? utcToday = null)
    {
        if (selectedOpp is null)
        {
            return "Select a sales opportunity above to view offers.";
        }

        if (selectedOffer is null)
        {
            if (!IsAgent)
            {
                return $"Administrator view is read-only. Select an offer under {selectedOpp.OpportunityCode} to inspect details.";
            }

            return selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage)
                ? $"Select an offer under {selectedOpp.OpportunityCode} or click 'New Offer' to create a Draft."
                : $"{selectedOpp.OpportunityCode} is read-only for new offers.";
        }

        if (!IsAgent)
        {
            return $"Administrator read-only view • Offer #{selectedOffer.OfferId} ({selectedOffer.Status}).";
        }

        if (!selectedOpp.IsActive || !SalesOpportunityStages.IsOpen(selectedOpp.Stage))
        {
            bool archivedTerminalAllowed = selectedOpp.IsActive && !SalesOpportunityStages.IsWon(selectedOpp.Stage) &&
                                           selectedOffer.IsActive && OfferStatuses.CanArchive(selectedOffer.Status);
            return archivedTerminalAllowed
                ? $"Parent {selectedOpp.OpportunityCode} is {SalesOpportunityStages.ToDisplayLabel(selectedOpp.Stage)} — offer transitions are locked; Archive remains allowed."
                : $"Parent {selectedOpp.OpportunityCode} is read-only for offer actions.";
        }

        if (!selectedOffer.IsActive)
        {
            return $"Offer #{selectedOffer.OfferId} is archived and read-only.";
        }

        var todayUtc = utcToday ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (OfferStatuses.IsSubmitted(selectedOffer.Status) &&
            selectedOffer.ExpirationDate.HasValue &&
            selectedOffer.ExpirationDate.Value < todayUtc)
        {
            return $"Offer #{selectedOffer.OfferId} passed ExpirationDate ({selectedOffer.ExpirationDate.Value:yyyy-MM-dd} UTC) — Accept disabled; Expire or Withdraw available.";
        }

        return OfferStatuses.IsDraft(selectedOffer.Status)
            ? $"Offer #{selectedOffer.OfferId} (Draft) — edit terms, Submit (advances stage to Negotiation), Withdraw, or Archive."
            : OfferStatuses.IsSubmitted(selectedOffer.Status)
                ? $"Offer #{selectedOffer.OfferId} (Submitted) — Accept (marks Won), Reject, Withdraw, or Expire when past ExpirationDate."
                : $"Offer #{selectedOffer.OfferId} ({selectedOffer.Status}) — terminal status; View Details or Archive.";
    }

    public bool ReplaceCachedOpportunity(SalesOpportunityDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _opportunities.FindIndex(x => x.SalesOpportunityId == updated.SalesOpportunityId);
        if (idx < 0) return false;

        _opportunities[idx] = updated;
        return true;
    }

    public bool ReplaceCachedOffer(OfferDto updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        int idx = _offers.FindIndex(o => o.OfferId == updated.OfferId);
        if (idx < 0) return false;

        _offers[idx] = updated;
        return true;
    }

    public async Task<SalesOpportunityDto> LoadOpportunityDetailsAsync(
        int opportunityId,
        CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetSalesOpportunityAsync(opportunityId, cancellationToken);
        ReplaceCachedOpportunity(fresh);
        return fresh;
    }

    public async Task<OfferDto> LoadOfferDetailsAsync(
        int opportunityId,
        int offerId,
        CancellationToken cancellationToken = default)
    {
        var fresh = await _gateway.GetOfferAsync(opportunityId, offerId, cancellationToken);
        ReplaceCachedOffer(fresh);
        return fresh;
    }

    public async Task<SalesEditorLookupsResult> LoadEditorLookupsAsync(
        bool loadLeads,
        bool loadProperties,
        CancellationToken cancellationToken = default)
    {
        Task<List<LeadDto>>? leadsTask = loadLeads ? _gateway.GetLeadsAsync(cancellationToken) : null;
        Task<List<PropertyDto>>? propsTask = loadProperties ? _gateway.GetPropertiesAsync(cancellationToken) : null;

        if (leadsTask is not null && propsTask is not null)
        {
            await Task.WhenAll(leadsTask, propsTask);
        }
        else if (leadsTask is not null)
        {
            await leadsTask;
        }
        else if (propsTask is not null)
        {
            await propsTask;
        }

        IReadOnlyList<LeadDto>? loadedLeads = null;
        if (leadsTask is not null)
        {
            _leads = leadsTask.Result ?? [];
            LeadsLoaded = true;
            loadedLeads = _leads;
        }

        IReadOnlyList<PropertyDto>? loadedProps = null;
        if (propsTask is not null)
        {
            _properties = propsTask.Result ?? [];
            PropertiesLoaded = true;
            loadedProps = _properties;
        }

        return new SalesEditorLookupsResult(loadedLeads, loadedProps);
    }

    public Task<SalesOpportunityDto> CreateOpportunityAsync(
        CreateSalesOpportunityDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or modify sales opportunities.");
        return _gateway.CreateSalesOpportunityAsync(request, cancellationToken);
    }

    public Task<SalesOpportunityDto> UpdateOpportunityAsync(
        int opportunityId,
        UpdateSalesOpportunityDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or modify sales opportunities.");
        return _gateway.UpdateSalesOpportunityAsync(opportunityId, request, cancellationToken);
    }

    public Task<SalesOpportunityDto> ChangeOpportunityStageAsync(
        int opportunityId,
        string stage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stage))
        {
            throw new ArgumentException("Target stage is required.", nameof(stage));
        }

        EnsureAgent("Only Agents can change the opportunity pipeline stage.");
        return _gateway.ChangeSalesOpportunityStageAsync(opportunityId, stage, cancellationToken);
    }

    public Task<SalesOpportunityDto> LoseOpportunityAsync(
        int opportunityId,
        LoseSalesOpportunityDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can update the outcome of a sales opportunity.");
        return _gateway.LoseSalesOpportunityAsync(opportunityId, request, cancellationToken);
    }

    public Task<SalesOpportunityDto> CancelOpportunityAsync(
        int opportunityId,
        CancelSalesOpportunityDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can update the outcome of a sales opportunity.");
        return _gateway.CancelSalesOpportunityAsync(opportunityId, request, cancellationToken);
    }

    public Task<SalesOperationResult<SalesOpportunityDto>> ArchiveOpportunityAsync(
        SalesOpportunityDto opportunity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(opportunity);

        if (!IsAgent)
        {
            return Task.FromResult(new SalesOperationResult<SalesOpportunityDto>(false, false, false, null, null, "Only Agents can archive sales opportunities."));
        }

        if (!opportunity.IsActive || SalesOpportunityStages.IsWon(opportunity.Stage))
        {
            return Task.FromResult(new SalesOperationResult<SalesOpportunityDto>(false, false, false, null, null, $"Opportunity '{opportunity.OpportunityCode}' cannot be archived."));
        }

        return ExecuteOpportunityOperationAsync(
            () => _gateway.ArchiveSalesOpportunityAsync(opportunity.SalesOpportunityId, cancellationToken),
            archived => $"Archived sales opportunity '{archived.OpportunityCode}'.",
            cancellationToken);
    }

    public Task<SalesOpportunityDto> RestoreOpportunityAsync(int opportunityId, CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can restore sales opportunities.");
        return _gateway.RestoreSalesOpportunityAsync(opportunityId, cancellationToken);
    }

    public Task<OfferDto> CreateOfferAsync(int opportunityId, SaveOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or modify offers.");
        return _gateway.CreateOfferAsync(opportunityId, request, cancellationToken);
    }

    public Task<OfferDto> UpdateOfferAsync(int opportunityId, int offerId, SaveOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can create or modify offers.");
        return _gateway.UpdateOfferAsync(opportunityId, offerId, request, cancellationToken);
    }

    public Task<SalesOperationResult<OfferDto>> SubmitOfferAsync(
        SalesOpportunityDto parentOpportunity,
        OfferDto offer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parentOpportunity);
        ArgumentNullException.ThrowIfNull(offer);

        if (!IsAgent)
        {
            return Task.FromResult(new SalesOperationResult<OfferDto>(false, false, false, null, null, "Only Agents can submit offers."));
        }

        if (!parentOpportunity.IsActive || !SalesOpportunityStages.IsOpen(parentOpportunity.Stage) || !offer.IsActive || !OfferStatuses.IsDraft(offer.Status))
        {
            return Task.FromResult(new SalesOperationResult<OfferDto>(false, false, false, null, null, $"Offer #{offer.OfferId} is not eligible for submission."));
        }

        return ExecuteOfferOperationAsync(
            () => _gateway.SubmitOfferAsync(parentOpportunity.SalesOpportunityId, offer.OfferId, cancellationToken),
            submitted => $"Submitted offer #{submitted.OfferId}. Parent opportunity refreshed.",
            cancellationToken);
    }

    public Task<OfferDto> AcceptOfferAsync(int opportunityId, int offerId, AcceptOfferDto? request, CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can change offer statuses.");
        return _gateway.AcceptOfferAsync(opportunityId, offerId, request, cancellationToken);
    }

    public Task<OfferDto> RejectOfferAsync(int opportunityId, int offerId, RejectOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can change offer statuses.");
        return _gateway.RejectOfferAsync(opportunityId, offerId, request, cancellationToken);
    }

    public Task<OfferDto> WithdrawOfferAsync(int opportunityId, int offerId, WithdrawOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAgent("Only Agents can change offer statuses.");
        return _gateway.WithdrawOfferAsync(opportunityId, offerId, request, cancellationToken);
    }

    public Task<OfferDto> ExpireOfferAsync(int opportunityId, int offerId, ExpireOfferDto? request, CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can change offer statuses.");
        return _gateway.ExpireOfferAsync(opportunityId, offerId, request, cancellationToken);
    }

    public Task<SalesOperationResult<OfferDto>> ArchiveOfferAsync(
        SalesOpportunityDto parentOpportunity,
        OfferDto offer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parentOpportunity);
        ArgumentNullException.ThrowIfNull(offer);

        if (!IsAgent)
        {
            return Task.FromResult(new SalesOperationResult<OfferDto>(false, false, false, null, null, "Only Agents can archive offers."));
        }

        if (!parentOpportunity.IsActive || SalesOpportunityStages.IsWon(parentOpportunity.Stage) || !offer.IsActive || !OfferStatuses.CanArchive(offer.Status))
        {
            return Task.FromResult(new SalesOperationResult<OfferDto>(false, false, false, null, null, $"Offer #{offer.OfferId} cannot be archived."));
        }

        return ExecuteOfferOperationAsync(
            () => _gateway.ArchiveOfferAsync(parentOpportunity.SalesOpportunityId, offer.OfferId, cancellationToken),
            archived => $"Archived offer #{archived.OfferId}.",
            cancellationToken);
    }

    public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken = default)
    {
        EnsureAgent("Only Agents can restore offers.");
        return _gateway.RestoreOfferAsync(opportunityId, offerId, cancellationToken);
    }

    private async Task<SalesOperationResult<T>> ExecuteOperationAsync<T>(
        Func<Task<T>> operation,
        Func<T, string> successFormatter,
        CancellationToken cancellationToken) where T : class
    {
        try
        {
            var data = await operation();
            return new SalesOperationResult<T>(true, false, false, data, successFormatter(data), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SalesOperationResult<T>(false, true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new SalesOperationResult<T>(false, false, true, null, null, null);
            }

            return new SalesOperationResult<T>(false, false, false, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new SalesOperationResult<T>(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    private async Task<SalesOperationResult<SalesOpportunityDto>> ExecuteOpportunityOperationAsync(
        Func<Task<SalesOpportunityDto>> op,
        Func<SalesOpportunityDto, string> successFormatter,
        CancellationToken ct)
    {
        var result = await ExecuteOperationAsync(op, successFormatter, ct);
        if (result.Succeeded && result.Data is not null)
        {
            ReplaceCachedOpportunity(result.Data);
        }

        return result;
    }

    private async Task<SalesOperationResult<OfferDto>> ExecuteOfferOperationAsync(
        Func<Task<OfferDto>> op,
        Func<OfferDto, string> successFormatter,
        CancellationToken ct)
    {
        var result = await ExecuteOperationAsync(op, successFormatter, ct);
        if (result.Succeeded && result.Data is not null)
        {
            ReplaceCachedOffer(result.Data);
        }

        return result;
    }

    private bool MatchesOpportunitySearch(SalesOpportunityDto item, string query)
    {
        string agentText = ResolveAgentDisplay(item.AssignedAgentUserId);

        return item.OpportunityCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.LeadName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.PropertyCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.PropertyName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               agentText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               SalesOpportunityStages.ToDisplayLabel(item.Stage).Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(item.Notes) && item.Notes.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatCurrencyValue(decimal? amount) =>
        amount.HasValue ? $"PHP {amount.Value:N2}" : "—";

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

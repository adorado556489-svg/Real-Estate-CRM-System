using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record CommissionDropdownOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public sealed record CommissionActionState(
    bool CanFilter,
    bool CanDatePickers,
    bool CanResetFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanChangePageSize,
    bool CanCreateCommission,
    bool CanViewDetails,
    bool CanApprove,
    bool CanMarkPaid,
    bool CanCancel,
    bool CanConfigureOrChangeRate,
    bool CanEditActiveSettingDetails,
    bool CanActivateSelectedHistoryRate,
    string ActionHint);

public sealed record CommissionsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PaginatedAgentCommissionsDto? Page,
    ActiveCommissionRuleResponseDto? ActiveRuleSnapshot,
    int EffectivePage,
    string? ErrorMessage);

public sealed record CommissionSettingsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<CommissionRuleDto> AllRules,
    ActiveCommissionRuleResponseDto? ActiveSnapshot,
    CommissionRuleDto? ActiveRule,
    IReadOnlyList<CommissionRuleDto> HistoricalRules,
    string? ErrorMessage);

public sealed record CommissionOperationResult<T>(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    T? Data,
    string? ErrorMessage,
    ApiClientException? ApiError = null);

internal interface ICommissionsApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    int? ActiveCompanyDatabaseId { get; }

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);
    Task<ActiveCommissionRuleResponseDto> GetActiveCommissionRuleAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CommissionRuleDto>> GetCommissionRulesAsync(bool? isActive, CancellationToken cancellationToken);
    Task<CommissionRuleDto> CreateCommissionRuleAsync(CreateCommissionRuleRequestDto request, CancellationToken cancellationToken);
    Task<CommissionRuleDto> UpdateCommissionRuleAsync(int ruleId, UpdateCommissionRuleRequestDto request, CancellationToken cancellationToken);
    Task<CommissionRuleDto> SetCommissionRuleStatusAsync(int ruleId, bool isActive, CancellationToken cancellationToken);
    Task<IReadOnlyList<EligibleCommissionDealDto>> GetEligibleCommissionDealsAsync(CancellationToken cancellationToken);
    Task<CommissionPreviewDto> PreviewCommissionAsync(int salesOpportunityId, CancellationToken cancellationToken);
    Task<AgentCommissionDto> CreateCommissionAsync(CreateCommissionRequestDto request, CancellationToken cancellationToken);
    Task<PaginatedAgentCommissionsDto> GetCommissionsAsync(CommissionsQuery? query, CancellationToken cancellationToken);
    Task<AgentCommissionDto> GetCommissionAsync(int commissionId, CancellationToken cancellationToken);
    Task<AgentCommissionDto> ApproveCommissionAsync(int commissionId, CancellationToken cancellationToken);
    Task<AgentCommissionDto> MarkCommissionPaidAsync(int commissionId, MarkCommissionPaidRequestDto request, CancellationToken cancellationToken);
    Task<AgentCommissionDto> CancelCommissionAsync(int commissionId, CancelCommissionRequestDto request, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Agent Commissions, Admin commission lifecycle
/// transitions, and Company Commission Settings rules.
/// </summary>
public sealed class CommissionsController
{
    private sealed class CrmApiClientCommissionsGateway : ICommissionsApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientCommissionsGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAdmin => _api.Session.IsAdmin;
        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);

        public Task<ActiveCommissionRuleResponseDto> GetActiveCommissionRuleAsync(CancellationToken cancellationToken) =>
            _api.GetActiveCommissionRuleAsync(cancellationToken);

        public Task<IReadOnlyList<CommissionRuleDto>> GetCommissionRulesAsync(bool? isActive, CancellationToken cancellationToken) =>
            _api.GetCommissionRulesAsync(isActive, cancellationToken);

        public Task<CommissionRuleDto> CreateCommissionRuleAsync(CreateCommissionRuleRequestDto request, CancellationToken cancellationToken) =>
            _api.CreateCommissionRuleAsync(request, cancellationToken);

        public Task<CommissionRuleDto> UpdateCommissionRuleAsync(int ruleId, UpdateCommissionRuleRequestDto request, CancellationToken cancellationToken) =>
            _api.UpdateCommissionRuleAsync(ruleId, request, cancellationToken);

        public Task<CommissionRuleDto> SetCommissionRuleStatusAsync(int ruleId, bool isActive, CancellationToken cancellationToken) =>
            _api.SetCommissionRuleStatusAsync(ruleId, isActive, cancellationToken);

        public Task<IReadOnlyList<EligibleCommissionDealDto>> GetEligibleCommissionDealsAsync(CancellationToken cancellationToken) =>
            _api.GetEligibleCommissionDealsAsync(cancellationToken);

        public Task<CommissionPreviewDto> PreviewCommissionAsync(int salesOpportunityId, CancellationToken cancellationToken) =>
            _api.PreviewCommissionAsync(salesOpportunityId, cancellationToken);

        public Task<AgentCommissionDto> CreateCommissionAsync(CreateCommissionRequestDto request, CancellationToken cancellationToken) =>
            _api.CreateCommissionAsync(request, cancellationToken);

        public Task<PaginatedAgentCommissionsDto> GetCommissionsAsync(CommissionsQuery? query, CancellationToken cancellationToken) =>
            _api.GetCommissionsAsync(query, cancellationToken);

        public Task<AgentCommissionDto> GetCommissionAsync(int commissionId, CancellationToken cancellationToken) =>
            _api.GetCommissionAsync(commissionId, cancellationToken);

        public Task<AgentCommissionDto> ApproveCommissionAsync(int commissionId, CancellationToken cancellationToken) =>
            _api.ApproveCommissionAsync(commissionId, cancellationToken);

        public Task<AgentCommissionDto> MarkCommissionPaidAsync(int commissionId, MarkCommissionPaidRequestDto request, CancellationToken cancellationToken) =>
            _api.MarkCommissionPaidAsync(commissionId, request, cancellationToken);

        public Task<AgentCommissionDto> CancelCommissionAsync(int commissionId, CancelCommissionRequestDto request, CancellationToken cancellationToken) =>
            _api.CancelCommissionAsync(commissionId, request, cancellationToken);
    }

    private readonly ICommissionsApiGateway _gateway;
    private PaginatedAgentCommissionsDto? _lastPage;
    private List<AgentCommissionDto> _commissions = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private ActiveCommissionRuleResponseDto? _activeRuleSnapshot;
    private List<CommissionRuleDto> _allRules = [];
    private CommissionRuleDto? _activeAdminRule;
    private List<CommissionRuleDto> _historicalRules = [];

    public CommissionsController(CrmApiClient api)
        : this(new CrmApiClientCommissionsGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal CommissionsController(ICommissionsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public bool HasActiveDatabase => _gateway.ActiveCompanyDatabaseId.HasValue;

    public PaginatedAgentCommissionsDto? LastPage => _lastPage;
    public IReadOnlyList<AgentCommissionDto> Commissions => _commissions;
    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;
    public ActiveCommissionRuleResponseDto? ActiveRuleSnapshot => _activeRuleSnapshot;
    public IReadOnlyList<CommissionRuleDto> AllRules => _allRules;
    public CommissionRuleDto? ActiveAdminRule => _activeAdminRule;
    public IReadOnlyList<CommissionRuleDto> HistoricalRules => _historicalRules;
    public bool HasLoadError { get; private set; }
    public bool HasSettingsLoadError { get; private set; }

    public IReadOnlyList<CommissionDropdownOption> BuildAgentFilterOptions()
    {
        var options = new List<CommissionDropdownOption> { new("All Company Agents", null) };
        foreach (var agent in _agents)
        {
            string label = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive) label = $"{label} (Inactive)";
            options.Add(new CommissionDropdownOption(label, agent.Id));
        }

        return options;
    }

    public CommissionsQuery BuildQuery(
        string? search,
        string? status,
        string? creditedAgentUserId,
        bool dateFilterEnabled,
        DateTime fromDate,
        DateTime toDate,
        int page,
        int pageSize)
    {
        var fromDateOnly = dateFilterEnabled ? DateOnly.FromDateTime(fromDate.Date) : (DateOnly?)null;
        var toDateOnly = dateFilterEnabled ? DateOnly.FromDateTime(toDate.Date) : (DateOnly?)null;
        if (fromDateOnly.HasValue && toDateOnly.HasValue && fromDateOnly.Value > toDateOnly.Value)
        {
            (fromDateOnly, toDateOnly) = (toDateOnly, fromDateOnly);
        }

        return new CommissionsQuery
        {
            Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            Status = string.IsNullOrWhiteSpace(status) ? null : status.Trim(),
            CreditedAgentUserId = IsAdmin && !string.IsNullOrWhiteSpace(creditedAgentUserId)
                ? creditedAgentUserId.Trim()
                : null,
            DateFrom = fromDateOnly,
            DateTo = toDateOnly,
            Page = Math.Max(1, page),
            PageSize = Math.Max(1, pageSize),
        };
    }

    public async Task<bool> LoadAgentsSafeAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            _agents = [];
            return true;
        }

        try
        {
            var agents = await _gateway.GetAgentsAsync(includeInactive: true, search: null, cancellationToken);
            _agents = agents ?? [];
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task<ActiveCommissionRuleResponseDto?> LoadActiveRuleSafeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _activeRuleSnapshot = await _gateway.GetActiveCommissionRuleAsync(cancellationToken);
            return _activeRuleSnapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return _activeRuleSnapshot;
        }
        catch
        {
            return _activeRuleSnapshot;
        }
    }

    public async Task<CommissionsLoadResult> LoadCommissionsAsync(
        CommissionsQuery query,
        bool includeActiveRuleBanner = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        HasLoadError = false;

        try
        {
            if (includeActiveRuleBanner)
            {
                await LoadActiveRuleSafeAsync(cancellationToken);
            }

            var pageResponse = await _gateway.GetCommissionsAsync(query, cancellationToken);
            if (pageResponse.TotalPages > 0 && query.Page > pageResponse.TotalPages)
            {
                var clampedQuery = new CommissionsQuery
                {
                    Search = query.Search,
                    Status = query.Status,
                    CreditedAgentUserId = query.CreditedAgentUserId,
                    DateFrom = query.DateFrom,
                    DateTo = query.DateTo,
                    Page = pageResponse.TotalPages,
                    PageSize = query.PageSize,
                };
                pageResponse = await _gateway.GetCommissionsAsync(clampedQuery, cancellationToken);
            }

            _lastPage = pageResponse;
            _commissions = pageResponse.Items.ToList();
            HasLoadError = false;
            return new CommissionsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Page: pageResponse,
                ActiveRuleSnapshot: _activeRuleSnapshot,
                EffectivePage: pageResponse.Page,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommissionsLoadResult(false, true, false, _lastPage, _activeRuleSnapshot, query.Page, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CommissionsLoadResult(false, false, true, _lastPage, _activeRuleSnapshot, query.Page, null);
            }

            HasLoadError = true;
            _lastPage = null;
            _commissions = [];
            return new CommissionsLoadResult(false, false, false, null, _activeRuleSnapshot, query.Page, ex.Message);
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            _lastPage = null;
            _commissions = [];
            return new CommissionsLoadResult(
                false,
                false,
                false,
                null,
                _activeRuleSnapshot,
                query.Page,
                $"Unexpected error while loading commissions: {ex.Message}");
        }
    }

    public async Task<CommissionSettingsLoadResult> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new CommissionSettingsLoadResult(
                false,
                false,
                false,
                Array.Empty<CommissionRuleDto>(),
                _activeRuleSnapshot,
                null,
                Array.Empty<CommissionRuleDto>(),
                "Only Administrators can view or modify company commission settings.");
        }

        HasSettingsLoadError = false;

        try
        {
            var rulesTask = _gateway.GetCommissionRulesAsync(isActive: null, cancellationToken);
            var activeTask = _gateway.GetActiveCommissionRuleAsync(cancellationToken);
            await Task.WhenAll(rulesTask, activeTask);

            var rules = (await rulesTask).ToList();
            var activeSnapshot = await activeTask;
            var activeRule = activeSnapshot.ActiveRule ?? rules.FirstOrDefault(r => r.IsActive);
            var historical = rules
                .Where(r => !r.IsActive)
                .OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt)
                .ThenByDescending(r => r.CommissionRuleId)
                .ToList();

            _allRules = rules;
            _activeRuleSnapshot = activeSnapshot;
            _activeAdminRule = activeRule;
            _historicalRules = historical;

            return new CommissionSettingsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                AllRules: rules,
                ActiveSnapshot: activeSnapshot,
                ActiveRule: activeRule,
                HistoricalRules: historical,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommissionSettingsLoadResult(false, true, false, _allRules, _activeRuleSnapshot, _activeAdminRule, _historicalRules, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CommissionSettingsLoadResult(false, false, true, _allRules, _activeRuleSnapshot, _activeAdminRule, _historicalRules, null);
            }

            HasSettingsLoadError = true;
            _allRules = [];
            _activeAdminRule = null;
            _historicalRules = [];
            return new CommissionSettingsLoadResult(
                false,
                false,
                false,
                Array.Empty<CommissionRuleDto>(),
                _activeRuleSnapshot,
                null,
                Array.Empty<CommissionRuleDto>(),
                ex.Message);
        }
        catch (Exception ex)
        {
            HasSettingsLoadError = true;
            _allRules = [];
            _activeAdminRule = null;
            _historicalRules = [];
            return new CommissionSettingsLoadResult(
                false,
                false,
                false,
                Array.Empty<CommissionRuleDto>(),
                _activeRuleSnapshot,
                null,
                Array.Empty<CommissionRuleDto>(),
                $"Unexpected error while loading commission settings: {ex.Message}");
        }
    }

    public static bool CanApprove(AgentCommissionDto? commission, bool isAdmin) =>
        isAdmin &&
        commission is not null &&
        string.Equals(commission.Status, AgentCommissionStatuses.Pending, StringComparison.OrdinalIgnoreCase);

    public static bool CanMarkPaid(AgentCommissionDto? commission, bool isAdmin) =>
        isAdmin &&
        commission is not null &&
        string.Equals(commission.Status, AgentCommissionStatuses.Approved, StringComparison.OrdinalIgnoreCase);

    public static bool CanCancel(AgentCommissionDto? commission, bool isAdmin) =>
        isAdmin &&
        commission is not null &&
        (string.Equals(commission.Status, AgentCommissionStatuses.Pending, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(commission.Status, AgentCommissionStatuses.Approved, StringComparison.OrdinalIgnoreCase));

    public static bool IsRuleEditable(CommissionRuleDto? rule, bool isAdmin) =>
        isAdmin && rule is not null;

    public CommissionActionState EvaluateActionState(
        AgentCommissionDto? selectedCommission,
        CommissionRuleDto? selectedHistoryRule,
        bool isSettingsTab,
        bool isLoading,
        bool isDateFilterChecked,
        bool activeRuleExists)
    {
        bool hasSelection = selectedCommission is not null;
        string hint = selectedCommission is null
            ? "Select a commission record to inspect breakdown details."
            : $"{selectedCommission.CommissionCode} ({selectedCommission.Status}) — PHP {selectedCommission.CommissionAmount:N2} ({selectedCommission.AppliedRatePercent:0.##}% of PHP {selectedCommission.BasisAmount:N2})";

        return new CommissionActionState(
            CanFilter: !isLoading && !isSettingsTab,
            CanDatePickers: !isLoading && !isSettingsTab && isDateFilterChecked,
            CanResetFilters: !isLoading && !isSettingsTab,
            CanRefresh: !isLoading,
            CanRetry: !isLoading,
            CanChangePageSize: !isLoading && !isSettingsTab,
            CanCreateCommission: !isLoading && IsAdmin,
            CanViewDetails: !isLoading && hasSelection,
            CanApprove: !isLoading && CanApprove(selectedCommission, IsAdmin),
            CanMarkPaid: !isLoading && CanMarkPaid(selectedCommission, IsAdmin),
            CanCancel: !isLoading && CanCancel(selectedCommission, IsAdmin),
            CanConfigureOrChangeRate: !isLoading && IsAdmin,
            CanEditActiveSettingDetails: !isLoading && IsAdmin && activeRuleExists,
            CanActivateSelectedHistoryRate: !isLoading && IsAdmin && selectedHistoryRule is not null,
            ActionHint: hint);
    }

    public Task<CommissionOperationResult<AgentCommissionDto>> GetCommissionAsync(
        int commissionId,
        CancellationToken cancellationToken = default)
    {
        if (commissionId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(false, false, false, null, "A valid commission ID is required."));
        }

        return ExecuteAsync(() => _gateway.GetCommissionAsync(commissionId, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<IReadOnlyList<EligibleCommissionDealDto>>> GetEligibleDealsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<IReadOnlyList<EligibleCommissionDealDto>>(
                false,
                false,
                false,
                null,
                "Only Administrators can view eligible deals or create commissions."));
        }

        return ExecuteAsync(() => _gateway.GetEligibleCommissionDealsAsync(cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<CommissionPreviewDto>> PreviewCommissionAsync(
        int salesOpportunityId,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionPreviewDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can preview commission calculations."));
        }

        if (salesOpportunityId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionPreviewDto>(
                false,
                false,
                false,
                null,
                "A valid Won Sales Opportunity is required."));
        }

        return ExecuteAsync(() => _gateway.PreviewCommissionAsync(salesOpportunityId, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<AgentCommissionDto>> CreateCommissionAsync(
        CreateCommissionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can create agent commissions."));
        }

        if (request.SalesOpportunityId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Please select a Won Sales Opportunity."));
        }

        return ExecuteAsync(() => _gateway.CreateCommissionAsync(request, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<AgentCommissionDto>> ApproveCommissionAsync(
        int commissionId,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can approve commissions."));
        }

        if (commissionId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "A valid commission ID is required."));
        }

        return ExecuteAsync(() => _gateway.ApproveCommissionAsync(commissionId, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<AgentCommissionDto>> MarkCommissionPaidAsync(
        int commissionId,
        MarkCommissionPaidRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can mark commissions as paid."));
        }

        if (commissionId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "A valid commission ID is required."));
        }

        if (string.IsNullOrWhiteSpace(request.PayoutDate))
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Payout date is required."));
        }

        if (string.IsNullOrWhiteSpace(request.PayoutMethod))
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Payout method is required."));
        }

        return ExecuteAsync(() => _gateway.MarkCommissionPaidAsync(commissionId, request, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<AgentCommissionDto>> CancelCommissionAsync(
        int commissionId,
        CancelCommissionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can cancel commissions."));
        }

        if (commissionId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "A valid commission ID is required."));
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Task.FromResult(new CommissionOperationResult<AgentCommissionDto>(
                false,
                false,
                false,
                null,
                "Cancellation reason is required."));
        }

        return ExecuteAsync(() => _gateway.CancelCommissionAsync(commissionId, request, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<CommissionRuleDto>> CreateCommissionRuleAsync(
        CreateCommissionRuleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can manage company commission settings."));
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Setting name is required."));
        }

        if (request.RatePercent <= 0m || request.RatePercent > 100m)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Commission rate must be greater than 0% and at most 100%."));
        }

        return ExecuteAsync(() => _gateway.CreateCommissionRuleAsync(request, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<CommissionRuleDto>> UpdateCommissionRuleAsync(
        int ruleId,
        UpdateCommissionRuleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can manage company commission settings."));
        }

        if (ruleId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "A valid commission rule ID is required."));
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Setting name is required."));
        }

        if (request.RatePercent.HasValue && (request.RatePercent.Value <= 0m || request.RatePercent.Value > 100m))
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Commission rate must be greater than 0% and at most 100%."));
        }

        return ExecuteAsync(() => _gateway.UpdateCommissionRuleAsync(ruleId, request, cancellationToken), cancellationToken);
    }

    public Task<CommissionOperationResult<CommissionRuleDto>> SetCommissionRuleStatusAsync(
        int ruleId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "Only Administrators can activate or deactivate commission rates."));
        }

        if (ruleId <= 0)
        {
            return Task.FromResult(new CommissionOperationResult<CommissionRuleDto>(
                false,
                false,
                false,
                null,
                "A valid commission rule ID is required."));
        }

        return ExecuteAsync(() => _gateway.SetCommissionRuleStatusAsync(ruleId, isActive, cancellationToken), cancellationToken);
    }

    private async Task<CommissionOperationResult<T>> ExecuteAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        try
        {
            var data = await action();
            return new CommissionOperationResult<T>(true, false, false, data, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommissionOperationResult<T>(false, true, false, default, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CommissionOperationResult<T>(false, false, true, default, null, ex);
            }

            return new CommissionOperationResult<T>(false, false, false, default, ex.Message, ex);
        }
        catch (Exception ex)
        {
            return new CommissionOperationResult<T>(false, false, false, default, $"Operation failed: {ex.Message}");
        }
    }
}

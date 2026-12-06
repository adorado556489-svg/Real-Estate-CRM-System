using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record PaymentDropdownOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public sealed record PaymentActionState(
    bool CanFilter,
    bool CanDatePickers,
    bool CanResetFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanChangePageSize,
    bool CanRecordPayment,
    bool CanViewDetails,
    bool CanVoid,
    bool CanRefund,
    string ActionHint);

public sealed record PaymentsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PaginatedCustomerPaymentsDto? Page,
    int EffectivePage,
    string? ErrorMessage);

public sealed record PaymentOperationResult<T>(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    T? Data,
    string? ErrorMessage);

public sealed record RecordPaymentLookupsResult(
    IReadOnlyList<CustomerDto> EligibleCustomers,
    IReadOnlyList<SalesOpportunityDto> EligibleOpportunities,
    IReadOnlyList<SalesOpportunityDto> AllWonOpportunities,
    IReadOnlySet<int> ActiveCustomerLeadIds);

internal interface IPaymentsApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken);
    Task<PaginatedCustomerPaymentsDto> GetPaymentsAsync(CustomerPaymentsQuery? query, CancellationToken cancellationToken);
    Task<CustomerPaymentDto> GetPaymentAsync(int paymentId, CancellationToken cancellationToken);
    Task<CustomerPaymentDto> RecordPaymentAsync(RecordCustomerPaymentDto request, CancellationToken cancellationToken);
    Task<OpportunityPaymentSummaryDto> GetOpportunityPaymentsAsync(int opportunityId, CancellationToken cancellationToken);
    Task<CustomerPaymentDto> VoidPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken);
    Task<CustomerPaymentDto> RefundPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken);
    Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken cancellationToken);
    Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating Customer Payments pagination, filtering,
/// deal balance loading, payment recording, and Admin-only Void/Refund reversals.
/// </summary>
public sealed class PaymentsController
{
    private sealed class CrmApiClientPaymentsGateway : IPaymentsApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientPaymentsGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAdmin => _api.Session.IsAdmin;
        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public AuthenticatedUserDto? CurrentUser => _api.Session.User;
        public AuthenticatedCompanyDto? Company => _api.Session.Company;
        public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
        public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

        public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(bool includeInactive, string? search, CancellationToken cancellationToken) =>
            _api.GetAgentsAsync(includeInactive, search, cancellationToken);

        public Task<PaginatedCustomerPaymentsDto> GetPaymentsAsync(CustomerPaymentsQuery? query, CancellationToken cancellationToken) =>
            _api.GetPaymentsAsync(query, cancellationToken);

        public Task<CustomerPaymentDto> GetPaymentAsync(int paymentId, CancellationToken cancellationToken) =>
            _api.GetPaymentAsync(paymentId, cancellationToken);

        public Task<CustomerPaymentDto> RecordPaymentAsync(RecordCustomerPaymentDto request, CancellationToken cancellationToken) =>
            _api.RecordPaymentAsync(request, cancellationToken);

        public Task<OpportunityPaymentSummaryDto> GetOpportunityPaymentsAsync(int opportunityId, CancellationToken cancellationToken) =>
            _api.GetOpportunityPaymentsAsync(opportunityId, cancellationToken);

        public Task<CustomerPaymentDto> VoidPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken) =>
            _api.VoidPaymentAsync(paymentId, reason, cancellationToken);

        public Task<CustomerPaymentDto> RefundPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken) =>
            _api.RefundPaymentAsync(paymentId, reason, cancellationToken);

        public Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(SalesOpportunityQuery? query, CancellationToken cancellationToken) =>
            _api.GetSalesOpportunitiesAsync(query, cancellationToken);

        public Task<PaginatedCustomersDto> GetCustomersAsync(CustomerQuery? query, CancellationToken cancellationToken) =>
            _api.GetCustomersAsync(query, cancellationToken);
    }

    private readonly IPaymentsApiGateway _gateway;
    private PaginatedCustomerPaymentsDto? _lastPage;
    private List<CustomerPaymentDto> _pageItems = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public PaymentsController(CrmApiClient api)
        : this(new CrmApiClientPaymentsGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal PaymentsController(IPaymentsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;
    public bool IsAuthenticated => _gateway.IsAuthenticated;
    public bool HasActiveDatabase => _gateway.ActiveCompanyDatabaseId.HasValue;

    public PaginatedCustomerPaymentsDto? LastPage => _lastPage;
    public IReadOnlyList<CustomerPaymentDto> PageItems => _pageItems;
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
            : dbId.HasValue ? $"Database {dbId.Value}" : "Tenant Database";

        string scope = IsAdmin
            ? "Company-wide customer payments & audit reversals"
            : "Record & track payments for your assigned customers";

        return $"{companyText} • {dbText} — {scope}";
    }

    public IReadOnlyList<PaymentDropdownOption> BuildAgentFilterOptions()
    {
        var options = new List<PaymentDropdownOption> { new("All Agents", null) };
        foreach (var agent in _agents)
        {
            string label = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive) label = $"{label} (Inactive)";
            options.Add(new PaymentDropdownOption(label, agent.Id));
        }

        return options;
    }

    public async Task<bool> LoadAgentDirectorySafeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var agents = await _gateway.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken);
            _agents = agents ?? [];
            _agentLookup = _agents
                .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                .GroupBy(a => a.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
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

    public async Task<PaymentsLoadResult> LoadPaymentsAsync(
        CustomerPaymentsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        HasLoadError = false;

        try
        {
            var pageResponse = await _gateway.GetPaymentsAsync(query, cancellationToken);
            if (pageResponse.TotalPages > 0 && query.Page > pageResponse.TotalPages)
            {
                var clampedQuery = new CustomerPaymentsQuery
                {
                    Search = query.Search,
                    CustomerId = query.CustomerId,
                    SalesOpportunityId = query.SalesOpportunityId,
                    OfferId = query.OfferId,
                    PaymentType = query.PaymentType,
                    PaymentMethod = query.PaymentMethod,
                    Status = query.Status,
                    PaymentDateFrom = query.PaymentDateFrom,
                    PaymentDateTo = query.PaymentDateTo,
                    AssignedAgentUserId = query.AssignedAgentUserId,
                    Page = pageResponse.TotalPages,
                    PageSize = query.PageSize,
                };
                pageResponse = await _gateway.GetPaymentsAsync(clampedQuery, cancellationToken);
            }

            _lastPage = pageResponse;
            _pageItems = pageResponse.Items.ToList();
            HasLoadError = false;
            return new PaymentsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Page: pageResponse,
                EffectivePage: pageResponse.Page,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PaymentsLoadResult(false, true, false, _lastPage, query.Page, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new PaymentsLoadResult(false, false, true, _lastPage, query.Page, null);
            }

            HasLoadError = true;
            _lastPage = null;
            _pageItems = [];
            return new PaymentsLoadResult(false, false, false, null, query.Page, ex.Message);
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            _lastPage = null;
            _pageItems = [];
            return new PaymentsLoadResult(false, false, false, null, query.Page, $"Unexpected error while loading payments: {ex.Message}");
        }
    }

    public static bool CanReversePayment(CustomerPaymentDto? payment, bool isAdmin) =>
        isAdmin &&
        payment is not null &&
        string.Equals(payment.Status, CustomerPaymentStatuses.Completed, StringComparison.OrdinalIgnoreCase);

    public bool IsReversalEligible(CustomerPaymentDto? payment, bool isVoid, out string? reason)
    {
        if (!IsAdmin)
        {
            reason = "Only Administrators can void or refund customer payments.";
            return false;
        }

        if (payment is null || !string.Equals(payment.Status, CustomerPaymentStatuses.Completed, StringComparison.OrdinalIgnoreCase))
        {
            string code = payment?.PaymentCode ?? "Payment";
            string status = payment?.Status ?? "Unknown";
            reason = $"Payment '{code}' has status '{status}'. Only Completed payments can be {(isVoid ? "voided" : "refunded")}.";
            return false;
        }

        reason = null;
        return true;
    }

    public PaymentActionState EvaluateActionState(
        CustomerPaymentDto? selected,
        bool isLoading,
        bool isDateFilterChecked)
    {
        bool hasSelection = selected is not null;
        bool canReverse = !isLoading && CanReversePayment(selected, IsAdmin);

        string hint = selected is null
            ? "Select a payment row to inspect full receipt details and deal balance."
            : $"{selected.PaymentCode} ({selected.Status})  •  Deal Remaining Balance: PHP {selected.DealRemainingBalance:N2} ({DealPaymentProgressStatuses.ToDisplayLabel(selected.DealPaymentProgressStatus)})";

        return new PaymentActionState(
            CanFilter: !isLoading,
            CanDatePickers: !isLoading && isDateFilterChecked,
            CanResetFilters: !isLoading,
            CanRefresh: !isLoading,
            CanRetry: !isLoading,
            CanChangePageSize: !isLoading,
            CanRecordPayment: !isLoading,
            CanViewDetails: !isLoading && hasSelection,
            CanVoid: canReverse,
            CanRefund: canReverse,
            ActionHint: hint);
    }

    public (string SummaryText, bool CanPrev, bool CanNext) BuildPaginationState(bool isLoading)
    {
        if (HasLoadError)
        {
            return ("Unable to load payments.", false, false);
        }

        if (_lastPage is null)
        {
            return (isLoading ? "Loading payments from API..." : "Showing 0 payment(s).", false, false);
        }

        int total = _lastPage.TotalCount;
        int totalPages = Math.Max(1, _lastPage.TotalPages);
        string summary;
        if (total == 0)
        {
            summary = "Showing 0 payments.";
        }
        else
        {
            int firstItem = ((_lastPage.Page - 1) * _lastPage.PageSize) + 1;
            int lastItem = firstItem + _pageItems.Count - 1;
            summary =
                $"Showing {firstItem}–{lastItem} of {total} payment(s)  (Page {_lastPage.Page} of {totalPages})  •  Completed Total: PHP {_lastPage.TotalCompletedAmount:N2}";
        }

        return (summary, !isLoading && _lastPage.Page > 1, !isLoading && _lastPage.Page < _lastPage.TotalPages);
    }

    public string BuildEmptyStateMessage(bool isLoading, bool hasActiveFilters) =>
        isLoading
            ? "Loading payments..."
            : HasLoadError
                ? "Unable to load payments. Use Retry above to try again."
                : hasActiveFilters
                    ? "No payments match your current search or filter criteria."
                    : IsAdmin
                        ? "No customer payments have been recorded yet in this tenant database."
                        : "No payments recorded yet for your assigned customers. Click 'Record Payment' when a deal has an active Buyer Customer and Accepted Offer.";

    public Task<CustomerPaymentDto> LoadPaymentDetailsAsync(int paymentId, CancellationToken cancellationToken = default) =>
        _gateway.GetPaymentAsync(paymentId, cancellationToken);

    public Task<OpportunityPaymentSummaryDto> LoadOpportunityPaymentsAsync(int opportunityId, CancellationToken cancellationToken = default) =>
        _gateway.GetOpportunityPaymentsAsync(opportunityId, cancellationToken);

    public async Task<RecordPaymentLookupsResult> LoadRecordPaymentLookupsAsync(CancellationToken cancellationToken = default)
    {
        var customersTask = LoadAllActiveBuyerCustomersAsync(cancellationToken);
        var oppsTask = _gateway.GetSalesOpportunitiesAsync(
            new SalesOpportunityQuery { Stage = SalesOpportunityStages.Won, IsActive = true },
            cancellationToken);

        await Task.WhenAll(customersTask, oppsTask);

        var allCustomers = customersTask.Result;
        var allWonOpps = oppsTask.Result ?? [];
        var customerLeadIds = allCustomers.Select(c => c.LeadId).ToHashSet();

        var eligibleOpps = allWonOpps
            .Where(o => o.IsActive &&
                        SalesOpportunityStages.IsWon(o.Stage) &&
                        customerLeadIds.Contains(o.LeadId))
            .OrderBy(o => o.OpportunityCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var oppLeadIds = eligibleOpps.Select(o => o.LeadId).ToHashSet();
        var eligibleCustomers = allCustomers
            .Where(c => oppLeadIds.Contains(c.LeadId))
            .OrderBy(c => c.CustomerCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new RecordPaymentLookupsResult(
            EligibleCustomers: eligibleCustomers,
            EligibleOpportunities: eligibleOpps,
            AllWonOpportunities: allWonOpps,
            ActiveCustomerLeadIds: customerLeadIds);
    }

    public Task<CustomerPaymentDto> RecordPaymentAsync(
        RecordCustomerPaymentDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_gateway.IsAuthenticated)
        {
            throw new InvalidOperationException("User must be authenticated to record a payment.");
        }

        return _gateway.RecordPaymentAsync(request, cancellationToken);
    }

    public Task<CustomerPaymentDto> VoidPaymentAsync(
        CustomerPaymentDto payment,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Void reason is required.", nameof(reason));
        }

        if (!IsReversalEligible(payment, isVoid: true, out string? error))
        {
            throw new InvalidOperationException(error ?? "Payment cannot be voided.");
        }

        return _gateway.VoidPaymentAsync(payment.CustomerPaymentId, reason.Trim(), cancellationToken);
    }

    public Task<CustomerPaymentDto> RefundPaymentAsync(
        CustomerPaymentDto payment,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Refund reason is required.", nameof(reason));
        }

        if (!IsReversalEligible(payment, isVoid: false, out string? error))
        {
            throw new InvalidOperationException(error ?? "Payment cannot be refunded.");
        }

        return _gateway.RefundPaymentAsync(payment.CustomerPaymentId, reason.Trim(), cancellationToken);
    }

    private async Task<List<CustomerDto>> LoadAllActiveBuyerCustomersAsync(CancellationToken ct)
    {
        var results = new List<CustomerDto>();
        int page = 1;
        while (true)
        {
            var resp = await _gateway.GetCustomersAsync(
                new CustomerQuery
                {
                    CustomerType = LeadTypes.Buyer,
                    Status = CustomerStatuses.Active,
                    Page = page,
                    PageSize = 100,
                },
                ct);

            results.AddRange(resp.Items);
            if (resp.TotalPages <= page || resp.Items.Count == 0)
            {
                break;
            }

            page++;
        }

        return results;
    }
}

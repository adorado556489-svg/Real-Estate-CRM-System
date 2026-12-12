using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record CustomerAgentFilterOption(string Label, string? AgentUserId)
{
    public override string ToString() => Label;
}

public sealed record CustomerPageLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool MissingActiveDatabase,
    PaginatedCustomersDto? Page,
    IReadOnlyList<CustomerDto> PageItems,
    string? ErrorMessage);

public sealed record CustomerAgentsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<AgentDirectoryItemDto> Agents);

public sealed record CustomerDetailLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    CustomerDto? Customer,
    CustomerPaymentHistoryDto? PaymentHistory,
    string? PaymentsLoadError,
    string? ErrorMessage);

public sealed record CustomerActionState(
    bool CanEditFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanViewDetails,
    bool CanViewLead,
    string ActionHint);

internal interface ICustomersApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<PaginatedCustomersDto> GetCustomersAsync(
        CustomerQuery? query,
        CancellationToken cancellationToken);

    Task<CustomerDto> GetCustomerAsync(
        int customerId,
        CancellationToken cancellationToken);

    Task<CustomerPaymentHistoryDto> GetCustomerPaymentsAsync(
        int customerId,
        CancellationToken cancellationToken);

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken);

    PaymentsController CreatePaymentsController();

    CustomerDocumentsController CreateCustomerDocumentsController();

    LoyaltyController CreateLoyaltyController();
}

internal sealed class CustomersApiGateway : ICustomersApiGateway
{
    private readonly CrmApiClient _api;

    public CustomersApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;
    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public Task<PaginatedCustomersDto> GetCustomersAsync(
        CustomerQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetCustomersAsync(query, cancellationToken);

    public Task<CustomerDto> GetCustomerAsync(
        int customerId,
        CancellationToken cancellationToken) =>
        _api.GetCustomerAsync(customerId, cancellationToken);

    public Task<CustomerPaymentHistoryDto> GetCustomerPaymentsAsync(
        int customerId,
        CancellationToken cancellationToken) =>
        _api.GetCustomerPaymentsAsync(customerId, cancellationToken);

    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken) =>
        _api.GetAgentsAsync(includeInactive, search, cancellationToken);

    public PaymentsController CreatePaymentsController() => new(_api);

    public CustomerDocumentsController CreateCustomerDocumentsController() => new(_api);

    public LoyaltyController CreateLoyaltyController() => new(_api);
}

/// <summary>
/// WinForms MVC controller coordinating paginated converted-customer directory loading,
/// filtering, agent lookup resolution, customer detail &amp; payment history loading, and UI state
/// between <see cref="ICustomersApiGateway"/> and <see cref="Views.CustomersView"/>.
/// </summary>
public sealed class CustomersController
{
    private const int MaxPageSize = 100;

    private readonly ICustomersApiGateway _gateway;
    private List<CustomerDto> _pageItems = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    public CustomersController(CrmApiClient api)
        : this(new CustomersApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal CustomersController(ICustomersApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public int? ActiveCompanyDatabaseId => _gateway.ActiveCompanyDatabaseId;

    public PaginatedCustomersDto? LastPage { get; private set; }

    public IReadOnlyList<CustomerDto> PageItems => _pageItems;

    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyDictionary<string, AgentDirectoryItemDto> AgentLookup => _agentLookup;

    public int CurrentPage { get; set; } = CustomerQuery.DefaultPage;

    public int PageSize { get; set; } = CustomerQuery.DefaultPageSize;

    public bool HasLoadError { get; private set; }

    public PaymentsController CreatePaymentsController() => _gateway.CreatePaymentsController();

    public CustomerDocumentsController CreateCustomerDocumentsController() => _gateway.CreateCustomerDocumentsController();

    public LoyaltyController CreateLoyaltyController() => _gateway.CreateLoyaltyController();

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
            ? "Company-wide converted customer directory"
            : "Customers converted from your assigned Qualified leads";

        return $"{companyText} • {dbText} — {scope}";
    }

    public IReadOnlyList<CustomerAgentFilterOption> GetAgentFilterOptions()
    {
        var options = new List<CustomerAgentFilterOption>(_agents.Count + 1)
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

            options.Add(new CustomerAgentFilterOption(label, agent.Id));
        }

        return options;
    }

    public string ResolveAgentDisplay(
        string? agentUserId,
        string unassignedText = "Unassigned",
        string fallbackText = "Assigned Agent")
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

    public bool TryUpdateCachedCustomer(CustomerDto updatedCustomer)
    {
        ArgumentNullException.ThrowIfNull(updatedCustomer);

        int idx = _pageItems.FindIndex(c => c.CustomerId == updatedCustomer.CustomerId);
        if (idx < 0)
        {
            return false;
        }

        _pageItems[idx] = updatedCustomer;
        return true;
    }

    public CustomerActionState EvaluateActionState(CustomerDto? selected, bool isLoading)
    {
        bool hasSelection = selected is not null;
        string hint = selected is null
            ? (IsAdmin
                ? "Select any company Customer to inspect conversion history and originating Lead details."
                : "Select one of your Customers to view details or jump back to the originating Lead.")
            : selected.LeadIsActive
                ? $"Customer '{selected.CustomerCode}' ({selected.CustomerType}) • Converted from Lead '{selected.LeadCode}' ({selected.LeadStatus})."
                : $"Customer '{selected.CustomerCode}' ({selected.CustomerType}) • Originating Lead '{selected.LeadCode}' is archived.";

        return new CustomerActionState(
            CanEditFilters: !isLoading,
            CanRefresh: !isLoading,
            CanRetry: !isLoading,
            CanViewDetails: !isLoading && hasSelection,
            CanViewLead: !isLoading && selected is { LeadIsActive: true },
            ActionHint: hint);
    }

    public async Task<CustomerAgentsLoadResult> LoadAgentDirectoryAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var agents = await _gateway.GetAgentsAsync(
                includeInactive: IsAdmin,
                search: null,
                cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return new CustomerAgentsLoadResult(false, WasCanceled: true, SessionExpired: false, Agents: _agents);
            }

            _agents = agents ?? [];
            _agentLookup = _agents
                .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                .GroupBy(a => a.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            return new CustomerAgentsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Agents: _agents);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CustomerAgentsLoadResult(false, WasCanceled: true, SessionExpired: false, Agents: _agents);
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_gateway.IsAuthenticated)
        {
            return new CustomerAgentsLoadResult(false, WasCanceled: false, SessionExpired: true, Agents: _agents);
        }
        catch
        {
            // Agent lookup is best-effort for friendly names.
            return new CustomerAgentsLoadResult(false, WasCanceled: false, SessionExpired: false, Agents: _agents);
        }
    }

    public async Task<CustomerPageLoadResult> LoadCustomersAsync(
        CustomerQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!_gateway.IsAuthenticated)
        {
            return new CustomerPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: true,
                MissingActiveDatabase: false,
                Page: LastPage,
                PageItems: _pageItems,
                ErrorMessage: null);
        }

        if (!_gateway.ActiveCompanyDatabaseId.HasValue)
        {
            return new CustomerPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: true,
                Page: LastPage,
                PageItems: _pageItems,
                ErrorMessage: null);
        }

        HasLoadError = false;

        try
        {
            int requestedPage = query.Page <= 0 ? CustomerQuery.DefaultPage : query.Page;
            int requestedPageSize = Math.Clamp(
                query.PageSize <= 0 ? CustomerQuery.DefaultPageSize : query.PageSize,
                1,
                MaxPageSize);

            var effectiveQuery = new CustomerQuery
            {
                Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
                CustomerType = query.CustomerType,
                Status = query.Status,
                AssignedAgentUserId = IsAdmin ? query.AssignedAgentUserId : null,
                Page = requestedPage,
                PageSize = requestedPageSize,
            };

            var pageResponse = await _gateway.GetCustomersAsync(effectiveQuery, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CustomerPageLoadResult(false, WasCanceled: true, false, false, LastPage, _pageItems, null);
            }

            if (pageResponse.TotalPages > 0 && requestedPage > pageResponse.TotalPages)
            {
                CurrentPage = pageResponse.TotalPages;
                effectiveQuery.Page = pageResponse.TotalPages;
                pageResponse = await _gateway.GetCustomersAsync(effectiveQuery, cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                {
                    return new CustomerPageLoadResult(false, WasCanceled: true, false, false, LastPage, _pageItems, null);
                }
            }

            LastPage = pageResponse;
            CurrentPage = Math.Max(1, pageResponse.Page);
            PageSize = Math.Clamp(pageResponse.PageSize, 1, MaxPageSize);
            _pageItems = pageResponse.Items.ToList();
            HasLoadError = false;

            return new CustomerPageLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Page: pageResponse,
                PageItems: _pageItems,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CustomerPageLoadResult(false, WasCanceled: true, false, false, LastPage, _pageItems, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CustomerPageLoadResult(false, false, SessionExpired: true, false, LastPage, _pageItems, null);
            }

            HasLoadError = true;
            LastPage = null;
            _pageItems = [];
            return new CustomerPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Page: null,
                PageItems: _pageItems,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            LastPage = null;
            _pageItems = [];
            return new CustomerPageLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Page: null,
                PageItems: _pageItems,
                ErrorMessage: $"Unexpected error while loading customers: {ex.Message}");
        }
    }

    public async Task<CustomerDetailLoadResult> LoadCustomerDetailsAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var customerTask = _gateway.GetCustomerAsync(customerId, cancellationToken);
            var historyTask = TryLoadPaymentHistorySafeAsync(customerId, cancellationToken);
            await Task.WhenAll(customerTask, historyTask);

            if (cancellationToken.IsCancellationRequested)
            {
                return new CustomerDetailLoadResult(false, WasCanceled: true, false, null, null, null, null);
            }

            var (history, paymentsError) = historyTask.Result;
            return new CustomerDetailLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Customer: customerTask.Result,
                PaymentHistory: history,
                PaymentsLoadError: paymentsError,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CustomerDetailLoadResult(false, WasCanceled: true, false, null, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CustomerDetailLoadResult(false, false, SessionExpired: true, null, null, null, null);
            }

            return new CustomerDetailLoadResult(false, false, false, null, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new CustomerDetailLoadResult(
                false,
                false,
                false,
                null,
                null,
                null,
                $"Unexpected error while loading customer details: {ex.Message}");
        }
    }

    private async Task<(CustomerPaymentHistoryDto? History, string? ErrorMessage)> TryLoadPaymentHistorySafeAsync(
        int customerId,
        CancellationToken cancellationToken)
    {
        try
        {
            var history = await _gateway.GetCustomerPaymentsAsync(customerId, cancellationToken);
            return (history, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex)
        {
            return (null, ex.Message);
        }
    }
}

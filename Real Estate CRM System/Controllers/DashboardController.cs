using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record DashboardFilterOption<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

internal sealed record DashboardLoadRequest(
    DashboardDatePreset DatePreset,
    DateOnly? CustomFrom,
    DateOnly? CustomTo,
    string? AssignedAgentUserId,
    string? PropertyType,
    DateOnly? UtcToday = null);

internal sealed record DashboardLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsValidationError,
    DashboardDateResolution DateResolution,
    DashboardSummaryDto? Summary,
    bool PropertyTypesChanged,
    string? ErrorMessage);

public sealed record DashboardAgentsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    IReadOnlyList<AgentDirectoryItemDto> Agents);

internal interface IDashboardApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }

    Task<DashboardSummaryDto> GetDashboardSummaryAsync(
        DashboardFilterQuery? query,
        CancellationToken cancellationToken);

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken);
}

internal sealed class DashboardApiGateway : IDashboardApiGateway
{
    private readonly CrmApiClient _api;

    public DashboardApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;

    public Task<DashboardSummaryDto> GetDashboardSummaryAsync(
        DashboardFilterQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetDashboardSummaryAsync(query, cancellationToken);

    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken) =>
        _api.GetAgentsAsync(includeInactive, search, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating dashboard summary loading, date/agent/property-type
/// filtering, role scoping, and state management between <see cref="IDashboardApiGateway"/>
/// and <see cref="Views.DashboardView"/>.
/// </summary>
public sealed class DashboardController
{
    private readonly IDashboardApiGateway _gateway;
    private readonly List<AgentDirectoryItemDto> _agents = [];
    private readonly HashSet<string> _discoveredPropertyTypes = new(StringComparer.OrdinalIgnoreCase);

    private DashboardSummaryDto? _lastSummary;
    private int _loadSequence;

    public DashboardController(CrmApiClient api)
        : this(new DashboardApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal DashboardController(IDashboardApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public AuthenticatedCompanyDto? Company => _gateway.Company;

    public DashboardSummaryDto? LastSummary => _lastSummary;

    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyCollection<string> DiscoveredPropertyTypes => _discoveredPropertyTypes;

    public bool HasLoadError { get; private set; }

    public string GetUserDisplayFirstName()
    {
        var user = _gateway.CurrentUser;
        return !string.IsNullOrWhiteSpace(user?.FirstName)
            ? user.FirstName.Trim()
            : (!string.IsNullOrWhiteSpace(user?.FullName)
                ? user.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]
                : (user?.Email ?? "User"));
    }

    public string GetCompanyDisplayName() =>
        _gateway.Company?.CompanyName ?? "Company Workspace";

    internal IReadOnlyList<DashboardFilterOption<DashboardDatePreset>> GetDatePresetOptions() =>
    [
        new DashboardFilterOption<DashboardDatePreset>("All Time", DashboardDatePreset.AllTime),
        new DashboardFilterOption<DashboardDatePreset>("Today", DashboardDatePreset.Today),
        new DashboardFilterOption<DashboardDatePreset>("Last 7 Days", DashboardDatePreset.Last7Days),
        new DashboardFilterOption<DashboardDatePreset>("Last 30 Days", DashboardDatePreset.Last30Days),
        new DashboardFilterOption<DashboardDatePreset>("This Month", DashboardDatePreset.ThisMonth),
        new DashboardFilterOption<DashboardDatePreset>("Last Month", DashboardDatePreset.LastMonth),
        new DashboardFilterOption<DashboardDatePreset>("This Year", DashboardDatePreset.ThisYear),
        new DashboardFilterOption<DashboardDatePreset>("Custom Date Range", DashboardDatePreset.Custom),
    ];

    public IReadOnlyList<DashboardFilterOption<string?>> GetAgentFilterOptions()
    {
        var options = new List<DashboardFilterOption<string?>>(_agents.Count + 1)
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

            options.Add(new DashboardFilterOption<string?>(label, agent.Id));
        }

        return options;
    }

    public IReadOnlyList<DashboardFilterOption<string?>> GetPropertyTypeFilterOptions(
        IEnumerable<string>? baselineSuggestions = null)
    {
        var merged = DashboardFilterState.MergePropertyTypes(
            baselineSuggestions ?? Array.Empty<string>(),
            _discoveredPropertyTypes);

        var options = new List<DashboardFilterOption<string?>>(merged.Count + 1)
        {
            new("All Types", null),
        };

        foreach (var typeName in merged)
        {
            options.Add(new DashboardFilterOption<string?>(typeName, typeName));
        }

        return options;
    }

    internal DashboardDateResolution ResolveDateRange(
        DashboardDatePreset preset,
        DateOnly? customFrom = null,
        DateOnly? customTo = null,
        DateOnly? utcToday = null) =>
        DashboardFilterState.ResolveDateRange(
            preset,
            utcToday ?? DateOnly.FromDateTime(DateTime.UtcNow),
            customFrom,
            customTo);

    internal string BuildFilterSummary(
        DashboardDatePreset preset,
        DashboardDateResolution resolution,
        string? selectedAgentLabel,
        string? selectedPropertyType)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        return DashboardFilterState.BuildActiveFilterSummary(
            preset,
            resolution.DateFrom,
            resolution.DateTo,
            IsAdmin,
            selectedAgentLabel,
            selectedPropertyType);
    }

    internal bool HasNonDefaultFilters(
        DashboardDatePreset preset,
        string? selectedAgentId,
        string? selectedPropertyType) =>
        DashboardFilterState.HasNonDefaultFilters(
            preset,
            IsAdmin,
            selectedAgentId,
            selectedPropertyType);

    public async Task<DashboardAgentsLoadResult> LoadAgentDirectoryAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new DashboardAgentsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                Agents: _agents);
        }

        try
        {
            var agents = await _gateway.GetAgentsAsync(
                includeInactive: true,
                search: null,
                cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return new DashboardAgentsLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    Agents: _agents);
            }

            _agents.Clear();
            if (agents is not null)
            {
                _agents.AddRange(agents);
            }

            return new DashboardAgentsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                Agents: _agents);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DashboardAgentsLoadResult(
                Succeeded: false,
                WasCanceled: true,
                Agents: _agents);
        }
        catch
        {
            // Keep existing / "All Agents" fallback if agent directory cannot be retrieved.
            return new DashboardAgentsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                Agents: _agents);
        }
    }

    internal async Task<DashboardLoadResult> LoadDashboardAsync(
        DashboardLoadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var resolution = ResolveDateRange(
            request.DatePreset,
            request.CustomFrom,
            request.CustomTo,
            request.UtcToday);

        if (!_gateway.IsAuthenticated)
        {
            return new DashboardLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: true,
                IsValidationError: false,
                DateResolution: resolution,
                Summary: _lastSummary,
                PropertyTypesChanged: false,
                ErrorMessage: null);
        }

        if (!resolution.IsValid)
        {
            _loadSequence++;
            HasLoadError = false;
            return new DashboardLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: true,
                DateResolution: resolution,
                Summary: _lastSummary,
                PropertyTypesChanged: false,
                ErrorMessage: resolution.ValidationError);
        }

        int requestSeq = ++_loadSequence;
        HasLoadError = false;

        try
        {
            var query = new DashboardFilterQuery
            {
                DateFrom = resolution.DateFrom,
                DateTo = resolution.DateTo,
                AssignedAgentUserId = IsAdmin ? request.AssignedAgentUserId : null,
                PropertyType = request.PropertyType,
            };

            var summary = await _gateway.GetDashboardSummaryAsync(query, cancellationToken);
            if (cancellationToken.IsCancellationRequested || requestSeq != _loadSequence)
            {
                return new DashboardLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    IsValidationError: false,
                    DateResolution: resolution,
                    Summary: _lastSummary,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            if (summary is null)
            {
                _lastSummary = null;
                HasLoadError = true;
                return new DashboardLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: false,
                    IsValidationError: false,
                    DateResolution: resolution,
                    Summary: null,
                    PropertyTypesChanged: false,
                    ErrorMessage: "Unable to load dashboard summary: server returned an empty response.");
            }

            _lastSummary = summary;
            bool propertyTypesChanged = MergeDiscoveredPropertyTypes(summary.AvailablePropertyTypes);
            HasLoadError = false;

            return new DashboardLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                DateResolution: resolution,
                Summary: summary,
                PropertyTypesChanged: propertyTypesChanged,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DashboardLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                IsValidationError: false,
                DateResolution: resolution,
                Summary: _lastSummary,
                PropertyTypesChanged: false,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new DashboardLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    IsValidationError: false,
                    DateResolution: resolution,
                    Summary: _lastSummary,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            if (requestSeq != _loadSequence)
            {
                return new DashboardLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    IsValidationError: false,
                    DateResolution: resolution,
                    Summary: _lastSummary,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            _lastSummary = null;
            HasLoadError = true;

            return new DashboardLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                DateResolution: resolution,
                Summary: null,
                PropertyTypesChanged: false,
                ErrorMessage: string.IsNullOrWhiteSpace(ex.Message)
                    ? "Failed to load dashboard summary from the server."
                    : ex.Message);
        }
        catch (Exception)
        {
            if (requestSeq != _loadSequence)
            {
                return new DashboardLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    IsValidationError: false,
                    DateResolution: resolution,
                    Summary: _lastSummary,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            _lastSummary = null;
            HasLoadError = true;

            return new DashboardLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                DateResolution: resolution,
                Summary: null,
                PropertyTypesChanged: false,
                ErrorMessage: "An unexpected error occurred while loading the dashboard. Please retry.");
        }
    }

    private bool MergeDiscoveredPropertyTypes(IEnumerable<string>? availableTypes)
    {
        if (availableTypes is null)
        {
            return false;
        }

        bool added = false;
        foreach (var raw in availableTypes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (_discoveredPropertyTypes.Add(raw.Trim()))
            {
                added = true;
            }
        }

        return added;
    }
}

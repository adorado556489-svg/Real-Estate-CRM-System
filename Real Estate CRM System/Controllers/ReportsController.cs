using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public enum ReportSection
{
    Overview,
    Properties,
    LeadsCustomers,
    Sales,
    AgentPerformance,
    Activity,
}

public sealed record ReportFilterOption(string Label, string? Value)
{
    public override string ToString() => Label;
}

internal sealed record ReportSectionLoadRequest(
    ReportSection Section,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    RetentionPeriodPreset RetentionPreset,
    string? AssignedAgentUserId,
    string? DetailFilter1Value,
    string? DetailFilter2Value,
    AppliedReportFilterSnapshot FilterSnapshot,
    DateOnly? ReportingToday = null);

public sealed record ReportSectionLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool IsValidationError,
    bool MissingActiveDatabase,
    ReportSection Section,
    bool PropertyTypesChanged,
    string? ErrorMessage);

internal sealed record RetentionRefreshRequest(
    ReportSection ActiveSection,
    DateOnly? GlobalDateFrom,
    DateOnly? GlobalDateTo,
    RetentionPeriodPreset RetentionPreset,
    string? AssignedAgentUserId,
    string? LeadType,
    string? LeadStatus,
    DateOnly? ReportingToday = null);

public sealed record RetentionRefreshResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool MissingActiveDatabase,
    CustomerRetentionReportDto? Retention,
    string? ErrorMessage);

public sealed record ReportsAgentsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    IReadOnlyList<AgentDirectoryItemDto> Agents);

internal interface IReportsApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }
    int? ActiveCompanyDatabaseId { get; }
    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken);

    Task<ReportsOverviewDto> GetReportsOverviewAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);

    Task<PropertyInventoryReportDto> GetPropertyInventoryReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);

    Task<LeadsCustomersReportDto> GetLeadsCustomersReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);

    Task<SalesPerformanceReportDto> GetSalesPerformanceReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);

    Task<AgentPerformanceReportDto> GetAgentPerformanceReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);

    Task<ActivityReportDto> GetActivityReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken);
}

internal sealed class ReportsApiGateway : IReportsApiGateway
{
    private readonly CrmApiClient _api;

    public ReportsApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;
    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive,
        string? search,
        CancellationToken cancellationToken) =>
        _api.GetAgentsAsync(includeInactive, search, cancellationToken);

    public Task<ReportsOverviewDto> GetReportsOverviewAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetReportsOverviewAsync(query, cancellationToken);

    public Task<PropertyInventoryReportDto> GetPropertyInventoryReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetPropertyInventoryReportAsync(query, cancellationToken);

    public Task<LeadsCustomersReportDto> GetLeadsCustomersReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetLeadsCustomersReportAsync(query, cancellationToken);

    public Task<SalesPerformanceReportDto> GetSalesPerformanceReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetSalesPerformanceReportAsync(query, cancellationToken);

    public Task<AgentPerformanceReportDto> GetAgentPerformanceReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetAgentPerformanceReportAsync(query, cancellationToken);

    public Task<ActivityReportDto> GetActivityReportAsync(
        ReportQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetActivityReportAsync(query, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating BI report section loading, retention period refreshes,
/// filter snapshot tracking, property type discovery, and session/error state between
/// <see cref="IReportsApiGateway"/> and <see cref="Views.ReportsView"/>.
/// </summary>
public sealed class ReportsController
{
    private readonly IReportsApiGateway _gateway;
    private readonly List<AgentDirectoryItemDto> _agents = [];
    private readonly HashSet<string> _discoveredPropertyTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppliedReportFilterTracker _appliedFilters = new();

    public ReportsController(CrmApiClient api)
        : this(new ReportsApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal ReportsController(IReportsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public int? ActiveCompanyDatabaseId => _gateway.ActiveCompanyDatabaseId;

    public ReportSection ActiveSection { get; set; } = ReportSection.Overview;

    public IReadOnlyList<AgentDirectoryItemDto> Agents => _agents;

    public IReadOnlyCollection<string> DiscoveredPropertyTypes => _discoveredPropertyTypes;

    public ReportsOverviewDto? Overview { get; private set; }

    public PropertyInventoryReportDto? PropertiesReport { get; private set; }

    public LeadsCustomersReportDto? LeadsReport { get; private set; }

    public SalesPerformanceReportDto? SalesReport { get; private set; }

    public AgentPerformanceReportDto? AgentPerfReport { get; private set; }

    public ActivityReportDto? ActivityReport { get; private set; }

    public DateOnly? AppliedCustomRetentionStart { get; private set; }

    public DateOnly? AppliedCustomRetentionEnd { get; private set; }

    public bool HasLoadError { get; private set; }

    public bool HasActiveReportData(ReportSection? section = null) => (section ?? ActiveSection) switch
    {
        ReportSection.Overview => Overview is not null,
        ReportSection.Properties => PropertiesReport is not null,
        ReportSection.LeadsCustomers => LeadsReport is not null,
        ReportSection.Sales => SalesReport is not null,
        ReportSection.AgentPerformance => AgentPerfReport is not null,
        ReportSection.Activity => ActivityReport is not null,
        _ => false,
    };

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
            ? "Company-wide BI analytics & agent scorecards"
            : "Personal portfolio analytics & performance metrics";

        return $"{companyText} • {dbText} — {scope}";
    }

    public string BuildExportCompanyLabel()
    {
        var company = _gateway.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _gateway.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _gateway.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;
        string? dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : null;

        return string.IsNullOrWhiteSpace(dbText) || string.Equals(dbText, companyText, StringComparison.OrdinalIgnoreCase)
            ? companyText
            : $"{companyText} ({dbText})";
    }

    public IReadOnlyList<ReportFilterOption> GetAgentFilterOptions()
    {
        var options = new List<ReportFilterOption>(_agents.Count + 1)
        {
            new("All Company Agents", null),
        };

        foreach (var agent in _agents)
        {
            string label = LeadsController.FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                label = $"{label} (Inactive)";
            }

            options.Add(new ReportFilterOption(label, agent.Id));
        }

        return options;
    }

    public IReadOnlyList<ReportFilterOption> GetPropertyTypeFilterOptions(
        IEnumerable<string>? baselineSuggestions = null)
    {
        var options = new List<ReportFilterOption>
        {
            new("All Property Types", null),
        };

        var propertyTypes = (baselineSuggestions ?? Array.Empty<string>())
            .Concat(_discoveredPropertyTypes)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);

        foreach (var propertyType in propertyTypes)
        {
            options.Add(new ReportFilterOption(propertyType, propertyType));
        }

        return options;
    }

    internal (DateOnly? RetentionDateFrom, DateOnly? RetentionDateTo) ResolveEffectiveRetentionDateRange(
        RetentionPeriodPreset preset,
        DateOnly? globalDateFrom,
        DateOnly? globalDateTo,
        DateOnly? reportingToday = null)
    {
        DateOnly today = reportingToday ?? RetentionPeriodHelper.GetReportingToday();

        if (preset == RetentionPeriodPreset.Custom)
        {
            if (AppliedCustomRetentionStart.HasValue && AppliedCustomRetentionEnd.HasValue)
            {
                return (AppliedCustomRetentionStart.Value, AppliedCustomRetentionEnd.Value);
            }

            if (globalDateFrom.HasValue || globalDateTo.HasValue)
            {
                var fallback = RetentionPeriodHelper.ResolvePresetRange(
                    RetentionPeriodPreset.Last90Days,
                    today);
                return (fallback.DateFrom, fallback.DateTo);
            }

            return (null, null);
        }

        if (preset == RetentionPeriodPreset.Last90Days && !globalDateFrom.HasValue && !globalDateTo.HasValue)
        {
            return (null, null);
        }

        var resolved = RetentionPeriodHelper.ResolvePresetRange(preset, today);
        return (resolved.DateFrom, resolved.DateTo);
    }

    internal RetentionValidationResult ApplyCustomRetentionRange(
        DateOnly start,
        DateOnly end,
        DateOnly? reportingToday = null)
    {
        var validation = RetentionPeriodHelper.ValidateCustomRange(
            start,
            end,
            reportingToday ?? RetentionPeriodHelper.GetReportingToday());

        if (validation.IsValid)
        {
            AppliedCustomRetentionStart = start;
            AppliedCustomRetentionEnd = end;
        }

        return validation;
    }

    public void ClearCustomRetentionRange()
    {
        AppliedCustomRetentionStart = null;
        AppliedCustomRetentionEnd = null;
    }

    internal ReportFilterContext BuildFilterContext(
        ReportSection section,
        string? scopeLabel,
        DateTime? generatedAtUtc,
        AppliedReportFilterSnapshot fallbackSnapshot) =>
        _appliedFilters.BuildFilterContext(
            section.ToString(),
            IsAdmin,
            scopeLabel,
            generatedAtUtc,
            fallbackSnapshot);

    public void ClearSectionCache(ReportSection section)
    {
        _appliedFilters.ClearSection(section.ToString());
        switch (section)
        {
            case ReportSection.Properties:
                PropertiesReport = null;
                break;
            case ReportSection.LeadsCustomers:
                LeadsReport = null;
                break;
            case ReportSection.Sales:
                SalesReport = null;
                break;
            case ReportSection.AgentPerformance:
                AgentPerfReport = null;
                break;
            case ReportSection.Activity:
                ActivityReport = null;
                break;
            default:
                Overview = null;
                break;
        }
    }

    public async Task<ReportsAgentsLoadResult> LoadAgentDirectoryAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new ReportsAgentsLoadResult(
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
                return new ReportsAgentsLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    Agents: _agents);
            }

            _agents.Clear();
            if (agents is not null)
            {
                _agents.AddRange(agents);
            }

            return new ReportsAgentsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                Agents: _agents);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ReportsAgentsLoadResult(
                Succeeded: false,
                WasCanceled: true,
                Agents: _agents);
        }
        catch
        {
            // Agent dropdown stays with All Company Agents fallback if directory fails.
            return new ReportsAgentsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                Agents: _agents);
        }
    }

    internal async Task<ReportSectionLoadResult> LoadSectionAsync(
        ReportSectionLoadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        HasLoadError = false;

        if (!_gateway.IsAuthenticated)
        {
            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: true,
                IsValidationError: false,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: null);
        }

        if (!_gateway.ActiveCompanyDatabaseId.HasValue)
        {
            ClearSectionCache(request.Section);
            HasLoadError = true;
            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                MissingActiveDatabase: true,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: "No active company database is selected for this session.");
        }

        if (request.DateFrom.HasValue && request.DateTo.HasValue && request.DateFrom.Value > request.DateTo.Value)
        {
            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: true,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: "The 'From' date cannot be after the 'To' date.");
        }

        string sectionKey = request.Section.ToString();
        long loadRequestId = _appliedFilters.BeginLoad(sectionKey);

        try
        {
            var (retentionDateFrom, retentionDateTo) = ResolveEffectiveRetentionDateRange(
                request.RetentionPreset,
                request.DateFrom,
                request.DateTo,
                request.ReportingToday);

            var query = new ReportQuery
            {
                DateFrom = request.DateFrom,
                DateTo = request.DateTo,
                RetentionDateFrom = retentionDateFrom,
                RetentionDateTo = retentionDateTo,
                AssignedAgentUserId = IsAdmin ? request.AssignedAgentUserId : null,
            };

            PropertyInventoryReportDto? loadedProperties = null;
            LeadsCustomersReportDto? loadedLeads = null;
            SalesPerformanceReportDto? loadedSales = null;
            AgentPerformanceReportDto? loadedAgents = null;
            ActivityReportDto? loadedActivity = null;
            ReportsOverviewDto? loadedOverview = null;

            switch (request.Section)
            {
                case ReportSection.Properties:
                    query.ListingStatus = request.DetailFilter1Value;
                    query.PropertyType = request.DetailFilter2Value;
                    loadedProperties = await _gateway.GetPropertyInventoryReportAsync(query, cancellationToken);
                    break;

                case ReportSection.LeadsCustomers:
                    query.LeadType = request.DetailFilter1Value;
                    query.LeadStatus = request.DetailFilter2Value;
                    loadedLeads = await _gateway.GetLeadsCustomersReportAsync(query, cancellationToken);
                    break;

                case ReportSection.Sales:
                    query.Stage = request.DetailFilter1Value;
                    loadedSales = await _gateway.GetSalesPerformanceReportAsync(query, cancellationToken);
                    break;

                case ReportSection.AgentPerformance:
                    loadedAgents = await _gateway.GetAgentPerformanceReportAsync(query, cancellationToken);
                    break;

                case ReportSection.Activity:
                    query.FollowUpStatus = request.DetailFilter1Value;
                    query.AppointmentStatus = request.DetailFilter2Value;
                    loadedActivity = await _gateway.GetActivityReportAsync(query, cancellationToken);
                    break;

                default:
                    loadedOverview = await _gateway.GetReportsOverviewAsync(query, cancellationToken);
                    break;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                _appliedFilters.CancelLoad(sectionKey, loadRequestId);
                return new ReportSectionLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    IsValidationError: false,
                    MissingActiveDatabase: false,
                    Section: request.Section,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            if (!_appliedFilters.CommitLoad(sectionKey, loadRequestId, request.FilterSnapshot))
            {
                return new ReportSectionLoadResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    IsValidationError: false,
                    MissingActiveDatabase: false,
                    Section: request.Section,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            bool propertyTypesChanged = false;
            switch (request.Section)
            {
                case ReportSection.Properties:
                    PropertiesReport = loadedProperties;
                    if (loadedProperties is not null)
                    {
                        propertyTypesChanged = MergeDiscoveredPropertyTypes(loadedProperties.ByPropertyType);
                    }
                    break;

                case ReportSection.LeadsCustomers:
                    LeadsReport = loadedLeads;
                    break;

                case ReportSection.Sales:
                    SalesReport = loadedSales;
                    break;

                case ReportSection.AgentPerformance:
                    AgentPerfReport = loadedAgents;
                    break;

                case ReportSection.Activity:
                    ActivityReport = loadedActivity;
                    break;

                default:
                    Overview = loadedOverview;
                    if (loadedOverview is not null)
                    {
                        propertyTypesChanged = MergeDiscoveredPropertyTypes(loadedOverview.PropertyInventory.ByPropertyType);
                    }
                    break;
            }

            HasLoadError = false;
            return new ReportSectionLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: propertyTypesChanged,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _appliedFilters.CancelLoad(sectionKey, loadRequestId);
            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                IsValidationError: false,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new ReportSectionLoadResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    IsValidationError: false,
                    MissingActiveDatabase: false,
                    Section: request.Section,
                    PropertyTypesChanged: false,
                    ErrorMessage: null);
            }

            _appliedFilters.FailLoad(sectionKey, loadRequestId);
            ClearSectionCache(request.Section);
            HasLoadError = true;

            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            _appliedFilters.FailLoad(sectionKey, loadRequestId);
            ClearSectionCache(request.Section);
            HasLoadError = true;

            return new ReportSectionLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                IsValidationError: false,
                MissingActiveDatabase: false,
                Section: request.Section,
                PropertyTypesChanged: false,
                ErrorMessage: "Unable to load the report right now. Please try again.");
        }
    }

    internal async Task<RetentionRefreshResult> RefreshRetentionAsync(
        RetentionRefreshRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_gateway.IsAuthenticated)
        {
            return new RetentionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: true,
                MissingActiveDatabase: false,
                Retention: null,
                ErrorMessage: null);
        }

        if (!_gateway.ActiveCompanyDatabaseId.HasValue)
        {
            return new RetentionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: true,
                Retention: null,
                ErrorMessage: "No active company database is selected for this session.");
        }

        try
        {
            var (retFrom, retTo) = ResolveEffectiveRetentionDateRange(
                request.RetentionPreset,
                request.GlobalDateFrom,
                request.GlobalDateTo,
                request.ReportingToday);

            var query = new ReportQuery
            {
                DateFrom = request.GlobalDateFrom,
                DateTo = request.GlobalDateTo,
                RetentionDateFrom = retFrom,
                RetentionDateTo = retTo,
                AssignedAgentUserId = IsAdmin ? request.AssignedAgentUserId : null,
            };

            if (request.ActiveSection == ReportSection.LeadsCustomers)
            {
                query.LeadType = request.LeadType;
                query.LeadStatus = request.LeadStatus;
            }

            LeadsCustomersReportDto loadedLeads = await _gateway.GetLeadsCustomersReportAsync(query, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new RetentionRefreshResult(
                    Succeeded: false,
                    WasCanceled: true,
                    SessionExpired: false,
                    MissingActiveDatabase: false,
                    Retention: null,
                    ErrorMessage: null);
            }

            if (Overview is not null)
            {
                Overview.LeadsAndCustomers.CustomerRetention = loadedLeads.CustomerRetention;
            }

            if (LeadsReport is not null)
            {
                LeadsReport.CustomerRetention = loadedLeads.CustomerRetention;
            }

            return new RetentionRefreshResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Retention: loadedLeads.CustomerRetention,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new RetentionRefreshResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Retention: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new RetentionRefreshResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    MissingActiveDatabase: false,
                    Retention: null,
                    ErrorMessage: null);
            }

            return new RetentionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Retention: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            return new RetentionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                MissingActiveDatabase: false,
                Retention: null,
                ErrorMessage: "Unable to update customer retention right now. Please try again.");
        }
    }

    private bool MergeDiscoveredPropertyTypes(IEnumerable<ReportCategoryMetricDto>? items)
    {
        if (items is null)
        {
            return false;
        }

        bool added = false;
        foreach (var item in items)
        {
            string? key = item.Key?.Trim();
            if (string.IsNullOrWhiteSpace(key) ||
                string.Equals(key, "Unspecified", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_discoveredPropertyTypes.Add(key))
            {
                added = true;
            }
        }

        return added;
    }
}

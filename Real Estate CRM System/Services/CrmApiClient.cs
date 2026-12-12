using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RealEstate.desktop.Models;

namespace RealEstate.desktop.Services;

/// <summary>
/// HTTP client for communicating with RealEstate.api using the active tenant settings
/// and in-memory JWT Bearer authentication session.
/// </summary>
public sealed class CrmApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _http;

    public ApiConnectionSettings Settings { get; }

    public UserSession Session { get; }

    public CrmApiClient(ApiConnectionSettings settings, UserSession session)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Session = session ?? throw new ArgumentNullException(nameof(session));

        var handler = new SocketsHttpHandler
        {
            // Never silently follow redirects; cross-scheme/port redirects strip Bearer tokens.
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            SslOptions =
            {
                // Trust ASP.NET Core developer certificates on localhost during local development.
                RemoteCertificateValidationCallback = (_, _, _, errors) =>
                {
                    if (errors == System.Net.Security.SslPolicyErrors.None)
                    {
                        return true;
                    }

                    if (Uri.TryCreate(Settings.BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback)
                    {
                        return true;
                    }

                    return false;
                }
            }
        };

        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    internal CrmApiClient(ApiConnectionSettings settings, UserSession session, HttpMessageHandler messageHandler)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Session = session ?? throw new ArgumentNullException(nameof(session));
        ArgumentNullException.ThrowIfNull(messageHandler);

        _http = new HttpClient(messageHandler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    private string BuildUrl(string relativePath, string? baseUrlOverride = null)
    {
        string baseUrl = ApiConnectionSettings.NormalizeBaseUrl(baseUrlOverride ?? Settings.BaseUrl);
        return $"{baseUrl}/{relativePath.TrimStart('/')}";
    }

    private string AuthenticatedTenantRoute(string suffix = "")
    {
        if (!Session.IsAuthenticated || Session.Company is null || Session.Company.CompanyId <= 0)
        {
            throw new ApiClientException("Your session is not active. Please sign in again.", statusCode: 401);
        }

        if (!Session.ActiveCompanyDatabaseId.HasValue || Session.ActiveCompanyDatabaseId.Value <= 0)
        {
            throw new ApiClientException(
                "No active tenant database is selected for this company session.",
                statusCode: null);
        }

        string core = $"companies/{Session.Company.CompanyId}/databases/{Session.ActiveCompanyDatabaseId.Value}";
        return string.IsNullOrEmpty(suffix) ? core : $"{core}/{suffix.TrimStart('/')}";
    }

    private string AuthenticatedCompanyRoute(string suffix = "")
    {
        if (!Session.IsAuthenticated || Session.Company is null || Session.Company.CompanyId <= 0)
        {
            throw new ApiClientException("Your session is not active. Please sign in again.", statusCode: 401);
        }

        string core = $"companies/{Session.Company.CompanyId}";
        return string.IsNullOrEmpty(suffix) ? core : $"{core}/{suffix.TrimStart('/')}";
    }

    private static string AppendQueryParameters(string path, params (string Key, string? Value)[] parameters)
    {
        var parts = new List<string>();
        foreach (var (key, value) in parameters)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value.Trim())}");
            }
        }

        return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
    }

    // -----------------------------------------------------------------------
    // Dashboard Summary
    // -----------------------------------------------------------------------
    public Task<DashboardSummaryDto> GetDashboardSummaryAsync(
        DashboardFilterQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new DashboardFilterQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("dashboard/summary"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("propertyType", !string.IsNullOrWhiteSpace(q.PropertyType) ? q.PropertyType.Trim() : null));

        return SendAsync<DashboardSummaryDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Reports & Business Intelligence
    // -----------------------------------------------------------------------
    public Task<ReportsOverviewDto> GetReportsOverviewAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/overview"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("retentionDateFrom", q.RetentionDateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("retentionDateTo", q.RetentionDateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<ReportsOverviewDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<PropertyInventoryReportDto> GetPropertyInventoryReportAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/properties"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("listingStatus", q.ListingStatus),
            ("propertyType", q.PropertyType),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<PropertyInventoryReportDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<LeadsCustomersReportDto> GetLeadsCustomersReportAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/leads-customers"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("retentionDateFrom", q.RetentionDateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("retentionDateTo", q.RetentionDateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("leadType", q.LeadType),
            ("leadStatus", q.LeadStatus),
            ("source", q.Source),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<LeadsCustomersReportDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<SalesPerformanceReportDto> GetSalesPerformanceReportAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/sales"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("stage", q.Stage),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<SalesPerformanceReportDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<AgentPerformanceReportDto> GetAgentPerformanceReportAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/agent-performance"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<AgentPerformanceReportDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<ActivityReportDto> GetActivityReportAsync(
        ReportQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ReportQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("reports/activity"),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("followUpStatus", q.FollowUpStatus),
            ("appointmentStatus", q.AppointmentStatus),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null));

        return SendAsync<ActivityReportDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Commission Management
    // -----------------------------------------------------------------------
    public Task<IReadOnlyList<CommissionRuleDto>> GetCommissionRulesAsync(
        bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("commission-rules"),
            ("isActive", isActive?.ToString().ToLowerInvariant()));

        return SendAsync<IReadOnlyList<CommissionRuleDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<ActiveCommissionRuleResponseDto> GetActiveCommissionRuleAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync<ActiveCommissionRuleResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute("commission-rules/active"),
            body: null,
            cancellationToken);

    // -----------------------------------------------------------------------
    // Audit Logs (Admin-only, append-only)
    // -----------------------------------------------------------------------
    public Task<PaginatedAuditLogsDto> GetAuditLogsAsync(
        AuditLogsQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new AuditLogsQuery();
        int page = q.Page <= 0 ? AuditLogsQuery.DefaultPage : q.Page;
        int pageSize = q.PageSize <= 0 ? AuditLogsQuery.DefaultPageSize : q.PageSize;

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("audit-logs"),
            ("page", page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", pageSize.ToString(CultureInfo.InvariantCulture)),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("actorUserId", q.ActorUserId),
            ("entityType", q.EntityType),
            ("action", q.Action),
            ("search", q.Search));

        return SendAsync<PaginatedAuditLogsDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<AuditLogDetailDto> GetAuditLogByIdAsync(
        long auditLogId,
        CancellationToken cancellationToken = default) =>
        SendAsync<AuditLogDetailDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"audit-logs/{auditLogId}"),
            body: null,
            cancellationToken);

    public Task<CommissionRuleDto> GetCommissionRuleAsync(
        int ruleId,
        CancellationToken cancellationToken = default) =>
        SendAsync<CommissionRuleDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"commission-rules/{ruleId}"),
            body: null,
            cancellationToken);

    public Task<CommissionRuleDto> CreateCommissionRuleAsync(
        CreateCommissionRuleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CommissionRuleDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("commission-rules"),
            request,
            cancellationToken);
    }

    public Task<CommissionRuleDto> UpdateCommissionRuleAsync(
        int ruleId,
        UpdateCommissionRuleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CommissionRuleDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"commission-rules/{ruleId}"),
            request,
            cancellationToken);
    }

    public Task<CommissionRuleDto> SetCommissionRuleStatusAsync(
        int ruleId,
        bool isActive,
        CancellationToken cancellationToken = default) =>
        SendAsync<CommissionRuleDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"commission-rules/{ruleId}/status"),
            new { isActive },
            cancellationToken);

    public Task<IReadOnlyList<EligibleCommissionDealDto>> GetEligibleCommissionDealsAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync<IReadOnlyList<EligibleCommissionDealDto>>(
            HttpMethod.Get,
            AuthenticatedTenantRoute("commissions/eligible-deals"),
            body: null,
            cancellationToken);

    public Task<CommissionPreviewDto> PreviewCommissionAsync(
        int salesOpportunityId,
        CancellationToken cancellationToken = default) =>
        SendAsync<CommissionPreviewDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("commissions/preview"),
            new { salesOpportunityId },
            cancellationToken);

    public Task<AgentCommissionDto> CreateCommissionAsync(
        CreateCommissionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<AgentCommissionDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("commissions"),
            request,
            cancellationToken);
    }

    public Task<PaginatedAgentCommissionsDto> GetCommissionsAsync(
        CommissionsQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new CommissionsQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("commissions"),
            ("status", q.Status),
            ("creditedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.CreditedAgentUserId) ? q.CreditedAgentUserId : null),
            ("dateFrom", q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("dateTo", q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("search", q.Search),
            ("page", q.Page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", q.PageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedAgentCommissionsDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<AgentCommissionDto> GetCommissionAsync(
        int commissionId,
        CancellationToken cancellationToken = default) =>
        SendAsync<AgentCommissionDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"commissions/{commissionId}"),
            body: null,
            cancellationToken);

    public Task<AgentCommissionDto> ApproveCommissionAsync(
        int commissionId,
        CancellationToken cancellationToken = default) =>
        SendAsync<AgentCommissionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"commissions/{commissionId}/approve"),
            body: null,
            cancellationToken);

    public Task<AgentCommissionDto> MarkCommissionPaidAsync(
        int commissionId,
        MarkCommissionPaidRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<AgentCommissionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"commissions/{commissionId}/mark-paid"),
            request,
            cancellationToken);
    }

    public Task<AgentCommissionDto> CancelCommissionAsync(
        int commissionId,
        CancelCommissionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<AgentCommissionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"commissions/{commissionId}/cancel"),
            request,
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Authentication
    // -----------------------------------------------------------------------
    public Task<LoginResponseDto> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        return SendAsync<LoginResponseDto>(
            HttpMethod.Post,
            "auth/login",
            new LoginRequestDto
            {
                Email = email.Trim(),
                Password = password
            },
            isAnonymous: true,
            cancellationToken);
    }

    public Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken = default) =>
        SendAsync<CurrentUserResponseDto>(
            HttpMethod.Get,
            "auth/me",
            body: null,
            isAnonymous: false,
            cancellationToken);

    public Task<ChangePasswordResponseDto> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentPassword);
        ArgumentException.ThrowIfNullOrWhiteSpace(newPassword);

        return SendAsync<ChangePasswordResponseDto>(
            HttpMethod.Post,
            "auth/change-password",
            new ChangePasswordRequestDto
            {
                CurrentPassword = currentPassword,
                NewPassword = newPassword
            },
            isAnonymous: false,
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Platform Administration (SuperAdmin only)
    // -----------------------------------------------------------------------
    public Task<PlatformCompaniesResponseDto> GetPlatformCompaniesAsync(
        string? status = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        string path = AppendQueryParameters(
            "platform/companies",
            ("status", string.IsNullOrWhiteSpace(status) ? null : status.Trim()),
            ("search", string.IsNullOrWhiteSpace(search) ? null : search.Trim()));

        return SendAsync<PlatformCompaniesResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> GetPlatformCompanyDetailAsync(
        int companyId,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Get,
            $"platform/companies/{companyId}",
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> RegisterCompanyAsync(
        RegisterCompanyRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureSuperAdminSession();

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Post,
            "platform/companies",
            body: request,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> ActivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Patch,
            $"platform/companies/{companyId}/activate",
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> DeactivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Patch,
            $"platform/companies/{companyId}/deactivate",
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> RegisterCompanyDatabaseAsync(
        int companyId,
        RegisterCompanyDatabaseRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Post,
            $"platform/companies/{companyId}/databases",
            body: request,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformCompanyDetailDto> UpdateCompanyDatabaseStatusAsync(
        int companyId,
        int companyDatabaseId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        if (companyDatabaseId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyDatabaseId), "CompanyDatabaseId must be a positive integer.");
        }

        return SendAsync<PlatformCompanyDetailDto>(
            HttpMethod.Patch,
            $"platform/companies/{companyId}/databases/{companyDatabaseId}/status",
            body: new UpdateCompanyDatabaseStatusRequestDto { IsActive = isActive },
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformDatabaseConnectionTestResponseDto> TestPlatformDatabaseConnectionAsync(
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be a positive integer.");
        }

        if (companyDatabaseId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyDatabaseId), "CompanyDatabaseId must be a positive integer.");
        }

        return SendAsync<PlatformDatabaseConnectionTestResponseDto>(
            HttpMethod.Post,
            $"platform/companies/{companyId}/databases/{companyDatabaseId}/test-connection",
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    public Task<PlatformAuditLogListResponseDto> GetPlatformAuditLogsAsync(
        PlatformAuditLogsQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureSuperAdminSession();

        var q = query ?? new PlatformAuditLogsQuery();
        string? dateFrom = q.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string? dateTo = q.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        string path = AppendQueryParameters(
            "platform/audit-logs",
            ("page", q.Page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", q.PageSize.ToString(CultureInfo.InvariantCulture)),
            ("companyId", q.CompanyId.HasValue && q.CompanyId.Value > 0 ? q.CompanyId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("action", string.IsNullOrWhiteSpace(q.Action) ? null : q.Action.Trim()),
            ("dateFrom", dateFrom),
            ("dateTo", dateTo),
            ("search", string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim()));

        return SendAsync<PlatformAuditLogListResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            isAnonymous: false,
            cancellationToken);
    }

    private void EnsureSuperAdminSession()
    {
        if (!Session.IsAuthenticated || !Session.IsSuperAdmin)
        {
            throw new ApiClientException("SuperAdmin authentication is required.", statusCode: 403);
        }
    }

    // -----------------------------------------------------------------------
    // Connectivity
    // -----------------------------------------------------------------------
    public async Task<TenantConnectionTestDto> TestTenantConnectionAsync(
        int? companyDatabaseId = null,
        CancellationToken cancellationToken = default)
    {
        if (!Session.IsAuthenticated || Session.Company is null || Session.Company.CompanyId <= 0)
        {
            throw new ApiClientException("Your session is not active. Please sign in again.", statusCode: 401);
        }

        int? targetDbId = companyDatabaseId ?? Session.ActiveCompanyDatabaseId;
        if (!targetDbId.HasValue || targetDbId.Value <= 0)
        {
            throw new ApiClientException(
                "No active tenant database is selected for this company session.",
                statusCode: null);
        }

        if (!Session.TenantDatabases.Any(db => db.CompanyDatabaseId == targetDbId.Value))
        {
            throw new ApiClientException(
                "The selected tenant database does not belong to the active company session.",
                statusCode: null);
        }

        int companyId = Session.Company.CompanyId;
        int dbId = targetDbId.Value;
        string url = BuildUrl($"test-tenant-connection/{companyId}/{dbId}");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AttachBearerToken(request);

            using var response = await _http.SendAsync(request, cancellationToken);
            string raw = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Session.NotifyUnauthorized();
                return new TenantConnectionTestDto
                {
                    CompanyId = companyId,
                    CompanyDatabaseId = dbId,
                    DatabaseConnected = false,
                    Message = FormatErrorMessage((int)response.StatusCode, raw, isAnonymousLogin: false),
                };
            }

            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<TenantConnectionTestDto>(raw, JsonOptions);
                    if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Message))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            parsed.DatabaseConnected = false;
                        }

                        return parsed;
                    }
                }
                catch
                {
                    // Fall through to generic error formatting.
                }
            }

            if (response.IsSuccessStatusCode)
            {
                return new TenantConnectionTestDto
                {
                    CompanyId = companyId,
                    CompanyDatabaseId = dbId,
                    DatabaseConnected = true,
                    Message = "Connected to tenant database.",
                };
            }

            return new TenantConnectionTestDto
            {
                CompanyId = companyId,
                CompanyDatabaseId = dbId,
                DatabaseConnected = false,
                Message = FormatErrorMessage((int)response.StatusCode, raw, isAnonymousLogin: false, redirectLocation: response.Headers.Location),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw CreateTransportException(url, ex);
        }
    }

    // -----------------------------------------------------------------------
    // Agent Directory (Company-scoped read-only lookup)
    // -----------------------------------------------------------------------
    public Task<List<AgentDirectoryItemDto>> GetAgentsAsync(
        bool includeInactive = false,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        string path = AppendQueryParameters(
            AuthenticatedCompanyRoute("agents"),
            ("includeInactive", includeInactive ? "true" : null),
            ("search", search));

        return SendAsync<List<AgentDirectoryItemDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Company Users (Admin Only, Company-scoped)
    // -----------------------------------------------------------------------
    public Task<List<CompanyUserDto>> GetCompanyUsersAsync(
        CompanyUsersQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new CompanyUsersQuery();
        string path = AppendQueryParameters(
            AuthenticatedCompanyRoute("users"),
            ("role", q.Role),
            ("isActive", q.IsActive.HasValue ? (q.IsActive.Value ? "true" : "false") : null));

        return SendAsync<List<CompanyUserDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<CompanyUserDto> GetCompanyUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return SendAsync<CompanyUserDto>(
            HttpMethod.Get,
            AuthenticatedCompanyRoute($"users/{Uri.EscapeDataString(userId.Trim())}"),
            body: null,
            cancellationToken);
    }

    public Task<CompanyUserDto> CreateCompanyUserAsync(CreateUserDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CompanyUserDto>(HttpMethod.Post, AuthenticatedCompanyRoute("users"), request, cancellationToken);
    }

    public Task<CompanyUserDto> UpdateCompanyUserAsync(string userId, UpdateUserDto request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CompanyUserDto>(
            HttpMethod.Put,
            AuthenticatedCompanyRoute($"users/{Uri.EscapeDataString(userId.Trim())}"),
            request,
            cancellationToken);
    }

    public Task<CompanyUserDto> UpdateCompanyUserStatusAsync(string userId, bool isActive, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return SendAsync<CompanyUserDto>(
            HttpMethod.Patch,
            AuthenticatedCompanyRoute($"users/{Uri.EscapeDataString(userId.Trim())}/status"),
            new UpdateUserStatusDto { IsActive = isActive },
            cancellationToken);
    }

    public Task<AdminResetPasswordResponseDto> ResetCompanyUserPasswordAsync(
        string userId,
        AdminResetPasswordDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.NewPassword);
        return SendAsync<AdminResetPasswordResponseDto>(
            HttpMethod.Post,
            AuthenticatedCompanyRoute($"users/{Uri.EscapeDataString(userId.Trim())}/reset-password"),
            request,
            cancellationToken);
    }

    public Task<CompanyUserDto> UnlockCompanyUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return SendAsync<CompanyUserDto>(
            HttpMethod.Patch,
            AuthenticatedCompanyRoute($"users/{Uri.EscapeDataString(userId.Trim())}/unlock"),
            body: null,
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Properties CRUD & Listing Workflow
    // -----------------------------------------------------------------------
    public Task<List<PropertyDto>> GetPropertiesAsync(
        string? listingStatus = null,
        string? propertyType = null,
        CancellationToken cancellationToken = default)
    {
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("properties"),
            ("listingStatus", listingStatus),
            ("propertyType", propertyType));

        return SendAsync<List<PropertyDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<PropertyDto> GetPropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(HttpMethod.Get, AuthenticatedTenantRoute($"properties/{propertyId}"), body: null, cancellationToken);

    public Task<PropertyDto> CreatePropertyAsync(SavePropertyDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PropertyDto>(HttpMethod.Post, AuthenticatedTenantRoute("properties"), request, cancellationToken);
    }

    public Task<PropertyDto> UpdatePropertyAsync(int propertyId, SavePropertyDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PropertyDto>(HttpMethod.Put, AuthenticatedTenantRoute($"properties/{propertyId}"), request, cancellationToken);
    }

    public Task<PropertyDto> SubmitPropertyForReviewAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"properties/{propertyId}/submit-for-review"), body: null, cancellationToken);

    public Task<PropertyDto> ApprovePropertyAsync(
        int propertyId,
        ApprovePropertyDto? request = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"properties/{propertyId}/approve"),
            request ?? new ApprovePropertyDto(),
            cancellationToken);

    public Task<PropertyDto> RejectPropertyAsync(
        int propertyId,
        RejectPropertyDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PropertyDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"properties/{propertyId}/reject"), request, cancellationToken);
    }

    public Task<PropertyDto> PublishPropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"properties/{propertyId}/publish"), body: null, cancellationToken);

    public Task<PropertyDto> UnpublishPropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"properties/{propertyId}/unpublish"), body: null, cancellationToken);

    public Task<PropertyDto> ArchivePropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"properties/{propertyId}/archive"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Leads CRUD + Archive & Assign
    // -----------------------------------------------------------------------
    public Task<List<LeadDto>> GetLeadsAsync(CancellationToken cancellationToken = default) =>
        SendAsync<List<LeadDto>>(HttpMethod.Get, AuthenticatedTenantRoute("leads"), body: null, cancellationToken);

    public Task<LeadDto> GetLeadAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<LeadDto>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}"), body: null, cancellationToken);

    public Task<LeadDto> CreateLeadAsync(SaveLeadDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LeadDto>(HttpMethod.Post, AuthenticatedTenantRoute("leads"), request, cancellationToken);
    }

    public Task<LeadDto> UpdateLeadAsync(int leadId, SaveLeadDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LeadDto>(HttpMethod.Put, AuthenticatedTenantRoute($"leads/{leadId}"), request, cancellationToken);
    }

    public Task<LeadDto> ArchiveLeadAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<LeadDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"leads/{leadId}/archive"), body: null, cancellationToken);

    public Task<LeadDto> AssignLeadAsync(int leadId, string assignedAgentUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assignedAgentUserId);
        return SendAsync<LeadDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"leads/{leadId}/assign"),
            new AssignLeadDto { AssignedAgentUserId = assignedAgentUserId.Trim() },
            cancellationToken);
    }

    public Task<CustomerDto> ConvertLeadToCustomerAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute($"leads/{leadId}/convert"),
            body: null,
            cancellationToken);

    // -----------------------------------------------------------------------
    // Customers (read-only; created via Lead-to-Customer conversion)
    // -----------------------------------------------------------------------
    public Task<PaginatedCustomersDto> GetCustomersAsync(
        CustomerQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new CustomerQuery();
        int effectivePage = q.Page >= 1 ? q.Page : CustomerQuery.DefaultPage;
        int effectivePageSize = Math.Clamp(q.PageSize, 1, 100);

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("customers"),
            ("search", q.Search),
            ("customerType", q.CustomerType),
            ("status", q.Status),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("page", effectivePage.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", effectivePageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedCustomersDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<CustomerDto> GetCustomerAsync(int customerId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerDto>(HttpMethod.Get, AuthenticatedTenantRoute($"customers/{customerId}"), body: null, cancellationToken);

    public Task<CustomerDto> GetCustomerByLeadAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerDto>(HttpMethod.Get, AuthenticatedTenantRoute($"customers/by-lead/{leadId}"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Customer Payments & Payment History
    // -----------------------------------------------------------------------
    public Task<PaginatedCustomerPaymentsDto> GetPaymentsAsync(
        CustomerPaymentsQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new CustomerPaymentsQuery();
        int effectivePage = q.Page >= 1 ? q.Page : CustomerPaymentsQuery.DefaultPage;
        int effectivePageSize = Math.Clamp(q.PageSize, 1, 100);

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("payments"),
            ("search", q.Search),
            ("customerId", q.CustomerId is > 0 ? q.CustomerId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("salesOpportunityId", q.SalesOpportunityId is > 0 ? q.SalesOpportunityId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("offerId", q.OfferId is > 0 ? q.OfferId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("paymentType", q.PaymentType),
            ("paymentMethod", q.PaymentMethod),
            ("status", q.Status),
            ("paymentDateFrom", q.PaymentDateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("paymentDateTo", q.PaymentDateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("page", effectivePage.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", effectivePageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedCustomerPaymentsDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<CustomerPaymentDto> GetPaymentAsync(int paymentId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerPaymentDto>(HttpMethod.Get, AuthenticatedTenantRoute($"payments/{paymentId}"), body: null, cancellationToken);

    public Task<CustomerPaymentDto> RecordPaymentAsync(RecordCustomerPaymentDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CustomerPaymentDto>(HttpMethod.Post, AuthenticatedTenantRoute("payments"), request, cancellationToken);
    }

    public Task<CustomerPaymentHistoryDto> GetCustomerPaymentsAsync(int customerId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerPaymentHistoryDto>(HttpMethod.Get, AuthenticatedTenantRoute($"customers/{customerId}/payments"), body: null, cancellationToken);

    public Task<OpportunityPaymentSummaryDto> GetOpportunityPaymentsAsync(int opportunityId, CancellationToken cancellationToken = default) =>
        SendAsync<OpportunityPaymentSummaryDto>(HttpMethod.Get, AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/payments"), body: null, cancellationToken);

    public Task<CustomerPaymentDto> VoidPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return SendAsync<CustomerPaymentDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"payments/{paymentId}/void"),
            new ReverseCustomerPaymentDto { Reason = reason.Trim() },
            cancellationToken);
    }

    public Task<CustomerPaymentDto> RefundPaymentAsync(int paymentId, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return SendAsync<CustomerPaymentDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"payments/{paymentId}/refund"),
            new ReverseCustomerPaymentDto { Reason = reason.Trim() },
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Buyer Inquiries (Buyer Leads only)
    // -----------------------------------------------------------------------
    public Task<List<BuyerInquiryDto>> GetInquiriesAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<List<BuyerInquiryDto>>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/inquiries"), body: null, cancellationToken);

    public Task<BuyerInquiryDto> GetInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken = default) =>
        SendAsync<BuyerInquiryDto>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/inquiries/{inquiryId}"), body: null, cancellationToken);

    public Task<BuyerInquiryDto> CreateInquiryAsync(int leadId, SaveBuyerInquiryDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<BuyerInquiryDto>(HttpMethod.Post, AuthenticatedTenantRoute($"leads/{leadId}/inquiries"), request, cancellationToken);
    }

    public Task<BuyerInquiryDto> UpdateInquiryAsync(int leadId, int inquiryId, SaveBuyerInquiryDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<BuyerInquiryDto>(HttpMethod.Put, AuthenticatedTenantRoute($"leads/{leadId}/inquiries/{inquiryId}"), request, cancellationToken);
    }

    public Task DeleteInquiryAsync(int leadId, int inquiryId, CancellationToken cancellationToken = default) =>
        SendNoContentAsync(HttpMethod.Delete, AuthenticatedTenantRoute($"leads/{leadId}/inquiries/{inquiryId}"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Property Submissions (Seller Leads only)
    // -----------------------------------------------------------------------
    public Task<List<PropertySubmissionDto>> GetSubmissionsAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<List<PropertySubmissionDto>>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/submissions"), body: null, cancellationToken);

    public Task<PropertySubmissionDto> GetSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertySubmissionDto>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/submissions/{submissionId}"), body: null, cancellationToken);

    public Task<PropertySubmissionDto> CreateSubmissionAsync(int leadId, SavePropertySubmissionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PropertySubmissionDto>(HttpMethod.Post, AuthenticatedTenantRoute($"leads/{leadId}/submissions"), request, cancellationToken);
    }

    public Task<PropertySubmissionDto> UpdateSubmissionAsync(int leadId, int submissionId, SavePropertySubmissionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PropertySubmissionDto>(HttpMethod.Put, AuthenticatedTenantRoute($"leads/{leadId}/submissions/{submissionId}"), request, cancellationToken);
    }

    public Task<PropertySubmissionDto> UpdateSubmissionStatusAsync(int leadId, int submissionId, string status, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        return SendAsync<PropertySubmissionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"leads/{leadId}/submissions/{submissionId}/status"),
            new StatusPatchDto { Status = status.Trim() },
            cancellationToken);
    }

    public Task DeleteSubmissionAsync(int leadId, int submissionId, CancellationToken cancellationToken = default) =>
        SendNoContentAsync(HttpMethod.Delete, AuthenticatedTenantRoute($"leads/{leadId}/submissions/{submissionId}"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Customer Interactions (Buyer & Seller Leads)
    // -----------------------------------------------------------------------
    public Task<List<CustomerInteractionDto>> GetInteractionsAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<List<CustomerInteractionDto>>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/interactions"), body: null, cancellationToken);

    public Task<CustomerInteractionDto> GetInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken = default) =>
        SendAsync<CustomerInteractionDto>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/interactions/{interactionId}"), body: null, cancellationToken);

    public Task<CustomerInteractionDto> CreateInteractionAsync(int leadId, CreateCustomerInteractionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CustomerInteractionDto>(HttpMethod.Post, AuthenticatedTenantRoute($"leads/{leadId}/interactions"), request, cancellationToken);
    }

    public Task<CustomerInteractionDto> UpdateInteractionAsync(int leadId, int interactionId, UpdateCustomerInteractionDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CustomerInteractionDto>(HttpMethod.Put, AuthenticatedTenantRoute($"leads/{leadId}/interactions/{interactionId}"), request, cancellationToken);
    }

    public Task DeleteInteractionAsync(int leadId, int interactionId, CancellationToken cancellationToken = default) =>
        SendNoContentAsync(HttpMethod.Delete, AuthenticatedTenantRoute($"leads/{leadId}/interactions/{interactionId}"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Follow-up Activities (Cross-Lead Agenda & Lead-Scoped CRUD)
    // -----------------------------------------------------------------------
    public Task<PaginatedFollowUpAgendaDto> GetFollowUpAgendaAsync(
        FollowUpAgendaQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new FollowUpAgendaQuery();
        int effectivePage = Math.Max(1, q.Page);
        int effectivePageSize = Math.Clamp(q.PageSize, 1, FollowUpAgendaQuery.MaxPageSize);

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("follow-ups"),
            ("status", q.Status),
            ("overdueOnly", q.OverdueOnly ? "true" : null),
            ("todayOnly", q.TodayOnly ? "true" : null),
            ("dueFrom", !q.OverdueOnly && !q.TodayOnly && q.DueFromUtc.HasValue ? NormalizeUtcIso(q.DueFromUtc.Value) : null),
            ("dueTo", !q.OverdueOnly && !q.TodayOnly && q.DueToUtc.HasValue ? NormalizeUtcIso(q.DueToUtc.Value) : null),
            ("leadId", q.LeadId is > 0 ? q.LeadId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("page", effectivePage.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", effectivePageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedFollowUpAgendaDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<List<FollowUpActivityDto>> GetFollowUpsAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<List<FollowUpActivityDto>>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/follow-ups"), body: null, cancellationToken);

    public Task<FollowUpActivityDto> GetFollowUpAsync(int leadId, int followUpId, CancellationToken cancellationToken = default) =>
        SendAsync<FollowUpActivityDto>(HttpMethod.Get, AuthenticatedTenantRoute($"leads/{leadId}/follow-ups/{followUpId}"), body: null, cancellationToken);

    public Task<FollowUpActivityDto> CreateFollowUpAsync(int leadId, SaveFollowUpActivityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<FollowUpActivityDto>(HttpMethod.Post, AuthenticatedTenantRoute($"leads/{leadId}/follow-ups"), request, cancellationToken);
    }

    public Task<FollowUpActivityDto> UpdateFollowUpAsync(int leadId, int followUpId, SaveFollowUpActivityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<FollowUpActivityDto>(HttpMethod.Put, AuthenticatedTenantRoute($"leads/{leadId}/follow-ups/{followUpId}"), request, cancellationToken);
    }

    public Task<FollowUpActivityDto> UpdateFollowUpStatusAsync(int leadId, int followUpId, string status, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        return SendAsync<FollowUpActivityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"leads/{leadId}/follow-ups/{followUpId}/status"),
            new StatusPatchDto { Status = status.Trim() },
            cancellationToken);
    }

    public Task DeleteFollowUpAsync(int leadId, int followUpId, CancellationToken cancellationToken = default) =>
        SendNoContentAsync(HttpMethod.Delete, AuthenticatedTenantRoute($"leads/{leadId}/follow-ups/{followUpId}"), body: null, cancellationToken);

    // -----------------------------------------------------------------------
    // Viewing Appointments
    // -----------------------------------------------------------------------
    public Task<List<ViewingAppointmentDto>> GetViewingAppointmentsAsync(
        ViewingAppointmentQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ViewingAppointmentQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("viewing-appointments"),
            ("status", q.Status),
            ("propertyId", q.PropertyId is > 0 ? q.PropertyId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("leadId", q.LeadId is > 0 ? q.LeadId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("fromDate", q.FromDateUtc.HasValue ? NormalizeUtcIso(q.FromDateUtc.Value) : null),
            ("toDate", q.ToDateUtc.HasValue ? NormalizeUtcIso(q.ToDateUtc.Value) : null));

        return SendAsync<List<ViewingAppointmentDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<ViewingAppointmentDto> GetViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken = default) =>
        SendAsync<ViewingAppointmentDto>(HttpMethod.Get, AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}"), body: null, cancellationToken);

    public Task<ViewingAppointmentDto> CreateViewingAppointmentAsync(SaveViewingAppointmentDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<ViewingAppointmentDto>(HttpMethod.Post, AuthenticatedTenantRoute("viewing-appointments"), request, cancellationToken);
    }

    public Task<ViewingAppointmentDto> UpdateViewingAppointmentAsync(int appointmentId, SaveViewingAppointmentDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<ViewingAppointmentDto>(HttpMethod.Put, AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}"), request, cancellationToken);
    }

    public Task<ViewingAppointmentDto> ConfirmViewingAppointmentAsync(int appointmentId, CancellationToken cancellationToken = default) =>
        SendAsync<ViewingAppointmentDto>(HttpMethod.Patch, AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}/confirm"), body: null, cancellationToken);

    public Task<ViewingAppointmentDto> CompleteViewingAppointmentAsync(
        int appointmentId,
        CompleteViewingAppointmentDto? request = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<ViewingAppointmentDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}/complete"),
            request ?? new CompleteViewingAppointmentDto(),
            cancellationToken);

    public Task<ViewingAppointmentDto> CancelViewingAppointmentAsync(
        int appointmentId,
        CancelViewingAppointmentDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.CancellationReason);
        return SendAsync<ViewingAppointmentDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}/cancel"),
            request,
            cancellationToken);
    }

    public Task<ViewingAppointmentDto> MarkViewingAppointmentNoShowAsync(
        int appointmentId,
        NoShowViewingAppointmentDto? request = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<ViewingAppointmentDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"viewing-appointments/{appointmentId}/no-show"),
            request ?? new NoShowViewingAppointmentDto(),
            cancellationToken);

    // -----------------------------------------------------------------------
    // Sales Opportunities
    // -----------------------------------------------------------------------
    public Task<List<SalesOpportunityDto>> GetSalesOpportunitiesAsync(
        SalesOpportunityQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new SalesOpportunityQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("sales-opportunities"),
            ("assignedAgentUserId", Session.IsAdmin && !string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? q.AssignedAgentUserId : null),
            ("stage", q.Stage),
            ("leadId", q.LeadId is > 0 ? q.LeadId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("propertyId", q.PropertyId is > 0 ? q.PropertyId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("isActive", q.IsActive.HasValue ? (q.IsActive.Value ? "true" : "false") : null),
            ("openOnly", q.OpenOnly ? "true" : null));

        return SendAsync<List<SalesOpportunityDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<SalesOpportunityDto> GetSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken = default) =>
        SendAsync<SalesOpportunityDto>(HttpMethod.Get, AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}"), body: null, cancellationToken);

    public Task<SalesOpportunityDto> CreateSalesOpportunityAsync(CreateSalesOpportunityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<SalesOpportunityDto>(HttpMethod.Post, AuthenticatedTenantRoute("sales-opportunities"), request, cancellationToken);
    }

    public Task<SalesOpportunityDto> UpdateSalesOpportunityAsync(int opportunityId, UpdateSalesOpportunityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<SalesOpportunityDto>(HttpMethod.Put, AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}"), request, cancellationToken);
    }

    public Task<SalesOpportunityDto> ChangeSalesOpportunityStageAsync(int opportunityId, string stage, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        return SendAsync<SalesOpportunityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/stage"),
            new ChangeSalesOpportunityStageDto { Stage = stage.Trim() },
            cancellationToken);
    }

    public Task<SalesOpportunityDto> LoseSalesOpportunityAsync(int opportunityId, LoseSalesOpportunityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LossReason);
        return SendAsync<SalesOpportunityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/lose"),
            request,
            cancellationToken);
    }

    public Task<SalesOpportunityDto> CancelSalesOpportunityAsync(int opportunityId, CancelSalesOpportunityDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.CancellationReason);
        return SendAsync<SalesOpportunityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/cancel"),
            request,
            cancellationToken);
    }

    public Task<SalesOpportunityDto> ArchiveSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken = default) =>
        SendAsync<SalesOpportunityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/archive"),
            body: null,
            cancellationToken);

    // -----------------------------------------------------------------------
    // Offers (scoped under a parent Sales Opportunity)
    // -----------------------------------------------------------------------
    public Task<List<OfferDto>> GetOffersAsync(
        int opportunityId,
        OfferQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new OfferQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers"),
            ("status", q.Status),
            ("isActive", q.IsActive.HasValue ? (q.IsActive.Value ? "true" : "false") : null));

        return SendAsync<List<OfferDto>>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<OfferDto> GetOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}"),
            body: null,
            cancellationToken);

    public Task<OfferDto> CreateOfferAsync(int opportunityId, SaveOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<OfferDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers"),
            request,
            cancellationToken);
    }

    public Task<OfferDto> UpdateOfferAsync(int opportunityId, int offerId, SaveOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<OfferDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}"),
            request,
            cancellationToken);
    }

    public Task<OfferDto> SubmitOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/submit"),
            body: null,
            cancellationToken);

    public Task<OfferDto> AcceptOfferAsync(int opportunityId, int offerId, AcceptOfferDto? request = null, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/accept"),
            request ?? new AcceptOfferDto(),
            cancellationToken);

    public Task<OfferDto> RejectOfferAsync(int opportunityId, int offerId, RejectOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DecisionNotes);
        return SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/reject"),
            request,
            cancellationToken);
    }

    public Task<OfferDto> WithdrawOfferAsync(int opportunityId, int offerId, WithdrawOfferDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.WithdrawalReason);
        return SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/withdraw"),
            request,
            cancellationToken);
    }

    public Task<OfferDto> ExpireOfferAsync(int opportunityId, int offerId, ExpireOfferDto? request = null, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/expire"),
            request ?? new ExpireOfferDto(),
            cancellationToken);

    public Task<OfferDto> ArchiveOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/archive"),
            body: null,
            cancellationToken);

    // -----------------------------------------------------------------------
    // Archived Records & Role-Based Restore
    // -----------------------------------------------------------------------
    public Task<ArchivedRecordsResponseDto> GetArchivedRecordsAsync(
        ArchivedRecordsQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var q = query ?? new ArchivedRecordsQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("archived-records"),
            ("module", q.Module),
            ("search", q.Search));

        return SendAsync<ArchivedRecordsResponseDto>(HttpMethod.Get, path, body: null, cancellationToken);
    }

    public Task<PropertyDto> RestorePropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        SendAsync<PropertyDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"properties/{propertyId}/restore"),
            body: null,
            cancellationToken);

    public Task<LeadDto> RestoreLeadAsync(int leadId, CancellationToken cancellationToken = default) =>
        SendAsync<LeadDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"leads/{leadId}/restore"),
            body: null,
            cancellationToken);

    public Task<SalesOpportunityDto> RestoreSalesOpportunityAsync(int opportunityId, CancellationToken cancellationToken = default) =>
        SendAsync<SalesOpportunityDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/restore"),
            body: null,
            cancellationToken);

    public Task<OfferDto> RestoreOfferAsync(int opportunityId, int offerId, CancellationToken cancellationToken = default) =>
        SendAsync<OfferDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"sales-opportunities/{opportunityId}/offers/{offerId}/restore"),
            body: null,
            cancellationToken);

    // -----------------------------------------------------------------------
    // Customer Documents & Verification
    // -----------------------------------------------------------------------
    public Task<CustomerDocumentChecklistResponseDto> GetLeadDocumentsAsync(
        int leadId,
        int? propertyId = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be a positive integer.");
        }

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute($"leads/{leadId}/documents"),
            ("propertyId", propertyId.HasValue && propertyId.Value > 0 ? propertyId.Value.ToString(CultureInfo.InvariantCulture) : null));

        return SendAsync<CustomerDocumentChecklistResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public async Task<CustomerDocumentDetailResponseDto> UploadLeadDocumentAsync(
        int leadId,
        string filePath,
        string documentType,
        int? propertyId = null,
        DateOnly? expirationDate = null,
        string? submissionNotes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAgentTenantSession();
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentType);

        byte[] fileBytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
        string fileName = Path.GetFileName(filePath);
        string mimeType = ResolveDocumentMimeType(fileName);

        return await SendMultipartAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute($"leads/{leadId}/documents"),
            () => BuildDocumentMultipartContent(
                fileBytes,
                fileName,
                mimeType,
                documentType.Trim(),
                propertyId,
                expirationDate,
                submissionNotes),
            cancellationToken);
    }

    public async Task<CustomerDocumentDetailResponseDto> ReplaceLeadDocumentAsync(
        int leadId,
        int documentId,
        string filePath,
        DateOnly? expirationDate = null,
        string? submissionNotes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAgentTenantSession();
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be a positive integer.");
        }

        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        byte[] fileBytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
        string fileName = Path.GetFileName(filePath);
        string mimeType = ResolveDocumentMimeType(fileName);

        return await SendMultipartAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"leads/{leadId}/documents/{documentId}/replace"),
            () => BuildDocumentMultipartContent(
                fileBytes,
                fileName,
                mimeType,
                documentType: null,
                propertyId: null,
                expirationDate,
                submissionNotes),
            cancellationToken);
    }

    public Task<CustomerDocumentChecklistResponseDto> GetCustomerDocumentsAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return SendAsync<CustomerDocumentChecklistResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"customers/{customerId}/documents"),
            body: null,
            cancellationToken);
    }

    public Task<PropertyDocumentChecklistResponseDto> GetPropertyDocumentsAsync(
        int propertyId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (propertyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(propertyId), "PropertyId must be a positive integer.");
        }

        return SendAsync<PropertyDocumentChecklistResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"properties/{propertyId}/documents"),
            body: null,
            cancellationToken);
    }

    public Task<DocumentReviewQueueResponseDto> GetDocumentReviewQueueAsync(
        DocumentReviewQueueQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminTenantSession();

        var q = query ?? new DocumentReviewQueueQuery();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("documents/review-queue"),
            ("page", q.NormalizedPage.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", q.NormalizedPageSize.ToString(CultureInfo.InvariantCulture)),
            ("status", string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim()),
            ("leadType", string.IsNullOrWhiteSpace(q.LeadType) ? null : q.LeadType.Trim()),
            ("documentType", string.IsNullOrWhiteSpace(q.DocumentType) ? null : q.DocumentType.Trim()),
            ("assignedAgentUserId", string.IsNullOrWhiteSpace(q.AssignedAgentUserId) ? null : q.AssignedAgentUserId.Trim()),
            ("search", string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim()));

        return SendAsync<DocumentReviewQueueResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<CustomerDocumentDetailResponseDto> GetDocumentDetailAsync(
        int documentId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        return SendAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"documents/{documentId}"),
            body: null,
            cancellationToken);
    }

    public Task<DocumentContentDownloadResult> DownloadDocumentContentAsync(
        int documentId,
        bool download = false,
        int? versionNumber = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        string path = AppendQueryParameters(
            AuthenticatedTenantRoute($"documents/{documentId}/content"),
            ("download", download ? "true" : "false"),
            ("version", versionNumber.HasValue && versionNumber.Value > 0 ? versionNumber.Value.ToString(CultureInfo.InvariantCulture) : null));

        return DownloadBinaryAsync(path, cancellationToken);
    }

    public Task<CustomerDocumentDetailResponseDto> ApproveCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminTenantSession();
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        return SendAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"documents/{documentId}/approve"),
            new ApproveCustomerDocumentRequestDto
            {
                ExpectedVersionNumber = expectedVersionNumber,
                ReviewNotes = string.IsNullOrWhiteSpace(reviewNotes) ? null : reviewNotes.Trim(),
            },
            cancellationToken);
    }

    public Task<CustomerDocumentDetailResponseDto> RejectCustomerDocumentAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminTenantSession();
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return SendAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"documents/{documentId}/reject"),
            new RejectCustomerDocumentRequestDto
            {
                ExpectedVersionNumber = expectedVersionNumber,
                Reason = reason.Trim(),
                ReviewNotes = string.IsNullOrWhiteSpace(reviewNotes) ? null : reviewNotes.Trim(),
            },
            cancellationToken);
    }

    public Task<CustomerDocumentDetailResponseDto> RequestCustomerDocumentReplacementAsync(
        int documentId,
        int expectedVersionNumber,
        string reason,
        string? reviewNotes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAdminTenantSession();
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId), "DocumentId must be a positive integer.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return SendAsync<CustomerDocumentDetailResponseDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"documents/{documentId}/request-replacement"),
            new RequestDocumentReplacementRequestDto
            {
                ExpectedVersionNumber = expectedVersionNumber,
                Reason = reason.Trim(),
                ReviewNotes = string.IsNullOrWhiteSpace(reviewNotes) ? null : reviewNotes.Trim(),
            },
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Customer Loyalty, Benefits, Promotions, Redemptions & Lead Referrals
    // -----------------------------------------------------------------------
    public Task<List<LoyaltyTierConfigDto>> GetLoyaltyTiersAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        return SendAsync<List<LoyaltyTierConfigDto>>(
            HttpMethod.Get,
            AuthenticatedTenantRoute("loyalty/tiers"),
            body: null,
            cancellationToken);
    }

    public Task<UpdateLoyaltyTierConfigResponseDto> UpdateLoyaltyTierAsync(
        string tierCode,
        UpdateLoyaltyTierConfigRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        ArgumentException.ThrowIfNullOrWhiteSpace(tierCode);
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync<UpdateLoyaltyTierConfigResponseDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"loyalty/tiers/{Uri.EscapeDataString(tierCode.Trim())}"),
            request,
            cancellationToken);
    }

    public Task<CustomerLoyaltySummaryResponseDto> GetLoyaltySummaryAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        return SendAsync<CustomerLoyaltySummaryResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute("loyalty/summary"),
            body: null,
            cancellationToken);
    }

    public Task<PaginatedCustomerLoyaltyResponseDto> GetLoyaltyCustomersAsync(
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("loyalty/customers"),
            ("page", Math.Max(1, page).ToString(CultureInfo.InvariantCulture)),
            ("pageSize", Math.Clamp(pageSize, 1, 100).ToString(CultureInfo.InvariantCulture)));
        return SendAsync<PaginatedCustomerLoyaltyResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<CustomerLoyaltyDetailResponseDto> GetCustomerLoyaltyDetailAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return SendAsync<CustomerLoyaltyDetailResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"customers/{customerId}/loyalty"),
            body: null,
            cancellationToken);
    }

    public Task<LoyaltyRecalculationResponseDto> RecalculateAllLoyaltyAsync(CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        return SendAsync<LoyaltyRecalculationResponseDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("loyalty/recalculate"),
            body: new { },
            cancellationToken);
    }

    public Task<CustomerLoyaltyDetailResponseDto> RecalculateCustomerLoyaltyAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return SendAsync<CustomerLoyaltyDetailResponseDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute($"customers/{customerId}/loyalty/recalculate"),
            body: new { },
            cancellationToken);
    }

    public Task<List<LoyaltyTierBenefitDto>> GetLoyaltyBenefitsAsync(
        LoyaltyBenefitQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        var q = query ?? new LoyaltyBenefitQuery();
        bool includeInactive = q.IncludeInactive && Session.IsAdmin;
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("loyalty/benefits"),
            ("tierCode", string.IsNullOrWhiteSpace(q.TierCode) ? null : q.TierCode.Trim()),
            ("category", string.IsNullOrWhiteSpace(q.Category) ? null : q.Category.Trim()),
            ("includeInactive", includeInactive ? "true" : null),
            ("search", string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim()));

        return SendAsync<List<LoyaltyTierBenefitDto>>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> CreateLoyaltyBenefitAsync(
        CreateLoyaltyTierBenefitRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LoyaltyTierBenefitDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("loyalty/benefits"),
            request,
            cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitAsync(
        int benefitId,
        UpdateLoyaltyTierBenefitRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (benefitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(benefitId), "BenefitId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LoyaltyTierBenefitDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"loyalty/benefits/{benefitId}"),
            request,
            cancellationToken);
    }

    public Task<LoyaltyTierBenefitDto> UpdateLoyaltyBenefitStatusAsync(
        int benefitId,
        UpdateLoyaltyTierBenefitStatusRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (benefitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(benefitId), "BenefitId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LoyaltyTierBenefitDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"loyalty/benefits/{benefitId}/status"),
            request,
            cancellationToken);
    }

    public Task<PaginatedPromotionsResponseDto> GetPromotionsAsync(
        PromotionQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        var q = query ?? new PromotionQuery();
        int page = Math.Max(1, q.Page);
        int pageSize = Math.Clamp(q.PageSize, 1, 100);
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("promotions"),
            ("status", string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim()),
            ("category", string.IsNullOrWhiteSpace(q.Category) ? null : q.Category.Trim()),
            ("targetAudience", string.IsNullOrWhiteSpace(q.TargetAudience) ? null : q.TargetAudience.Trim()),
            ("activeWindowOnly", q.ActiveWindowOnly.HasValue ? (q.ActiveWindowOnly.Value ? "true" : "false") : null),
            ("search", string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim()),
            ("page", page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", pageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedPromotionsResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<PromotionDto> GetPromotionAsync(
        int promotionId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        return SendAsync<PromotionDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"promotions/{promotionId}"),
            body: null,
            cancellationToken);
    }

    public Task<PromotionDto> CreatePromotionAsync(
        CreatePromotionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PromotionDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute("promotions"),
            request,
            cancellationToken);
    }

    public Task<PromotionDto> UpdatePromotionAsync(
        int promotionId,
        UpdatePromotionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PromotionDto>(
            HttpMethod.Put,
            AuthenticatedTenantRoute($"promotions/{promotionId}"),
            request,
            cancellationToken);
    }

    public Task<PromotionDto> UpdatePromotionStatusAsync(
        int promotionId,
        UpdatePromotionStatusRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (promotionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(promotionId), "PromotionId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<PromotionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"promotions/{promotionId}/status"),
            request,
            cancellationToken);
    }

    public Task<CustomerEligibleOffersResponseDto> GetCustomerEligibleOffersAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return SendAsync<CustomerEligibleOffersResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"customers/{customerId}/eligible-offers"),
            body: null,
            cancellationToken);
    }

    public Task<RecordCustomerRedemptionResponseDto> RecordCustomerRedemptionAsync(
        int customerId,
        RecordCustomerRedemptionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<RecordCustomerRedemptionResponseDto>(
            HttpMethod.Post,
            AuthenticatedTenantRoute($"customers/{customerId}/redemptions"),
            request,
            cancellationToken);
    }

    public Task<PaginatedRedemptionsResponseDto> GetCustomerRedemptionsAsync(
        int customerId,
        RedemptionQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        var q = query ?? new RedemptionQuery();
        int page = Math.Max(1, q.Page);
        int pageSize = Math.Clamp(q.PageSize, 1, 100);
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute($"customers/{customerId}/redemptions"),
            ("sourceType", string.IsNullOrWhiteSpace(q.SourceType) ? null : q.SourceType.Trim()),
            ("status", string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim()),
            ("page", page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", pageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedRedemptionsResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<PaginatedRedemptionsResponseDto> GetLoyaltyRedemptionsAsync(
        RedemptionQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        var q = query ?? new RedemptionQuery();
        int page = Math.Max(1, q.Page);
        int pageSize = Math.Clamp(q.PageSize, 1, 100);
        string path = AppendQueryParameters(
            AuthenticatedTenantRoute("loyalty/redemptions"),
            ("customerId", q.CustomerId.HasValue && q.CustomerId.Value > 0 ? q.CustomerId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("sourceType", string.IsNullOrWhiteSpace(q.SourceType) ? null : q.SourceType.Trim()),
            ("status", string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim()),
            ("promotionId", q.PromotionId.HasValue && q.PromotionId.Value > 0 ? q.PromotionId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("benefitId", q.BenefitId.HasValue && q.BenefitId.Value > 0 ? q.BenefitId.Value.ToString(CultureInfo.InvariantCulture) : null),
            ("search", string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim()),
            ("page", page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", pageSize.ToString(CultureInfo.InvariantCulture)));

        return SendAsync<PaginatedRedemptionsResponseDto>(
            HttpMethod.Get,
            path,
            body: null,
            cancellationToken);
    }

    public Task<CustomerBenefitRedemptionDto> FulfillRedemptionAsync(
        int redemptionId,
        FulfillRedemptionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (redemptionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(redemptionId), "RedemptionId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CustomerBenefitRedemptionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"redemptions/{redemptionId}/fulfill"),
            request,
            cancellationToken);
    }

    public Task<CustomerBenefitRedemptionDto> VoidRedemptionAsync(
        int redemptionId,
        VoidRedemptionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureLoyaltyAdminSession();
        if (redemptionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(redemptionId), "RedemptionId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CustomerBenefitRedemptionDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"redemptions/{redemptionId}/void"),
            request,
            cancellationToken);
    }

    public Task<CustomerReferralSummaryResponseDto> GetCustomerReferralsAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (customerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(customerId), "CustomerId must be a positive integer.");
        }

        return SendAsync<CustomerReferralSummaryResponseDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute($"customers/{customerId}/referrals"),
            body: null,
            cancellationToken);
    }

    public Task<LeadDto> UpdateLeadReferralAsync(
        int leadId,
        UpdateLeadReferralDto request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantUserSession();
        if (leadId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadId), "LeadId must be a positive integer.");
        }

        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<LeadDto>(
            HttpMethod.Patch,
            AuthenticatedTenantRoute($"leads/{leadId}/referral"),
            request,
            cancellationToken);
    }

    private void EnsureLoyaltyAdminSession()
    {
        if (!Session.IsAuthenticated || Session.IsSuperAdmin || !Session.IsAdmin || Session.Company is null)
        {
            throw new ApiClientException("Only company Administrators may manage loyalty configurations, promotions, or void redemptions.", statusCode: 403);
        }
    }

    private void EnsureTenantUserSession()
    {
        if (!Session.IsAuthenticated || Session.IsSuperAdmin || Session.Company is null)
        {
            throw new ApiClientException("Company Admin or Agent authentication is required for tenant document operations.", statusCode: 403);
        }
    }

    private void EnsureAgentTenantSession()
    {
        if (!Session.IsAuthenticated || Session.IsSuperAdmin || !Session.IsAgent || Session.Company is null)
        {
            throw new ApiClientException("Only company Agents may upload or replace customer documents.", statusCode: 403);
        }
    }

    private void EnsureAdminTenantSession()
    {
        if (!Session.IsAuthenticated || Session.IsSuperAdmin || !Session.IsAdmin || Session.Company is null)
        {
            throw new ApiClientException("Only company Administrators may review customer documents.", statusCode: 403);
        }
    }

    private static string ResolveDocumentMimeType(string fileName) =>
        Path.GetExtension(fileName).Trim().ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "application/octet-stream",
        };

    private static MultipartFormDataContent BuildDocumentMultipartContent(
        byte[] fileBytes,
        string fileName,
        string mimeType,
        string? documentType,
        int? propertyId,
        DateOnly? expirationDate,
        string? submissionNotes)
    {
        var form = new MultipartFormDataContent();

        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        form.Add(fileContent, "file", fileName);

        if (!string.IsNullOrWhiteSpace(documentType))
        {
            form.Add(new StringContent(documentType, Encoding.UTF8), "documentType");
        }

        if (propertyId.HasValue && propertyId.Value > 0)
        {
            form.Add(new StringContent(propertyId.Value.ToString(CultureInfo.InvariantCulture), Encoding.UTF8), "propertyId");
        }

        if (expirationDate.HasValue)
        {
            form.Add(new StringContent(expirationDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Encoding.UTF8), "expirationDate");
        }

        if (!string.IsNullOrWhiteSpace(submissionNotes))
        {
            form.Add(new StringContent(submissionNotes.Trim(), Encoding.UTF8), "submissionNotes");
        }

        return form;
    }

    private static string NormalizeUtcIso(DateTime dt)
    {
        DateTime utc = dt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : dt.ToUniversalTime();

        return utc.ToString("O", CultureInfo.InvariantCulture);
    }

    // -----------------------------------------------------------------------
    // Core HTTP Helpers
    // -----------------------------------------------------------------------
    private Task<T> SendAsync<T>(
        HttpMethod method,
        string relativePath,
        object? body,
        CancellationToken cancellationToken) =>
        SendAsync<T>(method, relativePath, body, isAnonymous: false, cancellationToken);

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string relativePath,
        object? body,
        bool isAnonymous,
        CancellationToken cancellationToken)
    {
        string url = BuildUrl(relativePath);
        try
        {
            using var request = new HttpRequestMessage(method, url);
            if (!isAnonymous)
            {
                AttachBearerToken(request);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: JsonOptions);
            }

            using var response = await _http.SendAsync(request, cancellationToken);
            string raw = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous, response.Headers.Location);
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ApiClientException("The server returned an empty response.", (int)response.StatusCode);
            }

            try
            {
                var result = JsonSerializer.Deserialize<T>(raw, JsonOptions);
                return result ?? throw new ApiClientException("The server returned an empty response.", (int)response.StatusCode);
            }
            catch (JsonException ex)
            {
                throw new ApiClientException("The server returned an unexpected response format.", (int)response.StatusCode, ex);
            }
        }
        catch (ApiClientException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw CreateTransportException(url, ex);
        }
    }

    private async Task SendNoContentAsync(
        HttpMethod method,
        string relativePath,
        object? body,
        CancellationToken cancellationToken)
    {
        string url = BuildUrl(relativePath);
        try
        {
            using var request = new HttpRequestMessage(method, url);
            AttachBearerToken(request);

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: JsonOptions);
            }

            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string raw = await response.Content.ReadAsStringAsync(cancellationToken);
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous: false, response.Headers.Location);
            }
        }
        catch (ApiClientException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw CreateTransportException(url, ex);
        }
    }

    private async Task<T> SendMultipartAsync<T>(
        HttpMethod method,
        string relativePath,
        Func<MultipartFormDataContent> contentFactory,
        CancellationToken cancellationToken)
    {
        string url = BuildUrl(relativePath);
        try
        {
            using var request = new HttpRequestMessage(method, url);
            AttachBearerToken(request);
            request.Content = contentFactory();

            using var response = await _http.SendAsync(request, cancellationToken);
            string raw = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous: false, response.Headers.Location);
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ApiClientException("The server returned an empty response.", (int)response.StatusCode);
            }

            try
            {
                var result = JsonSerializer.Deserialize<T>(raw, JsonOptions);
                return result ?? throw new ApiClientException("The server returned an empty response.", (int)response.StatusCode);
            }
            catch (JsonException ex)
            {
                throw new ApiClientException("The server returned an unexpected response format.", (int)response.StatusCode, ex);
            }
        }
        catch (ApiClientException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw CreateTransportException(url, ex);
        }
    }

    private async Task<DocumentContentDownloadResult> DownloadBinaryAsync(
        string relativePath,
        CancellationToken cancellationToken)
    {
        string url = BuildUrl(relativePath);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AttachBearerToken(request);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string raw = await response.Content.ReadAsStringAsync(cancellationToken);
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous: false, response.Headers.Location);
            }

            byte[] content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            string contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            string fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                ?? response.Content.Headers.ContentDisposition?.FileName
                ?? "document";
            fileName = fileName.Trim().Trim('"');

            return new DocumentContentDownloadResult(content, contentType, fileName);
        }
        catch (ApiClientException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw CreateTransportException(url, ex);
        }
    }

    private void AttachBearerToken(HttpRequestMessage request)
    {
        string? token = Session.AccessToken;
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (Session.ActiveCompanyDatabaseId is int databaseId && databaseId > 0)
        {
            request.Headers.TryAddWithoutValidation(
                "X-Company-Database-Id",
                databaseId.ToString(CultureInfo.InvariantCulture));
        }
    }

    private ApiClientException CreateHttpErrorException(
        HttpStatusCode statusCode,
        string rawBody,
        bool isAnonymous,
        Uri? redirectLocation = null)
    {
        if (statusCode == HttpStatusCode.Unauthorized && !isAnonymous)
        {
            Session.NotifyUnauthorized();
        }

        int numericCode = (int)statusCode;
        var (message, fieldErrors) = FormatErrorDetails(
            numericCode,
            rawBody,
            isAnonymousLogin: isAnonymous,
            redirectLocation: redirectLocation);
        return new ApiClientException(message, numericCode, fieldErrors: fieldErrors);
    }

    private static ApiClientException CreateTransportException(string url, Exception inner)
    {
        string baseUri = Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            ? $"{parsed.Scheme}://{parsed.Authority}"
            : "the configured API address";

        if (inner is TaskCanceledException)
        {
            return new ApiClientException(
                $"The request to RealEstate.api at {baseUri} timed out. Please verify the API server is running and responsive.",
                statusCode: null,
                inner: inner);
        }

        return new ApiClientException(
            $"Cannot reach RealEstate.api at {baseUri}. Make sure RealEstate.api is running, or verify the Base URL setting.",
            statusCode: null,
            inner: inner);
    }

    private static string FormatErrorMessage(
        int statusCode,
        string rawBody,
        bool isAnonymousLogin = false,
        Uri? redirectLocation = null) =>
        FormatErrorDetails(statusCode, rawBody, isAnonymousLogin, redirectLocation).Message;

    private static (string Message, IReadOnlyDictionary<string, IReadOnlyList<string>>? FieldErrors) FormatErrorDetails(
        int statusCode,
        string rawBody,
        bool isAnonymousLogin = false,
        Uri? redirectLocation = null)
    {
        if (statusCode < 500 && !string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    var sb = new StringBuilder();
                    string? primaryText = null;

                    if (TryGetPropertyIgnoreCase(root, "message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                    {
                        primaryText = msgProp.GetString();
                    }
                    else if (TryGetPropertyIgnoreCase(root, "title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                    {
                        primaryText = titleProp.GetString();
                    }

                    if (!string.IsNullOrWhiteSpace(primaryText))
                    {
                        sb.Append(primaryText);
                    }

                    if (TryGetPropertyIgnoreCase(root, "detail", out var detailProp) &&
                        detailProp.ValueKind == JsonValueKind.String)
                    {
                        string? detail = detailProp.GetString();
                        if (!string.IsNullOrWhiteSpace(detail) &&
                            !string.Equals(detail.Trim(), primaryText?.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            if (sb.Length > 0) sb.AppendLine();
                            sb.Append(detail);
                        }
                    }

                    Dictionary<string, IReadOnlyList<string>>? fieldErrors = null;
                    if (TryGetPropertyIgnoreCase(root, "errors", out var errorsProp) && errorsProp.ValueKind == JsonValueKind.Object)
                    {
                        fieldErrors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
                        foreach (var field in errorsProp.EnumerateObject())
                        {
                            var messages = new List<string>();
                            if (field.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in field.Value.EnumerateArray())
                                {
                                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } errText)
                                    {
                                        messages.Add(errText);
                                        if (sb.Length > 0) sb.AppendLine();
                                        sb.Append("• ").Append(errText);
                                    }
                                }
                            }
                            else if (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() is { Length: > 0 } errText)
                            {
                                messages.Add(errText);
                                if (sb.Length > 0) sb.AppendLine();
                                sb.Append("• ").Append(errText);
                            }

                            if (messages.Count > 0)
                            {
                                fieldErrors[field.Name] = messages;
                            }
                        }

                        if (fieldErrors.Count == 0)
                        {
                            fieldErrors = null;
                        }
                    }

                    if (sb.Length > 0)
                    {
                        return (sb.ToString(), fieldErrors);
                    }
                }
            }
            catch
            {
                // Ignore non-JSON body and return status summary below without exposing raw payload.
            }
        }

        string fallback = statusCode switch
        {
            >= 300 and <= 399 => FormatRedirectMessage(statusCode, redirectLocation),
            400 => "The request contains validation or date-format errors. Please review your inputs.",
            401 when isAnonymousLogin => "Invalid email or password.",
            401 => "Your session has expired or is no longer valid. Please sign in again.",
            403 => "You do not have permission to perform this action.",
            404 => "The requested record was not found or is no longer available.",
            409 => "This record conflicts with existing data (such as a duplicate value or conflicting status). Please review your entries and try again.",
            410 => "This document version is no longer available because it has been disposed or its retention period has expired.",
            422 => "The submitted data could not be processed. Please review your entries and try again.",
            429 => "Too many requests. Please wait a moment and try again.",
            >= 500 => "The server encountered an unexpected error. Please try again later.",
            _ => $"API request failed with HTTP {statusCode}."
        };

        return (fallback, null);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string FormatRedirectMessage(int statusCode, Uri? redirectLocation)
    {
        if (redirectLocation is { IsAbsoluteUri: true } &&
            string.Equals(redirectLocation.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return $"The API server redirected this request to HTTPS ({redirectLocation.Scheme}://{redirectLocation.Authority}). Update the API Base URL to use HTTPS in Settings and try again.";
        }

        return $"The API server returned a redirect response (HTTP {statusCode}). Verify the configured API Base URL.";
    }

    public void Dispose() => _http.Dispose();
}

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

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
    public Task<DashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken cancellationToken = default) =>
        SendAsync<DashboardSummaryDto>(
            HttpMethod.Get,
            AuthenticatedTenantRoute("dashboard/summary"),
            body: null,
            cancellationToken);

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
                Message = FormatErrorMessage((int)response.StatusCode, raw, isAnonymousLogin: false),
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
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous);
            }

            var result = JsonSerializer.Deserialize<T>(raw, JsonOptions);
            return result ?? throw new ApiClientException("API returned an empty response.");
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
                throw CreateHttpErrorException(response.StatusCode, raw, isAnonymous: false);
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

    private void AttachBearerToken(HttpRequestMessage request)
    {
        string? token = Session.AccessToken;
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private ApiClientException CreateHttpErrorException(
        HttpStatusCode statusCode,
        string rawBody,
        bool isAnonymous)
    {
        if (statusCode == HttpStatusCode.Unauthorized && !isAnonymous)
        {
            Session.NotifyUnauthorized();
        }

        int numericCode = (int)statusCode;
        string message = FormatErrorMessage(numericCode, rawBody, isAnonymousLogin: isAnonymous);
        return new ApiClientException(message, numericCode);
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

    private static string FormatErrorMessage(int statusCode, string rawBody, bool isAnonymousLogin = false)
    {
        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    var sb = new StringBuilder();
                    if (root.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                    {
                        sb.Append(msgProp.GetString());
                    }
                    else if (root.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                    {
                        sb.Append(titleProp.GetString());
                    }

                    if (root.TryGetProperty("errors", out var errorsProp) && errorsProp.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var field in errorsProp.EnumerateObject())
                        {
                            if (field.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in field.Value.EnumerateArray())
                                {
                                    if (item.ValueKind == JsonValueKind.String)
                                    {
                                        if (sb.Length > 0) sb.AppendLine();
                                        sb.Append("• ").Append(item.GetString());
                                    }
                                }
                            }
                            else if (field.Value.ValueKind == JsonValueKind.String)
                            {
                                if (sb.Length > 0) sb.AppendLine();
                                sb.Append("• ").Append(field.Value.GetString());
                            }
                        }
                    }

                    if (sb.Length > 0)
                    {
                        return sb.ToString();
                    }
                }
            }
            catch
            {
                // Ignore non-JSON body and return status summary below without exposing raw payload.
            }
        }

        return statusCode switch
        {
            400 => "The request contains validation or date-format errors. Please review your inputs.",
            401 when isAnonymousLogin => "Invalid email or password.",
            401 => "Your session has expired or is no longer valid. Please sign in again.",
            403 => "You do not have permission to perform this action.",
            404 => "The requested record was not found or is no longer available.",
            409 => "The operation conflicts with an existing schedule or record state.",
            429 => "Too many login attempts. Please wait a moment and try again.",
            >= 500 => "The server encountered an unexpected error. Please try again later.",
            _ => $"API request failed with HTTP {statusCode}."
        };
    }

    public void Dispose() => _http.Dispose();
}

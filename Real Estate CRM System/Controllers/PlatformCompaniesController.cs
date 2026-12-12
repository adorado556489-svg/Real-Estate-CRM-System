using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public enum PlatformAdminSection
{
    OverviewAndCompanies,
    AuditLogs,
}

public sealed record PlatformSectionHeader(string Eyebrow, string Title, string Subtitle);

public sealed record PlatformStatusFilterOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public sealed record PlatformAuditActionFilterOption(string Label, string? ApiValue)
{
    public override string ToString() => Label;
}

public sealed record PlatformAuditCompanyFilterOption(string Label, int? CompanyId)
{
    public override string ToString() => Label;
}

public sealed record PlatformDashboardKpiCardModel(
    string Key,
    string Title,
    string Value,
    string DeltaText,
    string DeltaPeriod,
    bool UsePositiveDelta);

public sealed record PlatformDashboardSummaryModel(
    int TotalCompanies,
    int ActiveCompanies,
    int InactiveCompanies,
    int CompaniesWithDatabases,
    int CompaniesReadyForActivation,
    int TotalDatabases,
    int TotalUsers,
    int ActiveUsers,
    IReadOnlyList<PlatformDashboardKpiCardModel> Cards);

public sealed record PlatformRecentActivityItemModel(
    long AuditLogId,
    string TimestampDisplay,
    string ActionCode,
    string ActionLabel,
    string TargetDisplay,
    string ActorDisplay,
    string Description,
    PlatformCompanyAuditEntryDto Source);

public sealed record PlatformDatabaseActionState(
    bool CanRegisterDatabase,
    bool CanToggleStatus,
    bool CanTestConnection,
    string ToggleButtonText,
    bool WillBlockIfLastActiveOnActiveCompany,
    string ActionHint);

public sealed record PlatformDatabaseConnectionTestResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PlatformDatabaseConnectionTestResponseDto? Result,
    string? ErrorMessage);

public sealed class PlatformAuditFilterModel
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 50;
    public const int MaxSearchLength = 200;

    public static readonly IReadOnlyList<int> PageSizeOptions = [10, 25, 50];

    public int Page { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;
    public int? CompanyId { get; set; }
    public string? Action { get; set; }
    public bool UseDateRange { get; set; }
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? Search { get; set; }

    public PlatformAuditFilterModel Clone() => new()
    {
        Page = Page,
        PageSize = PageSize,
        CompanyId = CompanyId,
        Action = Action,
        UseDateRange = UseDateRange,
        DateFrom = DateFrom,
        DateTo = DateTo,
        Search = Search,
    };
}

public sealed record PlatformAuditLogsLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PlatformAuditLogListResponseDto? Response,
    string? ErrorMessage);

public sealed record PlatformCompanyActionState(
    bool CanRefresh,
    bool CanRegister,
    bool CanViewDetails,
    bool CanActivate,
    bool CanDeactivate,
    string ActionHint);

public sealed record PlatformCompaniesLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PlatformCompaniesResponseDto? Response,
    string? ErrorMessage);

public sealed record PlatformCompanyMutationResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    PlatformCompanyDetailDto? Detail,
    string? SuccessMessage,
    string? ErrorMessage,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? FieldErrors);

internal interface IPlatformCompaniesApiGateway
{
    bool IsAuthenticated { get; }
    bool IsSuperAdmin { get; }
    AuthenticatedUserDto? CurrentUser { get; }

    Task<PlatformCompaniesResponseDto> GetPlatformCompaniesAsync(
        string? status,
        string? search,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> GetPlatformCompanyDetailAsync(
        int companyId,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> RegisterCompanyAsync(
        RegisterCompanyRequestDto request,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> ActivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> DeactivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> RegisterCompanyDatabaseAsync(
        int companyId,
        RegisterCompanyDatabaseRequestDto request,
        CancellationToken cancellationToken);

    Task<PlatformCompanyDetailDto> UpdateCompanyDatabaseStatusAsync(
        int companyId,
        int companyDatabaseId,
        bool isActive,
        CancellationToken cancellationToken);

    Task<PlatformDatabaseConnectionTestResponseDto> TestPlatformDatabaseConnectionAsync(
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken);

    Task<PlatformAuditLogListResponseDto> GetPlatformAuditLogsAsync(
        PlatformAuditLogsQuery query,
        CancellationToken cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating platform company directory loading, filtering,
/// registration, detail inspection, activation/deactivation transitions, tenant database
/// management, and global platform audit log inspection.
/// </summary>
public sealed partial class PlatformCompaniesController
{
    private sealed class CrmApiClientPlatformCompaniesGateway : IPlatformCompaniesApiGateway
    {
        private readonly CrmApiClient _api;

        public CrmApiClientPlatformCompaniesGateway(CrmApiClient api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public bool IsAuthenticated => _api.Session.IsAuthenticated;
        public bool IsSuperAdmin => _api.Session.IsSuperAdmin;
        public AuthenticatedUserDto? CurrentUser => _api.Session.User;

        public Task<PlatformCompaniesResponseDto> GetPlatformCompaniesAsync(
            string? status,
            string? search,
            CancellationToken cancellationToken) =>
            _api.GetPlatformCompaniesAsync(status, search, cancellationToken);

        public Task<PlatformCompanyDetailDto> GetPlatformCompanyDetailAsync(
            int companyId,
            CancellationToken cancellationToken) =>
            _api.GetPlatformCompanyDetailAsync(companyId, cancellationToken);

        public Task<PlatformCompanyDetailDto> RegisterCompanyAsync(
            RegisterCompanyRequestDto request,
            CancellationToken cancellationToken) =>
            _api.RegisterCompanyAsync(request, cancellationToken);

        public Task<PlatformCompanyDetailDto> ActivateCompanyAsync(
            int companyId,
            CancellationToken cancellationToken) =>
            _api.ActivateCompanyAsync(companyId, cancellationToken);

        public Task<PlatformCompanyDetailDto> DeactivateCompanyAsync(
            int companyId,
            CancellationToken cancellationToken) =>
            _api.DeactivateCompanyAsync(companyId, cancellationToken);

        public Task<PlatformCompanyDetailDto> RegisterCompanyDatabaseAsync(
            int companyId,
            RegisterCompanyDatabaseRequestDto request,
            CancellationToken cancellationToken) =>
            _api.RegisterCompanyDatabaseAsync(companyId, request, cancellationToken);

        public Task<PlatformCompanyDetailDto> UpdateCompanyDatabaseStatusAsync(
            int companyId,
            int companyDatabaseId,
            bool isActive,
            CancellationToken cancellationToken) =>
            _api.UpdateCompanyDatabaseStatusAsync(companyId, companyDatabaseId, isActive, cancellationToken);

        public Task<PlatformDatabaseConnectionTestResponseDto> TestPlatformDatabaseConnectionAsync(
            int companyId,
            int companyDatabaseId,
            CancellationToken cancellationToken) =>
            _api.TestPlatformDatabaseConnectionAsync(companyId, companyDatabaseId, cancellationToken);

        public Task<PlatformAuditLogListResponseDto> GetPlatformAuditLogsAsync(
            PlatformAuditLogsQuery query,
            CancellationToken cancellationToken) =>
            _api.GetPlatformAuditLogsAsync(query, cancellationToken);
    }

    public static readonly IReadOnlyList<PlatformStatusFilterOption> StatusFilterOptions =
    [
        new("All Companies", null),
        new("Active Only", "active"),
        new("Inactive Only", "inactive"),
    ];

    public static readonly IReadOnlyList<PlatformAuditActionFilterOption> AuditActionFilterOptions =
    [
        new("All Actions", null),
        new("Company Registered", PlatformAuditActionCodes.CompanyRegistered),
        new("Company Activated", PlatformAuditActionCodes.CompanyActivated),
        new("Company Deactivated", PlatformAuditActionCodes.CompanyDeactivated),
        new("Database Registered", PlatformAuditActionCodes.CompanyDatabaseRegistered),
        new("Database Enabled", PlatformAuditActionCodes.CompanyDatabaseActivated),
        new("Database Disabled", PlatformAuditActionCodes.CompanyDatabaseDeactivated),
    ];

    private static readonly string[] SensitiveSnapshotMarkers =
    [
        "password",
        "token",
        "secret",
        "securitystamp",
        "concurrencystamp",
        "credential",
        "connectionstring",
        "apikey",
        "signingkey",
        "salt",
        "twofactor",
        "authenticator",
    ];

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly IPlatformCompaniesApiGateway _gateway;

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{1,49}$", RegexOptions.CultureInvariant)]
    private static partial Regex CompanyCodeRegex();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex CredentialKeyRegex();

    public PlatformCompaniesController(CrmApiClient api)
        : this(new CrmApiClientPlatformCompaniesGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal PlatformCompaniesController(IPlatformCompaniesApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsSuperAdmin => _gateway.IsAuthenticated && _gateway.IsSuperAdmin;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public PlatformAdminSection ActiveSection { get; private set; } = PlatformAdminSection.OverviewAndCompanies;

    public PlatformAdminSection SelectSection(PlatformAdminSection section)
    {
        ActiveSection = section;
        return ActiveSection;
    }

    public static PlatformSectionHeader GetSectionHeader(PlatformAdminSection section) =>
        section switch
        {
            PlatformAdminSection.AuditLogs => new(
                "PLATFORM ADMINISTRATION",
                "Platform Audit Logs",
                "Inspect MasterCRM company registration, database lifecycle, and activation audit history."),
            _ => new(
                "PLATFORM ADMINISTRATION",
                "Platform Overview & Companies",
                "Monitor platform readiness metrics, inspect tenant databases, and manage company activation."),
        };

    public static PlatformDashboardSummaryModel BuildDashboardSummary(PlatformCompaniesResponseDto? response)
    {
        if (response is null)
        {
            return new PlatformDashboardSummaryModel(
                TotalCompanies: 0,
                ActiveCompanies: 0,
                InactiveCompanies: 0,
                CompaniesWithDatabases: 0,
                CompaniesReadyForActivation: 0,
                TotalDatabases: 0,
                TotalUsers: 0,
                ActiveUsers: 0,
                Cards:
                [
                    new("companies", "Total Companies", "—", "— active · — inactive", "MasterCRM", false),
                    new("databases", "Companies w/ Databases", "—", "— total databases", "DB registrations", false),
                    new("readiness", "Ready for Activation", "—", "— inactive total", "onboarding queue", false),
                    new("users", "Platform Users", "—", "— total users", "active / total", false),
                ]);
        }

        IReadOnlyList<PlatformDashboardKpiCardModel> cards =
        [
            new(
                "companies",
                "Total Companies",
                response.TotalCompanies.ToString(CultureInfo.InvariantCulture),
                $"{response.ActiveCompanies} active · {response.InactiveCompanies} inactive",
                "MasterCRM",
                response.ActiveCompanies > 0),
            new(
                "databases",
                "Companies w/ Databases",
                response.CompaniesWithDatabases.ToString(CultureInfo.InvariantCulture),
                $"{response.TotalDatabases} total database(s)",
                "tenant DBs",
                response.CompaniesWithDatabases > 0),
            new(
                "readiness",
                "Ready for Activation",
                response.CompaniesReadyForActivation.ToString(CultureInfo.InvariantCulture),
                $"{response.InactiveCompanies} inactive total",
                "activation queue",
                response.CompaniesReadyForActivation > 0),
            new(
                "users",
                "Active / Total Users",
                $"{response.ActiveUsers} / {response.TotalUsers}",
                $"{response.TotalUsers} registered user(s)",
                "company accounts",
                response.ActiveUsers > 0),
        ];

        return new PlatformDashboardSummaryModel(
            TotalCompanies: response.TotalCompanies,
            ActiveCompanies: response.ActiveCompanies,
            InactiveCompanies: response.InactiveCompanies,
            CompaniesWithDatabases: response.CompaniesWithDatabases,
            CompaniesReadyForActivation: response.CompaniesReadyForActivation,
            TotalDatabases: response.TotalDatabases,
            TotalUsers: response.TotalUsers,
            ActiveUsers: response.ActiveUsers,
            Cards: cards);
    }

    public static IReadOnlyList<PlatformRecentActivityItemModel> MapRecentActivity(
        IReadOnlyList<PlatformCompanyAuditEntryDto>? entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return Array.Empty<PlatformRecentActivityItemModel>();
        }

        return entries
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.PlatformAuditLogId)
            .Select(e => new PlatformRecentActivityItemModel(
                AuditLogId: e.PlatformAuditLogId,
                TimestampDisplay: FormatUtcToLocalTimestamp(e.CreatedAtUtc),
                ActionCode: e.Action,
                ActionLabel: FormatAuditActionLabel(e.Action),
                TargetDisplay: string.IsNullOrWhiteSpace(e.EntityDisplayLabel)
                    ? (e.TargetCompanyId.HasValue ? $"Company #{e.TargetCompanyId.Value}" : "Platform")
                    : e.EntityDisplayLabel.Trim(),
                ActorDisplay: FormatActorDisplay(e.ActorDisplayName, e.ActorEmail),
                Description: e.Description,
                Source: e))
            .ToList();
    }

    public static string FormatDatabaseStatusLabel(string? status) =>
        status switch
        {
            PlatformDatabaseRegistrationStatuses.NotConfigured => "Not Configured",
            PlatformDatabaseRegistrationStatuses.InactiveOnly => "Inactive DB Only",
            PlatformDatabaseRegistrationStatuses.IncompleteConfig => "Incomplete Config",
            PlatformDatabaseRegistrationStatuses.Ready => "Ready",
            PlatformDatabaseRegistrationStatuses.ReadyMultiple => "Ready (Multi-DB)",
            _ => string.IsNullOrWhiteSpace(status) ? "Unknown" : status.Trim()
        };

    public static Dictionary<string, string> ValidateRegistrationInput(
        string? rawCompanyCode,
        string? rawCompanyName,
        out string normalizedCode,
        out string trimmedName)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        normalizedCode = string.IsNullOrWhiteSpace(rawCompanyCode)
            ? string.Empty
            : rawCompanyCode.Trim().ToUpperInvariant();

        trimmedName = string.IsNullOrWhiteSpace(rawCompanyName)
            ? string.Empty
            : rawCompanyName.Trim();

        if (normalizedCode.Length == 0)
        {
            errors["CompanyCode"] = "Company Code is required.";
        }
        else if (normalizedCode.Length < 2 || normalizedCode.Length > 50)
        {
            errors["CompanyCode"] = "Company Code must be between 2 and 50 characters.";
        }
        else if (!CompanyCodeRegex().IsMatch(normalizedCode))
        {
            errors["CompanyCode"] =
                "Company Code must start with a letter or digit and use only letters, digits, '_' or '-'.";
        }

        if (trimmedName.Length == 0)
        {
            errors["CompanyName"] = "Company Name is required.";
        }
        else if (trimmedName.Length < 2 || trimmedName.Length > 200)
        {
            errors["CompanyName"] = "Company Name must be between 2 and 200 characters.";
        }

        return errors;
    }

    public PlatformCompanyActionState EvaluateActions(
        PlatformCompanySummaryDto? selected,
        bool isBusy)
    {
        if (!IsSuperAdmin)
        {
            return new PlatformCompanyActionState(
                CanRefresh: false,
                CanRegister: false,
                CanViewDetails: false,
                CanActivate: false,
                CanDeactivate: false,
                ActionHint: "SuperAdmin authentication is required.");
        }

        if (isBusy)
        {
            return new PlatformCompanyActionState(
                CanRefresh: false,
                CanRegister: false,
                CanViewDetails: false,
                CanActivate: false,
                CanDeactivate: false,
                ActionHint: "Platform operation in progress...");
        }

        if (selected is null)
        {
            return new PlatformCompanyActionState(
                CanRefresh: true,
                CanRegister: true,
                CanViewDetails: false,
                CanActivate: false,
                CanDeactivate: false,
                ActionHint: "Select a company to view details, activate, or deactivate.");
        }

        bool canActivate = !selected.IsActive && selected.CanActivate;
        bool canDeactivate = selected.IsActive;

        string hint;
        if (selected.IsActive)
        {
            hint = $"'{selected.CompanyCode}' is Active. View details or deactivate the company.";
        }
        else if (selected.CanActivate)
        {
            hint = $"'{selected.CompanyCode}' is Inactive and ready for activation.";
        }
        else
        {
            hint = string.IsNullOrWhiteSpace(selected.ActivationBlockedReason)
                ? $"'{selected.CompanyCode}' is Inactive and requires an active valid tenant database before activation."
                : selected.ActivationBlockedReason;
        }

        return new PlatformCompanyActionState(
            CanRefresh: true,
            CanRegister: true,
            CanViewDetails: true,
            CanActivate: canActivate,
            CanDeactivate: canDeactivate,
            ActionHint: hint);
    }

    public async Task<PlatformCompaniesLoadResult> LoadCompaniesAsync(
        string? statusFilter,
        string? search,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return new PlatformCompaniesLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Response: null,
                ErrorMessage: "SuperAdmin authentication is required.");
        }

        try
        {
            var response = await _gateway.GetPlatformCompaniesAsync(statusFilter, search, cancellationToken);
            return new PlatformCompaniesLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Response: response,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PlatformCompaniesLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                Response: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            return new PlatformCompaniesLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: ex.IsUnauthorized,
                Response: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            return new PlatformCompaniesLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Response: null,
                ErrorMessage: "Unable to load registered companies from MasterCRM. Please try again.");
        }
    }

    public async Task<PlatformCompanyMutationResult> GetCompanyDetailAsync(
        int companyId,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        try
        {
            var detail = await _gateway.GetPlatformCompanyDetailAsync(companyId, cancellationToken);
            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: detail,
                SuccessMessage: null,
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to load company details. Please try again.");
        }
    }

    public async Task<PlatformCompanyMutationResult> RegisterCompanyAsync(
        string? rawCompanyCode,
        string? rawCompanyName,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        var errors = ValidateRegistrationInput(
            rawCompanyCode,
            rawCompanyName,
            out string normalizedCode,
            out string trimmedName);

        if (errors.Count > 0)
        {
            var wrapped = errors.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<string>)[kvp.Value],
                StringComparer.OrdinalIgnoreCase);

            return new PlatformCompanyMutationResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Detail: null,
                SuccessMessage: null,
                ErrorMessage: string.Join(Environment.NewLine, errors.Values),
                FieldErrors: wrapped);
        }

        try
        {
            var created = await _gateway.RegisterCompanyAsync(
                new RegisterCompanyRequestDto
                {
                    CompanyCode = normalizedCode,
                    CompanyName = trimmedName
                },
                cancellationToken);

            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: created,
                SuccessMessage: $"Registered new inactive company '{created.CompanyCode}' ({created.CompanyName}).",
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to register company. Please try again.");
        }
    }

    public async Task<PlatformCompanyMutationResult> ActivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        try
        {
            var updated = await _gateway.ActivateCompanyAsync(companyId, cancellationToken);
            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: updated,
                SuccessMessage: $"Activated company '{updated.CompanyCode}' ({updated.CompanyName}).",
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to activate company. Please try again.");
        }
    }

    public async Task<PlatformCompanyMutationResult> DeactivateCompanyAsync(
        int companyId,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        try
        {
            var updated = await _gateway.DeactivateCompanyAsync(companyId, cancellationToken);
            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: updated,
                SuccessMessage: $"Deactivated company '{updated.CompanyCode}' ({updated.CompanyName}). All company user sessions have been invalidated.",
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to deactivate company. Please try again.");
        }
    }

    public static Dictionary<string, string> ValidateDatabaseRegistrationInput(
        string? rawServerName,
        string? rawDatabaseName,
        string? rawCredentialKey,
        out string trimmedServerName,
        out string trimmedDatabaseName,
        out string trimmedCredentialKey)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        trimmedServerName = string.IsNullOrWhiteSpace(rawServerName)
            ? string.Empty
            : rawServerName.Trim();
        trimmedDatabaseName = string.IsNullOrWhiteSpace(rawDatabaseName)
            ? string.Empty
            : rawDatabaseName.Trim();
        trimmedCredentialKey = string.IsNullOrWhiteSpace(rawCredentialKey)
            ? string.Empty
            : rawCredentialKey.Trim();

        ValidateDatabaseField(trimmedServerName, "ServerName", "Server Name", 200, errors);
        ValidateDatabaseField(trimmedDatabaseName, "DatabaseName", "Database Name", 200, errors);

        if (trimmedCredentialKey.Length == 0)
        {
            errors["CredentialKey"] = "Credential Key is required.";
        }
        else if (trimmedCredentialKey.Length > 100)
        {
            errors["CredentialKey"] = "Credential Key cannot exceed 100 characters.";
        }
        else if (!CredentialKeyRegex().IsMatch(trimmedCredentialKey))
        {
            errors["CredentialKey"] =
                "Credential Key must use only ASCII letters, digits, underscores ('_'), or hyphens ('-').";
        }

        return errors;
    }

    public PlatformDatabaseActionState EvaluateDatabaseActions(
        PlatformCompanyDetailDto? detail,
        PlatformCompanyDetailDatabaseDto? selectedDb,
        bool isBusy)
    {
        if (!IsSuperAdmin)
        {
            return new PlatformDatabaseActionState(
                CanRegisterDatabase: false,
                CanToggleStatus: false,
                CanTestConnection: false,
                ToggleButtonText: "Disable Database",
                WillBlockIfLastActiveOnActiveCompany: false,
                ActionHint: "SuperAdmin authentication is required.");
        }

        if (isBusy)
        {
            return new PlatformDatabaseActionState(
                CanRegisterDatabase: false,
                CanToggleStatus: false,
                CanTestConnection: false,
                ToggleButtonText: selectedDb is not null && !selectedDb.IsActive ? "Enable Database" : "Disable Database",
                WillBlockIfLastActiveOnActiveCompany: false,
                ActionHint: "Database operation in progress...");
        }

        if (detail is null)
        {
            return new PlatformDatabaseActionState(
                CanRegisterDatabase: false,
                CanToggleStatus: false,
                CanTestConnection: false,
                ToggleButtonText: "Disable Database",
                WillBlockIfLastActiveOnActiveCompany: false,
                ActionHint: "Loading company database registrations...");
        }

        if (selectedDb is null)
        {
            return new PlatformDatabaseActionState(
                CanRegisterDatabase: true,
                CanToggleStatus: false,
                CanTestConnection: false,
                ToggleButtonText: "Disable Database",
                WillBlockIfLastActiveOnActiveCompany: false,
                ActionHint: "Register a database or select an existing registration to toggle status or test connectivity.");
        }

        string toggleText = selectedDb.IsActive ? "Disable Database" : "Enable Database";
        bool willBlock = detail.IsActive &&
                         selectedDb.IsActive &&
                         selectedDb.IsValidForActivation &&
                         detail.ValidActiveDatabaseCount <= 1;

        string hint = willBlock
            ? $"'{selectedDb.DatabaseName}' is the last active valid database for an Active company. Deactivate the company before disabling it."
            : $"Selected '{selectedDb.DatabaseName}'. Test Connection checks connectivity on demand without altering activation.";

        return new PlatformDatabaseActionState(
            CanRegisterDatabase: true,
            CanToggleStatus: true,
            CanTestConnection: true,
            ToggleButtonText: toggleText,
            WillBlockIfLastActiveOnActiveCompany: willBlock,
            ActionHint: hint);
    }

    public async Task<PlatformCompanyMutationResult> RegisterCompanyDatabaseAsync(
        int companyId,
        string? rawServerName,
        string? rawDatabaseName,
        string? rawCredentialKey,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        var errors = ValidateDatabaseRegistrationInput(
            rawServerName,
            rawDatabaseName,
            rawCredentialKey,
            out string trimmedServer,
            out string trimmedDb,
            out string trimmedKey);

        if (errors.Count > 0)
        {
            var wrapped = errors.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<string>)[kvp.Value],
                StringComparer.OrdinalIgnoreCase);

            return new PlatformCompanyMutationResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Detail: null,
                SuccessMessage: null,
                ErrorMessage: string.Join(Environment.NewLine, errors.Values),
                FieldErrors: wrapped);
        }

        try
        {
            var updated = await _gateway.RegisterCompanyDatabaseAsync(
                companyId,
                new RegisterCompanyDatabaseRequestDto
                {
                    ServerName = trimmedServer,
                    DatabaseName = trimmedDb,
                    CredentialKey = trimmedKey
                },
                cancellationToken);

            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: updated,
                SuccessMessage: $"Registered tenant database '{trimmedDb}' for '{updated.CompanyCode}'.",
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to register tenant database. Please try again.");
        }
    }

    public async Task<PlatformCompanyMutationResult> UpdateCompanyDatabaseStatusAsync(
        int companyId,
        int companyDatabaseId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return UnauthorizedResult();
        }

        try
        {
            var updated = await _gateway.UpdateCompanyDatabaseStatusAsync(
                companyId,
                companyDatabaseId,
                isActive,
                cancellationToken);

            string verb = isActive ? "Enabled" : "Disabled";
            return new PlatformCompanyMutationResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Detail: updated,
                SuccessMessage: $"{verb} tenant database registration #{companyDatabaseId} for '{updated.CompanyCode}'.",
                ErrorMessage: null,
                FieldErrors: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CanceledResult();
        }
        catch (ApiClientException ex)
        {
            return ApiErrorResult(ex);
        }
        catch (Exception)
        {
            return UnexpectedErrorResult("Unable to update tenant database status. Please try again.");
        }
    }

    public async Task<PlatformDatabaseConnectionTestResult> TestDatabaseConnectionAsync(
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin)
        {
            return new PlatformDatabaseConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Result: null,
                ErrorMessage: "SuperAdmin authentication is required.");
        }

        try
        {
            var response = await _gateway.TestPlatformDatabaseConnectionAsync(
                companyId,
                companyDatabaseId,
                cancellationToken);

            return new PlatformDatabaseConnectionTestResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Result: response,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PlatformDatabaseConnectionTestResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                Result: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            return new PlatformDatabaseConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: ex.IsUnauthorized,
                Result: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            return new PlatformDatabaseConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Result: null,
                ErrorMessage: "Unable to complete the database connectivity check. Please try again.");
        }
    }

    public static string? ValidateAuditFilter(PlatformAuditFilterModel filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.Page < 1)
        {
            return "Page must be at least 1.";
        }

        if (filter.PageSize < 1 || filter.PageSize > PlatformAuditFilterModel.MaxPageSize)
        {
            return $"Page size must be between 1 and {PlatformAuditFilterModel.MaxPageSize}.";
        }

        if (filter.UseDateRange &&
            filter.DateFrom.HasValue &&
            filter.DateTo.HasValue &&
            filter.DateFrom.Value > filter.DateTo.Value)
        {
            return "The 'From' date cannot be later than the 'To' date.";
        }

        if (!string.IsNullOrWhiteSpace(filter.Search) &&
            filter.Search.Trim().Length > PlatformAuditFilterModel.MaxSearchLength)
        {
            return $"Search text cannot exceed {PlatformAuditFilterModel.MaxSearchLength} characters.";
        }

        return null;
    }

    public async Task<PlatformAuditLogsLoadResult> LoadAuditLogsAsync(
        PlatformAuditFilterModel filter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (!IsSuperAdmin)
        {
            return new PlatformAuditLogsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Response: null,
                ErrorMessage: "SuperAdmin authentication is required.");
        }

        string? validationError = ValidateAuditFilter(filter);
        if (validationError is not null)
        {
            return new PlatformAuditLogsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Response: null,
                ErrorMessage: validationError);
        }

        var query = new PlatformAuditLogsQuery
        {
            Page = filter.Page,
            PageSize = filter.PageSize,
            CompanyId = filter.CompanyId,
            Action = string.IsNullOrWhiteSpace(filter.Action) ? null : filter.Action.Trim(),
            DateFrom = filter.UseDateRange ? filter.DateFrom : null,
            DateTo = filter.UseDateRange ? filter.DateTo : null,
            Search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim(),
        };

        try
        {
            var response = await _gateway.GetPlatformAuditLogsAsync(query, cancellationToken);
            return new PlatformAuditLogsLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Response: response,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PlatformAuditLogsLoadResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                Response: null,
                ErrorMessage: null);
        }
        catch (ApiClientException ex)
        {
            return new PlatformAuditLogsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: ex.IsUnauthorized,
                Response: null,
                ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            return new PlatformAuditLogsLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Response: null,
                ErrorMessage: "Unable to load platform audit logs from MasterCRM. Please try again.");
        }
    }

    public static string FormatAuditActionLabel(string? action) =>
        action?.Trim() switch
        {
            PlatformAuditActionCodes.CompanyRegistered => "Company Registered",
            PlatformAuditActionCodes.CompanyActivated => "Company Activated",
            PlatformAuditActionCodes.CompanyDeactivated => "Company Deactivated",
            PlatformAuditActionCodes.CompanyDatabaseRegistered => "Database Registered",
            PlatformAuditActionCodes.CompanyDatabaseActivated => "Database Enabled",
            PlatformAuditActionCodes.CompanyDatabaseDeactivated => "Database Disabled",
            _ => string.IsNullOrWhiteSpace(action) ? "Unknown" : action.Trim(),
        };

    public static string FormatAuditEntityTypeLabel(string? entityType) =>
        entityType?.Trim() switch
        {
            "Company" => "Company",
            "CompanyDatabase" => "Tenant Database",
            _ => string.IsNullOrWhiteSpace(entityType) ? "Platform" : entityType.Trim(),
        };

    public static string FormatActorDisplay(string? displayName, string? email)
    {
        string name = string.IsNullOrWhiteSpace(displayName) ? "Super Admin" : displayName.Trim();
        return string.IsNullOrWhiteSpace(email) ? name : $"{name} ({email.Trim()})";
    }

    public static string FormatUtcToLocalTimestamp(DateTime utcValue)
    {
        if (utcValue == default)
        {
            return "—";
        }

        DateTime utc = utcValue.Kind == DateTimeKind.Utc
            ? utcValue
            : DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static IReadOnlyList<AuditLogFieldChangeModel> BuildAuditSnapshotFieldChanges(
        string? oldValuesJson,
        string? newValuesJson)
    {
        var allChanges = AuditLogPresentationFormatter.ParseFieldChanges(oldValuesJson, newValuesJson);
        if (allChanges.Count == 0)
        {
            return allChanges;
        }

        return allChanges
            .Where(c => !IsSensitiveSnapshotKey(c.FieldLabel))
            .ToList();
    }

    public static string FormatAuditSnapshotJsonForDisplay(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return "None";
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
            }

            var sanitized = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!IsSensitiveSnapshotKey(prop.Name))
                {
                    sanitized[prop.Name] = prop.Value.Clone();
                }
            }

            return sanitized.Count == 0
                ? "None"
                : JsonSerializer.Serialize(sanitized, PrettyJsonOptions);
        }
        catch (JsonException)
        {
            return "Snapshot JSON could not be parsed.";
        }
    }

    private static bool IsSensitiveSnapshotKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        string compact = key.Replace(" ", string.Empty, StringComparison.Ordinal);
        return SensitiveSnapshotMarkers.Any(marker =>
            compact.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static void ValidateDatabaseField(
        string trimmedValue,
        string key,
        string displayName,
        int maxLength,
        Dictionary<string, string> errors)
    {
        if (trimmedValue.Length == 0)
        {
            errors[key] = $"{displayName} is required.";
            return;
        }

        if (trimmedValue.Length > maxLength)
        {
            errors[key] = $"{displayName} cannot exceed {maxLength} characters.";
            return;
        }

        if (trimmedValue.IndexOfAny(['\r', '\n', '\0', ';']) >= 0)
        {
            errors[key] = $"{displayName} cannot contain semicolons or control characters.";
        }
    }

    private static PlatformCompanyMutationResult UnauthorizedResult() =>
        new(false, false, false, null, null, "SuperAdmin authentication is required.", null);

    private static PlatformCompanyMutationResult CanceledResult() =>
        new(false, true, false, null, null, null, null);

    private static PlatformCompanyMutationResult ApiErrorResult(ApiClientException ex) =>
        new(false, false, ex.IsUnauthorized, null, null, ex.Message, ex.FieldErrors);

    private static PlatformCompanyMutationResult UnexpectedErrorResult(string message) =>
        new(false, false, false, null, null, message, null);
}

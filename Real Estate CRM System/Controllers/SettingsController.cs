using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public enum SettingsBannerTone
{
    Info,
    Success,
    Error,
}

public enum SettingsFailedSessionAction
{
    None,
    RefreshSession,
    TestConnection,
}

public enum SettingsPasswordField
{
    None,
    CurrentPassword,
    NewPassword,
    ConfirmPassword,
}

public sealed class SettingsTenantDatabaseOption
{
    public TenantDatabaseSummaryDto Database { get; }

    public bool IsDefault { get; }

    public SettingsTenantDatabaseOption(TenantDatabaseSummaryDto database, bool isDefault)
    {
        Database = database ?? throw new ArgumentNullException(nameof(database));
        IsDefault = isDefault;
    }

    public override string ToString()
    {
        string name = string.IsNullOrWhiteSpace(Database.CompanyName)
            ? $"Database #{Database.CompanyDatabaseId}"
            : Database.CompanyName.Trim();
        string code = string.IsNullOrWhiteSpace(Database.CompanyCode)
            ? string.Empty
            : $" ({Database.CompanyCode.Trim()})";
        string suffix = IsDefault ? " [Default]" : string.Empty;
        return $"{name}{code} — ID #{Database.CompanyDatabaseId}{suffix}";
    }
}

public sealed record SettingsSessionViewState(
    bool IsAuthenticated,
    string AccountDisplay,
    string CompanyDisplay,
    string ExpiresDisplay,
    IReadOnlyList<SettingsTenantDatabaseOption> DatabaseOptions,
    int SelectedDatabaseIndex,
    bool HasAnyDatabases,
    bool HasMultipleDatabases,
    string TenantDatabaseNote);

public sealed record SettingsDatabaseSwitchResult(
    bool Succeeded,
    bool DatabaseChanged,
    SettingsBannerTone Tone,
    string Message);

public sealed record SettingsConnectionTestResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool DatabaseConnected,
    SettingsBannerTone Tone,
    SettingsFailedSessionAction RetryAction,
    string? Message);

public sealed record SettingsSessionRefreshResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool ActiveDatabaseChanged,
    SettingsBannerTone Tone,
    SettingsFailedSessionAction RetryAction,
    string? Message);

public sealed record SettingsBaseUrlEvaluation(
    bool IsValid,
    bool IsUnchanged,
    bool RequiresConfirmation,
    bool RequiresReauthentication,
    string CurrentBaseUrl,
    string NormalizedUrl,
    string? ErrorMessage,
    string? ConfirmationMessage);

public sealed record SettingsBaseUrlSaveResult(
    bool Succeeded,
    bool RequiresReauthentication,
    string NormalizedUrl,
    SettingsBannerTone Tone,
    string? Message);

public sealed record SettingsPasswordValidationResult(
    bool IsValid,
    SettingsPasswordField InvalidField,
    string? ErrorMessage);

public sealed record SettingsPasswordChangeResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    bool RequiresReauthentication,
    SettingsPasswordField FocusField,
    bool SelectFocusedFieldText,
    string? Message);

internal interface ISettingsApiGateway
{
    event EventHandler? SessionChanged;

    event EventHandler? SettingsChanged;

    bool IsAuthenticated { get; }

    AuthenticatedUserDto? CurrentUser { get; }

    AuthenticatedCompanyDto? Company { get; }

    DateTime? ExpiresAtUtc { get; }

    int? DefaultCompanyDatabaseId { get; }

    int? ActiveCompanyDatabaseId { get; }

    IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; }

    string BaseUrl { get; }

    void SetActiveCompanyDatabase(int companyDatabaseId);

    void UpdateFromCurrentUser(CurrentUserResponseDto currentUser);

    void UpdateBaseUrl(string baseUrl);

    Task<TenantConnectionTestDto> TestTenantConnectionAsync(
        int? companyDatabaseId,
        CancellationToken cancellationToken);

    Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken);

    Task<ChangePasswordResponseDto> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken);
}

internal sealed class SettingsApiGateway : ISettingsApiGateway
{
    private readonly CrmApiClient _api;

    public SettingsApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public event EventHandler? SessionChanged
    {
        add => _api.Session.SessionChanged += value;
        remove => _api.Session.SessionChanged -= value;
    }

    public event EventHandler? SettingsChanged
    {
        add => _api.Settings.SettingsChanged += value;
        remove => _api.Settings.SettingsChanged -= value;
    }

    public bool IsAuthenticated => _api.Session.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _api.Session.User;

    public AuthenticatedCompanyDto? Company => _api.Session.Company;

    public DateTime? ExpiresAtUtc => _api.Session.ExpiresAtUtc;

    public int? DefaultCompanyDatabaseId => _api.Session.DefaultCompanyDatabaseId;

    public int? ActiveCompanyDatabaseId => _api.Session.ActiveCompanyDatabaseId;

    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases => _api.Session.TenantDatabases;

    public string BaseUrl => _api.Settings.BaseUrl;

    public void SetActiveCompanyDatabase(int companyDatabaseId) =>
        _api.Session.SetActiveCompanyDatabase(companyDatabaseId);

    public void UpdateFromCurrentUser(CurrentUserResponseDto currentUser) =>
        _api.Session.UpdateFromCurrentUser(currentUser);

    public void UpdateBaseUrl(string baseUrl) =>
        _api.Settings.UpdateBaseUrl(baseUrl);

    public Task<TenantConnectionTestDto> TestTenantConnectionAsync(
        int? companyDatabaseId,
        CancellationToken cancellationToken) =>
        _api.TestTenantConnectionAsync(companyDatabaseId, cancellationToken);

    public Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        _api.GetCurrentUserAsync(cancellationToken);

    public Task<ChangePasswordResponseDto> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken) =>
        _api.ChangePasswordAsync(currentPassword, newPassword, cancellationToken);
}

/// <summary>
/// WinForms MVC controller coordinating session state presentation, tenant database switching,
/// connectivity checks, API Base URL validation/updates, and password change workflows
/// between <see cref="ISettingsApiGateway"/> and <see cref="Views.SettingsView"/>.
/// </summary>
public sealed class SettingsController
{
    private readonly ISettingsApiGateway _gateway;

    public SettingsController(CrmApiClient api)
        : this(new SettingsApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal SettingsController(ISettingsApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public event EventHandler? SessionChanged
    {
        add => _gateway.SessionChanged += value;
        remove => _gateway.SessionChanged -= value;
    }

    public event EventHandler? SettingsChanged
    {
        add => _gateway.SettingsChanged += value;
        remove => _gateway.SettingsChanged -= value;
    }

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public bool HasAnyDatabases => _gateway.TenantDatabases.Count > 0;

    public bool HasMultipleDatabases => _gateway.TenantDatabases.Count > 1;

    public string CurrentBaseUrl => _gateway.BaseUrl;

    public string DefaultHttpUrl => ApiConnectionSettings.DefaultHttpUrl;

    public string DefaultHttpsUrl => ApiConnectionSettings.DefaultHttpsUrl;

    public SettingsFailedSessionAction LastFailedSessionAction { get; private set; } = SettingsFailedSessionAction.None;

    public string ConnectionNotice =>
        $"Default URL: {ApiConnectionSettings.DefaultHttpUrl}. Only the API Base URL is persisted locally; " +
        "access tokens, passwords, and secrets are never saved. Changing the Base URL while signed in " +
        "requires signing out and signing in again — active sessions are never redirected silently.";

    public SettingsSessionViewState BuildSessionState()
    {
        var user = _gateway.CurrentUser;
        var company = _gateway.Company;
        bool isAuthenticated = _gateway.IsAuthenticated;

        string accountDisplay;
        string companyDisplay;
        string expiresDisplay;

        if (!isAuthenticated || user is null || company is null)
        {
            accountDisplay = "Not authenticated";
            companyDisplay = "No active company session";
            expiresDisplay = "—";
        }
        else
        {
            string displayName = string.IsNullOrWhiteSpace(user.FullName)
                ? user.Email
                : $"{user.FullName} ({user.Email})";
            string role = string.IsNullOrWhiteSpace(user.Role) ? "Unknown Role" : user.Role;
            accountDisplay = $"{displayName}  ·  {role}";
            companyDisplay = $"{company.CompanyName} ({company.CompanyCode})";

            DateTime? expiresUtc = _gateway.ExpiresAtUtc;
            expiresDisplay = expiresUtc.HasValue
                ? expiresUtc.Value.ToLocalTime().ToString("MMM d, yyyy  h:mm tt")
                : "In-memory session";
        }

        var databases = _gateway.TenantDatabases;
        int? activeDbId = _gateway.ActiveCompanyDatabaseId;
        int? defaultDbId = _gateway.DefaultCompanyDatabaseId;

        var options = new List<SettingsTenantDatabaseOption>(databases.Count);
        int selectedIndex = -1;

        for (int i = 0; i < databases.Count; i++)
        {
            var db = databases[i];
            bool isDefault = defaultDbId.HasValue && db.CompanyDatabaseId == defaultDbId.Value;
            options.Add(new SettingsTenantDatabaseOption(db, isDefault));

            if (activeDbId.HasValue && db.CompanyDatabaseId == activeDbId.Value)
            {
                selectedIndex = i;
            }
        }

        if (selectedIndex < 0 && options.Count > 0)
        {
            selectedIndex = 0;
        }

        bool hasAnyDatabases = databases.Count > 0;
        bool hasMultipleDatabases = databases.Count > 1;

        string tenantDatabaseNote = databases.Count switch
        {
            0 => "No active tenant databases were returned by the server for this company session.",
            1 => "Your company has one active tenant database, which is automatically assigned by the server. " +
                 "Database switches apply to the in-memory session only.",
            _ => "Multiple active tenant databases are available for your company. Selecting one updates your " +
                 "in-memory session and resets cached workspace pages (not persisted to disk).",
        };

        return new SettingsSessionViewState(
            isAuthenticated,
            accountDisplay,
            companyDisplay,
            expiresDisplay,
            options,
            selectedIndex,
            hasAnyDatabases,
            hasMultipleDatabases,
            tenantDatabaseNote);
    }

    public int? ResolveTestConnectionDatabaseId(int? selectedDatabaseId) =>
        selectedDatabaseId ?? _gateway.ActiveCompanyDatabaseId;

    public string BuildTestingConnectionMessage(int targetDatabaseId) =>
        $"Testing connectivity to tenant database #{targetDatabaseId} on {_gateway.BaseUrl}...";

    public SettingsDatabaseSwitchResult SwitchActiveTenantDatabase(SettingsTenantDatabaseOption? selectedOption)
    {
        LastFailedSessionAction = SettingsFailedSessionAction.None;

        if (selectedOption is null)
        {
            return new SettingsDatabaseSwitchResult(
                Succeeded: false,
                DatabaseChanged: false,
                Tone: SettingsBannerTone.Error,
                Message: "Select a tenant database from the list provided by the server.");
        }

        int targetId = selectedOption.Database.CompanyDatabaseId;
        if (_gateway.ActiveCompanyDatabaseId == targetId)
        {
            return new SettingsDatabaseSwitchResult(
                Succeeded: true,
                DatabaseChanged: false,
                Tone: SettingsBannerTone.Info,
                Message: $"{selectedOption} is already your active in-memory tenant database.");
        }

        try
        {
            _gateway.SetActiveCompanyDatabase(targetId);
            return new SettingsDatabaseSwitchResult(
                Succeeded: true,
                DatabaseChanged: true,
                Tone: SettingsBannerTone.Success,
                Message: $"Switched active session tenant database to {selectedOption}. Cached workspace screens have been cleared.");
        }
        catch (Exception ex)
        {
            return new SettingsDatabaseSwitchResult(
                Succeeded: false,
                DatabaseChanged: false,
                Tone: SettingsBannerTone.Error,
                Message: ex.Message);
        }
    }

    public async Task<SettingsConnectionTestResult> TestActiveConnectionAsync(
        int? selectedDatabaseId,
        CancellationToken cancellationToken = default)
    {
        int? targetDbId = ResolveTestConnectionDatabaseId(selectedDatabaseId);
        if (!targetDbId.HasValue || targetDbId.Value <= 0)
        {
            LastFailedSessionAction = SettingsFailedSessionAction.None;
            return new SettingsConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                DatabaseConnected: false,
                Tone: SettingsBannerTone.Error,
                RetryAction: SettingsFailedSessionAction.None,
                Message: "No authorized tenant database is selected for connection testing.");
        }

        try
        {
            var result = await _gateway.TestTenantConnectionAsync(targetDbId.Value, cancellationToken);
            var retryAction = result.DatabaseConnected
                ? SettingsFailedSessionAction.None
                : SettingsFailedSessionAction.TestConnection;
            LastFailedSessionAction = retryAction;

            return new SettingsConnectionTestResult(
                Succeeded: result.DatabaseConnected,
                WasCanceled: false,
                SessionExpired: false,
                DatabaseConnected: result.DatabaseConnected,
                Tone: result.DatabaseConnected ? SettingsBannerTone.Success : SettingsBannerTone.Error,
                RetryAction: retryAction,
                Message: $"Tenant database #{result.CompanyDatabaseId}: {result.Message}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SettingsConnectionTestResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                DatabaseConnected: false,
                Tone: SettingsBannerTone.Info,
                RetryAction: SettingsFailedSessionAction.None,
                Message: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new SettingsConnectionTestResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    DatabaseConnected: false,
                    Tone: SettingsBannerTone.Error,
                    RetryAction: SettingsFailedSessionAction.None,
                    Message: null);
            }

            LastFailedSessionAction = SettingsFailedSessionAction.TestConnection;
            return new SettingsConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                DatabaseConnected: false,
                Tone: SettingsBannerTone.Error,
                RetryAction: SettingsFailedSessionAction.TestConnection,
                Message: ex.Message);
        }
        catch (Exception)
        {
            LastFailedSessionAction = SettingsFailedSessionAction.TestConnection;
            return new SettingsConnectionTestResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                DatabaseConnected: false,
                Tone: SettingsBannerTone.Error,
                RetryAction: SettingsFailedSessionAction.TestConnection,
                Message: "An unexpected error occurred while checking the tenant database connection.");
        }
    }

    public async Task<SettingsSessionRefreshResult> RefreshSessionAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var currentUser = await _gateway.GetCurrentUserAsync(cancellationToken);
            int? previousDbId = _gateway.ActiveCompanyDatabaseId;
            _gateway.UpdateFromCurrentUser(currentUser);

            bool activeDatabaseChanged = previousDbId.HasValue && _gateway.ActiveCompanyDatabaseId != previousDbId;
            LastFailedSessionAction = SettingsFailedSessionAction.None;

            return new SettingsSessionRefreshResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                ActiveDatabaseChanged: activeDatabaseChanged,
                Tone: SettingsBannerTone.Success,
                RetryAction: SettingsFailedSessionAction.None,
                Message: "Session profile and available tenant databases refreshed from the API.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SettingsSessionRefreshResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                ActiveDatabaseChanged: false,
                Tone: SettingsBannerTone.Info,
                RetryAction: SettingsFailedSessionAction.None,
                Message: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new SettingsSessionRefreshResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    ActiveDatabaseChanged: false,
                    Tone: SettingsBannerTone.Error,
                    RetryAction: SettingsFailedSessionAction.None,
                    Message: null);
            }

            LastFailedSessionAction = SettingsFailedSessionAction.RefreshSession;
            return new SettingsSessionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                ActiveDatabaseChanged: false,
                Tone: SettingsBannerTone.Error,
                RetryAction: SettingsFailedSessionAction.RefreshSession,
                Message: ex.Message);
        }
        catch (Exception)
        {
            LastFailedSessionAction = SettingsFailedSessionAction.RefreshSession;
            return new SettingsSessionRefreshResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                ActiveDatabaseChanged: false,
                Tone: SettingsBannerTone.Error,
                RetryAction: SettingsFailedSessionAction.RefreshSession,
                Message: "An unexpected error occurred while refreshing session metadata.");
        }
    }

    public SettingsBaseUrlEvaluation EvaluateBaseUrlChange(string? rawBaseUrl)
    {
        string currentBaseUrl = _gateway.BaseUrl;
        if (!ApiConnectionSettings.TryValidateBaseUrl(rawBaseUrl, out string normalizedUrl, out string validationError))
        {
            return new SettingsBaseUrlEvaluation(
                IsValid: false,
                IsUnchanged: false,
                RequiresConfirmation: false,
                RequiresReauthentication: false,
                CurrentBaseUrl: currentBaseUrl,
                NormalizedUrl: string.Empty,
                ErrorMessage: validationError,
                ConfirmationMessage: null);
        }

        if (string.Equals(normalizedUrl, currentBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return new SettingsBaseUrlEvaluation(
                IsValid: true,
                IsUnchanged: true,
                RequiresConfirmation: false,
                RequiresReauthentication: false,
                CurrentBaseUrl: currentBaseUrl,
                NormalizedUrl: normalizedUrl,
                ErrorMessage: null,
                ConfirmationMessage: null);
        }

        bool requiresConfirmation = _gateway.IsAuthenticated;
        string? confirmationMessage = requiresConfirmation
            ? $"Changing the API Base URL from:\n  {currentBaseUrl}\nto:\n  {normalizedUrl}\n\n" +
              "Your active session token belongs to the previous server and will not be redirected silently. " +
              "Saving the new Base URL will sign you out and return to the Sign In screen.\n\n" +
              "Do you want to save the new API Base URL and sign out now?"
            : null;

        return new SettingsBaseUrlEvaluation(
            IsValid: true,
            IsUnchanged: false,
            RequiresConfirmation: requiresConfirmation,
            RequiresReauthentication: true,
            CurrentBaseUrl: currentBaseUrl,
            NormalizedUrl: normalizedUrl,
            ErrorMessage: null,
            ConfirmationMessage: confirmationMessage);
    }

    public SettingsBaseUrlSaveResult ApplyBaseUrl(string? rawBaseUrl)
    {
        if (!ApiConnectionSettings.TryValidateBaseUrl(rawBaseUrl, out string normalizedUrl, out string validationError))
        {
            return new SettingsBaseUrlSaveResult(
                Succeeded: false,
                RequiresReauthentication: false,
                NormalizedUrl: string.Empty,
                Tone: SettingsBannerTone.Error,
                Message: validationError);
        }

        bool isUnchanged = string.Equals(normalizedUrl, _gateway.BaseUrl, StringComparison.OrdinalIgnoreCase);
        _gateway.UpdateBaseUrl(normalizedUrl);

        if (isUnchanged)
        {
            return new SettingsBaseUrlSaveResult(
                Succeeded: true,
                RequiresReauthentication: false,
                NormalizedUrl: normalizedUrl,
                Tone: SettingsBannerTone.Success,
                Message: $"API Base URL is already set to {normalizedUrl}. No sign-out is required.");
        }

        return new SettingsBaseUrlSaveResult(
            Succeeded: true,
            RequiresReauthentication: true,
            NormalizedUrl: normalizedUrl,
            Tone: SettingsBannerTone.Info,
            Message: null);
    }

    public string BuildBaseUrlChangeCancelledMessage(string currentBaseUrl) =>
        $"API Base URL change cancelled. Your active session remains connected to {currentBaseUrl}.";

    public SettingsPasswordValidationResult ValidateChangePassword(
        string? currentPassword,
        string? newPassword,
        string? confirmPassword)
    {
        // Preserve intentional leading/trailing whitespace matching AuthEndpoints.ValidateChangePasswordInput.
        if (string.IsNullOrWhiteSpace(currentPassword))
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.CurrentPassword,
                ErrorMessage: "Current password is required.");
        }

        if (currentPassword.Length > 128)
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.CurrentPassword,
                ErrorMessage: "Current password cannot exceed 128 characters.");
        }

        if (string.IsNullOrWhiteSpace(newPassword))
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.NewPassword,
                ErrorMessage: "New password is required.");
        }

        if (newPassword.Length > 128)
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.NewPassword,
                ErrorMessage: "New password cannot exceed 128 characters.");
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.NewPassword,
                ErrorMessage: "New password must be different from your current password.");
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            return new SettingsPasswordValidationResult(
                IsValid: false,
                InvalidField: SettingsPasswordField.ConfirmPassword,
                ErrorMessage: "New password and confirmation do not match.");
        }

        return new SettingsPasswordValidationResult(
            IsValid: true,
            InvalidField: SettingsPasswordField.None,
            ErrorMessage: null);
    }

    public async Task<SettingsPasswordChangeResult> ChangePasswordAsync(
        string? currentPassword,
        string? newPassword,
        string? confirmPassword,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateChangePassword(currentPassword, newPassword, confirmPassword);
        if (!validation.IsValid)
        {
            return new SettingsPasswordChangeResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                RequiresReauthentication: false,
                FocusField: validation.InvalidField,
                SelectFocusedFieldText: false,
                Message: validation.ErrorMessage);
        }

        try
        {
            var response = await _gateway.ChangePasswordAsync(currentPassword!, newPassword!, cancellationToken);
            string message = string.IsNullOrWhiteSpace(response.Message)
                ? "Password changed successfully. Please sign in again with your new password."
                : response.Message;

            return new SettingsPasswordChangeResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                RequiresReauthentication: true,
                FocusField: SettingsPasswordField.None,
                SelectFocusedFieldText: false,
                Message: message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SettingsPasswordChangeResult(
                Succeeded: false,
                WasCanceled: true,
                SessionExpired: false,
                RequiresReauthentication: false,
                FocusField: SettingsPasswordField.None,
                SelectFocusedFieldText: false,
                Message: null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new SettingsPasswordChangeResult(
                    Succeeded: false,
                    WasCanceled: false,
                    SessionExpired: true,
                    RequiresReauthentication: false,
                    FocusField: SettingsPasswordField.None,
                    SelectFocusedFieldText: false,
                    Message: null);
            }

            SettingsPasswordField focusField = SettingsPasswordField.None;
            bool selectText = false;
            if (ex.Message.Contains("Current password is incorrect", StringComparison.OrdinalIgnoreCase))
            {
                focusField = SettingsPasswordField.CurrentPassword;
                selectText = true;
            }
            else if (ex.IsBadRequest)
            {
                focusField = SettingsPasswordField.NewPassword;
            }

            return new SettingsPasswordChangeResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                RequiresReauthentication: false,
                FocusField: focusField,
                SelectFocusedFieldText: selectText,
                Message: ex.Message);
        }
        catch (Exception)
        {
            return new SettingsPasswordChangeResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                RequiresReauthentication: false,
                FocusField: SettingsPasswordField.None,
                SelectFocusedFieldText: false,
                Message: "An unexpected error occurred while changing your password. Please try again.");
        }
    }
}

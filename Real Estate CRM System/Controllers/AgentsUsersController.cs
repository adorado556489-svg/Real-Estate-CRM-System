using System.Globalization;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;

namespace RealEstate.desktop.Controllers;

public sealed record UserRoleFilterOption(string Label, string? ApiRole)
{
    public override string ToString() => Label;
}

public sealed record UserStatusFilterOption(string Label, bool? IsActive)
{
    public override string ToString() => Label;
}

public sealed record CompanyUsersLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    IReadOnlyList<CompanyUserDto> Users,
    string? ErrorMessage);

public sealed record CompanyUserDetailLoadResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    CompanyUserDto? User,
    string? ErrorMessage);

public sealed record CompanyUserMutationResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    CompanyUserDto? User,
    string? SuccessMessage,
    string? ErrorMessage,
    ApiClientException? ApiError = null);

public sealed record ResetUserPasswordResult(
    bool Succeeded,
    bool WasCanceled,
    bool SessionExpired,
    string? Message,
    string? ErrorMessage,
    ApiClientException? ApiError = null);

public sealed record AgentsUsersActionState(
    bool CanEditFilters,
    bool CanRefresh,
    bool CanRetry,
    bool CanAddUser,
    bool CanViewDetails,
    bool CanEdit,
    bool CanActivate,
    bool CanDeactivate,
    bool CanResetPassword,
    bool CanUnlock,
    string ActionHint);

internal interface IAgentsUsersApiGateway
{
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    AuthenticatedUserDto? CurrentUser { get; }
    AuthenticatedCompanyDto? Company { get; }

    Task<List<CompanyUserDto>> GetCompanyUsersAsync(
        CompanyUsersQuery? query,
        CancellationToken cancellationToken);

    Task<CompanyUserDto> GetCompanyUserAsync(
        string userId,
        CancellationToken cancellationToken);

    Task<CompanyUserDto> CreateCompanyUserAsync(
        CreateUserDto request,
        CancellationToken cancellationToken);

    Task<CompanyUserDto> UpdateCompanyUserAsync(
        string userId,
        UpdateUserDto request,
        CancellationToken cancellationToken);

    Task<CompanyUserDto> UpdateCompanyUserStatusAsync(
        string userId,
        bool isActive,
        CancellationToken cancellationToken);

    Task<AdminResetPasswordResponseDto> ResetCompanyUserPasswordAsync(
        string userId,
        AdminResetPasswordDto request,
        CancellationToken cancellationToken);

    Task<CompanyUserDto> UnlockCompanyUserAsync(
        string userId,
        CancellationToken cancellationToken);

    Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken);

    void UpdateSessionFromCurrentUser(CurrentUserResponseDto currentUser);
}

internal sealed class AgentsUsersApiGateway : IAgentsUsersApiGateway
{
    private readonly CrmApiClient _api;

    public AgentsUsersApiGateway(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsAdmin => _api.Session.IsAdmin;
    public bool IsAuthenticated => _api.Session.IsAuthenticated;
    public AuthenticatedUserDto? CurrentUser => _api.Session.User;
    public AuthenticatedCompanyDto? Company => _api.Session.Company;

    public Task<List<CompanyUserDto>> GetCompanyUsersAsync(
        CompanyUsersQuery? query,
        CancellationToken cancellationToken) =>
        _api.GetCompanyUsersAsync(query, cancellationToken);

    public Task<CompanyUserDto> GetCompanyUserAsync(
        string userId,
        CancellationToken cancellationToken) =>
        _api.GetCompanyUserAsync(userId, cancellationToken);

    public Task<CompanyUserDto> CreateCompanyUserAsync(
        CreateUserDto request,
        CancellationToken cancellationToken) =>
        _api.CreateCompanyUserAsync(request, cancellationToken);

    public Task<CompanyUserDto> UpdateCompanyUserAsync(
        string userId,
        UpdateUserDto request,
        CancellationToken cancellationToken) =>
        _api.UpdateCompanyUserAsync(userId, request, cancellationToken);

    public Task<CompanyUserDto> UpdateCompanyUserStatusAsync(
        string userId,
        bool isActive,
        CancellationToken cancellationToken) =>
        _api.UpdateCompanyUserStatusAsync(userId, isActive, cancellationToken);

    public Task<AdminResetPasswordResponseDto> ResetCompanyUserPasswordAsync(
        string userId,
        AdminResetPasswordDto request,
        CancellationToken cancellationToken) =>
        _api.ResetCompanyUserPasswordAsync(userId, request, cancellationToken);

    public Task<CompanyUserDto> UnlockCompanyUserAsync(
        string userId,
        CancellationToken cancellationToken) =>
        _api.UnlockCompanyUserAsync(userId, cancellationToken);

    public Task<CurrentUserResponseDto> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        _api.GetCurrentUserAsync(cancellationToken);

    public void UpdateSessionFromCurrentUser(CurrentUserResponseDto currentUser) =>
        _api.Session.UpdateFromCurrentUser(currentUser);
}

/// <summary>
/// WinForms MVC controller coordinating company user directory loading, filtering,
/// account lifecycle operations, self-session refresh, and permission guards between
/// <see cref="IAgentsUsersApiGateway"/> and <see cref="Views.AgentsUsersView"/>.
/// </summary>
public sealed class AgentsUsersController
{
    private readonly IAgentsUsersApiGateway _gateway;
    private List<CompanyUserDto> _users = [];

    public AgentsUsersController(CrmApiClient api)
        : this(new AgentsUsersApiGateway(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    internal AgentsUsersController(IAgentsUsersApiGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public bool IsAdmin => _gateway.IsAdmin;

    public bool IsAuthenticated => _gateway.IsAuthenticated;

    public AuthenticatedUserDto? CurrentUser => _gateway.CurrentUser;

    public AuthenticatedCompanyDto? Company => _gateway.Company;

    public IReadOnlyList<CompanyUserDto> Users => _users;

    public bool HasLoadError { get; private set; }

    public string BuildHeaderSubtitle()
    {
        string companyName = GetCompanyDisplayName();
        return $"{companyName} — Manage company user accounts, roles, access status, and lockouts";
    }

    public string GetCompanyDisplayName(int? fallbackCompanyId = null)
    {
        if (_gateway.Company is not null && !string.IsNullOrWhiteSpace(_gateway.Company.CompanyName))
        {
            return _gateway.Company.CompanyName;
        }

        return fallbackCompanyId.HasValue
            ? $"Company #{fallbackCompanyId.Value}"
            : "Active Company";
    }

    public bool IsCurrentUser(string? userId) =>
        !string.IsNullOrWhiteSpace(userId) &&
        string.Equals(userId, _gateway.CurrentUser?.Id, StringComparison.Ordinal);

    public IReadOnlyList<UserRoleFilterOption> GetRoleFilterOptions() =>
    [
        new("All Roles", null),
        new(AppRoles.Admin, AppRoles.Admin),
        new(AppRoles.Agent, AppRoles.Agent),
    ];

    public IReadOnlyList<UserStatusFilterOption> GetStatusFilterOptions() =>
    [
        new("All Accounts", null),
        new("Active Only", true),
        new("Inactive Only", false),
    ];

    public IReadOnlyList<CompanyUserDto> FilterUsers(string? searchText)
    {
        string query = (searchText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            return _users.ToList();
        }

        return _users.Where(u => MatchesSearch(u, query)).ToList();
    }

    public static bool MatchesSearch(CompanyUserDto user, string query)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return user.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               InputValidation.FormatFullName(user.FirstName, null, user.LastName)
                   .Contains(query, StringComparison.OrdinalIgnoreCase) ||
               user.Email.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(user.PhoneNumber) && user.PhoneNumber.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               user.RoleLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               user.StatusLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (user.IsLockedOut && "Locked Out".Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    public bool TryUpdateCachedUser(CompanyUserDto updatedUser)
    {
        ArgumentNullException.ThrowIfNull(updatedUser);

        int idx = _users.FindIndex(u => string.Equals(u.Id, updatedUser.Id, StringComparison.Ordinal));
        if (idx < 0)
        {
            return false;
        }

        _users[idx] = updatedUser;
        return true;
    }

    public AgentsUsersActionState EvaluateActionState(
        CompanyUserDto? selected,
        bool isBusy,
        bool unfilteredView = true)
    {
        bool hasSelection = selected is not null;
        bool isSelf = selected is not null && IsCurrentUser(selected.Id);

        return new AgentsUsersActionState(
            CanEditFilters: !isBusy,
            CanRefresh: !isBusy,
            CanRetry: !isBusy,
            CanAddUser: !isBusy && IsAdmin,
            CanViewDetails: !isBusy && hasSelection,
            CanEdit: !isBusy && IsAdmin && hasSelection,
            CanActivate: !isBusy && IsAdmin && selected is not null && !selected.IsActive,
            CanDeactivate: !isBusy && IsAdmin && selected is not null && selected.IsActive && !isSelf,
            CanResetPassword: !isBusy && IsAdmin && hasSelection,
            CanUnlock: !isBusy && IsAdmin && selected is not null && (selected.IsLockedOut || selected.AccessFailedCount > 0),
            ActionHint: BuildActionHint(selected, unfilteredView));
    }

    public string BuildActionHint(CompanyUserDto? selected, bool unfilteredView = true)
    {
        if (selected is null)
        {
            return "Select a company user to inspect details, edit profile/role, activate/deactivate, reset password, or unlock.";
        }

        if (IsCurrentUser(selected.Id))
        {
            return $"{selected.DisplayName} (You) — self-demotion and self-deactivation are blocked by server policy.";
        }

        if (selected.IsLockedOut)
        {
            string until = selected.LockoutEnd.HasValue
                ? $" until {selected.LockoutEnd.Value.UtcDateTime.ToLocalTime().ToString("MMM d, yyyy h:mm tt", Formatters.Culture)}"
                : string.Empty;
            return $"{selected.DisplayName} is Locked Out{until}. Click Unlock to clear lockout and reset failed attempts.";
        }

        int activeAdmins = _users.Count(u => u.IsActive && AppRoles.IsAdmin(u.Role));
        if (selected.IsActive && AppRoles.IsAdmin(selected.Role) && activeAdmins <= 1 && unfilteredView)
        {
            return $"{selected.DisplayName} is the last active Administrator — deactivating or demoting will be rejected to preserve Admin access.";
        }

        return $"{selected.DisplayName} ({selected.RoleLabel}) — Status: {selected.StatusLabel}.";
    }

    public async Task<CompanyUsersLoadResult> LoadUsersAsync(
        CompanyUsersQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdmin)
        {
            return new CompanyUsersLoadResult(
                Succeeded: false,
                WasCanceled: false,
                SessionExpired: false,
                Users: _users,
                ErrorMessage: "Only Administrators can view company users.");
        }

        HasLoadError = false;

        try
        {
            var users = await _gateway.GetCompanyUsersAsync(query, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUsersLoadResult(false, WasCanceled: true, false, _users, null);
            }

            _users = users ?? [];
            HasLoadError = false;

            return new CompanyUsersLoadResult(
                Succeeded: true,
                WasCanceled: false,
                SessionExpired: false,
                Users: _users,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUsersLoadResult(false, WasCanceled: true, false, _users, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUsersLoadResult(false, false, SessionExpired: true, _users, null);
            }

            _users = [];
            HasLoadError = true;
            return new CompanyUsersLoadResult(false, false, false, _users, ex.Message);
        }
        catch (Exception ex)
        {
            _users = [];
            HasLoadError = true;
            return new CompanyUsersLoadResult(
                false,
                false,
                false,
                _users,
                $"Unexpected error while loading company users: {ex.Message}");
        }
    }

    public async Task<CompanyUserDetailLoadResult> LoadUserDetailsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var fresh = await _gateway.GetCompanyUserAsync(userId, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUserDetailLoadResult(false, WasCanceled: true, false, null, null);
            }

            return new CompanyUserDetailLoadResult(true, false, false, fresh, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUserDetailLoadResult(false, WasCanceled: true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUserDetailLoadResult(false, false, SessionExpired: true, null, null);
            }

            return new CompanyUserDetailLoadResult(false, false, false, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new CompanyUserDetailLoadResult(
                false,
                false,
                false,
                null,
                $"Unexpected error loading user details: {ex.Message}");
        }
    }

    public async Task<CompanyUserMutationResult> CreateUserAsync(
        CreateUserDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                "Only Administrators can create or modify user accounts.");
        }

        try
        {
            var saved = await _gateway.CreateCompanyUserAsync(request, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            return new CompanyUserMutationResult(
                true,
                false,
                false,
                saved,
                $"Created user '{saved.DisplayName}' ({saved.RoleLabel}).",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUserMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new CompanyUserMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                InputValidation.FriendlyUnexpectedSaveError("saving the user"));
        }
    }

    public async Task<CompanyUserMutationResult> UpdateUserAsync(
        string userId,
        UpdateUserDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                "Only Administrators can create or modify user accounts.");
        }

        try
        {
            var saved = await _gateway.UpdateCompanyUserAsync(userId, request, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            return new CompanyUserMutationResult(
                true,
                false,
                false,
                saved,
                $"Updated user '{saved.DisplayName}' ({saved.RoleLabel}).",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUserMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new CompanyUserMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                InputValidation.FriendlyUnexpectedSaveError("saving the user"));
        }
    }

    public async Task RefreshCurrentUserSessionIfSelfAsync(
        string? savedUserId,
        CancellationToken cancellationToken = default)
    {
        if (!IsCurrentUser(savedUserId))
        {
            return;
        }

        try
        {
            var refreshed = await _gateway.GetCurrentUserAsync(cancellationToken);
            _gateway.UpdateSessionFromCurrentUser(refreshed);
        }
        catch
        {
            // Non-fatal; user grid refresh still shows saved profile.
        }
    }

    public async Task<ResetUserPasswordResult> ResetUserPasswordAsync(
        string userId,
        AdminResetPasswordDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAdmin)
        {
            return new ResetUserPasswordResult(
                false, false, false, null,
                "Only Administrators can reset user passwords.");
        }

        try
        {
            var response = await _gateway.ResetCompanyUserPasswordAsync(userId, request, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new ResetUserPasswordResult(false, WasCanceled: true, false, null, null);
            }

            return new ResetUserPasswordResult(true, false, false, response.Message, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ResetUserPasswordResult(false, WasCanceled: true, false, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new ResetUserPasswordResult(false, false, SessionExpired: true, null, null);
            }

            return new ResetUserPasswordResult(false, false, false, null, ex.Message, ex);
        }
        catch (Exception)
        {
            return new ResetUserPasswordResult(
                false, false, false, null,
                InputValidation.FriendlyUnexpectedSaveError("resetting the password"));
        }
    }

    public async Task<CompanyUserMutationResult> ChangeUserStatusAsync(
        CompanyUserDto target,
        bool activate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!IsAdmin)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                "Only Administrators can change user status.");
        }

        if (target.IsActive == activate)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                $"User '{target.DisplayName}' is already {(activate ? "active" : "inactive")}.");
        }

        if (!activate && IsCurrentUser(target.Id))
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                "Administrators cannot deactivate their own account.");
        }

        try
        {
            var updated = await _gateway.UpdateCompanyUserStatusAsync(target.Id, activate, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            return new CompanyUserMutationResult(
                true,
                false,
                false,
                updated,
                $"{(updated.IsActive ? "Activated" : "Deactivated")} '{updated.DisplayName}'.",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUserMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new CompanyUserMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception ex)
        {
            return new CompanyUserMutationResult(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }

    public async Task<CompanyUserMutationResult> UnlockUserAsync(
        CompanyUserDto target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!IsAdmin)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                "Only Administrators can unlock user accounts.");
        }

        if (!target.IsLockedOut && target.AccessFailedCount <= 0)
        {
            return new CompanyUserMutationResult(
                false, false, false, null, null,
                $"User '{target.DisplayName}' does not have an active lockout or failed attempts.");
        }

        try
        {
            var updated = await _gateway.UnlockCompanyUserAsync(target.Id, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
            }

            return new CompanyUserMutationResult(
                true,
                false,
                false,
                updated,
                $"Unlocked account for '{updated.DisplayName}' and reset failed attempt counter.",
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CompanyUserMutationResult(false, WasCanceled: true, false, null, null, null);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_gateway.IsAuthenticated)
            {
                return new CompanyUserMutationResult(false, false, SessionExpired: true, null, null, null);
            }

            return new CompanyUserMutationResult(false, false, false, null, null, ex.Message, ex);
        }
        catch (Exception ex)
        {
            return new CompanyUserMutationResult(false, false, false, null, null, $"Unexpected error: {ex.Message}");
        }
    }
}

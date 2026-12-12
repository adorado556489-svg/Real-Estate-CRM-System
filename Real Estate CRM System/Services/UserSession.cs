namespace RealEstate.desktop.Services;

/// <summary>
/// Centralized, strictly in-memory authenticated session state for the WinForms desktop client.
/// Never persists JWT access tokens or credentials to files, user settings, or databases.
/// </summary>
public sealed class UserSession
{
    private readonly object _syncRoot = new();

    private string? _accessToken;
    private DateTime? _expiresAtUtc;
    private AuthenticatedUserDto? _user;
    private AuthenticatedCompanyDto? _company;
    private int? _defaultCompanyDatabaseId;
    private int? _activeCompanyDatabaseId;
    private bool _requiresDatabaseSelection;
    private IReadOnlyList<TenantDatabaseSummaryDto> _tenantDatabases = Array.Empty<TenantDatabaseSummaryDto>();

    public event EventHandler? SessionChanged;

    public event EventHandler? SessionExpiredOrUnauthorized;

    public string? AccessToken
    {
        get { lock (_syncRoot) return _accessToken; }
    }

    public DateTime? ExpiresAtUtc
    {
        get { lock (_syncRoot) return _expiresAtUtc; }
    }

    public AuthenticatedUserDto? User
    {
        get { lock (_syncRoot) return _user; }
    }

    public AuthenticatedCompanyDto? Company
    {
        get { lock (_syncRoot) return _company; }
    }

    public string? Role
    {
        get { lock (_syncRoot) return _user?.Role; }
    }

    public int? DefaultCompanyDatabaseId
    {
        get { lock (_syncRoot) return _defaultCompanyDatabaseId; }
    }

    public int? ActiveCompanyDatabaseId
    {
        get { lock (_syncRoot) return _activeCompanyDatabaseId; }
    }

    public bool RequiresDatabaseSelection
    {
        get { lock (_syncRoot) return _requiresDatabaseSelection; }
    }

    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases
    {
        get { lock (_syncRoot) return _tenantDatabases; }
    }

    public TenantDatabaseSummaryDto? DefaultCompanyDatabase
    {
        get
        {
            lock (_syncRoot)
            {
                if (!_defaultCompanyDatabaseId.HasValue)
                {
                    return null;
                }

                return _tenantDatabases.FirstOrDefault(db =>
                    db.CompanyDatabaseId == _defaultCompanyDatabaseId.Value);
            }
        }
    }

    public TenantDatabaseSummaryDto? ActiveCompanyDatabase
    {
        get
        {
            lock (_syncRoot)
            {
                if (!_activeCompanyDatabaseId.HasValue)
                {
                    return null;
                }

                return _tenantDatabases.FirstOrDefault(db =>
                    db.CompanyDatabaseId == _activeCompanyDatabaseId.Value);
            }
        }
    }

    public bool IsAuthenticated
    {
        get
        {
            lock (_syncRoot)
            {
                return !string.IsNullOrWhiteSpace(_accessToken) &&
                       _expiresAtUtc.HasValue &&
                       _expiresAtUtc.Value > DateTime.UtcNow &&
                       _user is not null &&
                       (AppRoles.IsSuperAdmin(_user.Role) ? _company is null : _company is not null);
            }
        }
    }

    public bool IsSuperAdmin
    {
        get
        {
            lock (_syncRoot)
            {
                return IsAuthenticated &&
                       AppRoles.IsSuperAdmin(_user?.Role) &&
                       _company is null;
            }
        }
    }

    public bool IsAdmin
    {
        get
        {
            lock (_syncRoot)
            {
                return IsAuthenticated &&
                       _company is not null &&
                       AppRoles.IsAdmin(_user?.Role);
            }
        }
    }

    public bool IsAgent
    {
        get
        {
            lock (_syncRoot)
            {
                return IsAuthenticated &&
                       _company is not null &&
                       AppRoles.IsAgent(_user?.Role);
            }
        }
    }

    public static DesktopShellTarget DeterminePostLoginTarget(UserSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!session.IsAuthenticated)
        {
            return DesktopShellTarget.Login;
        }

        if (session.IsSuperAdmin)
        {
            return DesktopShellTarget.SuperAdmin;
        }

        if (session.IsAdmin || session.IsAgent)
        {
            return DesktopShellTarget.CompanyCrm;
        }

        return DesktopShellTarget.Login;
    }

    public void SetFromLogin(LoginResponseDto loginResponse)
    {
        ArgumentNullException.ThrowIfNull(loginResponse);

        if (string.IsNullOrWhiteSpace(loginResponse.AccessToken))
        {
            throw new ArgumentException("AccessToken is required.", nameof(loginResponse));
        }

        if (loginResponse.User is null)
        {
            throw new ArgumentException("User information is required.", nameof(loginResponse));
        }

        var isSuperAdmin = AppRoles.IsSuperAdmin(loginResponse.User.Role);
        if (isSuperAdmin)
        {
            if (loginResponse.Company is not null)
            {
                throw new ArgumentException("Company information must be null for SuperAdmin.", nameof(loginResponse));
            }
        }
        else if (loginResponse.Company is null)
        {
            throw new ArgumentException("Company information is required.", nameof(loginResponse));
        }

        lock (_syncRoot)
        {
            _accessToken = loginResponse.AccessToken;
            _expiresAtUtc = NormalizeUtc(loginResponse.ExpiresAtUtc);
            _user = loginResponse.User;

            if (isSuperAdmin)
            {
                _company = null;
                _defaultCompanyDatabaseId = null;
                _requiresDatabaseSelection = false;
                _tenantDatabases = Array.Empty<TenantDatabaseSummaryDto>();
                _activeCompanyDatabaseId = null;
            }
            else
            {
                _company = loginResponse.Company;
                _defaultCompanyDatabaseId = loginResponse.DefaultCompanyDatabaseId;
                _requiresDatabaseSelection = loginResponse.RequiresDatabaseSelection;
                _tenantDatabases = loginResponse.TenantDatabases?.ToArray() ?? Array.Empty<TenantDatabaseSummaryDto>();
                _activeCompanyDatabaseId = loginResponse.DefaultCompanyDatabaseId
                    ?? (_tenantDatabases.Count == 1 ? _tenantDatabases[0].CompanyDatabaseId : null);
            }
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateFromCurrentUser(CurrentUserResponseDto currentUser)
    {
        ArgumentNullException.ThrowIfNull(currentUser);

        if (currentUser.User is null)
        {
            return;
        }

        var isSuperAdmin = AppRoles.IsSuperAdmin(currentUser.User.Role);
        if (isSuperAdmin)
        {
            if (currentUser.Company is not null)
            {
                return;
            }
        }
        else if (currentUser.Company is null)
        {
            return;
        }

        lock (_syncRoot)
        {
            _user = currentUser.User;

            if (isSuperAdmin)
            {
                _company = null;
                _defaultCompanyDatabaseId = null;
                _requiresDatabaseSelection = false;
                _tenantDatabases = Array.Empty<TenantDatabaseSummaryDto>();
                _activeCompanyDatabaseId = null;
            }
            else
            {
                _company = currentUser.Company;
                _defaultCompanyDatabaseId = currentUser.DefaultCompanyDatabaseId;
                _requiresDatabaseSelection = currentUser.RequiresDatabaseSelection;
                _tenantDatabases = currentUser.TenantDatabases?.ToArray() ?? Array.Empty<TenantDatabaseSummaryDto>();

                if (!_activeCompanyDatabaseId.HasValue ||
                    !_tenantDatabases.Any(db => db.CompanyDatabaseId == _activeCompanyDatabaseId.Value))
                {
                    _activeCompanyDatabaseId = currentUser.DefaultCompanyDatabaseId
                        ?? (_tenantDatabases.Count == 1 ? _tenantDatabases[0].CompanyDatabaseId : null);
                }
            }
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetActiveCompanyDatabase(int companyDatabaseId)
    {
        if (companyDatabaseId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyDatabaseId), "CompanyDatabaseId must be positive.");
        }

        lock (_syncRoot)
        {
            if (_tenantDatabases.Count == 0 ||
                !_tenantDatabases.Any(db => db.CompanyDatabaseId == companyDatabaseId))
            {
                throw new InvalidOperationException(
                    $"Tenant database ID {companyDatabaseId} does not belong to the active company session.");
            }

            _activeCompanyDatabaseId = companyDatabaseId;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        bool hadSession;
        lock (_syncRoot)
        {
            hadSession = _accessToken is not null || _user is not null || _company is not null;
            ClearLocked();
        }

        if (hadSession)
        {
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool NotifyUnauthorized()
    {
        bool hadSession;
        lock (_syncRoot)
        {
            hadSession = !string.IsNullOrWhiteSpace(_accessToken);
            ClearLocked();
        }

        if (hadSession)
        {
            SessionChanged?.Invoke(this, EventArgs.Empty);
            SessionExpiredOrUnauthorized?.Invoke(this, EventArgs.Empty);
        }

        return hadSession;
    }

    private void ClearLocked()
    {
        _accessToken = null;
        _expiresAtUtc = null;
        _user = null;
        _company = null;
        _defaultCompanyDatabaseId = null;
        _activeCompanyDatabaseId = null;
        _requiresDatabaseSelection = false;
        _tenantDatabases = Array.Empty<TenantDatabaseSummaryDto>();
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}

public enum DesktopShellTarget
{
    Login = 0,
    CompanyCrm = 1,
    SuperAdmin = 2
}

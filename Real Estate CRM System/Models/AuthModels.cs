namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Authentication & Session DTOs (matched to AuthEndpoints.cs)
// ---------------------------------------------------------------------------
public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class ChangePasswordRequestDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class ChangePasswordResponseDto
{
    public string Message { get; set; } = string.Empty;
}

public sealed class AuthenticatedUserDto
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    public string FullName => InputValidation.FormatFullName(FirstName, MiddleName, LastName);
}

public sealed class AuthenticatedCompanyDto
{
    public int CompanyId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

public sealed class TenantDatabaseSummaryDto
{
    public int CompanyDatabaseId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

public sealed class LoginResponseDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public AuthenticatedUserDto User { get; set; } = new();
    public AuthenticatedCompanyDto? Company { get; set; }
    public int? DefaultCompanyDatabaseId { get; set; }
    public bool RequiresDatabaseSelection { get; set; }
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = Array.Empty<TenantDatabaseSummaryDto>();
}

public sealed class CurrentUserResponseDto
{
    public AuthenticatedUserDto User { get; set; } = new();
    public AuthenticatedCompanyDto? Company { get; set; }
    public int? DefaultCompanyDatabaseId { get; set; }
    public bool RequiresDatabaseSelection { get; set; }
    public IReadOnlyList<TenantDatabaseSummaryDto> TenantDatabases { get; set; } = Array.Empty<TenantDatabaseSummaryDto>();
}

public sealed class TenantConnectionTestDto
{
    public int CompanyId { get; set; }
    public int CompanyDatabaseId { get; set; }
    public bool DatabaseConnected { get; set; }
    public string Message { get; set; } = string.Empty;
}

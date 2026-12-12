using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Contracts;

public sealed class LoginRequest
{
    public string? Email { get; set; }

    public string? Password { get; set; }
}

public sealed class ChangePasswordRequest
{
    public string? CurrentPassword { get; set; }

    public string? NewPassword { get; set; }
}

public sealed class AuthenticatedUserDto
{
    public required string Id { get; init; }

    public required string UserName { get; init; }

    public required string Email { get; init; }

    public string? PhoneNumber { get; init; }

    public required string FirstName { get; init; }

    public string? MiddleName { get; init; }

    public required string LastName { get; init; }

    public required string Role { get; init; }

    public required bool IsActive { get; init; }
}

public sealed class AuthenticatedCompanyDto
{
    public required int CompanyId { get; init; }

    public required string CompanyCode { get; init; }

    public required string CompanyName { get; init; }
}

public sealed class LoginResponse
{
    public required string AccessToken { get; init; }

    public required string TokenType { get; init; }

    public required DateTime ExpiresAtUtc { get; init; }

    public required AuthenticatedUserDto User { get; init; }

    public AuthenticatedCompanyDto? Company { get; init; }

    public int? DefaultCompanyDatabaseId { get; init; }

    public required bool RequiresDatabaseSelection { get; init; }

    public required IReadOnlyList<TenantDatabaseSummary> TenantDatabases { get; init; }
}

public sealed class CurrentUserResponse
{
    public required AuthenticatedUserDto User { get; init; }

    public AuthenticatedCompanyDto? Company { get; init; }

    public int? DefaultCompanyDatabaseId { get; init; }

    public required bool RequiresDatabaseSelection { get; init; }

    public required IReadOnlyList<TenantDatabaseSummary> TenantDatabases { get; init; }
}

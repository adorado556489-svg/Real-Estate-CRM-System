namespace RealEstate.api.Contracts;

// Client-supplied fields for creating a company user.
// Server-controlled fields (Id, CompanyId, IsActive, LockoutEnabled, CreatedAt, PasswordHash) are excluded.
public sealed class CreateUserRequest
{
    public string? FirstName { get; set; }

    public string? MiddleName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Password { get; set; }

    public string? Role { get; set; }
}

// Client-editable profile and role fields for updating an existing company user.
// CompanyId, CreatedAt, IsActive, and Password/PasswordHash are excluded.
public sealed class UpdateUserRequest
{
    public string? FirstName { get; set; }

    public string? MiddleName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Role { get; set; }
}

// Dedicated status payload for activating or deactivating a user.
public sealed class UpdateUserStatusRequest
{
    public bool? IsActive { get; set; }
}

// Dedicated payload for an Administrator resetting a company user's password.
// Password reset tokens are generated and consumed internally and never exposed.
public sealed class AdminResetPasswordRequest
{
    public string? NewPassword { get; set; }
}

// Safe outward representation of an ApplicationUser.
// Sensitive Identity fields (PasswordHash, SecurityStamp, ConcurrencyStamp, etc.) are never included.
public sealed class UserResponse
{
    public required string Id { get; init; }

    public required int CompanyId { get; init; }

    public required string UserName { get; init; }

    public required string Email { get; init; }

    public string? PhoneNumber { get; init; }

    public required string FirstName { get; init; }

    public string? MiddleName { get; init; }

    public required string LastName { get; init; }

    public string? Role { get; init; }

    public required bool IsActive { get; init; }

    public required bool IsLockedOut { get; init; }

    public DateTimeOffset? LockoutEnd { get; init; }

    public required int AccessFailedCount { get; init; }

    public required DateTime CreatedAt { get; init; }
}

// Safe read-only directory projection for company Agents.
// Sensitive Identity fields (PasswordHash, SecurityStamp, ConcurrencyStamp, lockout metadata, etc.) are never selected or exposed.
public sealed class AgentDirectoryItemResponse
{
    public required string Id { get; init; }

    public required string FirstName { get; init; }

    public string? MiddleName { get; init; }

    public required string LastName { get; init; }

    public required string FullName { get; init; }

    public required string Email { get; init; }

    public required bool IsActive { get; init; }
}

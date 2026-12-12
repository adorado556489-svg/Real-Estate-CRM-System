namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Company Users (Admin Management; matched to UserEndpoints.cs)
// ---------------------------------------------------------------------------
public static class AppRoles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Agent = "Agent";

    public static readonly string[] CompanyRoles = [Admin, Agent];
    public static readonly string[] All = [SuperAdmin, Admin, Agent];

    public static bool IsSuperAdmin(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        string.Equals(role.Trim(), SuperAdmin, StringComparison.OrdinalIgnoreCase);

    public static bool IsAdmin(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        string.Equals(role.Trim(), Admin, StringComparison.OrdinalIgnoreCase);

    public static bool IsAgent(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        string.Equals(role.Trim(), Agent, StringComparison.OrdinalIgnoreCase);
}

public sealed class CompanyUserDto
{
    public string Id { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string? Role { get; set; }
    public bool IsActive { get; set; }
    public bool IsLockedOut { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public int AccessFailedCount { get; set; }
    public DateTime CreatedAt { get; set; }

    public string FullName => InputValidation.FormatFullName(FirstName, MiddleName, LastName);

    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Email : FullName;

    public string RoleLabel => string.IsNullOrWhiteSpace(Role) ? "Unassigned" : Role!;

    public string StatusLabel => IsActive ? "Active" : "Inactive";
}

public sealed class CreateUserDto
{
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Password { get; set; } = string.Empty;
    public string Role { get; set; } = AppRoles.Agent;
}

public sealed class UpdateUserDto
{
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Role { get; set; } = AppRoles.Agent;
}

public sealed class UpdateUserStatusDto
{
    public bool IsActive { get; set; }
}

public sealed class AdminResetPasswordDto
{
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class AdminResetPasswordResponseDto
{
    public string Message { get; set; } = string.Empty;
}

public sealed class CompanyUsersQuery
{
    public string? Role { get; set; }
    public bool? IsActive { get; set; }
}

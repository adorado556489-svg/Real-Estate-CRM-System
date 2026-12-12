namespace RealEstate.api.Contracts;

/// <summary>
/// Directory database summary DTO used by GET /platform/companies.
/// Deliberately excludes ServerName, CredentialKey, connection strings, and credentials.
/// </summary>
public sealed class PlatformCompanyDirectoryDatabaseSummaryDto
{
    public required int CompanyDatabaseId { get; init; }

    public required string DatabaseName { get; init; }

    public required bool IsActive { get; init; }

    public required bool IsValidForActivation { get; init; }

    public required bool IsRuntimeConfigured { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>
/// Detailed database summary DTO used exclusively by single-company detail responses.
/// Includes ServerName for operational inspection while excluding CredentialKey and secrets.
/// </summary>
public sealed class PlatformCompanyDetailDatabaseDto
{
    public required int CompanyDatabaseId { get; init; }

    public required string ServerName { get; init; }

    public required string DatabaseName { get; init; }

    public required bool IsActive { get; init; }

    public required bool IsValidForActivation { get; init; }

    public required bool IsRuntimeConfigured { get; init; }

    public required DateTime CreatedAt { get; init; }
}

public sealed class PlatformCompanySummaryDto
{
    public required int CompanyId { get; init; }

    public required string CompanyCode { get; init; }

    public required string CompanyName { get; init; }

    public required bool IsActive { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required int UserCount { get; init; }

    public required int ActiveUserCount { get; init; }

    public required int TotalDatabaseCount { get; init; }

    public required int ActiveDatabaseCount { get; init; }

    public required int ValidActiveDatabaseCount { get; init; }

    public required string DatabaseRegistrationStatus { get; init; }

    public required bool CanActivate { get; init; }

    public string? ActivationBlockedReason { get; init; }

    public required IReadOnlyList<PlatformCompanyDirectoryDatabaseSummaryDto> Databases { get; init; }
}

public sealed class PlatformCompaniesResponse
{
    public required int TotalCompanies { get; init; }

    public required int ActiveCompanies { get; init; }

    public required int InactiveCompanies { get; init; }

    public int CompaniesWithDatabases { get; init; }

    public int CompaniesReadyForActivation { get; init; }

    public int TotalDatabases { get; init; }

    public int TotalUsers { get; init; }

    public int ActiveUsers { get; init; }

    public IReadOnlyList<PlatformCompanyAuditEntryDto> RecentAuditEvents { get; init; } = Array.Empty<PlatformCompanyAuditEntryDto>();

    public required IReadOnlyList<PlatformCompanySummaryDto> Items { get; init; }
}

public sealed class PlatformCompanyAuditEntryDto
{
    public required long PlatformAuditLogId { get; init; }

    public required string Action { get; init; }

    public int? TargetCompanyId { get; init; }

    public string? EntityDisplayLabel { get; init; }

    public required string ActorDisplayName { get; init; }

    public string? ActorEmail { get; init; }

    public required string Description { get; init; }

    public string? OldValues { get; init; }

    public string? NewValues { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class PlatformCompanyDetailDto
{
    public required int CompanyId { get; init; }

    public required string CompanyCode { get; init; }

    public required string CompanyName { get; init; }

    public required bool IsActive { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required int UserCount { get; init; }

    public required int ActiveUserCount { get; init; }

    public required int AdminCount { get; init; }

    public required int AgentCount { get; init; }

    public required int DeviceCount { get; init; }

    public required int TotalDatabaseCount { get; init; }

    public required int ActiveDatabaseCount { get; init; }

    public required int ValidActiveDatabaseCount { get; init; }

    public required string DatabaseRegistrationStatus { get; init; }

    public required bool CanActivate { get; init; }

    public string? ActivationBlockedReason { get; init; }

    public required IReadOnlyList<PlatformCompanyDetailDatabaseDto> Databases { get; init; }

    public required IReadOnlyList<PlatformCompanyAuditEntryDto> RecentAuditEvents { get; init; }
}

public sealed class RegisterCompanyRequest
{
    public string? CompanyCode { get; set; }

    public string? CompanyName { get; set; }
}

public sealed class RegisterCompanyDatabaseRequest
{
    public string? ServerName { get; set; }

    public string? DatabaseName { get; set; }

    public string? CredentialKey { get; set; }
}

public sealed class UpdateCompanyDatabaseStatusRequest
{
    public bool? IsActive { get; set; }
}

public sealed class PlatformDatabaseConnectionTestResponse
{
    public required int CompanyDatabaseId { get; init; }

    public required bool ConfigurationValid { get; init; }

    public required bool DatabaseConnected { get; init; }

    public required string Message { get; init; }
}

public sealed class PlatformAuditLogListItemDto
{
    public required long PlatformAuditLogId { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public required string EntityId { get; init; }

    public int? TargetCompanyId { get; init; }

    public string? CompanyCode { get; init; }

    public string? CompanyName { get; init; }

    public string? EntityDisplayLabel { get; init; }

    public required string ActorUserId { get; init; }

    public required string ActorDisplayName { get; init; }

    public string? ActorEmail { get; init; }

    public required string ActorRole { get; init; }

    public required string Description { get; init; }

    public string? OldValues { get; init; }

    public string? NewValues { get; init; }

    public required DateTime CreatedAtUtc { get; init; }
}

public sealed class PlatformAuditLogListResponse
{
    public required int Page { get; init; }

    public required int PageSize { get; init; }

    public required int TotalCount { get; init; }

    public required int TotalPages { get; init; }

    public required IReadOnlyList<PlatformAuditLogListItemDto> Items { get; init; }
}

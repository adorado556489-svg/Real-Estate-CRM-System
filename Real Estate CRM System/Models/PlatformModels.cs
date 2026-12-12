namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Platform Administration (SuperAdmin-only safe MasterCRM metadata)
// ---------------------------------------------------------------------------
public static class PlatformDatabaseRegistrationStatuses
{
    public const string NotConfigured = "NotConfigured";
    public const string InactiveOnly = "InactiveOnly";
    public const string IncompleteConfig = "IncompleteConfig";
    public const string Ready = "Ready";
    public const string ReadyMultiple = "ReadyMultiple";
}

/// <summary>
/// Directory database summary DTO returned by GET /platform/companies.
/// Intentionally excludes ServerName, CredentialKey, connection strings, and credentials.
/// </summary>
public sealed class PlatformCompanyDirectoryDatabaseSummaryDto
{
    public int CompanyDatabaseId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsValidForActivation { get; set; }
    public bool IsRuntimeConfigured { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Detailed database summary DTO returned only by GET /platform/companies/{companyId}.
/// Includes ServerName for the SuperAdmin Company Details dialog while excluding secrets.
/// </summary>
public sealed class PlatformCompanyDetailDatabaseDto
{
    public int CompanyDatabaseId { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsValidForActivation { get; set; }
    public bool IsRuntimeConfigured { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class PlatformCompanySummaryDto
{
    public int CompanyId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public int UserCount { get; set; }
    public int ActiveUserCount { get; set; }
    public int TotalDatabaseCount { get; set; }
    public int ActiveDatabaseCount { get; set; }
    public int ValidActiveDatabaseCount { get; set; }
    public string DatabaseRegistrationStatus { get; set; } = PlatformDatabaseRegistrationStatuses.NotConfigured;
    public bool CanActivate { get; set; }
    public string? ActivationBlockedReason { get; set; }
    public IReadOnlyList<PlatformCompanyDirectoryDatabaseSummaryDto> Databases { get; set; } = Array.Empty<PlatformCompanyDirectoryDatabaseSummaryDto>();
}

public sealed class PlatformCompaniesResponseDto
{
    public int TotalCompanies { get; set; }
    public int ActiveCompanies { get; set; }
    public int InactiveCompanies { get; set; }
    public int CompaniesWithDatabases { get; set; }
    public int CompaniesReadyForActivation { get; set; }
    public int TotalDatabases { get; set; }
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public IReadOnlyList<PlatformCompanyAuditEntryDto> RecentAuditEvents { get; set; } = Array.Empty<PlatformCompanyAuditEntryDto>();
    public IReadOnlyList<PlatformCompanySummaryDto> Items { get; set; } = Array.Empty<PlatformCompanySummaryDto>();
}

public sealed class PlatformCompanyAuditEntryDto
{
    public long PlatformAuditLogId { get; set; }
    public string Action { get; set; } = string.Empty;
    public int? TargetCompanyId { get; set; }
    public string? EntityDisplayLabel { get; set; }
    public string ActorDisplayName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PlatformCompanyDetailDto
{
    public int CompanyId { get; set; }
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public int UserCount { get; set; }
    public int ActiveUserCount { get; set; }
    public int AdminCount { get; set; }
    public int AgentCount { get; set; }
    public int DeviceCount { get; set; }
    public int TotalDatabaseCount { get; set; }
    public int ActiveDatabaseCount { get; set; }
    public int ValidActiveDatabaseCount { get; set; }
    public string DatabaseRegistrationStatus { get; set; } = PlatformDatabaseRegistrationStatuses.NotConfigured;
    public bool CanActivate { get; set; }
    public string? ActivationBlockedReason { get; set; }
    public IReadOnlyList<PlatformCompanyDetailDatabaseDto> Databases { get; set; } = Array.Empty<PlatformCompanyDetailDatabaseDto>();
    public IReadOnlyList<PlatformCompanyAuditEntryDto> RecentAuditEvents { get; set; } = Array.Empty<PlatformCompanyAuditEntryDto>();
}

public sealed class RegisterCompanyRequestDto
{
    public string CompanyCode { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

public static class PlatformAuditActionCodes
{
    public const string CompanyRegistered = "CompanyRegistered";
    public const string CompanyActivated = "CompanyActivated";
    public const string CompanyDeactivated = "CompanyDeactivated";
    public const string CompanyDatabaseRegistered = "CompanyDatabaseRegistered";
    public const string CompanyDatabaseActivated = "CompanyDatabaseActivated";
    public const string CompanyDatabaseDeactivated = "CompanyDatabaseDeactivated";
}

public sealed class RegisterCompanyDatabaseRequestDto
{
    public string ServerName { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public string CredentialKey { get; set; } = string.Empty;
}

public sealed class UpdateCompanyDatabaseStatusRequestDto
{
    public bool IsActive { get; set; }
}

public sealed class PlatformDatabaseConnectionTestResponseDto
{
    public int CompanyDatabaseId { get; set; }
    public bool ConfigurationValid { get; set; }
    public bool DatabaseConnected { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class PlatformAuditLogListItemDto
{
    public long PlatformAuditLogId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public int? TargetCompanyId { get; set; }
    public string? CompanyCode { get; set; }
    public string? CompanyName { get; set; }
    public string? EntityDisplayLabel { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorDisplayName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string ActorRole { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PlatformAuditLogListResponseDto
{
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public IReadOnlyList<PlatformAuditLogListItemDto> Items { get; set; } = Array.Empty<PlatformAuditLogListItemDto>();
}

public sealed class PlatformAuditLogsQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int? CompanyId { get; set; }
    public string? Action { get; set; }
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string? Search { get; set; }
}

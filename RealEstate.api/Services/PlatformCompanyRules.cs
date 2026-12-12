using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using RealEstate.api.Contracts;
using RealEstate.domain.entities;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Services;

/// <summary>
/// Validation, database readiness evaluation, and safe query/filter rules
/// for SuperAdmin platform company management.
/// </summary>
internal static partial class PlatformCompanyRules
{
    public const int MinCompanyCodeLength = 2;
    public const int MaxCompanyCodeLength = 50;
    public const int MinCompanyNameLength = 2;
    public const int MaxCompanyNameLength = 200;
    public const int MaxServerNameLength = 200;
    public const int MaxDatabaseNameLength = 200;
    public const int MaxSearchLength = 200;
    public const int DefaultAuditPage = 1;
    public const int DefaultAuditPageSize = 25;
    public const int MaxAuditPageSize = 50;
    public const int RecentDashboardAuditEventsLimit = 10;

    public static class DatabaseRegistrationStatuses
    {
        public const string NotConfigured = "NotConfigured";
        public const string InactiveOnly = "InactiveOnly";
        public const string IncompleteConfig = "IncompleteConfig";
        public const string Ready = "Ready";
        public const string ReadyMultiple = "ReadyMultiple";

        public static readonly string[] All =
        [
            NotConfigured,
            InactiveOnly,
            IncompleteConfig,
            Ready,
            ReadyMultiple
        ];
    }

    public sealed record DatabaseReadinessResult(
        bool IsActive,
        bool HasMetadata,
        bool HasValidCredentialKey,
        bool HasRuntimeCredentials,
        bool IsValidForActivation);

    public sealed record CompanyReadinessSummary(
        int TotalDatabaseCount,
        int ActiveDatabaseCount,
        int ValidActiveDatabaseCount,
        string DatabaseRegistrationStatus,
        bool CanActivate,
        string? ActivationBlockedReason);

    public sealed record PlatformDashboardAggregates(
        int TotalCompanies,
        int ActiveCompanies,
        int InactiveCompanies,
        int CompaniesWithDatabases,
        int CompaniesReadyForActivation,
        int TotalDatabases,
        int TotalUsers,
        int ActiveUsers);

    public sealed record DatabaseStatusChangeEvaluation(
        bool Found,
        bool IsNoOp,
        bool IsAllowed,
        bool IsBlocked,
        string? BlockedReason)
    {
        public static DatabaseStatusChangeEvaluation NotFound() =>
            new(false, false, false, false, null);

        public static DatabaseStatusChangeEvaluation NoOp() =>
            new(true, true, true, false, null);

        public static DatabaseStatusChangeEvaluation Allowed() =>
            new(true, false, true, false, null);

        public static DatabaseStatusChangeEvaluation Blocked(string reason) =>
            new(true, false, false, true, reason);
    }

    public sealed record ValidatedPlatformAuditLogQuery(
        int Page,
        int PageSize,
        int? CompanyId,
        string? Action,
        DateTime? UtcStart,
        DateTime? UtcEndExclusive,
        string? Search);

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{1,49}$", RegexOptions.CultureInvariant)]
    private static partial Regex CompanyCodeRegex();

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
            errors["CompanyCode"] = "CompanyCode is required.";
        }
        else if (normalizedCode.Length < MinCompanyCodeLength || normalizedCode.Length > MaxCompanyCodeLength)
        {
            errors["CompanyCode"] =
                $"CompanyCode must be between {MinCompanyCodeLength} and {MaxCompanyCodeLength} characters.";
        }
        else if (!CompanyCodeRegex().IsMatch(normalizedCode))
        {
            errors["CompanyCode"] =
                "CompanyCode must start with an ASCII letter or digit and may contain only uppercase letters, digits, underscores ('_'), and hyphens ('-').";
        }

        if (trimmedName.Length == 0)
        {
            errors["CompanyName"] = "CompanyName is required.";
        }
        else if (trimmedName.Length < MinCompanyNameLength || trimmedName.Length > MaxCompanyNameLength)
        {
            errors["CompanyName"] =
                $"CompanyName must be between {MinCompanyNameLength} and {MaxCompanyNameLength} characters.";
        }

        return errors;
    }

    public static bool HasRuntimeCredentials(
        IConfiguration configuration,
        string? credentialKey)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (!TenantCredentialKeyValidator.IsValid(credentialKey))
        {
            return false;
        }

        string sectionPath = $"TenantCredentials:{credentialKey}";
        string? userId = configuration[$"{sectionPath}:UserId"];
        string? password = configuration[$"{sectionPath}:Password"];

        return !string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(password);
    }

    public static DatabaseReadinessResult EvaluateDatabaseRegistration(
        string? serverName,
        string? databaseName,
        string? credentialKey,
        bool isActive,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        bool hasMetadata = !string.IsNullOrWhiteSpace(serverName) && !string.IsNullOrWhiteSpace(databaseName);
        bool hasValidKey = TenantCredentialKeyValidator.IsValid(credentialKey);
        bool hasRuntimeCredentials = hasValidKey && HasRuntimeCredentials(configuration, credentialKey);
        bool isValidForActivation = isActive && hasMetadata && hasValidKey && hasRuntimeCredentials;

        return new DatabaseReadinessResult(
            IsActive: isActive,
            HasMetadata: hasMetadata,
            HasValidCredentialKey: hasValidKey,
            HasRuntimeCredentials: hasRuntimeCredentials,
            IsValidForActivation: isValidForActivation);
    }

    public static CompanyReadinessSummary EvaluateCompanyReadiness(
        IReadOnlyList<DatabaseReadinessResult> databases,
        bool companyIsActive)
    {
        ArgumentNullException.ThrowIfNull(databases);

        int totalCount = databases.Count;
        int activeCount = databases.Count(d => d.IsActive);
        int validActiveCount = databases.Count(d => d.IsValidForActivation);

        string status;
        string? blockedReason = null;

        if (totalCount == 0)
        {
            status = DatabaseRegistrationStatuses.NotConfigured;
            blockedReason = "Register and configure at least one active tenant database before activating this company.";
        }
        else if (activeCount == 0)
        {
            status = DatabaseRegistrationStatuses.InactiveOnly;
            blockedReason = "Enable at least one registered tenant database before activating this company.";
        }
        else if (validActiveCount == 0)
        {
            status = DatabaseRegistrationStatuses.IncompleteConfig;
            blockedReason = "At least one active tenant database must have valid server, database, and runtime credential configuration before activation.";
        }
        else
        {
            status = validActiveCount == 1
                ? DatabaseRegistrationStatuses.Ready
                : DatabaseRegistrationStatuses.ReadyMultiple;
        }

        bool canActivate = !companyIsActive && validActiveCount > 0;

        return new CompanyReadinessSummary(
            TotalDatabaseCount: totalCount,
            ActiveDatabaseCount: activeCount,
            ValidActiveDatabaseCount: validActiveCount,
            DatabaseRegistrationStatus: status,
            CanActivate: canActivate,
            ActivationBlockedReason: canActivate || companyIsActive ? null : blockedReason);
    }

    public static bool TryNormalizeStatusFilter(
        string? rawStatus,
        out bool? isActiveFilter,
        out string? errorMessage)
    {
        errorMessage = null;
        isActiveFilter = null;

        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return true;
        }

        switch (rawStatus.Trim().ToLowerInvariant())
        {
            case "all":
                isActiveFilter = null;
                return true;
            case "active":
            case "true":
                isActiveFilter = true;
                return true;
            case "inactive":
            case "false":
                isActiveFilter = false;
                return true;
            default:
                errorMessage = "status filter must be one of: all, active, inactive.";
                return false;
        }
    }

    public static PlatformDashboardAggregates ComputeDashboardAggregates(
        IReadOnlyList<PlatformCompanySummaryDto> allSummaries)
    {
        ArgumentNullException.ThrowIfNull(allSummaries);

        return new PlatformDashboardAggregates(
            TotalCompanies: allSummaries.Count,
            ActiveCompanies: allSummaries.Count(c => c.IsActive),
            InactiveCompanies: allSummaries.Count(c => !c.IsActive),
            CompaniesWithDatabases: allSummaries.Count(c => c.TotalDatabaseCount > 0),
            CompaniesReadyForActivation: allSummaries.Count(c => !c.IsActive && c.CanActivate),
            TotalDatabases: allSummaries.Sum(c => c.TotalDatabaseCount),
            TotalUsers: allSummaries.Sum(c => c.UserCount),
            ActiveUsers: allSummaries.Sum(c => c.ActiveUserCount));
    }

    public static Dictionary<string, string> ValidateDatabaseRegistrationInput(
        string? rawServerName,
        string? rawDatabaseName,
        string? rawCredentialKey,
        IConfiguration configuration,
        out string trimmedServerName,
        out string trimmedDatabaseName,
        out string trimmedCredentialKey)
    {
        ArgumentNullException.ThrowIfNull(configuration);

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

        ValidateSqlIdentifierField(trimmedServerName, "ServerName", MaxServerNameLength, errors);
        ValidateSqlIdentifierField(trimmedDatabaseName, "DatabaseName", MaxDatabaseNameLength, errors);

        if (trimmedCredentialKey.Length == 0)
        {
            errors["CredentialKey"] = "CredentialKey is required.";
        }
        else if (!TenantCredentialKeyValidator.IsValid(trimmedCredentialKey))
        {
            errors["CredentialKey"] =
                $"CredentialKey must match {TenantCredentialKeyValidator.AllowedPattern} (1 to {TenantCredentialKeyValidator.MaxLength} ASCII letters, digits, underscores, or hyphens).";
        }
        else if (!HasRuntimeCredentials(configuration, trimmedCredentialKey))
        {
            errors["CredentialKey"] =
                "Server-side TenantCredentials runtime configuration (UserId and Password) is missing for the specified CredentialKey.";
        }

        return errors;
    }

    public static (string? ConflictField, string? ConflictMessage) EvaluateDatabaseUniquenessConflict(
        string serverName,
        string databaseName,
        string credentialKey,
        IEnumerable<(string? ServerName, string? DatabaseName, string? CredentialKey)> existingRegistrations)
    {
        ArgumentNullException.ThrowIfNull(existingRegistrations);

        foreach (var existing in existingRegistrations)
        {
            if (!string.IsNullOrWhiteSpace(existing.CredentialKey) &&
                string.Equals(existing.CredentialKey.Trim(), credentialKey, StringComparison.OrdinalIgnoreCase))
            {
                return (
                    "CredentialKey",
                    "A tenant database registration using the specified CredentialKey already exists.");
            }
        }

        foreach (var existing in existingRegistrations)
        {
            if (!string.IsNullOrWhiteSpace(existing.ServerName) &&
                !string.IsNullOrWhiteSpace(existing.DatabaseName) &&
                string.Equals(existing.ServerName.Trim(), serverName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.DatabaseName.Trim(), databaseName, StringComparison.OrdinalIgnoreCase))
            {
                return (
                    "DatabaseName",
                    $"A tenant database registration for server '{serverName}' and database '{databaseName}' already exists.");
            }
        }

        return (null, null);
    }

    public static DatabaseStatusChangeEvaluation EvaluateDatabaseStatusChange(
        bool companyIsActive,
        int targetDatabaseId,
        bool requestedIsActive,
        IReadOnlyList<(int Id, DatabaseReadinessResult Readiness)> companyDatabases)
    {
        ArgumentNullException.ThrowIfNull(companyDatabases);

        var targetIndex = -1;
        for (int i = 0; i < companyDatabases.Count; i++)
        {
            if (companyDatabases[i].Id == targetDatabaseId)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            return DatabaseStatusChangeEvaluation.NotFound();
        }

        var target = companyDatabases[targetIndex];
        if (target.Readiness.IsActive == requestedIsActive)
        {
            return DatabaseStatusChangeEvaluation.NoOp();
        }

        if (!requestedIsActive && companyIsActive)
        {
            int remainingValidActiveCount = 0;
            for (int i = 0; i < companyDatabases.Count; i++)
            {
                if (i != targetIndex && companyDatabases[i].Readiness.IsValidForActivation)
                {
                    remainingValidActiveCount++;
                }
            }

            if (remainingValidActiveCount == 0)
            {
                return DatabaseStatusChangeEvaluation.Blocked(
                    "Cannot disable the last active valid tenant database while the company is Active. Deactivate the company first or configure another active valid tenant database.");
            }
        }

        return DatabaseStatusChangeEvaluation.Allowed();
    }

    public static (ValidatedPlatformAuditLogQuery? Query, Dictionary<string, string> Errors) ValidateAuditLogQuery(
        int? page,
        int? pageSize,
        int? companyId,
        string? action,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? search)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        int resolvedPage = page ?? DefaultAuditPage;
        if (resolvedPage < 1)
        {
            errors["page"] = "page must be at least 1.";
        }

        int resolvedPageSize = pageSize ?? DefaultAuditPageSize;
        if (resolvedPageSize < 1 || resolvedPageSize > MaxAuditPageSize)
        {
            errors["pageSize"] = $"pageSize must be between 1 and {MaxAuditPageSize}.";
        }

        if (companyId.HasValue && companyId.Value <= 0)
        {
            errors["companyId"] = "companyId must be a positive integer.";
        }

        string? matchedAction = null;
        if (!string.IsNullOrWhiteSpace(action))
        {
            string trimmedAction = action.Trim();
            matchedAction = PlatformAuditActions.All.FirstOrDefault(a =>
                string.Equals(a, trimmedAction, StringComparison.OrdinalIgnoreCase));

            if (matchedAction is null)
            {
                errors["action"] =
                    $"action must be one of: {string.Join(", ", PlatformAuditActions.All)}.";
            }
        }

        if (dateFrom.HasValue && dateTo.HasValue && dateFrom.Value > dateTo.Value)
        {
            errors["dateRange"] = "dateFrom cannot be later than dateTo.";
        }

        string? trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
        {
            errors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        DateTime? utcStart = dateFrom.HasValue
            ? DateTime.SpecifyKind(dateFrom.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc)
            : null;
        DateTime? utcEndExclusive = dateTo.HasValue
            ? DateTime.SpecifyKind(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc)
            : null;

        return (
            new ValidatedPlatformAuditLogQuery(
                resolvedPage,
                resolvedPageSize,
                companyId,
                matchedAction,
                utcStart,
                utcEndExclusive,
                trimmedSearch),
            errors);
    }

    public static PlatformAuditLogListResponse FilterAndPageAuditLogs(
        IEnumerable<PlatformAuditLogListItemDto> source,
        ValidatedPlatformAuditLogQuery query)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(query);

        IEnumerable<PlatformAuditLogListItemDto> filtered = source;

        if (query.CompanyId.HasValue)
        {
            filtered = filtered.Where(a => a.TargetCompanyId == query.CompanyId.Value);
        }

        if (!string.IsNullOrEmpty(query.Action))
        {
            filtered = filtered.Where(a =>
                string.Equals(a.Action, query.Action, StringComparison.Ordinal));
        }

        if (query.UtcStart.HasValue)
        {
            filtered = filtered.Where(a => a.CreatedAtUtc >= query.UtcStart.Value);
        }

        if (query.UtcEndExclusive.HasValue)
        {
            filtered = filtered.Where(a => a.CreatedAtUtc < query.UtcEndExclusive.Value);
        }

        if (!string.IsNullOrEmpty(query.Search))
        {
            filtered = filtered.Where(a =>
                ContainsIgnoreCase(a.ActorDisplayName, query.Search) ||
                ContainsIgnoreCase(a.ActorEmail, query.Search) ||
                ContainsIgnoreCase(a.EntityDisplayLabel, query.Search) ||
                ContainsIgnoreCase(a.Description, query.Search) ||
                ContainsIgnoreCase(a.EntityId, query.Search) ||
                ContainsIgnoreCase(a.CompanyCode, query.Search) ||
                ContainsIgnoreCase(a.CompanyName, query.Search));
        }

        var ordered = filtered
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.PlatformAuditLogId)
            .ToList();

        int totalCount = ordered.Count;
        int totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)query.PageSize);

        var items = ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        return new PlatformAuditLogListResponse
        {
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = totalCount,
            TotalPages = totalPages,
            Items = items
        };
    }

    private static bool ContainsIgnoreCase(string? value, string needle) =>
        !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static void ValidateSqlIdentifierField(
        string trimmedValue,
        string fieldName,
        int maxLength,
        Dictionary<string, string> errors)
    {
        if (trimmedValue.Length == 0)
        {
            errors[fieldName] = $"{fieldName} is required.";
            return;
        }

        if (trimmedValue.Length > maxLength)
        {
            errors[fieldName] = $"{fieldName} cannot exceed {maxLength} characters.";
            return;
        }

        if (trimmedValue.IndexOfAny(['\r', '\n', '\0', ';']) >= 0)
        {
            errors[fieldName] = $"{fieldName} cannot contain semicolons or control characters.";
        }
    }
}

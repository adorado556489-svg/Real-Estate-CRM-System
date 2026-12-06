using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Validation, authorization, sensitive-field filtering, and before/after snapshot diffing
/// for append-only tenant AuditLogs.
/// </summary>
internal static class AuditLogRules
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const int MaxFieldValueLength = 500;
    public const int MaxSearchLength = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private static readonly string[] SensitiveKeyMarkers =
    [
        "password",
        "token",
        "secret",
        "securitystamp",
        "concurrencystamp",
        "credential",
        "connectionstring",
        "apikey",
        "signingkey",
        "salt",
        "twofactor",
        "authenticator",
    ];

    public sealed record AuditDecision(bool IsAllowed, int StatusCode, string? ErrorMessage = null)
    {
        public static AuditDecision Allow() => new(true, StatusCodes.Status200OK);

        public static AuditDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static AuditDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);
    }

    public sealed record ValidatedAuditLogQuery(
        int Page,
        int PageSize,
        DateTime? UtcStart,
        DateTime? UtcEndExclusive,
        string? ActorUserId,
        string? EntityType,
        string? Action,
        string? Search);

    public static AuditDecision AuthorizeAdminOnly(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return AuditDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return AuditDecision.Forbidden(
                "Forbidden: you do not have permission to access audit logs belonging to another company.");
        }

        if (!currentUser.IsAdmin)
        {
            return AuditDecision.Forbidden(
                "Forbidden: only Administrators can access audit logs.");
        }

        return AuditDecision.Allow();
    }

    public static (ValidatedAuditLogQuery? Query, Dictionary<string, string> Errors) ValidateQuery(
        int? page,
        int? pageSize,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? actorUserId,
        string? entityType,
        string? action,
        string? search)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        int resolvedPage = page ?? DefaultPage;
        if (resolvedPage < 1)
        {
            errors["page"] = "page must be at least 1.";
        }

        int resolvedPageSize = pageSize ?? DefaultPageSize;
        if (resolvedPageSize < 1 || resolvedPageSize > MaxPageSize)
        {
            errors["pageSize"] = $"pageSize must be between 1 and {MaxPageSize}.";
        }

        if (dateFrom.HasValue && dateTo.HasValue && dateFrom.Value > dateTo.Value)
        {
            errors["dateRange"] = "dateFrom cannot be later than dateTo.";
        }

        string? matchedEntityType = null;
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            string trimmedEntity = entityType.Trim();
            matchedEntityType = AuditEntityTypes.All.FirstOrDefault(x =>
                string.Equals(x, trimmedEntity, StringComparison.OrdinalIgnoreCase));
            if (matchedEntityType is null)
            {
                errors["entityType"] = $"entityType must be one of: {string.Join(", ", AuditEntityTypes.All)}.";
            }
        }

        string? matchedAction = null;
        if (!string.IsNullOrWhiteSpace(action))
        {
            string trimmedAction = action.Trim();
            matchedAction = AuditActions.All.FirstOrDefault(x =>
                string.Equals(x, trimmedAction, StringComparison.OrdinalIgnoreCase));
            if (matchedAction is null)
            {
                errors["action"] = "Unsupported audit action filter.";
            }
        }

        string? trimmedActor = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId.Trim();
        if (trimmedActor is not null && trimmedActor.Length > 450)
        {
            errors["actorUserId"] = "actorUserId cannot exceed 450 characters.";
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
            new ValidatedAuditLogQuery(
                resolvedPage,
                resolvedPageSize,
                utcStart,
                utcEndExclusive,
                trimmedActor,
                matchedEntityType,
                matchedAction,
                trimmedSearch),
            errors);
    }

    public static bool IsSensitiveFieldName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        string trimmed = key.Trim();
        return SensitiveKeyMarkers.Any(marker =>
            trimmed.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static string ResolveActorFallbackName(string? fullName, string? email, string userId)
    {
        if (!string.IsNullOrWhiteSpace(fullName))
        {
            return Truncate(fullName.Trim(), 256);
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            return Truncate(email.Trim(), 256);
        }

        string safeId = string.IsNullOrWhiteSpace(userId) ? "unknown" : userId.Trim();
        string suffix = safeId.Length > 8 ? safeId[..8] : safeId;
        return $"Former User ({suffix})";
    }

    public static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return maxLength <= 1
            ? value[..maxLength]
            : string.Concat(value.AsSpan(0, maxLength - 1), "…");
    }

    public static (string? OldValuesJson, string? NewValuesJson) BuildChangedSnapshots(
        IReadOnlyDictionary<string, object?>? before,
        IReadOnlyDictionary<string, object?>? after)
    {
        if (before is null && after is null)
        {
            return (null, null);
        }

        if (before is null)
        {
            var sanitizedAfter = SanitizeNonEmpty(after!);
            return (null, sanitizedAfter.Count == 0 ? null : JsonSerializer.Serialize(sanitizedAfter, JsonOptions));
        }

        if (after is null)
        {
            var sanitizedBefore = SanitizeNonEmpty(before);
            return (sanitizedBefore.Count == 0 ? null : JsonSerializer.Serialize(sanitizedBefore, JsonOptions), null);
        }

        var oldChanged = new Dictionary<string, string?>(StringComparer.Ordinal);
        var newChanged = new Dictionary<string, string?>(StringComparer.Ordinal);

        var allKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (string key in before.Keys)
        {
            if (!IsSensitiveFieldName(key))
            {
                allKeys.Add(key.Trim());
            }
        }

        foreach (string key in after.Keys)
        {
            if (!IsSensitiveFieldName(key))
            {
                allKeys.Add(key.Trim());
            }
        }

        foreach (string key in allKeys)
        {
            before.TryGetValue(key, out object? rawBefore);
            after.TryGetValue(key, out object? rawAfter);

            string? normBefore = NormalizeValue(rawBefore);
            string? normAfter = NormalizeValue(rawAfter);

            if (string.Equals(normBefore, normAfter, StringComparison.Ordinal))
            {
                continue;
            }

            oldChanged[key] = normBefore;
            newChanged[key] = normAfter;
        }

        return (
            oldChanged.Count == 0 ? null : JsonSerializer.Serialize(oldChanged, JsonOptions),
            newChanged.Count == 0 ? null : JsonSerializer.Serialize(newChanged, JsonOptions));
    }

    private static Dictionary<string, string?> SanitizeNonEmpty(IReadOnlyDictionary<string, object?> source)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (rawKey, rawValue) in source)
        {
            if (IsSensitiveFieldName(rawKey))
            {
                continue;
            }

            string? normalized = NormalizeValue(rawValue);
            if (normalized is null)
            {
                continue;
            }

            result[rawKey.Trim()] = normalized;
        }

        return result;
    }

    private static string? NormalizeValue(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        string formatted = raw switch
        {
            string s => s.Trim(),
            decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
            double db => db.ToString("0.##", CultureInfo.InvariantCulture),
            float fl => fl.ToString("0.##", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            DateOnly dOnly => dOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime dt => (dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc))
                .ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture),
            IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
            _ => raw.ToString()?.Trim() ?? string.Empty
        };

        if (string.IsNullOrWhiteSpace(formatted))
        {
            return null;
        }

        return Truncate(formatted, MaxFieldValueLength);
    }
}

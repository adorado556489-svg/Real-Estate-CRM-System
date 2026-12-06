using Microsoft.AspNetCore.Http;
using RealEstate.infrastructure.identity;

namespace RealEstate.api.Services;

/// <summary>
/// Centralized authorization, date-range/enum filter validation, arithmetic rounding,
/// and time-bucket helpers for the Reports &amp; Business Intelligence module.
/// </summary>
internal static class ReportRules
{
    public const int DefaultTrendMonths = 6;
    public const int MaxTrendMonths = 24;
    public const int DefaultRetentionPeriodDays = 90;
    public const int MaxFilterLength = 100;
    private static readonly TimeZoneInfo ReportingTimeZone = ResolveReportingTimeZone();

    private static TimeZoneInfo ResolveReportingTimeZone()
    {
        foreach (string id in new[] { "Asia/Manila", "Singapore Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "Philippine Standard Time",
            TimeSpan.FromHours(8),
            "Philippine Standard Time",
            "Philippine Standard Time");
    }

    public static DateOnly GetReportingToday(DateTime utcNow)
    {
        DateTime normalizedUtc = utcNow.Kind == DateTimeKind.Utc
            ? utcNow
            : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, ReportingTimeZone);
        return DateOnly.FromDateTime(localTime);
    }

    public static DateTime ConvertReportingDateStartToUtc(DateOnly reportingDate)
    {
        if (reportingDate == DateOnly.MinValue)
        {
            return DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        }

        var localMidnight = reportingDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, ReportingTimeZone);
    }
    public const string CustomerRetentionMetricLabel = "Customer Retention Rate";
    public const string CustomerRetentionFormulaDescription =
        "Retained existing customers / customers acquired before the period × 100. Qualifying completed business: Won sales opportunities, Completed payments, or Accepted property submissions during the period. Excludes newly acquired customers, pending/rejected/cancelled/lost/voided/refunded transactions, interactions, and follow-ups.";

    public sealed record ReportDecision(
        bool IsAllowed,
        int StatusCode,
        string? ErrorMessage = null)
    {
        public static ReportDecision Allow() => new(true, StatusCodes.Status200OK);

        public static ReportDecision Unauthorized(string message = "Authentication is required.") =>
            new(false, StatusCodes.Status401Unauthorized, message);

        public static ReportDecision BadRequest(string message) =>
            new(false, StatusCodes.Status400BadRequest, message);

        public static ReportDecision Forbidden(string message) =>
            new(false, StatusCodes.Status403Forbidden, message);
    }

    public sealed record MonthBucket(
        int Year,
        int Month,
        DateOnly MonthStart,
        bool IsMonthToDate)
    {
        public string MonthKey => $"{Year:D4}-{Month:D2}";
        public string Label => MonthStart.ToString("MMM yyyy");
    }

    public sealed record RetentionPeriodWindow(
        DateOnly PeriodStart,
        DateOnly PeriodEnd,
        DateTime PeriodStartUtc,
        DateTime PeriodEndUtcExclusive,
        bool IsDefaultPeriod);

    public sealed record CustomerRetentionSummary(
        string MetricLabel,
        string FormulaDescription,
        DateOnly PeriodStart,
        DateOnly PeriodEnd,
        bool IsDefaultPeriod,
        int CustomersAtPeriodStart,
        int NewCustomersInPeriod,
        int RetainedCustomersCount,
        decimal RetentionRatePercent,
        bool HasSufficientBaseline,
        int CustomersWithCompletedBusinessCount,
        int RepeatCustomersCount,
        decimal RepeatCustomerRatePercent);

    public static ReportDecision AuthorizeCompanyMember(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId)
    {
        if (currentUser is null ||
            !currentUser.IsAuthenticated ||
            string.IsNullOrWhiteSpace(currentUser.UserId) ||
            !currentUser.CompanyId.HasValue ||
            (!currentUser.IsAdmin && !currentUser.IsAgent))
        {
            return ReportDecision.Unauthorized();
        }

        if (routeCompanyId <= 0 || currentUser.CompanyId.Value != routeCompanyId)
        {
            return ReportDecision.Forbidden(
                "Forbidden: you do not have permission to access reports belonging to another company.");
        }

        return ReportDecision.Allow();
    }

    public static ReportDecision EvaluateAgentFilter(
        IAuthenticatedUserAccessor? currentUser,
        int routeCompanyId,
        string? requestedAssignedAgentUserId)
    {
        var memberDecision = AuthorizeCompanyMember(currentUser, routeCompanyId);
        if (!memberDecision.IsAllowed)
        {
            return memberDecision;
        }

        var trimmedRequested = TrimOrNull(requestedAssignedAgentUserId);
        if (currentUser!.IsAgent &&
            trimmedRequested is not null &&
            !string.Equals(trimmedRequested, currentUser.UserId, StringComparison.Ordinal))
        {
            return ReportDecision.Forbidden(
                "Forbidden: Agents can only view reports scoped to their own assigned records.");
        }

        return ReportDecision.Allow();
    }

    public static ReportDecision EvaluateAgentPropertyStatusFilter(
        IAuthenticatedUserAccessor? currentUser,
        string? matchedListingStatus)
    {
        if (currentUser is not null &&
            currentUser.IsAgent &&
            matchedListingStatus is not null &&
            !string.Equals(matchedListingStatus, domain.entities.PropertyListingStatuses.Approved, StringComparison.Ordinal) &&
            !string.Equals(matchedListingStatus, domain.entities.PropertyListingStatuses.Published, StringComparison.Ordinal))
        {
            return ReportDecision.Forbidden(
                "Forbidden: Agents can only filter property inventory reports by Approved or Published listing status.");
        }

        return ReportDecision.Allow();
    }

    public static (DateTime? UtcStartInclusive, DateTime? UtcEndExclusive) ValidateDateRange(
        DateOnly? dateFrom,
        DateOnly? dateTo,
        IDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (dateFrom.HasValue && dateTo.HasValue && dateFrom.Value > dateTo.Value)
        {
            errors["dateTo"] = "dateTo must be greater than or equal to dateFrom.";
            return (null, null);
        }

        DateTime? utcStart = dateFrom.HasValue
            ? dateFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
            : null;

        DateTime? utcEndExclusive = null;
        if (dateTo.HasValue)
        {
            utcEndExclusive = dateTo.Value == DateOnly.MaxValue
                ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
                : dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }

        return (utcStart, utcEndExclusive);
    }

    public static void ValidateRetentionDateRange(
        DateOnly? retentionDateFrom,
        DateOnly? retentionDateTo,
        DateOnly reportingToday,
        IDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (retentionDateFrom.HasValue && retentionDateFrom.Value > reportingToday)
        {
            errors["retentionDateFrom"] = "Retention start date cannot be in the future.";
        }

        if (retentionDateTo.HasValue && retentionDateTo.Value > reportingToday)
        {
            errors["retentionDateTo"] = "Retention end date cannot be in the future.";
        }

        if (retentionDateFrom.HasValue &&
            retentionDateTo.HasValue &&
            retentionDateFrom.Value > retentionDateTo.Value &&
            !errors.ContainsKey("retentionDateTo"))
        {
            errors["retentionDateTo"] = "Retention end date must be on or after the start date.";
        }
    }

    public static string? ValidateOptionalEnumFilter(
        string? rawValue,
        IReadOnlyList<string> allowedValues,
        string fieldName,
        IDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(allowedValues);
        ArgumentNullException.ThrowIfNull(errors);

        var trimmed = TrimOrNull(rawValue);
        if (trimmed is null)
        {
            return null;
        }

        var match = allowedValues.FirstOrDefault(v =>
            string.Equals(v, trimmed, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            errors[fieldName] = $"{fieldName} must be one of: {string.Join(", ", allowedValues)}.";
            return null;
        }

        return match;
    }

    public static decimal CalculateRatePercent(int numerator, int denominator)
    {
        if (denominator <= 0 || numerator <= 0)
        {
            return 0m;
        }

        return decimal.Round((decimal)numerator * 100m / denominator, 2, MidpointRounding.AwayFromZero);
    }

    public static decimal CalculateRatioPercent(decimal numerator, decimal denominator)
    {
        if (denominator <= 0m || numerator <= 0m)
        {
            return 0m;
        }

        return decimal.Round(numerator * 100m / denominator, 2, MidpointRounding.AwayFromZero);
    }

    public static decimal CalculateAverage(decimal total, int count)
    {
        if (count <= 0)
        {
            return 0m;
        }

        return decimal.Round(total / count, 2, MidpointRounding.AwayFromZero);
    }

    public static RetentionPeriodWindow ResolveRetentionPeriod(
        DateOnly? dateFrom,
        DateOnly? dateTo,
        DateOnly reportingToday)
    {
        DateOnly periodStart;
        DateOnly periodEnd;
        bool isDefaultPeriod;

        if (dateFrom.HasValue && dateTo.HasValue)
        {
            periodStart = dateFrom.Value;
            periodEnd = dateTo.Value;
            isDefaultPeriod = false;
        }
        else if (dateFrom.HasValue)
        {
            periodStart = dateFrom.Value;
            periodEnd = reportingToday >= periodStart ? reportingToday : periodStart;
            isDefaultPeriod = false;
        }
        else
        {
            periodEnd = dateTo ?? reportingToday;
            periodStart = periodEnd.DayNumber >= DefaultRetentionPeriodDays - 1
                ? periodEnd.AddDays(-(DefaultRetentionPeriodDays - 1))
                : DateOnly.MinValue;
            isDefaultPeriod = true;
        }

        if (periodEnd < periodStart)
        {
            throw new ArgumentException("dateTo must be greater than or equal to dateFrom.", nameof(dateTo));
        }

        var periodStartUtc = ConvertReportingDateStartToUtc(periodStart);
        var periodEndUtcExclusive = periodEnd == DateOnly.MaxValue
            ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
            : ConvertReportingDateStartToUtc(periodEnd.AddDays(1));

        return new RetentionPeriodWindow(
            periodStart,
            periodEnd,
            periodStartUtc,
            periodEndUtcExclusive,
            isDefaultPeriod);
    }

    public static CustomerRetentionSummary ComputeCustomerRetention(
        RetentionPeriodWindow period,
        int customersAtPeriodStart,
        int newCustomersInPeriod,
        int retainedCustomersCount,
        int customersWithCompletedBusinessCount,
        int repeatCustomersCount)
    {
        ArgumentNullException.ThrowIfNull(period);

        var safeStart = Math.Max(0, customersAtPeriodStart);
        var safeNew = Math.Max(0, newCustomersInPeriod);
        var safeRetained = Math.Clamp(retainedCustomersCount, 0, safeStart);
        var safeCompleted = Math.Max(0, customersWithCompletedBusinessCount);
        var safeRepeat = Math.Clamp(repeatCustomersCount, 0, safeCompleted);

        return new CustomerRetentionSummary(
            MetricLabel: CustomerRetentionMetricLabel,
            FormulaDescription: CustomerRetentionFormulaDescription,
            PeriodStart: period.PeriodStart,
            PeriodEnd: period.PeriodEnd,
            IsDefaultPeriod: period.IsDefaultPeriod,
            CustomersAtPeriodStart: safeStart,
            NewCustomersInPeriod: safeNew,
            RetainedCustomersCount: safeRetained,
            RetentionRatePercent: CalculateRatePercent(safeRetained, safeStart),
            HasSufficientBaseline: safeStart > 0,
            CustomersWithCompletedBusinessCount: safeCompleted,
            RepeatCustomersCount: safeRepeat,
            RepeatCustomerRatePercent: CalculateRatePercent(safeRepeat, safeCompleted));
    }

    public static IReadOnlyList<MonthBucket> BuildMonthlyTrendBuckets(
        DateOnly? dateFrom,
        DateOnly? dateTo,
        DateOnly utcToday,
        int defaultMonthCount = DefaultTrendMonths,
        int maxMonthCount = MaxTrendMonths)
    {
        if (defaultMonthCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultMonthCount));
        }

        if (maxMonthCount < defaultMonthCount)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMonthCount));
        }

        var anchorEnd = dateTo ?? utcToday;
        var endMonth = new DateOnly(anchorEnd.Year, anchorEnd.Month, 1);

        DateOnly startMonth;
        if (dateFrom.HasValue)
        {
            var requestedStart = new DateOnly(dateFrom.Value.Year, dateFrom.Value.Month, 1);
            if (requestedStart > endMonth)
            {
                requestedStart = endMonth;
            }

            var minAllowedStart = endMonth.AddMonths(-(maxMonthCount - 1));
            startMonth = requestedStart < minAllowedStart ? minAllowedStart : requestedStart;
        }
        else
        {
            startMonth = endMonth.AddMonths(-(defaultMonthCount - 1));
        }

        var buckets = new List<MonthBucket>();
        for (var cursor = startMonth; cursor <= endMonth; cursor = cursor.AddMonths(1))
        {
            var isMtd = cursor.Year == utcToday.Year && cursor.Month == utcToday.Month;
            buckets.Add(new MonthBucket(cursor.Year, cursor.Month, cursor, isMtd));
        }

        return buckets;
    }

    public static IReadOnlyList<T> OrderCategoryItems<T>(
        IEnumerable<T> items,
        Func<T, string> keySelector,
        IReadOnlyList<string> canonicalOrder)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(canonicalOrder);

        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < canonicalOrder.Count; i++)
        {
            rank[canonicalOrder[i]] = i;
        }

        return items
            .OrderBy(item =>
            {
                var key = keySelector(item) ?? string.Empty;
                return rank.TryGetValue(key, out var idx) ? idx : int.MaxValue;
            })
            .ThenBy(item => keySelector(item) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IResult ToHttpResult(ReportDecision decision)
    {
        if (decision.IsAllowed)
        {
            throw new InvalidOperationException("Cannot convert an allowed ReportDecision into an error HTTP result.");
        }

        return decision.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => Results.Unauthorized(),
            StatusCodes.Status400BadRequest => Results.BadRequest(new { message = decision.ErrorMessage }),
            StatusCodes.Status403Forbidden => Results.Json(
                new { message = decision.ErrorMessage },
                statusCode: StatusCodes.Status403Forbidden),
            _ => Results.StatusCode(decision.StatusCode)
        };
    }

    public static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

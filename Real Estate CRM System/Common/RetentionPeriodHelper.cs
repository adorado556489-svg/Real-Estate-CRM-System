using System.Globalization;

namespace RealEstate.desktop.Common;

internal enum RetentionPeriodPreset
{
    Last30Days,
    Last90Days,
    Last6Months,
    Last1Year,
    Custom,
}

internal readonly record struct RetentionPeriodRange(
    DateOnly? DateFrom,
    DateOnly? DateTo,
    bool IsDefault90Days);

internal readonly record struct RetentionValidationResult(
    bool IsValid,
    string? ErrorMessage);

/// <summary>
/// Pure C# retention reporting-period presets, custom date validation,
/// headline formatting, and plain-language calculation explanations.
/// Shared between desktop views and unit tests.
/// </summary>
internal static class RetentionPeriodHelper
{
    public const string SourceCaption = "Data Source: Sales, Payments & Property Submissions";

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

    public static DateOnly GetReportingToday(DateTime? utcNow = null)
    {
        DateTime raw = utcNow ?? DateTime.UtcNow;
        DateTime normalizedUtc = raw.Kind == DateTimeKind.Utc
            ? raw
            : DateTime.SpecifyKind(raw, DateTimeKind.Utc);
        DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, ReportingTimeZone);
        return DateOnly.FromDateTime(localTime);
    }

    public static RetentionPeriodPreset ParsePresetKey(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "30d" => RetentionPeriodPreset.Last30Days,
        "90d" => RetentionPeriodPreset.Last90Days,
        "6m" => RetentionPeriodPreset.Last6Months,
        "1y" => RetentionPeriodPreset.Last1Year,
        "custom" => RetentionPeriodPreset.Custom,
        _ => RetentionPeriodPreset.Last90Days,
    };

    public static RetentionPeriodRange ResolvePresetRange(RetentionPeriodPreset preset, DateOnly today) => preset switch
    {
        RetentionPeriodPreset.Last30Days => new(today.AddDays(-29), today, false),
        RetentionPeriodPreset.Last90Days => new(today.AddDays(-89), today, true),
        RetentionPeriodPreset.Last6Months => new(today.AddMonths(-6), today, false),
        RetentionPeriodPreset.Last1Year => new(today.AddYears(-1), today, false),
        _ => new(today.AddDays(-89), today, true),
    };

    public static RetentionValidationResult ValidateCustomRange(DateOnly startDate, DateOnly endDate, DateOnly today)
    {
        if (startDate > today || endDate > today)
        {
            return new(false, "Future dates are not allowed. Choose dates on or before today.");
        }

        if (startDate > endDate)
        {
            return new(false, "Start date cannot be later than end date.");
        }

        return new(true, null);
    }

    public static string FormatReportingPeriod(string? periodStart, string? periodEnd)
    {
        if (DateOnly.TryParseExact(periodStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(periodEnd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            return $"{start:MMM d, yyyy} \u2013 {end:MMM d, yyyy}";
        }

        return "Last 90 Days";
    }

    public static string FormatRateHeadline(bool hasSufficientBaseline, decimal retentionRatePercent) =>
        hasSufficientBaseline ? $"{retentionRatePercent:0.##}%" : "N/A";

    public static string FormatRetainedSubtitle(bool hasSufficientBaseline, int retainedCount, int baselineCount) =>
        hasSufficientBaseline
            ? $"{retainedCount:N0} of {baselineCount:N0} existing customers returned."
            : "No eligible existing customers before this reporting period.";

    public static IReadOnlyList<string> GetCalculationExplanationPoints() =>
    [
        "Retained customers: Existing customers acquired before the selected period who completed qualifying business during the period.",
        "Qualifying completed business: Won sales opportunities, completed payments on won deals, or accepted seller property submissions.",
        "New customers: Customers acquired during the selected period are shown under New Customers and excluded from the retention percentage.",
        "Excluded activity: Pending, rejected, cancelled, lost, voided, or refunded transactions, plus calls, interactions, and follow-up tasks.",
        "Repeat Customer Rate vs. Retention Rate: Retention tracks pre-period customers returning within this window; Repeat Customer Rate tracks customers with 2 or more completed deals or submissions up to period end.",
    ];
}

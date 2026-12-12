using System.Globalization;

namespace RealEstate.desktop.Models;

internal enum DashboardDatePreset
{
    AllTime = 0,
    Today = 1,
    Last7Days = 2,
    Last30Days = 3,
    ThisMonth = 4,
    LastMonth = 5,
    ThisYear = 6,
    Custom = 7,
}

internal sealed record DashboardDateResolution(
    DateOnly? DateFrom,
    DateOnly? DateTo,
    string? ValidationError)
{
    public bool IsValid => string.IsNullOrEmpty(ValidationError);
}

/// <summary>
/// Pure C# helper for Dashboard date presets, custom date validation, property type merging,
/// and active filter indicator formatting.
/// </summary>
internal static class DashboardFilterState
{
    public static DashboardDateResolution ResolveDateRange(
        DashboardDatePreset preset,
        DateOnly utcToday,
        DateOnly? customFrom = null,
        DateOnly? customTo = null)
    {
        switch (preset)
        {
            case DashboardDatePreset.AllTime:
                return new DashboardDateResolution(null, null, null);

            case DashboardDatePreset.Today:
                return new DashboardDateResolution(utcToday, utcToday, null);

            case DashboardDatePreset.Last7Days:
                return new DashboardDateResolution(utcToday.AddDays(-6), utcToday, null);

            case DashboardDatePreset.Last30Days:
                return new DashboardDateResolution(utcToday.AddDays(-29), utcToday, null);

            case DashboardDatePreset.ThisMonth:
                return new DashboardDateResolution(new DateOnly(utcToday.Year, utcToday.Month, 1), utcToday, null);

            case DashboardDatePreset.LastMonth:
            {
                var prevMonthEnd = new DateOnly(utcToday.Year, utcToday.Month, 1).AddDays(-1);
                var prevMonthStart = new DateOnly(prevMonthEnd.Year, prevMonthEnd.Month, 1);
                return new DashboardDateResolution(prevMonthStart, prevMonthEnd, null);
            }

            case DashboardDatePreset.ThisYear:
                return new DashboardDateResolution(new DateOnly(utcToday.Year, 1, 1), utcToday, null);

            case DashboardDatePreset.Custom:
                if (!customFrom.HasValue || !customTo.HasValue)
                {
                    return new DashboardDateResolution(null, null, "Select both start and end dates for a custom range.");
                }

                if (customFrom.Value > customTo.Value)
                {
                    return new DashboardDateResolution(null, null, "Start date cannot be later than end date.");
                }

                return new DashboardDateResolution(customFrom.Value, customTo.Value, null);

            default:
                return new DashboardDateResolution(null, null, null);
        }
    }

    public static string GetPresetDisplayName(DashboardDatePreset preset) => preset switch
    {
        DashboardDatePreset.Today => "Today",
        DashboardDatePreset.Last7Days => "Last 7 Days",
        DashboardDatePreset.Last30Days => "Last 30 Days",
        DashboardDatePreset.ThisMonth => "This Month",
        DashboardDatePreset.LastMonth => "Last Month",
        DashboardDatePreset.ThisYear => "This Year",
        DashboardDatePreset.Custom => "Custom Date Range",
        _ => "All Time",
    };

    public static IReadOnlyList<string> MergePropertyTypes(
        IEnumerable<string>? suggestedTypes,
        IEnumerable<string>? discoveredTypes)
    {
        var merged = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        if (suggestedTypes is not null)
        {
            foreach (var t in suggestedTypes)
            {
                if (!string.IsNullOrWhiteSpace(t))
                {
                    merged.Add(t.Trim());
                }
            }
        }

        if (discoveredTypes is not null)
        {
            foreach (var t in discoveredTypes)
            {
                if (!string.IsNullOrWhiteSpace(t))
                {
                    merged.Add(t.Trim());
                }
            }
        }

        return merged.ToList();
    }

    public static bool HasNonDefaultFilters(
        DashboardDatePreset preset,
        bool isAdmin,
        string? assignedAgentUserId,
        string? propertyType)
    {
        if (preset != DashboardDatePreset.AllTime)
        {
            return true;
        }

        if (isAdmin && !string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(propertyType);
    }

    public static string BuildActiveFilterSummary(
        DashboardDatePreset preset,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        bool isAdmin,
        string? agentDisplayLabel,
        string? propertyType)
    {
        string dateText = preset == DashboardDatePreset.AllTime || !dateFrom.HasValue || !dateTo.HasValue
            ? "Date: All Time"
            : dateFrom.Value == dateTo.Value
                ? $"Date: {GetPresetDisplayName(preset)} ({dateFrom.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)})"
                : $"Date: {GetPresetDisplayName(preset)} ({dateFrom.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {dateTo.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)})";

        string agentText = isAdmin
            ? (string.IsNullOrWhiteSpace(agentDisplayLabel) ? "Agent: All Agents" : $"Agent: {agentDisplayLabel.Trim()}")
            : "Scope: Assigned Records Only";

        string typeText = string.IsNullOrWhiteSpace(propertyType)
            ? "Property Type: All Types"
            : $"Property Type: {propertyType.Trim()} (Properties, Opportunities & Viewings)";

        return $"{dateText}  •  {agentText}  •  {typeText}";
    }
}

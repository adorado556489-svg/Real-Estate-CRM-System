using System.Globalization;
using System.Text;

namespace RealEstate.desktop.Services;

/// <summary>
/// Canonical identifiers for every distinct Business Intelligence graph across the Desktop Reports workspace.
/// </summary>
internal enum ReportGraphId
{
    MonthlyWonRevenueTrend,
    SalesPipelineByStage,
    PropertyInventoryByListingStatus,
    PropertyInventoryByType,
    LeadsByFunnelStatus,
    ConversionByLeadSource,
    WonRevenueByAgent,
    ConvertedCustomersByAgent,
    FollowUpActivitiesByStatus,
    ViewingAppointmentsByStatus,
}

internal enum ReportChartKind
{
    MonthlyWonBar,
    HorizontalBar,
    Doughnut,
}

internal enum ReportChartAccent
{
    Default,
    Accent,
    Positive,
    Warning,
    Danger,
    Muted,
    Neutral,
}

internal sealed record GraphCategoryPoint(string Key, int Count, decimal? TotalValue = null);

internal sealed record GraphLeadSourcePoint(
    string Source,
    int LeadsCount,
    int ConvertedCount,
    decimal ConversionRatePercent);

internal sealed record GraphMonthlyWonPoint(
    string MonthStart,
    string Label,
    int WonCount,
    decimal WonValue,
    bool IsMonthToDate);

internal sealed record GraphAgentPerformancePoint(
    string AgentUserId,
    string AgentFullName,
    string AgentEmail,
    bool IsActive,
    int ActiveLeadsCount,
    int ConvertedCustomersCount,
    decimal LeadConversionRatePercent,
    int OpenOpportunitiesCount,
    int WonOpportunitiesCount,
    int LostOpportunitiesCount,
    decimal WinRatePercent,
    decimal TotalWonValue,
    decimal TotalCompletedPaymentsCollected,
    int CompletedFollowUpsCount,
    int OverdueFollowUpsCount,
    int CompletedViewingsCount);

internal sealed record ReportFilterContext(
    bool IsAdmin,
    string ScopeLabel,
    string DateRangeLabel,
    string? AgentFilterLabel,
    IReadOnlyList<string> SectionFilters,
    DateTime? GeneratedAtUtc,
    string? CompanyLabel = null);

internal sealed record GraphTableColumn(string Key, string Header, bool RightAlign);

internal sealed record GraphBarEntry(
    string Label,
    decimal Value,
    string ValueText,
    ReportChartAccent Accent,
    string? SecondaryText = null,
    string? TooltipText = null,
    string? GroupLabel = null,
    int? Rank = null);

internal sealed record GraphMonthlyPoint(
    DateTime MonthStart,
    decimal Amount,
    bool IsMonthToDate,
    int? DealCount = null);

internal sealed record ReportGraphAnalysisResult(
    ReportGraphId GraphId,
    string Title,
    string Subtitle,
    string ShortDescription,
    string BusinessQuestion,
    string ValueRepresentation,
    string CalculationSummary,
    string ScopeSummary,
    string ActiveFiltersSummary,
    string GeneratedAtSummary,
    ReportChartKind ChartKind,
    bool IsDataAvailable,
    bool HasData,
    int? SelectedIndex,
    IReadOnlyList<GraphBarEntry> HorizontalBars,
    IReadOnlyList<GraphMonthlyPoint> MonthlyBars,
    IReadOnlyList<string> Insights,
    IReadOnlyList<GraphTableColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    IReadOnlyList<string>? TotalsRow,
    string EmptyMessage,
    string DefaultCsvFileName,
    string? CompanyLabel = null,
    string DateRangeSummary = "All Time",
    DateTime? GeneratedAtUtc = null,
    string DataSourceSummary = "",
    string HowCountedSummary = "",
    string CompactFiltersSummary = "",
    string CompactTimestampSummary = "");

/// <summary>
/// Pure C# Business Intelligence analytics, insight generation, and CSV builder shared
/// by the desktop graph detail dialog, report view, and unit test suite.
/// </summary>
internal static class ReportGraphAnalytics
{
    private const string PesoSign = "\u20B1";
    private static readonly CultureInfo PhCulture = CreatePhCulture();

    public static readonly IReadOnlyList<string> SalesPipelineStageOrder =
    [
        "Prospecting",
        "Qualified",
        "Viewing",
        "Negotiation",
        "OnHold",
        "Won",
        "Lost",
        "Cancelled",
    ];

    public static readonly IReadOnlyList<string> PropertyListingStatusAdminOrder =
    [
        "Draft",
        "PendingReview",
        "Approved",
        "Rejected",
        "Published",
        "Unpublished",
    ];

    public static readonly IReadOnlyList<string> PropertyListingStatusAgentOrder =
    [
        "Approved",
        "Published",
    ];

    public static readonly IReadOnlyList<string> LeadStatusOrder =
    [
        "New",
        "Contacted",
        "Qualified",
        "Closed",
        "Lost",
    ];

    public static readonly IReadOnlyList<string> ViewingAppointmentStatusOrder =
    [
        "Scheduled",
        "Confirmed",
        "Completed",
        "Cancelled",
        "NoShow",
    ];

    private static CultureInfo CreatePhCulture()
    {
        var c = (CultureInfo)CultureInfo.GetCultureInfo("en-PH").Clone();
        c.NumberFormat.CurrencySymbol = PesoSign;
        c.NumberFormat.CurrencyDecimalDigits = 0;
        return c;
    }

    public static string FormatEnumLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Unknown";
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, "PendingReview", StringComparison.OrdinalIgnoreCase)) return "Pending Review";
        if (string.Equals(trimmed, "OnHold", StringComparison.OrdinalIgnoreCase)) return "On Hold";
        if (string.Equals(trimmed, "NoShow", StringComparison.OrdinalIgnoreCase)) return "No-Show";
        if (string.Equals(trimmed, "SiteVisit", StringComparison.OrdinalIgnoreCase)) return "Site Visit";

        var sb = new StringBuilder(trimmed.Length + 4);
        for (int i = 0; i < trimmed.Length; i++)
        {
            char ch = trimmed[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(trimmed[i - 1]) && trimmed[i - 1] != ' ')
            {
                sb.Append(' ');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    public static ReportChartAccent ResolveAccent(string? key)
    {
        string normalized = (key ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "published" or "won" or "qualified" or "converted" or "completed" or "paid" or "accepted"
                => ReportChartAccent.Positive,
            "approved" or "contacted" or "viewing" or "confirmed"
                => ReportChartAccent.Accent,
            "prospecting" or "new"
                => ReportChartAccent.Default,
            "pendingreview" or "pending review" or "negotiation" or "scheduled" or "pending"
                => ReportChartAccent.Warning,
            "rejected" or "lost" or "noshow" or "no-show" or "no show" or "overdue"
                => ReportChartAccent.Danger,
            "draft" or "onhold" or "on hold" or "closed" or "cancelled" or "archived"
                => ReportChartAccent.Muted,
            "unpublished"
                => ReportChartAccent.Neutral,
            _ => ReportChartAccent.Default,
        };
    }

    public static ReportGraphAnalysisResult BuildMonthlyWonRevenueTrend(
        IReadOnlyList<GraphMonthlyWonPoint>? months,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null,
        decimal? completedPaymentsCollected = null)
    {
        const string title = "Monthly Won Revenue Trend";
        const string subtitle = "Closed Won sales value over active trend window.";
        const string description = "Tracks monthly Closed Won opportunity value across the selected BI reporting horizon.";
        const string question = "How is closed revenue trending month over month, and which months drove the highest deal value?";
        const string valuesDesc = "Currency bars represent total Closed Won accepted-offer value (₱) per calendar month.";
        const string calculation = "Aggregates active Won sales opportunities by closing month using each deal's accepted offer valuation.";
        const string dataSource = "Source: Sales & Offers \u2192 Won Opportunities";
        const string howCounted = "Includes active Won sales opportunities grouped by closing month (or creation date when closing date is not set), using each deal's closed amount (or estimated value fallback).";

        if (!isDataAvailable)
        {
            return BuildUnavailable(
                ReportGraphId.MonthlyWonRevenueTrend,
                title,
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.MonthlyWonBar,
                context,
                "Monthly Won revenue data is unavailable because the report response did not return this series.",
                "monthly-won-revenue-trend.csv",
                dataSource,
                howCounted);
        }

        var items = months ?? Array.Empty<GraphMonthlyWonPoint>();
        var points = items
            .Select(m => new GraphMonthlyPoint(ParseMonthStart(m.MonthStart), m.WonValue, m.IsMonthToDate, m.WonCount))
            .ToList();

        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        decimal totalValue = items.Sum(m => m.WonValue);
        int totalDeals = items.Sum(m => m.WonCount);
        bool hasNonZero = items.Count > 0 && (totalValue > 0m || totalDeals > 0);

        var columns = new GraphTableColumn[]
        {
            new("Month", "Month", false),
            new("WonDeals", "Won Deals", true),
            new("WonValue", "Won Revenue (₱)", true),
            new("SharePct", "Share of Revenue", true),
            new("Status", "Period Status", false),
        };

        var rows = new List<IReadOnlyList<string>>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var m = items[i];
            decimal share = totalValue > 0m
                ? decimal.Round(m.WonValue * 100m / totalValue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            rows.Add(new[]
            {
                m.IsMonthToDate ? $"{m.Label} (MTD)" : m.Label,
                FormatInt(m.WonCount),
                FormatCurrencyExact(m.WonValue),
                totalValue > 0m ? $"{share:0.0}%" : "0.0%",
                m.IsMonthToDate ? "Month-to-date" : "Closed month",
            });
        }

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                FormatInt(totalDeals),
                FormatCurrencyExact(totalValue),
                totalValue > 0m ? "100.0%" : "0.0%",
                $"{items.Count} month(s)",
            }
            : null;

        var insights = new List<string>();
        if (items.Count == 0 || !hasNonZero)
        {
            insights.Add("No Closed Won sales were recorded within the active date range and scope.");
            if (items.Count > 0)
            {
                insights.Add($"All {items.Count} displayed month(s) currently show ₱0.00 in Closed Won revenue.");
            }
        }
        else
        {
            var peak = items.MaxBy(m => m.WonValue)!;
            decimal peakShare = totalValue > 0m
                ? decimal.Round(peak.WonValue * 100m / totalValue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            decimal avgMonthly = items.Count > 0 ? totalValue / items.Count : 0m;

            insights.Add(
                $"Total Closed Won revenue across {items.Count} month(s) is {FormatCurrencyExact(totalValue)} from {FormatInt(totalDeals)} won deal(s), averaging {FormatCurrencyExact(avgMonthly)} per month.");
            insights.Add(
                $"Peak revenue month: {peak.Label} with {FormatCurrencyExact(peak.WonValue)} ({peakShare:0.0}% of period total across {FormatInt(peak.WonCount)} deal(s)).");

            if (items.Count >= 2)
            {
                var prev = items[^2];
                var curr = items[^1];
                string currLabel = curr.IsMonthToDate ? $"{curr.Label} (MTD)" : curr.Label;
                if (prev.WonValue > 0m)
                {
                    decimal pct = decimal.Round((curr.WonValue - prev.WonValue) * 100m / prev.WonValue, 1, MidpointRounding.AwayFromZero);
                    string direction = pct > 0m ? "up" : (pct < 0m ? "down" : "unchanged");
                    insights.Add(
                        $"Recent trend: {currLabel} ({FormatCurrencyExact(curr.WonValue)}) is {direction} {Math.Abs(pct):0.0}% compared to {prev.Label} ({FormatCurrencyExact(prev.WonValue)}).");
                }
                else if (curr.WonValue > 0m)
                {
                    insights.Add(
                        $"Recent trend: {currLabel} recorded {FormatCurrencyExact(curr.WonValue)} after {prev.Label} recorded ₱0.00 (percentage growth is omitted because the prior-month baseline is zero).");
                }
                else
                {
                    insights.Add(
                        $"Recent trend: both {prev.Label} and {currLabel} recorded ₱0.00 in Closed Won revenue.");
                }
            }

            if (completedPaymentsCollected is decimal collected && totalValue > 0m)
            {
                decimal collectionRate = decimal.Round(collected * 100m / totalValue, 1, MidpointRounding.AwayFromZero);
                insights.Add(
                    $"Completed payments collected in scope stand at {FormatCurrencyExact(collected)} ({collectionRate:0.0}% of Closed Won revenue).");
            }
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            decimal share = totalValue > 0m
                ? decimal.Round(sel.WonValue * 100m / totalValue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            insights.Insert(0,
                $"Selected bar — {(sel.IsMonthToDate ? $"{sel.Label} (MTD)" : sel.Label)}: {FormatCurrencyExact(sel.WonValue)} across {FormatInt(sel.WonCount)} deal(s) ({share:0.0}% of total).");
        }

        return new ReportGraphAnalysisResult(
            ReportGraphId.MonthlyWonRevenueTrend,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.MonthlyWonBar,
            true,
            hasNonZero,
            clampedIndex,
            Array.Empty<GraphBarEntry>(),
            points,
            insights,
            columns,
            rows,
            totalsRow,
            "No Closed Won revenue recorded for the active filters.",
            "monthly-won-revenue-trend.csv",
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    public static ReportGraphAnalysisResult BuildSalesPipelineByStage(
        IReadOnlyList<GraphCategoryPoint>? stages,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null,
        bool includeAllCanonicalCategories = false)
    {
        const string title = "Sales Pipeline by Stage";
        const string subtitle = "Opportunity counts and valuation across active pipeline stages.";
        const string description = "Shows how sales opportunities are distributed from initial prospecting through closed outcomes.";
        const string question = "Where are active opportunities concentrated in the sales funnel, and how much deal value sits in each stage?";
        const string valuesDesc = "Bar length represents opportunity count; labels display deal count alongside total deal valuation (₱).";
        const string calculation = "Groups active sales opportunities by current pipeline stage within your role scope and active date filters.";
        const string dataSource = "Source: Sales & Offers \u2192 Opportunities";
        const string howCounted = "Counts active sales opportunities grouped by current pipeline stage. Won opportunities use closed amount (or estimated value fallback); all other stages use estimated deal value.";

        if (!isDataAvailable)
        {
            return BuildUnavailable(
                ReportGraphId.SalesPipelineByStage,
                title,
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.HorizontalBar,
                context,
                "Sales pipeline stage data is unavailable because the report response did not return this breakdown.",
                "sales-pipeline-by-stage.csv",
                dataSource,
                howCounted);
        }

        var items = NormalizeCanonicalCategories(
            stages,
            SalesPipelineStageOrder,
            includeAllCanonicalCategories,
            defaultZeroValue: 0m);
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        int totalCount = items.Sum(s => s.Count);
        decimal totalVal = items.Sum(s => s.TotalValue ?? 0m);
        bool hasData = items.Count > 0 && (totalCount > 0 || totalVal > 0m);

        var bars = items.Select(s =>
        {
            decimal val = s.TotalValue ?? 0m;
            decimal cShare = totalCount > 0 ? decimal.Round(s.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            decimal vShare = totalVal > 0m ? decimal.Round(val * 100m / totalVal, 1, MidpointRounding.AwayFromZero) : 0m;
            string label = FormatEnumLabel(s.Key);
            string dealWord = s.Count == 1 ? "deal" : "deals";
            return new GraphBarEntry(
                label,
                s.Count,
                $"{FormatInt(s.Count)} {dealWord}",
                ResolveAccent(s.Key),
                SecondaryText: FormatCompactCurrency(val),
                TooltipText: $"{label}: {FormatInt(s.Count)} {dealWord} ({cShare:0.0}%)  •  {FormatCurrencyExact(val)} ({vShare:0.0}% value)");
        }).ToList();

        var columns = new GraphTableColumn[]
        {
            new("Stage", "Pipeline Stage", false),
            new("Count", "Number of Opportunities", true),
            new("Value", "Total Deal Value (₱)", true),
            new("CountShare", "Share of Deals", true),
            new("ValueShare", "Share of Value", true),
        };

        var rows = items.Select(s =>
        {
            decimal val = s.TotalValue ?? 0m;
            decimal cShare = totalCount > 0 ? decimal.Round(s.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            decimal vShare = totalVal > 0m ? decimal.Round(val * 100m / totalVal, 1, MidpointRounding.AwayFromZero) : 0m;
            return (IReadOnlyList<string>)new[]
            {
                FormatEnumLabel(s.Key),
                FormatInt(s.Count),
                FormatCurrencyExact(val),
                totalCount > 0 ? $"{cShare:0.0}%" : "0.0%",
                totalVal > 0m ? $"{vShare:0.0}%" : "0.0%",
            };
        }).ToList();

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                FormatInt(totalCount),
                FormatCurrencyExact(totalVal),
                totalCount > 0 ? "100.0%" : "0.0%",
                totalVal > 0m ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (!hasData)
        {
            insights.Add("No sales opportunities match the active date range and scope filters.");
        }
        else
        {
            var topCount = items.MaxBy(s => s.Count)!;
            var topVal = items.MaxBy(s => s.TotalValue ?? 0m)!;
            decimal countShare = totalCount > 0 ? decimal.Round(topCount.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            insights.Add(
                $"Pipeline contains {FormatInt(totalCount)} opportunity(ies) totaling {FormatCurrencyExact(totalVal)} across {items.Count} stage(s).");
            insights.Add(
                $"Largest stage by deal volume: {FormatEnumLabel(topCount.Key)} with {FormatInt(topCount.Count)} deal(s) ({countShare:0.0}% of total).");
            insights.Add(
                $"Highest valuation stage: {FormatEnumLabel(topVal.Key)} at {FormatCurrencyExact(topVal.TotalValue ?? 0m)}.");
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            decimal cShare = totalCount > 0 ? decimal.Round(sel.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            insights.Insert(0,
                $"Selected stage — {FormatEnumLabel(sel.Key)}: {FormatInt(sel.Count)} deal(s) ({cShare:0.0}%) valued at {FormatCurrencyExact(sel.TotalValue ?? 0m)}.");
        }

        return new ReportGraphAnalysisResult(
            ReportGraphId.SalesPipelineByStage,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.HorizontalBar,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            "No sales opportunities match the current filters.",
            "sales-pipeline-by-stage.csv",
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    public static ReportGraphAnalysisResult BuildPropertyInventoryByListingStatus(
        IReadOnlyList<GraphCategoryPoint>? statuses,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null,
        bool includeAllCanonicalCategories = false)
    {
        var canonicalOrder = context.IsAdmin
            ? PropertyListingStatusAdminOrder
            : PropertyListingStatusAgentOrder;

        string howCounted = context.IsAdmin
            ? "Counts active (non-archived) properties grouped by current listing status and sums each property's listing asking price."
            : "Counts active Approved and Published properties visible to agents and sums each property's listing asking price.";

        return BuildCategoryWithValueGraph(
            ReportGraphId.PropertyInventoryByListingStatus,
            "Property Inventory by Listing Status",
            "Property counts and valuation across workflow statuses.",
            "Breaks down active property inventory by moderation and publishing status.",
            "How much property inventory is published vs. pending review, draft, rejected, or unpublished?",
            "Bar length reflects property listing count; labels also summarize total asking value (₱).",
            "Counts active non-deleted properties grouped by current listing status under active filters.",
            "Source: Properties \u2192 Listing Workflow",
            howCounted,
            "Property Listing Status",
            "Number of Properties",
            "Total Property Value (₱)",
            statuses,
            context,
            isDataAvailable,
            selectedIndex,
            "No properties match the selected filters.",
            "property-inventory-by-listing-status.csv",
            countShareHeader: "Share of Properties",
            valueShareHeader: "Share of Value",
            formatKeyAsEnum: true,
            canonicalOrder: canonicalOrder,
            includeAllCanonicalCategories: includeAllCanonicalCategories,
            itemSingular: "listing",
            itemPlural: "listings");
    }

    public static ReportGraphAnalysisResult BuildPropertyInventoryByType(
        IReadOnlyList<GraphCategoryPoint>? types,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null)
    {
        string howCounted = context.IsAdmin
            ? "Counts active (non-archived) properties grouped by property type and sums listing asking prices."
            : "Counts active Approved and Published properties visible to agents grouped by property type and sums listing asking prices.";

        return BuildCategoryWithValueGraph(
            ReportGraphId.PropertyInventoryByType,
            "Property Inventory by Type",
            "Portfolio mix by residential, commercial, or land property type.",
            "Shows property inventory concentration and valuation across property categories.",
            "Which property types make up the majority of available listings and inventory value?",
            "Bar length reflects listing count per property type; table includes exact asking valuation.",
            "Groups active non-deleted properties by property type and sums listing asking prices.",
            "Source: Properties \u2192 Property Categories",
            howCounted,
            "Property Type",
            "Number of Properties",
            "Total Property Value (₱)",
            types,
            context,
            isDataAvailable,
            selectedIndex,
            "No property types match the selected filters.",
            "property-inventory-by-type.csv",
            countShareHeader: "Share of Properties",
            valueShareHeader: "Share of Value",
            formatKeyAsEnum: false,
            itemSingular: "listing",
            itemPlural: "listings");
    }

    public static ReportGraphAnalysisResult BuildLeadsByFunnelStatus(
        IReadOnlyList<GraphCategoryPoint>? statuses,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null,
        bool includeAllCanonicalCategories = false)
    {
        return BuildCategoryCountOnlyGraph(
            ReportGraphId.LeadsByFunnelStatus,
            "Leads by Funnel Status",
            "Active lead pipeline stages and separate final outcomes (Closed / Lost).",
            "Displays active lead distribution across qualification stages separately from Closed and Lost final outcomes.",
            "How many leads sit in active qualification vs. Closed or Lost outcomes?",
            "Bars show active leads currently in each status, grouping Closed and Lost apart from the active funnel.",
            "Groups active leads by status within the active role scope and date filters.",
            "Source: Leads \u2192 Buyer and Seller Leads",
            "Counts active (non-archived) buyer and seller leads grouped by current lead status, showing active funnel stages alongside Closed and Lost outcomes.",
            "Lead Status",
            "Number of Leads",
            statuses,
            context,
            isDataAvailable,
            selectedIndex,
            "No leads match the selected filters.",
            "leads-by-funnel-status.csv",
            shareHeader: "Share of Leads",
            canonicalOrder: LeadStatusOrder,
            includeAllCanonicalCategories: includeAllCanonicalCategories,
            groupSelector: static key => IsTerminalLeadStatus(key) ? "Final Outcomes" : "Active Funnel");
    }

    public static ReportGraphAnalysisResult BuildConversionByLeadSource(
        IReadOnlyList<GraphLeadSourcePoint>? sources,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null)
    {
        const string title = "Conversion by Lead Source";
        const string subtitle = "Lead volume, converted count, and conversion rate per acquisition source.";
        const string description = "Evaluates lead acquisition channels by total volume generated and customer conversion rate.";
        const string question = "Which acquisition sources deliver the highest lead volume and strongest conversion to customers?";
        const string valuesDesc = "Bars represent lead count per source; labels show converted/total and conversion percentage.";
        const string calculation = "Groups leads by acquisition source and calculates conversion rate as Converted Leads / Total Leads.";
        const string dataSource = "Source: Leads \u2192 Lead Acquisition Sources";
        const string howCounted = "Counts active leads grouped by recorded acquisition source alongside leads that have a converted customer record (Converted / Total Leads).";

        if (!isDataAvailable)
        {
            return BuildUnavailable(
                ReportGraphId.ConversionByLeadSource,
                title,
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.HorizontalBar,
                context,
                "Lead source conversion data is unavailable because the report response did not return this breakdown.",
                "conversion-by-lead-source.csv",
                dataSource,
                howCounted);
        }

        var items = sources ?? Array.Empty<GraphLeadSourcePoint>();
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        int totalLeads = items.Sum(s => s.LeadsCount);
        int totalConverted = items.Sum(s => s.ConvertedCount);
        decimal overallRate = totalLeads > 0
            ? decimal.Round(totalConverted * 100m / totalLeads, 2, MidpointRounding.AwayFromZero)
            : 0m;
        bool hasData = items.Count > 0 && totalLeads > 0;

        var bars = items.Select(s =>
            new GraphBarEntry(
                FormatSourceLabel(s.Source),
                s.LeadsCount,
                $"{s.ConvertedCount}/{s.LeadsCount} ({s.ConversionRatePercent:0.#}%)",
                ReportChartAccent.Positive))
            .ToList();

        var columns = new GraphTableColumn[]
        {
            new("Source", "Lead Source", false),
            new("Leads", "Total Leads", true),
            new("Converted", "Converted Customers", true),
            new("Rate", "Conversion Rate", true),
            new("Share", "Share of Leads", true),
        };

        var rows = items.Select(s =>
        {
            decimal share = totalLeads > 0 ? decimal.Round(s.LeadsCount * 100m / totalLeads, 1, MidpointRounding.AwayFromZero) : 0m;
            return (IReadOnlyList<string>)new[]
            {
                FormatSourceLabel(s.Source),
                FormatInt(s.LeadsCount),
                FormatInt(s.ConvertedCount),
                $"{s.ConversionRatePercent:0.##}%",
                totalLeads > 0 ? $"{share:0.0}%" : "0.0%",
            };
        }).ToList();

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                FormatInt(totalLeads),
                FormatInt(totalConverted),
                $"{overallRate:0.##}%",
                totalLeads > 0 ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (!hasData)
        {
            insights.Add("No lead source attribution records were found for the active date range and scope.");
        }
        else
        {
            var topVolume = items.MaxBy(s => s.LeadsCount)!;
            var bestRate = items.Where(s => s.LeadsCount > 0).MaxBy(s => s.ConversionRatePercent)!;
            insights.Add(
                $"Overall attribution: {FormatInt(totalConverted)} converted out of {FormatInt(totalLeads)} lead(s) ({overallRate:0.##}% conversion rate) across {items.Count} source(s).");
            insights.Add(
                $"Highest lead volume source: {FormatSourceLabel(topVolume.Source)} with {FormatInt(topVolume.LeadsCount)} lead(s) ({topVolume.ConvertedCount} converted).");
            insights.Add(
                $"Highest conversion rate source: {FormatSourceLabel(bestRate.Source)} at {bestRate.ConversionRatePercent:0.##}% ({bestRate.ConvertedCount}/{bestRate.LeadsCount}).");
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            insights.Insert(0,
                $"Selected source — {FormatSourceLabel(sel.Source)}: {FormatInt(sel.LeadsCount)} lead(s), {FormatInt(sel.ConvertedCount)} converted ({sel.ConversionRatePercent:0.##}% conversion rate).");
        }

        return new ReportGraphAnalysisResult(
            ReportGraphId.ConversionByLeadSource,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.HorizontalBar,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            "No lead sources recorded for the selected filters.",
            "conversion-by-lead-source.csv",
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    public static ReportGraphAnalysisResult BuildWonRevenueByAgent(
        IReadOnlyList<GraphAgentPerformancePoint>? agents,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null)
    {
        string subtitle = context.IsAdmin
            ? "Closed Won revenue and won deals across active agents."
            : "Your Closed Won revenue and won deals for the active period.";
        const string description = "Measures Closed Won sales revenue and deal execution per visible agent scorecard row.";
        string question = context.IsAdmin
            ? "Which agents generated the strongest Closed Won revenue and completed payment collections?"
            : "How much Closed Won revenue and how many won deals have you closed in this period?";
        const string valuesDesc = "Bar length represents Closed Won revenue (₱); labels also display won opportunity count.";
        const string calculation = "Aggregates Won sales opportunities, accepted-offer valuations, win rates, and completed payments per agent.";
        const string dataSource = "Source: Sales & Offers \u2192 Won Opportunities by Agent";
        const string howCounted = "Totals active Won sales opportunities per agent using closed amount (or estimated value fallback), alongside Completed payments collected under active deals.";

        if (!isDataAvailable)
        {
            return BuildUnavailable(
                ReportGraphId.WonRevenueByAgent,
                "Won Revenue by Agent",
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.HorizontalBar,
                context,
                "Agent Won revenue data is unavailable because the report response did not return agent rows.",
                "won-revenue-by-agent.csv",
                dataSource,
                howCounted);
        }

        var items = (agents ?? Array.Empty<GraphAgentPerformancePoint>())
            .OrderByDescending(a => a.TotalWonValue)
            .ThenByDescending(a => a.WonOpportunitiesCount)
            .ThenBy(a => a.AgentFullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        decimal totalRevenue = items.Sum(a => a.TotalWonValue);
        int totalWonDeals = items.Sum(a => a.WonOpportunitiesCount);
        int totalLostDeals = items.Sum(a => a.LostOpportunitiesCount);
        decimal totalPayments = items.Sum(a => a.TotalCompletedPaymentsCollected);
        bool hasData = items.Count > 0 && (totalRevenue > 0m || totalWonDeals > 0);
        bool showRank = context.IsAdmin && items.Count > 1;

        var bars = items.Select((a, idx) =>
        {
            ReportChartAccent accent = a.TotalWonValue <= 0m
                ? ReportChartAccent.Neutral
                : (idx == 0 && showRank ? ReportChartAccent.Accent : ReportChartAccent.Default);
            decimal share = totalRevenue > 0m
                ? decimal.Round(a.TotalWonValue * 100m / totalRevenue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            return new GraphBarEntry(
                a.AgentFullName,
                a.TotalWonValue,
                FormatCompactCurrency(a.TotalWonValue),
                accent,
                SecondaryText: $"{FormatInt(a.WonOpportunitiesCount)} won",
                TooltipText: $"{a.AgentFullName}: {FormatCurrencyExact(a.TotalWonValue)} won ({share:0.0}% share)  •  {FormatInt(a.WonOpportunitiesCount)} won deal(s), {a.WinRatePercent:0.##}% win rate",
                Rank: showRank ? idx + 1 : null);
        }).ToList();

        var columns = new GraphTableColumn[]
        {
            new("Agent", "Agent Name", false),
            new("AgentEmail", "Agent Email", false),
            new("AccountStatus", "Account Status", false),
            new("WonDeals", "Won Deals", true),
            new("LostDeals", "Lost Deals", true),
            new("OpenDeals", "Open Deals", true),
            new("WinRate", "Win Rate", true),
            new("WonRevenue", "Won Revenue (₱)", true),
            new("Payments", "Payments Collected (₱)", true),
            new("SharePct", "Revenue Share", true),
        };

        var rows = items.Select(a =>
        {
            decimal share = totalRevenue > 0m
                ? decimal.Round(a.TotalWonValue * 100m / totalRevenue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            return (IReadOnlyList<string>)new[]
            {
                a.AgentFullName,
                CsvExportWriter.FormatTextOrMissing(a.AgentEmail),
                CsvExportWriter.FormatAccountStatus(a.IsActive),
                FormatInt(a.WonOpportunitiesCount),
                FormatInt(a.LostOpportunitiesCount),
                FormatInt(a.OpenOpportunitiesCount),
                $"{a.WinRatePercent:0.##}%",
                FormatCurrencyExact(a.TotalWonValue),
                FormatCurrencyExact(a.TotalCompletedPaymentsCollected),
                totalRevenue > 0m ? $"{share:0.0}%" : "0.0%",
            };
        }).ToList();

        int totalDecidedDeals = totalWonDeals + totalLostDeals;
        decimal overallWinRate = totalDecidedDeals > 0
            ? decimal.Round(totalWonDeals * 100m / totalDecidedDeals, 2, MidpointRounding.AwayFromZero)
            : 0m;

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                string.Empty,
                string.Empty,
                FormatInt(totalWonDeals),
                FormatInt(totalLostDeals),
                FormatInt(items.Sum(a => a.OpenOpportunitiesCount)),
                totalDecidedDeals > 0 ? $"{overallWinRate:0.##}%" : "0%",
                FormatCurrencyExact(totalRevenue),
                FormatCurrencyExact(totalPayments),
                totalRevenue > 0m ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (items.Count == 0 || !hasData)
        {
            insights.Add(context.IsAdmin
                ? "No Closed Won revenue is recorded for the visible agent selection and date range."
                : "You have no Closed Won revenue recorded for the selected date range.");
        }
        else if (!context.IsAdmin)
        {
            var self = items[0];
            insights.Add(
                $"Personal scope: {self.AgentFullName} closed {FormatInt(self.WonOpportunitiesCount)} won deal(s) totaling {FormatCurrencyExact(self.TotalWonValue)} ({self.WinRatePercent:0.##}% win rate).");
            insights.Add(
                $"Completed payments collected on your closed deals: {FormatCurrencyExact(self.TotalCompletedPaymentsCollected)}. Open opportunities in progress: {FormatInt(self.OpenOpportunitiesCount)}.");
            insights.Add("Agent-role view displays only your own metrics; company-wide rankings are hidden.");
        }
        else if (items.Count == 1 && !string.IsNullOrWhiteSpace(context.AgentFilterLabel) &&
                 !string.Equals(context.AgentFilterLabel, "All Agents", StringComparison.OrdinalIgnoreCase))
        {
            var single = items[0];
            insights.Add(
                $"Filtered agent ({single.AgentFullName}): {FormatCurrencyExact(single.TotalWonValue)} across {FormatInt(single.WonOpportunitiesCount)} won deal(s) ({single.WinRatePercent:0.##}% win rate).");
            insights.Add(
                $"Completed payments collected: {FormatCurrencyExact(single.TotalCompletedPaymentsCollected)}. Open deals: {FormatInt(single.OpenOpportunitiesCount)}.");
        }
        else
        {
            var top = items.MaxBy(a => a.TotalWonValue)!;
            decimal topShare = totalRevenue > 0m
                ? decimal.Round(top.TotalWonValue * 100m / totalRevenue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            insights.Add(
                $"Displayed agents closed {FormatInt(totalWonDeals)} won deal(s) worth {FormatCurrencyExact(totalRevenue)} with {FormatCurrencyExact(totalPayments)} collected.");
            insights.Add(
                $"Top revenue contributor: {top.AgentFullName} at {FormatCurrencyExact(top.TotalWonValue)} ({topShare:0.0}% of total won revenue across {FormatInt(top.WonOpportunitiesCount)} deal(s)).");
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            insights.Insert(0,
                $"Selected agent — {sel.AgentFullName}: {FormatCurrencyExact(sel.TotalWonValue)} won revenue across {FormatInt(sel.WonOpportunitiesCount)} won deal(s) ({sel.WinRatePercent:0.##}% win rate).");
        }

        return new ReportGraphAnalysisResult(
            ReportGraphId.WonRevenueByAgent,
            "Won Revenue by Agent",
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.HorizontalBar,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            "No agent performance records found.",
            "won-revenue-by-agent.csv",
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    public static ReportGraphAnalysisResult BuildConvertedCustomersByAgent(
        IReadOnlyList<GraphAgentPerformancePoint>? agents,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null)
    {
        string subtitle = context.IsAdmin
            ? "Customer conversions and conversion rate by agent."
            : "Your converted customers and lead conversion rate.";
        const string description = "Tracks converted customers relative to assigned active leads per visible agent scorecard.";
        string question = context.IsAdmin
            ? "Which agents convert the most leads into customers and maintain high conversion efficiency?"
            : "How effectively are your assigned leads converting into customers?";
        const string valuesDesc = "Bar length shows converted customers count; labels also display lead conversion rate percentage.";
        const string calculation = "Compares leads assigned to each agent against leads converted to customers within the active scope.";
        const string dataSource = "Source: Leads & Customers \u2192 Conversions by Agent";
        const string howCounted = "Counts converted customer records and active leads linked to each assigned agent to compute conversion rate (Converted Customers / Active Leads).";

        if (!isDataAvailable)
        {
            return BuildUnavailable(
                ReportGraphId.ConvertedCustomersByAgent,
                "Converted Customers by Agent",
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.HorizontalBar,
                context,
                "Agent conversion data is unavailable because the report response did not return agent rows.",
                "converted-customers-by-agent.csv",
                dataSource,
                howCounted);
        }

        var items = agents ?? Array.Empty<GraphAgentPerformancePoint>();
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        int totalLeads = items.Sum(a => a.ActiveLeadsCount);
        int totalConverted = items.Sum(a => a.ConvertedCustomersCount);
        bool hasData = items.Count > 0 && (totalConverted > 0 || totalLeads > 0);

        var bars = items.Select(a =>
            new GraphBarEntry(
                a.AgentFullName,
                a.ConvertedCustomersCount,
                $"{a.ConvertedCustomersCount} ({a.LeadConversionRatePercent:0.#}%)",
                ReportChartAccent.Positive))
            .ToList();

        var columns = new GraphTableColumn[]
        {
            new("Agent", "Agent Name", false),
            new("AgentEmail", "Agent Email", false),
            new("AccountStatus", "Account Status", false),
            new("Leads", "Active Leads", true),
            new("Converted", "Converted Customers", true),
            new("ConvRate", "Conversion Rate", true),
            new("SharePct", "Share of Conversions", true),
        };

        var rows = items.Select(a =>
        {
            decimal share = totalConverted > 0
                ? decimal.Round(a.ConvertedCustomersCount * 100m / totalConverted, 1, MidpointRounding.AwayFromZero)
                : 0m;
            return (IReadOnlyList<string>)new[]
            {
                a.AgentFullName,
                CsvExportWriter.FormatTextOrMissing(a.AgentEmail),
                CsvExportWriter.FormatAccountStatus(a.IsActive),
                FormatInt(a.ActiveLeadsCount),
                FormatInt(a.ConvertedCustomersCount),
                $"{a.LeadConversionRatePercent:0.##}%",
                totalConverted > 0 ? $"{share:0.0}%" : "0.0%",
            };
        }).ToList();

        decimal overallConvRate = totalLeads > 0
            ? decimal.Round(totalConverted * 100m / totalLeads, 2, MidpointRounding.AwayFromZero)
            : 0m;
        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                string.Empty,
                string.Empty,
                FormatInt(totalLeads),
                FormatInt(totalConverted),
                $"{overallConvRate:0.##}%",
                totalConverted > 0 ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (!hasData)
        {
            insights.Add(context.IsAdmin
                ? "No lead or customer conversions are recorded for the selected agents and filters."
                : "You have no lead or customer conversion records in the selected date range.");
        }
        else if (!context.IsAdmin)
        {
            var self = items[0];
            insights.Add(
                $"Personal scope: {self.AgentFullName} converted {FormatInt(self.ConvertedCustomersCount)} customer(s) from {FormatInt(self.ActiveLeadsCount)} active lead(s) ({self.LeadConversionRatePercent:0.##}% rate).");
            insights.Add("Agent-role view displays only your own conversion performance; peer comparisons are hidden.");
        }
        else
        {
            var topConv = items.MaxBy(a => a.ConvertedCustomersCount)!;
            var bestRate = items.Where(a => a.ActiveLeadsCount > 0).MaxBy(a => a.LeadConversionRatePercent);
            insights.Add(
                $"Visible agents account for {FormatInt(totalConverted)} converted customer(s) across {FormatInt(totalLeads)} active lead(s) ({overallConvRate:0.##}% overall conversion rate).");
            insights.Add(
                $"Highest conversion volume: {topConv.AgentFullName} with {FormatInt(topConv.ConvertedCustomersCount)} converted customer(s) ({topConv.LeadConversionRatePercent:0.##}%).");
            if (bestRate is not null && bestRate.AgentFullName != topConv.AgentFullName)
            {
                insights.Add(
                    $"Highest conversion rate: {bestRate.AgentFullName} at {bestRate.LeadConversionRatePercent:0.##}% ({bestRate.ConvertedCustomersCount}/{bestRate.ActiveLeadsCount}).");
            }
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            insights.Insert(0,
                $"Selected agent — {sel.AgentFullName}: {FormatInt(sel.ConvertedCustomersCount)} converted out of {FormatInt(sel.ActiveLeadsCount)} lead(s) ({sel.LeadConversionRatePercent:0.##}% rate).");
        }

        return new ReportGraphAnalysisResult(
            ReportGraphId.ConvertedCustomersByAgent,
            "Converted Customers by Agent",
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.HorizontalBar,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            "No agent conversions found.",
            "converted-customers-by-agent.csv",
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    public static ReportGraphAnalysisResult BuildFollowUpActivitiesByStatus(
        IReadOnlyList<GraphCategoryPoint>? statuses,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null)
    {
        return BuildCategoryCountOnlyGraph(
            ReportGraphId.FollowUpActivitiesByStatus,
            "Follow-Up Activities by Status",
            "Follow-up task completion and pending distribution.",
            "Tracks customer follow-up tasks by execution status (Pending, Completed, Cancelled).",
            "What proportion of scheduled follow-ups are completed versus still pending or cancelled?",
            "Bar length reflects follow-up activity count for each status.",
            "Counts active follow-up tasks grouped by status within active scope and date filters.",
            "Source: Follow-Ups \u2192 Follow-Up Activities",
            "Counts follow-up activities linked to active leads grouped by current task status (Pending, Completed, Cancelled).",
            "Follow-Up Status",
            "Number of Follow-Ups",
            statuses,
            context,
            isDataAvailable,
            selectedIndex,
            "No follow-up activities match the selected filters.",
            "follow-up-activities-by-status.csv",
            shareHeader: "Share of Follow-Ups");
    }

    public static ReportGraphAnalysisResult BuildViewingAppointmentsByStatus(
        IReadOnlyList<GraphCategoryPoint>? statuses,
        ReportFilterContext context,
        bool isDataAvailable = true,
        int? selectedIndex = null,
        bool includeAllCanonicalCategories = false)
    {
        return BuildCategoryCountOnlyGraph(
            ReportGraphId.ViewingAppointmentsByStatus,
            "Viewing Appointments by Status",
            "Viewing schedule outcomes and pending appointments.",
            "Shows property viewing appointments broken down by Scheduled, Confirmed, Completed, Cancelled, and No-Show outcomes.",
            "Are scheduled property viewings converting into completed showings, or are cancellations/no-shows rising?",
            "Doughnut chart shows appointment counts and percentage shares by status, with total appointments centered.",
            "Counts active viewing appointments grouped by current status within the active scope and date filters.",
            "Source: Appointments \u2192 Viewing Appointments",
            "Counts property viewing appointments linked to active leads grouped by appointment status (Scheduled, Confirmed, Completed, Cancelled, No-Show).",
            "Appointment Status",
            "Number of Appointments",
            statuses,
            context,
            isDataAvailable,
            selectedIndex,
            "No viewing appointments match the selected filters.",
            "viewing-appointments-by-status.csv",
            shareHeader: "Share of Appointments",
            canonicalOrder: ViewingAppointmentStatusOrder,
            includeAllCanonicalCategories: includeAllCanonicalCategories,
            chartKind: ReportChartKind.Doughnut);
    }

    public static string EscapeCsv(string? value) =>
        CsvExportWriter.EscapeCell(value);

    public static string BuildCsv(ReportGraphAnalysisResult analysis, DateTime? exportedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        var csv = new CsvDocumentBuilder();
        csv.AppendKeyValue("Graph", analysis.Title);
        csv.AppendKeyValue("Description", analysis.ShortDescription);
        if (!string.IsNullOrWhiteSpace(analysis.CompanyLabel))
        {
            csv.AppendKeyValue("Company", analysis.CompanyLabel.Trim());
        }

        csv.AppendKeyValue("Scope", analysis.ScopeSummary);
        csv.AppendKeyValue("Date Range", CsvExportWriter.FormatTextOrMissing(analysis.DateRangeSummary));
        csv.AppendKeyValue("Active Filters", analysis.ActiveFiltersSummary);
        csv.AppendKeyValue("Report Snapshot (UTC)", CsvExportWriter.FormatUtcTimestamp(analysis.GeneratedAtUtc));
        csv.AppendKeyValue("Exported At (UTC)", CsvExportWriter.FormatUtcTimestamp(exportedAtUtc ?? DateTime.UtcNow));
        csv.AppendBlankLine();

        csv.AppendRow(analysis.Columns.Select(c => c.Header));

        foreach (var row in analysis.Rows)
        {
            csv.AppendRow(row);
        }

        if (analysis.TotalsRow is not null)
        {
            csv.AppendRow(analysis.TotalsRow);
        }

        return csv.ToString();
    }

    private static ReportGraphAnalysisResult BuildCategoryWithValueGraph(
        ReportGraphId graphId,
        string title,
        string subtitle,
        string description,
        string question,
        string valuesDesc,
        string calculation,
        string dataSource,
        string howCounted,
        string categoryHeader,
        string countHeader,
        string valueHeader,
        IReadOnlyList<GraphCategoryPoint>? categories,
        ReportFilterContext context,
        bool isDataAvailable,
        int? selectedIndex,
        string emptyMessage,
        string csvFileName,
        string countShareHeader = "Share of Count",
        string valueShareHeader = "Share of Value",
        bool formatKeyAsEnum = true,
        IReadOnlyList<string>? canonicalOrder = null,
        bool includeAllCanonicalCategories = false,
        string itemSingular = "item",
        string itemPlural = "items")
    {
        if (!isDataAvailable)
        {
            return BuildUnavailable(
                graphId,
                title,
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                ReportChartKind.HorizontalBar,
                context,
                $"{title} data is unavailable because the report response did not return this breakdown.",
                csvFileName,
                dataSource,
                howCounted);
        }

        var items = canonicalOrder is null
            ? (categories ?? Array.Empty<GraphCategoryPoint>())
            : NormalizeCanonicalCategories(categories, canonicalOrder, includeAllCanonicalCategories, defaultZeroValue: 0m);
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        int totalCount = items.Sum(c => c.Count);
        decimal totalVal = items.Sum(c => c.TotalValue ?? 0m);
        bool hasData = items.Count > 0 && (totalCount > 0 || totalVal > 0m);

        var bars = items.Select(c =>
        {
            string label = FormatCategoryLabel(c.Key, formatKeyAsEnum);
            string unit = c.Count == 1 ? itemSingular : itemPlural;
            decimal cShare = totalCount > 0 ? decimal.Round(c.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            string valueText = $"{FormatInt(c.Count)} {unit}";
            string? secondaryText = c.TotalValue.HasValue ? FormatCompactCurrency(c.TotalValue.Value) : null;
            string tooltip = c.TotalValue.HasValue
                ? $"{label}: {FormatInt(c.Count)} {unit} ({cShare:0.0}%)  •  {FormatCurrencyExact(c.TotalValue.Value)}"
                : $"{label}: {FormatInt(c.Count)} {unit} ({cShare:0.0}%)";

            return new GraphBarEntry(
                label,
                c.Count,
                valueText,
                ResolveAccent(c.Key),
                SecondaryText: secondaryText,
                TooltipText: tooltip);
        }).ToList();

        var columns = new GraphTableColumn[]
        {
            new("Category", categoryHeader, false),
            new("Count", countHeader, true),
            new("Value", valueHeader, true),
            new("SharePct", countShareHeader, true),
            new("ValueSharePct", valueShareHeader, true),
        };

        var rows = items.Select(c =>
        {
            decimal val = c.TotalValue ?? 0m;
            decimal cShare = totalCount > 0 ? decimal.Round(c.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            decimal vShare = totalVal > 0m ? decimal.Round(val * 100m / totalVal, 1, MidpointRounding.AwayFromZero) : 0m;
            return (IReadOnlyList<string>)new[]
            {
                FormatCategoryLabel(c.Key, formatKeyAsEnum),
                FormatInt(c.Count),
                FormatCurrencyExact(val),
                totalCount > 0 ? $"{cShare:0.0}%" : "0.0%",
                totalVal > 0m ? $"{vShare:0.0}%" : "0.0%",
            };
        }).ToList();

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                FormatInt(totalCount),
                FormatCurrencyExact(totalVal),
                totalCount > 0 ? "100.0%" : "0.0%",
                totalVal > 0m ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (!hasData)
        {
            insights.Add(emptyMessage);
        }
        else
        {
            var top = items.MaxBy(c => c.Count)!;
            var topVal = items.MaxBy(c => c.TotalValue ?? 0m)!;
            decimal share = totalCount > 0 ? decimal.Round(top.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            insights.Add(
                $"Total portfolio across {items.Count} category(ies): {FormatInt(totalCount)} item(s) valued at {FormatCurrencyExact(totalVal)}.");
            insights.Add(
                $"Largest group by count: {FormatCategoryLabel(top.Key, formatKeyAsEnum)} with {FormatInt(top.Count)} ({share:0.0}% of total).");
            insights.Add(
                $"Highest group by valuation: {FormatCategoryLabel(topVal.Key, formatKeyAsEnum)} at {FormatCurrencyExact(topVal.TotalValue ?? 0m)}.");
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            decimal share = totalCount > 0 ? decimal.Round(sel.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            insights.Insert(0,
                $"Selected category — {FormatCategoryLabel(sel.Key, formatKeyAsEnum)}: {FormatInt(sel.Count)} ({share:0.0}%) valued at {FormatCurrencyExact(sel.TotalValue ?? 0m)}.");
        }

        return new ReportGraphAnalysisResult(
            graphId,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            ReportChartKind.HorizontalBar,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            emptyMessage,
            csvFileName,
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    private static ReportGraphAnalysisResult BuildCategoryCountOnlyGraph(
        ReportGraphId graphId,
        string title,
        string subtitle,
        string description,
        string question,
        string valuesDesc,
        string calculation,
        string dataSource,
        string howCounted,
        string categoryHeader,
        string countHeader,
        IReadOnlyList<GraphCategoryPoint>? categories,
        ReportFilterContext context,
        bool isDataAvailable,
        int? selectedIndex,
        string emptyMessage,
        string csvFileName,
        string shareHeader = "Share of Total",
        IReadOnlyList<string>? canonicalOrder = null,
        bool includeAllCanonicalCategories = false,
        ReportChartKind chartKind = ReportChartKind.HorizontalBar,
        Func<string, string?>? groupSelector = null)
    {
        if (!isDataAvailable)
        {
            return BuildUnavailable(
                graphId,
                title,
                subtitle,
                description,
                question,
                valuesDesc,
                calculation,
                chartKind,
                context,
                $"{title} data is unavailable because the report response did not return this breakdown.",
                csvFileName,
                dataSource,
                howCounted);
        }

        var items = canonicalOrder is null
            ? (categories ?? Array.Empty<GraphCategoryPoint>())
            : NormalizeCanonicalCategories(categories, canonicalOrder, includeAllCanonicalCategories, defaultZeroValue: null);
        int? clampedIndex = NormalizeIndex(selectedIndex, items.Count);
        int totalCount = items.Sum(c => c.Count);
        bool hasData = items.Count > 0 && totalCount > 0;

        var bars = items.Select(c =>
        {
            string label = FormatEnumLabel(c.Key);
            decimal share = totalCount > 0 ? decimal.Round(c.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            return new GraphBarEntry(
                label,
                c.Count,
                FormatInt(c.Count),
                ResolveAccent(c.Key),
                SecondaryText: totalCount > 0 ? $"{share:0.0}%" : "0.0%",
                TooltipText: $"{label}: {FormatInt(c.Count)} ({share:0.0}%)",
                GroupLabel: groupSelector?.Invoke(c.Key));
        }).ToList();

        var columns = new GraphTableColumn[]
        {
            new("Category", categoryHeader, false),
            new("Count", countHeader, true),
            new("SharePct", shareHeader, true),
        };

        var rows = items.Select(c =>
        {
            decimal share = totalCount > 0 ? decimal.Round(c.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            return (IReadOnlyList<string>)new[]
            {
                FormatEnumLabel(c.Key),
                FormatInt(c.Count),
                totalCount > 0 ? $"{share:0.0}%" : "0.0%",
            };
        }).ToList();

        string[]? totalsRow = items.Count > 0
            ? new[]
            {
                "Total",
                FormatInt(totalCount),
                totalCount > 0 ? "100.0%" : "0.0%",
            }
            : null;

        var insights = new List<string>();
        if (!hasData)
        {
            insights.Add(emptyMessage);
        }
        else
        {
            var top = items.MaxBy(c => c.Count)!;
            var lowest = items.MinBy(c => c.Count)!;
            decimal topShare = decimal.Round(top.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero);
            insights.Add(
                $"Total across {items.Count} group(s): {FormatInt(totalCount)} record(s).");
            insights.Add(
                $"Largest group: {FormatEnumLabel(top.Key)} with {FormatInt(top.Count)} ({topShare:0.0}% of total).");
            if (items.Count > 1 && lowest.Key != top.Key)
            {
                decimal lowShare = decimal.Round(lowest.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero);
                insights.Add(
                    $"Smallest group: {FormatEnumLabel(lowest.Key)} with {FormatInt(lowest.Count)} ({lowShare:0.0}% of total).");
            }
        }

        if (clampedIndex is int idx)
        {
            var sel = items[idx];
            decimal share = totalCount > 0 ? decimal.Round(sel.Count * 100m / totalCount, 1, MidpointRounding.AwayFromZero) : 0m;
            insights.Insert(0,
                $"Selected status — {FormatEnumLabel(sel.Key)}: {FormatInt(sel.Count)} ({share:0.0}% of total).");
        }

        return new ReportGraphAnalysisResult(
            graphId,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            chartKind,
            true,
            hasData,
            clampedIndex,
            bars,
            Array.Empty<GraphMonthlyPoint>(),
            insights,
            columns,
            rows,
            totalsRow,
            emptyMessage,
            csvFileName,
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    private static IReadOnlyList<GraphCategoryPoint> NormalizeCanonicalCategories(
        IReadOnlyList<GraphCategoryPoint>? input,
        IReadOnlyList<string> canonicalOrder,
        bool includeAllCanonicalCategories,
        decimal? defaultZeroValue)
    {
        var source = input ?? Array.Empty<GraphCategoryPoint>();
        var byKey = new Dictionary<string, GraphCategoryPoint>(StringComparer.OrdinalIgnoreCase);
        var extra = new List<GraphCategoryPoint>();

        var canonicalSet = new HashSet<string>(canonicalOrder, StringComparer.OrdinalIgnoreCase);
        foreach (var item in source)
        {
            string key = (item.Key ?? string.Empty).Trim();
            if (canonicalSet.Contains(key))
            {
                if (byKey.TryGetValue(key, out var existing))
                {
                    byKey[key] = new GraphCategoryPoint(
                        existing.Key,
                        existing.Count + item.Count,
                        existing.TotalValue.HasValue || item.TotalValue.HasValue
                            ? (existing.TotalValue ?? 0m) + (item.TotalValue ?? 0m)
                            : null);
                }
                else
                {
                    byKey[key] = new GraphCategoryPoint(key, item.Count, item.TotalValue);
                }
            }
            else
            {
                extra.Add(item);
            }
        }

        var ordered = new List<GraphCategoryPoint>(canonicalOrder.Count + extra.Count);
        foreach (var key in canonicalOrder)
        {
            if (byKey.TryGetValue(key, out var found))
            {
                ordered.Add(found);
            }
            else if (includeAllCanonicalCategories)
            {
                ordered.Add(new GraphCategoryPoint(key, 0, defaultZeroValue));
            }
        }

        ordered.AddRange(extra.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase));
        return ordered;
    }

    private static bool IsTerminalLeadStatus(string? status)
    {
        string trimmed = (status ?? string.Empty).Trim();
        return string.Equals(trimmed, "Closed", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "Lost", StringComparison.OrdinalIgnoreCase);
    }

    private static ReportGraphAnalysisResult BuildUnavailable(
        ReportGraphId graphId,
        string title,
        string subtitle,
        string description,
        string question,
        string valuesDesc,
        string calculation,
        ReportChartKind chartKind,
        ReportFilterContext context,
        string unavailableMessage,
        string csvFileName,
        string dataSource = "",
        string howCounted = "")
    {
        return new ReportGraphAnalysisResult(
            graphId,
            title,
            subtitle,
            description,
            question,
            valuesDesc,
            calculation,
            BuildScopeSummary(context),
            BuildActiveFiltersSummary(context),
            BuildGeneratedAtSummary(context),
            chartKind,
            false,
            false,
            null,
            Array.Empty<GraphBarEntry>(),
            Array.Empty<GraphMonthlyPoint>(),
            new[] { unavailableMessage },
            new[] { new GraphTableColumn("Status", "Status", false) },
            Array.Empty<IReadOnlyList<string>>(),
            null,
            unavailableMessage,
            csvFileName,
            context.CompanyLabel,
            CsvExportWriter.FormatTextOrMissing(context.DateRangeLabel),
            context.GeneratedAtUtc,
            dataSource,
            howCounted,
            FormatCompactFiltersSummary(context),
            FormatCompactTimestamp(context));
    }

    private static string FormatCategoryLabel(string? key, bool formatKeyAsEnum) =>
        formatKeyAsEnum
            ? FormatEnumLabel(key)
            : (string.IsNullOrWhiteSpace(key) ? "Unspecified" : key.Trim());

    private static string FormatSourceLabel(string? source) =>
        string.IsNullOrWhiteSpace(source) ? "Unspecified" : source.Trim();

    private static int? NormalizeIndex(int? index, int count) =>
        index is int i && i >= 0 && i < count ? i : null;

    private static DateTime ParseMonthStart(string monthStart) =>
        DateOnly.TryParse(monthStart, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.ToDateTime(TimeOnly.MinValue)
            : DateTime.UtcNow.Date;

    public static string FormatScopeSummary(ReportFilterContext context)
    {
        string roleText = context.IsAdmin ? "Admin (Company CRM)" : "Agent (Assigned Personal Records Only)";
        return string.IsNullOrWhiteSpace(context.ScopeLabel)
            ? roleText
            : $"{roleText}  •  API Scope: {context.ScopeLabel}";
    }

    public static string FormatActiveFiltersSummary(ReportFilterContext context)
    {
        var parts = new List<string>
        {
            $"Date Range: {context.DateRangeLabel}",
        };

        if (context.IsAdmin)
        {
            parts.Add($"Agent: {(string.IsNullOrWhiteSpace(context.AgentFilterLabel) ? "All Agents" : context.AgentFilterLabel)}");
        }

        if (context.SectionFilters.Count > 0)
        {
            parts.AddRange(context.SectionFilters);
        }

        return string.Join("  •  ", parts);
    }

    public static string FormatCompactFiltersSummary(ReportFilterContext context)
    {
        var parts = new List<string>
        {
            string.IsNullOrWhiteSpace(context.DateRangeLabel) ? "All Time" : context.DateRangeLabel.Trim(),
            context.IsAdmin
                ? (string.IsNullOrWhiteSpace(context.AgentFilterLabel) ? "All Agents" : context.AgentFilterLabel.Trim())
                : "My Assigned Records",
        };

        foreach (var sectionFilter in context.SectionFilters)
        {
            if (!string.IsNullOrWhiteSpace(sectionFilter))
            {
                parts.Add(sectionFilter.Trim());
            }
        }

        return string.Join(" \u00B7 ", parts);
    }

    public static string FormatCompactTimestamp(ReportFilterContext context) =>
        context.GeneratedAtUtc is DateTime utc
            ? utc.ToLocalTime().ToString("MMM d, yyyy 'at' h:mm tt", PhCulture)
            : "Current snapshot";

    private static string BuildScopeSummary(ReportFilterContext context) =>
        FormatScopeSummary(context);

    private static string BuildActiveFiltersSummary(ReportFilterContext context) =>
        FormatActiveFiltersSummary(context);

    private static string BuildGeneratedAtSummary(ReportFilterContext context) =>
        context.GeneratedAtUtc is DateTime utc
            ? utc.ToLocalTime().ToString("dddd, MMM d, yyyy 'at' h:mm tt", PhCulture)
            : "Current report snapshot";

    private static string FormatInt(int value) => value.ToString("N0", PhCulture);

    private static string FormatCurrencyExact(decimal amount) =>
        $"{PesoSign}{amount.ToString("#,##0.00", PhCulture)}";

    private static string FormatCompactCurrency(decimal amount) => Math.Abs(amount) switch
    {
        >= 1_000_000m => $"{PesoSign}{(amount / 1_000_000m).ToString("0.0", PhCulture)}M",
        >= 1_000m => $"{PesoSign}{(amount / 1_000m).ToString("0", PhCulture)}K",
        _ => amount.ToString("C0", PhCulture),
    };
}

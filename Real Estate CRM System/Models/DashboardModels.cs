using RealEstate.desktop.Navigation;

namespace RealEstate.desktop.Models;

// Presentation models for the dashboard. They hold dummy data only and are
// intentionally separate from RealEstate.domain until the API is connected.

/// <summary>Direction of a KPI change; drives the ▲ / ▼ arrow and its colour.</summary>
public enum DeltaDirection
{
    Up,
    Down,
    Neutral,
}

/// <param name="DeltaText">Signed change, e.g. "+12".</param>
/// <param name="DeltaPeriod">Time window, e.g. "this month".</param>
public sealed record DashboardMetric(
    string Title,
    string Value,
    string DeltaText,
    string DeltaPeriod,
    DeltaDirection Direction,
    string Glyph,
    AppPage TargetPage);

public sealed record PropertySummary(
    string Code,
    string Name,
    string Type,
    string Location,
    decimal Price,
    string Agent,
    string Status);

/// <param name="Stage">One of: New, Offer, Follow-up, Viewing.</param>
public sealed record LeadActivity(string ClientName, string Action, string PropertyName, DateTime OccurredAt, string Stage);

public sealed record ViewingAppointment(DateTime Start, string ClientName, string PropertyName, string AgentName);

/// <param name="Month">First day of the month.</param>
public sealed record MonthlySales(DateTime Month, decimal Amount, bool IsMonthToDate);

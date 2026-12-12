namespace RealEstate.desktop.Models;

// Presentation models used by dashboard/report charts, KPI cards, and property summary tables.

/// <summary>Direction of a KPI change; drives the ▲ / ▼ arrow and its colour.</summary>
public enum DeltaDirection
{
    Up,
    Down,
    Neutral,
}

public sealed record PropertySummary(
    string Code,
    string Name,
    string Type,
    string Location,
    decimal Price,
    string Agent,
    string Status);

/// <param name="Month">First day of the month.</param>
public sealed record MonthlySales(DateTime Month, decimal Amount, bool IsMonthToDate);

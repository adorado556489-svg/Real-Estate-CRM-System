using RealEstate.desktop.Models;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Data;

/// <summary>
/// Realistic dummy data for the dashboard. Replace with API calls in a later phase.
/// </summary>
internal static class SampleData
{
    public static IReadOnlyList<DashboardMetric> GetMetrics() =>
    [
        new("Total Properties", "248", "+12", "this month", DeltaDirection.Up, Glyphs.Properties, AppPage.Properties),
        new("Active Listings", "163", "+5", "this week", DeltaDirection.Up, Glyphs.Listing, AppPage.Properties),
        new("Total Leads", "1,284", "+86", "this month", DeltaDirection.Up, Glyphs.Leads, AppPage.Leads),
        new("Sales Opportunities", "42", "\u22123", "this week", DeltaDirection.Down, Glyphs.Opportunity, AppPage.Sales),
    ];

    public static IReadOnlyList<PropertySummary> GetRecentProperties() =>
    [
        new("RE-1048", "The Linden, Unit 12B", "Condominium", "Riverside District", 8_450_000m, "Elena Marsh", "Available"),
        new("RE-1047", "Casa Alma Villa", "House & Lot", "Hillcrest Estates", 24_800_000m, "David Cole", "Under Offer"),
        new("RE-1046", "Harbour View Loft", "Loft", "Harbour Point", 12_350_000m, "Sofia Lim", "Available"),
        new("RE-1045", "Cedar Grove Townhouse", "Townhouse", "Greenfield", 9_900_000m, "Marco Diaz", "Reserved"),
        new("RE-1044", "Maple Court Residence", "House & Lot", "Old Town", 15_600_000m, "Elena Marsh", "Sold"),
    ];

    public static IReadOnlyList<LeadActivity> GetRecentLeadActivities()
    {
        var now = DateTime.Now;
        var yesterday = DateTime.Today.AddDays(-1);
        return
        [
            new("Grace Thompson", "Requested a viewing", "Harbour View Loft", now.AddMinutes(-12), "Viewing"),
            new("Daniel Ong", "Submitted an offer", "Casa Alma Villa", now.AddMinutes(-64), "Offer"),
            new("Priya Nair", "Asked about financing", "The Linden, Unit 12B", now.AddHours(-3).AddMinutes(-5), "Follow-up"),
            new("Robert Hale", "New inquiry via website", "Cedar Grove Townhouse", yesterday.AddHours(16).AddMinutes(20), "New"),
            new("Ana Villanueva", "Scheduled a callback", "Maple Court Residence", yesterday.AddHours(11).AddMinutes(45), "Follow-up"),
        ];
    }

    public static IReadOnlyList<ViewingAppointment> GetUpcomingAppointments()
    {
        var today = DateTime.Today;
        return
        [
            new(today.AddDays(1).AddHours(10), "Grace Thompson", "Harbour View Loft", "Sofia Lim"),
            new(today.AddDays(1).AddHours(14.5), "Michael Tan", "The Linden, Unit 12B", "Elena Marsh"),
            new(today.AddDays(2).AddHours(11), "Daniel Ong", "Casa Alma Villa", "David Cole"),
            new(today.AddDays(3).AddHours(9.5), "Hannah Brooks", "Northgate Commercial Lot", "David Cole"),
            new(today.AddDays(4).AddHours(16), "Priya Nair", "Cedar Grove Townhouse", "Marco Diaz"),
        ];
    }

    /// <summary>Last six months of closed sales; the current month is month-to-date.</summary>
    public static IReadOnlyList<MonthlySales> GetMonthlySales()
    {
        decimal[] amounts = [3_100_000m, 4_600_000m, 3_800_000m, 5_200_000m, 4_900_000m, 6_400_000m];
        var currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        return amounts
            .Select((amount, index) =>
            {
                var month = currentMonth.AddMonths(index - (amounts.Length - 1));
                return new MonthlySales(month, amount, IsMonthToDate: month == currentMonth);
            })
            .ToList();
    }
}

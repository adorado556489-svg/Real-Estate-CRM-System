using System.Globalization;

namespace RealEstate.desktop.Common;

/// <summary>
/// Display formatting helpers. All currency uses the Philippine peso (en-PH, ₱, 0 decimals).
/// </summary>
internal static class Formatters
{
    private const string PesoSign = "\u20B1";

    /// <summary>en-PH culture with ₱ and AM/PM designators pinned for consistent output.</summary>
    public static readonly CultureInfo Culture = CreateCulture();

    public static string Currency(decimal amount) => amount.ToString("C0", Culture);

    public static string CurrencyExact(decimal amount) => $"{PesoSign}{amount.ToString("#,##0.00", Culture)}";

    /// <summary>Compact currency for chart labels and headlines, e.g. ₱6.4M.</summary>
    public static string CompactCurrency(decimal amount) => Math.Abs(amount) switch
    {
        >= 1_000_000m => $"{PesoSign}{(amount / 1_000_000m).ToString("0.0", Culture)}M",
        >= 1_000m => $"{PesoSign}{(amount / 1_000m).ToString("0", Culture)}K",
        _ => Currency(amount),
    };

    public static string Percent(decimal ratio) => ratio.ToString("P1", Culture);

    /// <summary>"Wednesday, Nov 18".</summary>
    public static string LongDay(DateTime date) => date.ToString("dddd, MMM d", Culture);

    /// <summary>"10:00 AM".</summary>
    public static string Time(DateTime date) => date.ToString("h:mm tt", Culture);

    /// <summary>"Wednesday, Nov 18, 2026 at 8:11 AM".</summary>
    public static string Timestamp(DateTime date) => date.ToString("dddd, MMM d, yyyy 'at' h:mm tt", Culture);

    public static string MonthShort(DateTime date) => date.ToString("MMM", Culture);

    public static string MonthLong(DateTime date) => date.ToString("MMMM", Culture);

    public static string Relative(DateTime moment, DateTime now)
    {
        var elapsed = now - moment;
        if (elapsed.TotalMinutes < 1)
        {
            return "Just now";
        }

        if (elapsed.TotalMinutes < 60)
        {
            return $"{(int)elapsed.TotalMinutes} min ago";
        }

        if (moment.Date == now.Date)
        {
            int hours = (int)elapsed.TotalHours;
            return hours == 1 ? "1 hr ago" : $"{hours} hrs ago";
        }

        return moment.Date == now.Date.AddDays(-1) ? "Yesterday" : moment.ToString("MMM d", Culture);
    }

    public static string Initials(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => string.Empty,
            1 => parts[0][..1].ToUpperInvariant(),
            _ => string.Concat(parts[0][0], parts[^1][0]).ToUpperInvariant(),
        };
    }

    private static CultureInfo CreateCulture()
    {
        CultureInfo culture;
        try
        {
            culture = (CultureInfo)CultureInfo.GetCultureInfo("en-PH").Clone();
        }
        catch (CultureNotFoundException)
        {
            culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        }

        culture.NumberFormat.CurrencySymbol = PesoSign;
        culture.NumberFormat.CurrencyPositivePattern = 0; // ₱n
        culture.NumberFormat.CurrencyNegativePattern = 1; // -₱n
        culture.NumberFormat.CurrencyDecimalDigits = 0;
        culture.DateTimeFormat.AMDesignator = "AM";
        culture.DateTimeFormat.PMDesignator = "PM";
        return culture;
    }
}

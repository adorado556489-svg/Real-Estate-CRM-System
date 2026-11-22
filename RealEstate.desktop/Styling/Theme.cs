using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace RealEstate.desktop.Styling;

/// <summary>Font roles used across the desktop client. Resolve with <see cref="Theme.GetFont(ThemeFont, Control)"/>.</summary>
public enum ThemeFont
{
    PageTitle,
    CardTitle,
    KpiValue,
    ChartHeadline,
    DateDay,
    Body,
    BodySemibold,
    Table,
    TableSemibold,
    Small,
    SmallSemibold,
    LinkHover,
    Micro,
    Nav,
    NavActive,
    DeltaSymbol,
    Icon,
    IconSmall,
    IconTiny,
    IconLarge,
}

/// <summary>Background / foreground pair for a status badge.</summary>
public readonly record struct BadgeColors(Color Back, Color Fore);

/// <summary>
/// Single source of truth for the Editorial "Warm Beige &amp; Terracotta" design system:
/// palette, status colours, typography, spacing and radii. No other file should hardcode colours or fonts.
/// </summary>
internal static class Theme
{
    private static readonly HashSet<string> InstalledFamilies = LoadInstalledFamilies();

    // ---------------------------------------------------------------- Palette
    public static readonly Color Beige = FromHex("#EDE5D9");
    public static readonly Color Ivory = FromHex("#FAF8F4");
    public static readonly Color White = FromHex("#FFFFFF");
    public static readonly Color Border = FromHex("#DDD3C7");
    public static readonly Color TextPrimary = FromHex("#49372E");

    /// <summary>Readable secondary text (5:1 on ivory). Use for all secondary copy.</summary>
    public static readonly Color TextSecondary = FromHex("#75685C");

    /// <summary>Decorative only (icons, dividers, hints). Fails contrast for text on ivory.</summary>
    public static readonly Color Taupe = FromHex("#A69A8C");

    /// <summary>Accent for highlights, active navigation and the current chart bar.</summary>
    public static readonly Color Accent = FromHex("#B9654B");

    /// <summary>Primary button fill and link text (passes 4.5:1 with white).</summary>
    public static readonly Color AccentStrong = FromHex("#AD5A41");

    /// <summary>Hover / pressed state for <see cref="AccentStrong"/>.</summary>
    public static readonly Color AccentDark = FromHex("#8E4A35");

    public static readonly Color PositiveDelta = FromHex("#1E6B3A");
    public static readonly Color NegativeDelta = FromHex("#B3261E");

    /// <summary>Non-current chart bars (3.2:1 against white).</summary>
    public static readonly Color ChartBar = FromHex("#9C8E7F");

    /// <summary>Avatar circles behind dark initials (8:1 with <see cref="TextPrimary"/>).</summary>
    public static readonly Color AvatarBack = FromHex("#E4D8CA");

    // Derived tints (blends of the palette, not new hues)
    public static readonly Color AccentTint = Blend(Accent, White, 0.14f);
    public static readonly Color AccentSelection = Blend(Accent, White, 0.08f);
    public static readonly Color AccentBarHover = Blend(TextPrimary, Accent, 0.2f);
    public static readonly Color ChartBarHover = Blend(TextPrimary, ChartBar, 0.25f);
    public static readonly Color SidebarHover = Blend(TextPrimary, Beige, 0.07f);
    public static readonly Color RowHover = Blend(Beige, White, 0.4f);
    public static readonly Color Divider = Blend(Border, White, 0.55f);

    // ---------------------------------------------------------------- Status badges
    private static readonly BadgeColors Green = new(FromHex("#E6F4EA"), FromHex("#1E6B3A"));
    private static readonly BadgeColors Amber = new(FromHex("#FDF1DC"), FromHex("#8A5300"));
    private static readonly BadgeColors Blue = new(FromHex("#E3EEFB"), FromHex("#1F4E8C"));
    private static readonly BadgeColors Red = new(FromHex("#FCE8E6"), FromHex("#B3261E"));
    private static readonly BadgeColors Muted = new(FromHex("#ECE8E4"), FromHex("#5B534D"));

    /// <summary>
    /// Badge colours for property statuses (Published, Approved, Pending Review, Rejected, Draft, Unpublished),
    /// lead types/statuses (Buyer, Seller, New, Contacted, Qualified, Closed, Lost),
    /// submission statuses (Pending, Accepted, Rejected),
    /// follow-up statuses and schedule indicators (Pending, Completed, Cancelled, Overdue, Due Today, Upcoming),
    /// viewing appointment statuses (Scheduled, Confirmed, Completed, Cancelled, No-Show),
    /// sales opportunity stages (Prospecting, Qualified, Viewing, Negotiation, On Hold, Won, Lost, Cancelled),
    /// offer statuses (Draft, Submitted, Accepted, Rejected, Withdrawn, Expired),
    /// user roles and account status (Admin, Agent, Active, Inactive, Locked Out),
    /// plus Archived and legacy sample labels. Badges always show a text label too.
    /// </summary>
    public static BadgeColors GetBadgeColors(string label) =>
        label.Trim().ToLowerInvariant() switch
        {
            "published" => Green,
            "approved" => Blue,
            "pending review" or "pendingreview" => Amber,
            "rejected" => Red,
            "draft" => Muted,
            "unpublished" => Muted,
            "buyer" => Blue,
            "seller" => Amber,
            "contacted" => Amber,
            "qualified" => Green,
            "closed" => Muted,
            "lost" => Red,
            "pending" => Amber,
            "accepted" => Green,
            "completed" => Green,
            "cancelled" => Muted,
            "overdue" => Red,
            "due today" => Amber,
            "upcoming" => Blue,
            "scheduled" => Amber,
            "confirmed" => Blue,
            "noshow" or "no-show" or "no show" => Red,
            "prospecting" => Blue,
            "negotiation" => Amber,
            "onhold" or "on hold" => Muted,
            "won" => Green,
            "submitted" => Blue,
            "withdrawn" => Muted,
            "expired" => Red,
            "archived" => Muted,
            "admin" => Amber,
            "agent" => Blue,
            "active" => Green,
            "inactive" => Muted,
            "locked" or "locked out" => Red,
            "available" => Green,
            "under offer" => Amber,
            "reserved" => Blue,
            "sold" => Muted,
            "viewing" => Green,
            "offer" => Amber,
            "new" => Blue,
            "follow-up" => Muted,
            _ => Muted,
        };

    // ---------------------------------------------------------------- Spacing, radius, metrics (logical px at 96 DPI)
    public static class Spacing
    {
        public const int XSmall = 4;
        public const int Small = 8;
        public const int Medium = 12;
        public const int Large = 16;
        public const int XLarge = 20;
        public const int Page = 28;
    }

    public static class Radius
    {
        public const float Card = 8f;
        public const float Control = 6f;
    }

    public static class Metrics
    {
        public const int SidebarExpanded = 268;
        public const int SidebarCollapsed = 64;
        public const int SidebarCollapseBelow = 1100;
        public const int HeaderHeight = 64;
        public const int CardHeader = 68;
        public const int CardInset = 20;
        public const int CardBottomInset = 16;
        public const int CompactBreakpoint = 900;
        public const int TableRowHeight = 56;
        public const int ListRowHeight = 62;
    }

    // ---------------------------------------------------------------- Typography
    /// <summary>Serif for page and card titles. Cambria has lining numerals.</summary>
    public static readonly string SerifFamily = FirstInstalled("Cambria", "Georgia", "Segoe UI");

    /// <summary>Lining-numeral font for KPI values and date tiles (never Georgia).</summary>
    public static readonly string NumberFamily = FirstInstalled("Cambria", "Segoe UI");

    public const string SansFamily = "Segoe UI";
    public const string SansSemiboldFamily = "Segoe UI Semibold";

    public static readonly string IconFamily = FirstInstalled("Segoe Fluent Icons", "Segoe MDL2 Assets");

    /// <summary>Font for ▲ / ▼ delta arrows.</summary>
    public static readonly string SymbolFamily =
        FontCoverage.Supports(SansFamily, "\u25B2\u25BC") ? SansFamily : "Segoe UI Symbol";

    /// <summary>Whether the number font has a real ₱ glyph; otherwise currency headlines use Segoe UI.</summary>
    public static readonly bool NumberFamilyHasPeso = FontCoverage.Supports(NumberFamily, "\u20B1");

    private static readonly int SystemDpi = ReadSystemDpi();
    private static readonly Dictionary<(ThemeFont Role, int Dpi), Font> FontCache = [];
    private static readonly object FontLock = new();

    /// <summary>Returns a cached font for <paramref name="role"/> scaled to the control's monitor DPI.</summary>
    public static Font GetFont(ThemeFont role, Control control) => GetFont(role, control.DeviceDpi);

    public static Font GetFont(ThemeFont role, int dpi)
    {
        if (dpi <= 0)
        {
            dpi = SystemDpi;
        }

        lock (FontLock)
        {
            if (FontCache.TryGetValue((role, dpi), out var cached))
            {
                return cached;
            }

            var (family, size, style) = Describe(role);

            // GDI device contexts stay at the system DPI under PerMonitorV2, so scale by monitor/system ratio.
            var font = new Font(family, size * dpi / SystemDpi, style, GraphicsUnit.Point);
            FontCache[(role, dpi)] = font;
            return font;
        }
    }

    private static (string Family, float Size, FontStyle Style) Describe(ThemeFont role) => role switch
    {
        ThemeFont.PageTitle => (SerifFamily, 22f, FontStyle.Regular),
        ThemeFont.CardTitle => (SerifFamily, 13f, FontStyle.Regular),
        ThemeFont.KpiValue => (NumberFamily, 24f, FontStyle.Regular),
        ThemeFont.ChartHeadline => (NumberFamilyHasPeso ? NumberFamily : SansSemiboldFamily, 19f, FontStyle.Regular),
        ThemeFont.DateDay => (NumberFamily, 14f, FontStyle.Regular),
        ThemeFont.Body => (SansFamily, 10f, FontStyle.Regular),
        ThemeFont.BodySemibold => (SansSemiboldFamily, 10f, FontStyle.Regular),
        ThemeFont.Table => (SansFamily, 9.75f, FontStyle.Regular),
        ThemeFont.TableSemibold => (SansSemiboldFamily, 9.75f, FontStyle.Regular),
        ThemeFont.Small => (SansFamily, 9f, FontStyle.Regular),
        ThemeFont.SmallSemibold => (SansSemiboldFamily, 9f, FontStyle.Regular),
        ThemeFont.LinkHover => (SansSemiboldFamily, 9f, FontStyle.Underline),
        ThemeFont.Micro => (SansSemiboldFamily, 7.5f, FontStyle.Regular),
        ThemeFont.Nav => (SansFamily, 10f, FontStyle.Regular),
        ThemeFont.NavActive => (SansSemiboldFamily, 10f, FontStyle.Regular),
        ThemeFont.DeltaSymbol => (SymbolFamily, 7.5f, FontStyle.Regular),
        ThemeFont.Icon => (IconFamily, 12f, FontStyle.Regular),
        ThemeFont.IconSmall => (IconFamily, 10f, FontStyle.Regular),
        ThemeFont.IconTiny => (IconFamily, 7.5f, FontStyle.Regular),
        ThemeFont.IconLarge => (IconFamily, 22f, FontStyle.Regular),
        _ => (SansFamily, 10f, FontStyle.Regular),
    };

    // ---------------------------------------------------------------- Helpers
    /// <summary>Blends two colours; <paramref name="amountOfA"/> is the weight of <paramref name="a"/>.</summary>
    public static Color Blend(Color a, Color b, float amountOfA)
    {
        int Mix(int x, int y) => (int)Math.Round(x * amountOfA + y * (1 - amountOfA));
        return Color.FromArgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    /// <summary>Adds light letter-spacing to small uppercase labels.</summary>
    public static string Track(string text) => string.Join('\u2009', text.ToCharArray());

    private static Color FromHex(string hex) => ColorTranslator.FromHtml(hex);

    private static string FirstInstalled(params string[] families) =>
        families.FirstOrDefault(InstalledFamilies.Contains) ?? families[^1];

    private static HashSet<string> LoadInstalledFamilies()
    {
        try
        {
            using var fonts = new InstalledFontCollection();
            return fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static int ReadSystemDpi()
    {
        try
        {
            using var graphics = Graphics.FromHwnd(IntPtr.Zero);
            return Math.Max(96, (int)Math.Round(graphics.DpiY));
        }
        catch (Exception)
        {
            return 96;
        }
    }

    /// <summary>Checks real glyph coverage (no font fallback) via GDI GetGlyphIndices.</summary>
    private static class FontCoverage
    {
        private const uint GgiMarkNonexistingGlyphs = 1;
        private const ushort MissingGlyph = 0xFFFF;

        public static bool Supports(string family, string text)
        {
            try
            {
                using var font = new Font(family, 10f);
                if (!string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase))
                {
                    return false; // family not installed; GDI+ substituted another font
                }

                using var bitmap = new Bitmap(1, 1);
                using var graphics = Graphics.FromImage(bitmap);
                IntPtr hdc = graphics.GetHdc();
                IntPtr hFont = font.ToHfont();
                IntPtr previous = SelectObject(hdc, hFont);
                try
                {
                    var indices = new ushort[text.Length];
                    uint result = GetGlyphIndicesW(hdc, text, text.Length, indices, GgiMarkNonexistingGlyphs);
                    return result != uint.MaxValue && indices.All(i => i != MissingGlyph);
                }
                finally
                {
                    SelectObject(hdc, previous);
                    DeleteObject(hFont);
                    graphics.ReleaseHdc(hdc);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetGlyphIndicesW(IntPtr hdc, string text, int count, [Out] ushort[] indices, uint flags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr gdiObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr gdiObject);
    }
}

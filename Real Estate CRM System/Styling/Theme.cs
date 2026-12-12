using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace RealEstate.desktop.Styling;

/// <summary>Font roles used across the desktop client. Resolve with <see cref="Theme.GetFont(ThemeFont, Control)"/>.</summary>
public enum ThemeFont
{
    Eyebrow,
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

/// <summary>Background, foreground, and optional border pair for a status or loyalty tier badge.</summary>
public readonly record struct BadgeColors(Color Back, Color Fore, Color? Border = null);

/// <summary>
/// Single source of truth for the official Gold, Midnight, Ivory &amp; Pure White design system:
/// palette tokens, loyalty tier badges, status badges, typography, spacing, and radii.
/// </summary>
internal static class Theme
{
    private static readonly HashSet<string> InstalledFamilies = LoadInstalledFamilies();

    // ---------------------------------------------------------------- Official Brand Identity Colors
    public static readonly Color RoyalGold = FromHex("#D4A63B");
    public static readonly Color Champagne = FromHex("#F2E4AF");
    public static readonly Color Bronze = FromHex("#9A6F17");
    public static readonly Color Ivory = FromHex("#F2EFE7");
    public static readonly Color PureWhite = FromHex("#FFFFFF");
    public static readonly Color Midnight = FromHex("#171717");

    // ---------------------------------------------------------------- Semantic Role Tokens & Legacy Aliases
    public static readonly Color NavyTop = Midnight;
    public static readonly Color NavyBottom = FromHex("#1F1D19");
    public static readonly Color BrandNavy = Midnight;

    public static readonly Color BrandBlue = RoyalGold;
    public static readonly Color BrandBlueHover = FromHex("#C4962C");
    public static readonly Color BrandBluePressed = FromHex("#B08320");
    public static readonly Color PrimaryButtonText = Midnight;
    public static readonly Color PrimaryButtonDisabledText = FromHex("#7A6D4E");
    public static readonly Color FocusBlue = Bronze;
    public static readonly Color DisabledBlueFill = Champagne;
    public static readonly Color SkyTint = FromHex("#FAF2D6");
    public static readonly Color InfoBorder = FromHex("#E5CE85");

    public static readonly Color Canvas = Ivory;
    public static readonly Color SurfaceSubtle = FromHex("#FAF8F3");
    public static readonly Color BorderHover = FromHex("#C5B68C");
    public static readonly Color TextMuted = FromHex("#736D61");

    public static readonly Color ErrorFill = FromHex("#FEF2F2");
    public static readonly Color ErrorPressed = FromHex("#FEE2E2");
    public static readonly Color ErrorBorder = FromHex("#FECACA");
    public static readonly Color ErrorAccent = FromHex("#DC2626");
    public static readonly Color ErrorText = FromHex("#991B1B");

    public static readonly Color SidebarDivider = FromHex("#2E2B25");
    public static readonly Color SidebarText = FromHex("#EDE9DF");
    public static readonly Color SidebarTextMuted = FromHex("#A39B8B");
    public static readonly Color SidebarItemHover = FromHex("#26231D");
    public static readonly Color SidebarItemActive = FromHex("#2D2618");
    public static readonly Color SidebarItemActiveBorder = FromHex("#70561E");
    public static readonly Color SidebarAccentBar = RoyalGold;
    public static readonly Color SidebarActiveIcon = Champagne;
    public static readonly Color SidebarScrollThumb = FromHex("#464034");
    public static readonly Color SidebarScrollThumbHover = FromHex("#6E5E42");

    // ---------------------------------------------------------------- Palette Aliases (Shared across views & dialogs)
    public static readonly Color Beige = FromHex("#E6DFCE");
    public static readonly Color White = PureWhite;
    public static readonly Color Border = FromHex("#DFD9CA");
    public static readonly Color TextPrimary = Midnight;

    /// <summary>Readable secondary text on white and ivory surfaces.</summary>
    public static readonly Color TextSecondary = FromHex("#4A463E");

    /// <summary>Muted secondary/decorative grey for icons, captions, and hints.</summary>
    public static readonly Color Taupe = TextMuted;

    /// <summary>Accent for highlights, active indicators, and primary brand emphasis.</summary>
    public static readonly Color Accent = RoyalGold;

    /// <summary>High-contrast Bronze accent for links, eyebrows, and outlined selected states on light surfaces.</summary>
    public static readonly Color AccentStrong = Bronze;

    /// <summary>Hover / pressed state for <see cref="AccentStrong"/>.</summary>
    public static readonly Color AccentDark = FromHex("#7D5810");

    public static readonly Color PositiveDelta = FromHex("#166534");
    public static readonly Color NegativeDelta = ErrorAccent;

    /// <summary>Non-current chart bars.</summary>
    public static readonly Color ChartBar = FromHex("#C9C1B0");

    /// <summary>Avatar circles behind initials.</summary>
    public static readonly Color AvatarBack = Champagne;

    // Derived tints
    public static readonly Color AccentTint = SkyTint;
    public static readonly Color AccentSelection = Champagne;
    public static readonly Color AccentBarHover = BrandBlueHover;
    public static readonly Color ChartBarHover = Bronze;
    public static readonly Color SidebarHover = SidebarItemHover;
    public static readonly Color GridHeaderBg = FromHex("#F7F4EC");
    public static readonly Color GridLine = FromHex("#EFECE3");
    public static readonly Color RowAlt = FromHex("#FCFBF8");
    public static readonly Color RowHover = FromHex("#FAF3DC");
    public static readonly Color Divider = FromHex("#EAE5D8");

    // ---------------------------------------------------------------- Loyalty Tier Badges (Distinct Metallic Series)
    public static readonly BadgeColors TierStandard = new(FromHex("#ECECE8"), FromHex("#52524E"), FromHex("#D4D4CE"));
    public static readonly BadgeColors TierSilver = new(FromHex("#E2E6EC"), FromHex("#374151"), FromHex("#B4BECD"));
    public static readonly BadgeColors TierGold = new(RoyalGold, Midnight, Bronze);
    public static readonly BadgeColors TierPlatinum = new(Champagne, Midnight, FromHex("#A98734"));

    // ---------------------------------------------------------------- Status badges
    private static readonly BadgeColors Green = new(FromHex("#ECFDF5"), FromHex("#166534"));
    private static readonly BadgeColors Amber = new(FromHex("#FBF4E2"), FromHex("#8A5412"));
    private static readonly BadgeColors Blue = new(FromHex("#EEF3F8"), FromHex("#2B4C73"));
    private static readonly BadgeColors Red = new(FromHex("#FEF2F2"), FromHex("#991B1B"));
    private static readonly BadgeColors Muted = new(FromHex("#F0EDE5"), FromHex("#57534A"));

    public static BadgeColors GetLoyaltyTierBadgeColors(string? tierCode) =>
        (tierCode ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "platinum" => TierPlatinum,
            "gold" => TierGold,
            "silver" => TierSilver,
            "standard" => TierStandard,
            _ => Muted,
        };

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
    public static BadgeColors GetBadgeColors(string? label) =>
        (label ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "published" => Green,
            "approved" => Blue,
            "pending review" or "pendingreview" => Amber,
            "replacement required" or "replacementrequired" => Amber,
            "rejected" => Red,
            "not uploaded" or "notuploaded" => Muted,
            "disposed" => Muted,
            "required" => Amber,
            "conditional" => Blue,
            "optional" => Muted,
            "draft" => Muted,
            "unpublished" => Muted,
            "buyer" => Blue,
            "seller" => Amber,
            "contacted" => Amber,
            "qualified" => Green,
            "converted" => Green,
            "closed" => Muted,
            "lost" => Red,
            "pending" => Amber,
            "paid" => Green,
            "accepted" => Green,
            "completed" => Green,
            "voided" => Red,
            "refunded" => Amber,
            "unpaid" => Muted,
            "partiallypaid" or "partially paid" => Amber,
            "paidinfull" or "paid in full" => Green,
            "notapplicable" or "n/a (seller)" or "n/a (unconverted)" => Muted,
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
            "property" => Blue,
            "lead" => Amber,
            "opportunity" or "sales opportunity" => Green,
            "blocked" => Red,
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
            "platinum" => TierPlatinum,
            "gold" => TierGold,
            "silver" => TierSilver,
            "standard" => TierStandard,
            "eligible" => Green,
            "not eligible" or "ineligible" => Red,
            "profile not evaluated" or "profilenotevaluated" => Amber,
            "pending recalculation" or "pendingrecalculation" => Amber,
            "inactive customer" or "inactivecustomer" => Muted,
            "recorded" => Blue,
            "fulfilled" => Green,
            "paused" => Amber,
            "ended" => Muted,
            "loyalty benefit" or "loyaltybenefit" => Blue,
            "promotion" => Amber,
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
        public const float Card = 12f;
        public const float Control = 8f;
        public const float Small = 6f;
    }

    public static class Metrics
    {
        public const int SidebarExpanded = 268;
        public const int SidebarCollapsed = 68;
        public const int SidebarCollapseBelow = 1100;
        public const int HeaderHeight = 64;
        public const int CardHeader = 76;
        public const int CardInset = 20;
        public const int CardBottomInset = 16;
        public const int CompactBreakpoint = 900;
        public const int TableRowHeight = 56;
        public const int ListRowHeight = 68;
    }

    // ---------------------------------------------------------------- Typography (Segoe UI matched to LoginForm)
    public static readonly string SerifFamily = FirstInstalled("Segoe UI Semibold", "Segoe UI");

    public static readonly string NumberFamily = FirstInstalled("Segoe UI Semibold", "Segoe UI");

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
        ThemeFont.Eyebrow => (SansSemiboldFamily, 8.25f, FontStyle.Regular),
        ThemeFont.PageTitle => (SansSemiboldFamily, 18.5f, FontStyle.Regular),
        ThemeFont.CardTitle => (SansSemiboldFamily, 12.25f, FontStyle.Regular),
        ThemeFont.KpiValue => (SansSemiboldFamily, 22f, FontStyle.Regular),
        ThemeFont.ChartHeadline => (SansSemiboldFamily, 18f, FontStyle.Regular),
        ThemeFont.DateDay => (SansSemiboldFamily, 13.5f, FontStyle.Regular),
        ThemeFont.Body => (SansFamily, 9.5f, FontStyle.Regular),
        ThemeFont.BodySemibold => (SansSemiboldFamily, 9.5f, FontStyle.Regular),
        ThemeFont.Table => (SansFamily, 9.5f, FontStyle.Regular),
        ThemeFont.TableSemibold => (SansSemiboldFamily, 9.5f, FontStyle.Regular),
        ThemeFont.Small => (SansFamily, 8.75f, FontStyle.Regular),
        ThemeFont.SmallSemibold => (SansSemiboldFamily, 8.75f, FontStyle.Regular),
        ThemeFont.LinkHover => (SansSemiboldFamily, 8.75f, FontStyle.Underline),
        ThemeFont.Micro => (SansSemiboldFamily, 7.75f, FontStyle.Regular),
        ThemeFont.Nav => (SansFamily, 9.75f, FontStyle.Regular),
        ThemeFont.NavActive => (SansSemiboldFamily, 9.75f, FontStyle.Regular),
        ThemeFont.DeltaSymbol => (SymbolFamily, 7.5f, FontStyle.Regular),
        ThemeFont.Icon => (IconFamily, 12f, FontStyle.Regular),
        ThemeFont.IconSmall => (IconFamily, 10f, FontStyle.Regular),
        ThemeFont.IconTiny => (IconFamily, 7.5f, FontStyle.Regular),
        ThemeFont.IconLarge => (IconFamily, 22f, FontStyle.Regular),
        _ => (SansFamily, 9.5f, FontStyle.Regular),
    };

    // ---------------------------------------------------------------- Helpers
    /// <summary>Blends two colours; <paramref name="amountOfA"/> is the weight of <paramref name="a"/>.</summary>
    public static Color Blend(Color a, Color b, float amountOfA)
    {
        int Mix(int x, int y) => (int)Math.Round(x * amountOfA + y * (1 - amountOfA));
        return Color.FromArgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    /// <summary>Adds light letter-spacing to small uppercase labels.</summary>
    public static string Track(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : string.Join('\u2009', text.ToCharArray());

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

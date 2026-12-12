using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// KPI summary card: top accent bar, title, dynamically scaled value, interactive icon chip and
/// hairline-separated footer ("▲ +12 this month" or neutral metric count). Hover highlights border.
/// </summary>
public sealed class KpiCard : InteractiveControl
{
    private readonly ToolTip _toolTip = new();
    private string _title = string.Empty;
    private string _value = string.Empty;
    private string _deltaText = string.Empty;
    private string _deltaPeriod = string.Empty;
    private string _glyph = string.Empty;
    private DeltaDirection _deltaDirection = DeltaDirection.Up;
    private bool _isPressed;
    private string _lastToolTipText = string.Empty;

    public KpiCard()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.PushButton;
    }

    public static int RecommendedMinimumLogicalHeight => 132;

    [Category("Appearance"), DefaultValue("")]
    public string Title { get => _title; set => SetField(ref _title, value); }

    [Category("Appearance"), DefaultValue("")]
    public string Value { get => _value; set => SetField(ref _value, value); }

    /// <summary>Signed change, e.g. "+12".</summary>
    [Category("Appearance"), DefaultValue("")]
    public string DeltaText { get => _deltaText; set => SetField(ref _deltaText, value); }

    /// <summary>Time window or metric context.</summary>
    [Category("Appearance"), DefaultValue("")]
    public string DeltaPeriod { get => _deltaPeriod; set => SetField(ref _deltaPeriod, value); }

    [Category("Appearance"), DefaultValue(DeltaDirection.Up)]
    public DeltaDirection DeltaDirection
    {
        get => _deltaDirection;
        set
        {
            _deltaDirection = value;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    /// <summary>Segoe Fluent/MDL2 icon code point.</summary>
    [Category("Appearance"), DefaultValue("")]
    public string Glyph { get => _glyph; set => SetField(ref _glyph, value); }

    private void SetField(ref string field, string? value)
    {
        field = value ?? string.Empty;
        UpdateAccessibleName();
        Invalidate();
    }

    private void UpdateAccessibleName()
    {
        string direction = _deltaDirection switch
        {
            DeltaDirection.Up => "up",
            DeltaDirection.Down => "down",
            _ => "unchanged",
        };
        AccessibleName = _title.Length == 0 ? "KPI" : $"{_title}: {_value}, {direction} {_deltaText} {_deltaPeriod}".Trim();

        if (!IsDisposed && _title.Length > 0)
        {
            string footer = string.Join(" ", new[] { _deltaText, _deltaPeriod }.Where(s => !string.IsNullOrWhiteSpace(s)));
            string tip = string.IsNullOrEmpty(footer) ? $"{_title}: {_value}" : $"{_title}: {_value}\n{footer}";
            if (!string.Equals(tip, _lastToolTipText, StringComparison.Ordinal))
            {
                _lastToolTipText = tip;
                _toolTip.SetToolTip(this, tip);
            }
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled)
        {
            _isPressed = false;
        }

        base.OnEnabledChanged(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (Enabled && e.Button == MouseButtons.Left)
        {
            _isPressed = true;
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_isPressed)
        {
            _isPressed = false;
            Invalidate();
        }

        base.OnMouseUp(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _isPressed = false;
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool activeHover = IsHovered || _isPressed;
        Color borderColor = _isPressed
            ? Theme.BrandBlue
            : IsHovered
                ? Theme.FocusBlue
                : Theme.Border;
        Color accentColor = activeHover
            ? Theme.BrandBlue
            : Theme.Blend(Theme.BrandBlue, Theme.Border, 0.35f);

        Surface.PaintCard(g, this, borderColor, showAccentStrip: true, accentColor: accentColor);

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Card));
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int chipSize = this.Px(34);
        var chip = new Rectangle(Width - inset - chipSize, this.Px(14), chipSize, chipSize);
        if (_glyph.Length > 0)
        {
            Shapes.FillRounded(g, chip, this.PxF(Theme.Radius.Control), activeHover ? Theme.RoyalGold : Theme.SkyTint);
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.Icon, this), chip,
                activeHover ? Theme.PrimaryButtonText : Theme.AccentStrong, TextDraw.CenterMiddle);
        }

        int titleWidth = _glyph.Length > 0
            ? Math.Max(0, chip.Left - inset - this.Px(8))
            : Math.Max(0, Width - inset * 2);
        TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(inset, this.Px(16), titleWidth, this.Px(22)), Theme.TextSecondary);

        bool hasFooter = _deltaText.Length > 0 || _deltaPeriod.Length > 0;
        int dividerY = hasFooter ? Math.Max(this.Px(84), Height - this.Px(38)) : Height - this.Px(10);
        int valueTop = this.Px(40);
        int valueHeight = Math.Max(this.Px(28), dividerY - valueTop - this.Px(4));
        int valueWidth = Math.Max(0, Width - inset * 2);
        if (_glyph.Length > 0 && chip.Bottom > valueTop + this.Px(6))
        {
            valueWidth = Math.Max(0, chip.Left - inset - this.Px(10));
        }

        Font valueFont = PickFittingValueFont(g, _value, valueWidth);
        TextDraw.Draw(g, _value, valueFont,
            new Rectangle(inset, valueTop, valueWidth, valueHeight), Theme.TextPrimary,
            UiAlignment.GetTextDrawFlags(UiValueKind.Numeric));

        if (!hasFooter)
        {
            return;
        }

        if (dividerY < Height - this.Px(24))
        {
            using var dividerPen = new Pen(Theme.Divider);
            g.DrawLine(dividerPen, inset, dividerY, Math.Max(inset, Width - inset), dividerY);
        }

        int footerTop = Math.Min(Height - this.Px(28), dividerY + this.Px(7));
        int footerHeight = Math.Max(this.Px(18), Height - footerTop - this.Px(6));
        int x = inset;
        Color deltaColor = _deltaDirection switch
        {
            DeltaDirection.Up => Theme.PositiveDelta,
            DeltaDirection.Down => Theme.NegativeDelta,
            _ => Theme.AccentStrong,
        };

        if (_deltaDirection != DeltaDirection.Neutral)
        {
            string arrow = _deltaDirection == DeltaDirection.Up ? "\u25B2" : "\u25BC";
            var arrowFont = Theme.GetFont(ThemeFont.DeltaSymbol, this);
            var arrowSize = TextDraw.Measure(g, arrow, arrowFont);
            TextDraw.Draw(g, arrow, arrowFont, new Rectangle(x, footerTop, arrowSize.Width, footerHeight), deltaColor);
            x += arrowSize.Width + this.Px(4);
        }

        if (_deltaText.Length > 0)
        {
            var deltaFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            var deltaSize = TextDraw.Measure(g, _deltaText, deltaFont);
            int maxDeltaW = Math.Max(0, Width - inset - x);
            TextDraw.Draw(g, _deltaText, deltaFont, new Rectangle(x, footerTop, Math.Min(deltaSize.Width + this.Px(2), maxDeltaW), footerHeight), deltaColor);
            x += deltaSize.Width + this.Px(5);
        }

        if (_deltaPeriod.Length > 0)
        {
            TextDraw.Draw(g, _deltaPeriod, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(x, footerTop, Math.Max(0, Width - x - inset), footerHeight), Theme.TextMuted);
        }
    }

    private Font PickFittingValueFont(Graphics g, string text, int maxWidth)
    {
        Font primary = Theme.GetFont(ThemeFont.KpiValue, this);
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
        {
            return primary;
        }

        ReadOnlySpan<ThemeFont> candidates =
        [
            ThemeFont.KpiValue,
            ThemeFont.ChartHeadline,
            ThemeFont.CardTitle,
            ThemeFont.BodySemibold,
        ];

        for (int i = 0; i < candidates.Length; i++)
        {
            Font candidate = Theme.GetFont(candidates[i], this);
            if (TextDraw.Measure(g, text, candidate).Width <= maxWidth)
            {
                return candidate;
            }
        }

        return Theme.GetFont(ThemeFont.BodySemibold, this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}

using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// KPI summary card: top accent bar, title, semibold value, interactive icon chip and a hairline-separated
/// footer ("▲ +12 this month" or neutral metric count). Hover highlights border in FocusBlue and inverts icon chip.
/// </summary>
public sealed class KpiCard : InteractiveControl
{
    private string _title = string.Empty;
    private string _value = string.Empty;
    private string _deltaText = string.Empty;
    private string _deltaPeriod = string.Empty;
    private string _glyph = string.Empty;
    private DeltaDirection _deltaDirection = DeltaDirection.Up;
    private bool _isPressed;

    public KpiCard()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.PushButton;
    }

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
        int chipSize = this.Px(38);
        var chip = new Rectangle(Width - inset - chipSize, this.Px(16), chipSize, chipSize);
        if (_glyph.Length > 0)
        {
            Shapes.FillRounded(g, chip, this.PxF(Theme.Radius.Control), activeHover ? Theme.BrandBlue : Theme.SkyTint);
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.Icon, this), chip,
                activeHover ? Theme.White : Theme.BrandBlue, TextDraw.CenterMiddle);
        }

        TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(inset, this.Px(18), Math.Max(0, chip.Left - inset - this.Px(8)), this.Px(20)), Theme.TextSecondary);

        int valueWidth = _glyph.Length > 0
            ? Math.Max(0, chip.Left - inset - this.Px(10))
            : Math.Max(0, Width - inset * 2);
        TextDraw.Draw(g, _value, Theme.GetFont(ThemeFont.KpiValue, this),
            new Rectangle(inset, this.Px(41), valueWidth, this.Px(38)), Theme.TextPrimary,
            UiAlignment.GetTextDrawFlags(UiValueKind.Numeric));

        if (_deltaText.Length == 0 && _deltaPeriod.Length == 0)
        {
            return;
        }

        int dividerY = Height - this.Px(40);
        if (dividerY > this.Px(76))
        {
            using var dividerPen = new Pen(Theme.Divider);
            g.DrawLine(dividerPen, inset, dividerY, Math.Max(inset, Width - inset), dividerY);
        }

        int footerTop = Height - this.Px(31);
        int footerHeight = this.Px(20);
        int x = inset;
        Color deltaColor = _deltaDirection switch
        {
            DeltaDirection.Up => Theme.PositiveDelta,
            DeltaDirection.Down => Theme.NegativeDelta,
            _ => Theme.BrandBlue,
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
            TextDraw.Draw(g, _deltaText, deltaFont, new Rectangle(x, footerTop, deltaSize.Width + this.Px(2), footerHeight), deltaColor);
            x += deltaSize.Width + this.Px(5);
        }

        if (_deltaPeriod.Length > 0)
        {
            TextDraw.Draw(g, _deltaPeriod, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(x, footerTop, Math.Max(0, Width - x - inset), footerHeight), Theme.TextMuted);
        }
    }
}

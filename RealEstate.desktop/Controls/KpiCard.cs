using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// KPI summary card: title, lining-numeral value, icon chip and a delta footer
/// ("▲ +12 this month") in green or red. Hover turns the border terracotta.
/// </summary>
public sealed class KpiCard : InteractiveControl
{
    private string _title = string.Empty;
    private string _value = string.Empty;
    private string _deltaText = string.Empty;
    private string _deltaPeriod = string.Empty;
    private string _glyph = string.Empty;
    private DeltaDirection _deltaDirection = DeltaDirection.Up;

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

    /// <summary>Time window, e.g. "this month".</summary>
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, this, IsHovered ? Theme.Accent : Theme.Border);

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Card));
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int chipSize = this.Px(36);
        var chip = new Rectangle(Width - inset - chipSize, this.Px(18), chipSize, chipSize);
        if (_glyph.Length > 0)
        {
            Shapes.FillRounded(g, chip, this.PxF(Theme.Radius.Control), Theme.Beige);
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.Icon, this), chip, Theme.TextPrimary, TextDraw.CenterMiddle);
        }

        TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.Body, this),
            new Rectangle(inset, this.Px(20), Math.Max(0, chip.Left - inset - this.Px(8)), this.Px(20)), Theme.TextSecondary);

        TextDraw.Draw(g, _value, Theme.GetFont(ThemeFont.KpiValue, this),
            new Rectangle(inset, this.Px(44), Math.Max(0, Width - inset * 2), this.Px(40)), Theme.TextPrimary);

        if (_deltaText.Length == 0 && _deltaPeriod.Length == 0)
        {
            return;
        }

        int footerTop = Height - this.Px(38);
        int footerHeight = this.Px(20);
        int x = inset;
        Color deltaColor = _deltaDirection switch
        {
            DeltaDirection.Up => Theme.PositiveDelta,
            DeltaDirection.Down => Theme.NegativeDelta,
            _ => Theme.TextSecondary,
        };

        if (_deltaDirection != DeltaDirection.Neutral)
        {
            string arrow = _deltaDirection == DeltaDirection.Up ? "\u25B2" : "\u25BC";
            var arrowFont = Theme.GetFont(ThemeFont.DeltaSymbol, this);
            var arrowSize = TextDraw.Measure(g, arrow, arrowFont);
            TextDraw.Draw(g, arrow, arrowFont, new Rectangle(x, footerTop, arrowSize.Width, footerHeight), deltaColor);
            x += arrowSize.Width + this.Px(4);
        }

        var deltaFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var deltaSize = TextDraw.Measure(g, _deltaText, deltaFont);
        TextDraw.Draw(g, _deltaText, deltaFont, new Rectangle(x, footerTop, deltaSize.Width, footerHeight), deltaColor);
        x += deltaSize.Width + this.Px(5);

        TextDraw.Draw(g, _deltaPeriod, Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(x, footerTop, Math.Max(0, Width - x - inset), footerHeight), Theme.TextSecondary);
    }
}

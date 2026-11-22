using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Outlined secondary button matching PrimaryButton metrics (Warm Beige &amp; Terracotta palette),
/// with an optional Danger style for destructive actions such as Delete.
/// </summary>
public sealed class SecondaryButton : InteractiveControl
{
    private string _glyph = string.Empty;
    private bool _danger;
    private bool _selected;

    public SecondaryButton()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [Category("Appearance"), DefaultValue("")]
    public string Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value ?? string.Empty;
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue(false)]
    public bool Danger
    {
        get => _danger;
        set
        {
            _danger = value;
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue(false)]
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            Invalidate();
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = this.PxF(Theme.Radius.Control);

        Color fill = !Enabled
            ? Theme.Ivory
            : _selected
                ? Theme.AccentTint
                : IsHovered
                    ? (_danger ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f) : Theme.RowHover)
                    : Theme.White;

        Color border = !Enabled
            ? Theme.Border
            : _selected
                ? Theme.AccentStrong
                : _danger
                    ? Theme.Blend(Theme.NegativeDelta, Theme.Border, 0.45f)
                    : (IsHovered ? Theme.Taupe : Theme.Border);

        Color fore = !Enabled
            ? Theme.Taupe
            : _selected
                ? Theme.AccentStrong
                : _danger
                    ? Theme.NegativeDelta
                    : Theme.TextPrimary;

        using (var path = Shapes.RoundedRect(bounds, radius))
        using (var fillBrush = new SolidBrush(fill))
        using (var borderPen = new Pen(border))
        {
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        var font = Theme.GetFont(ThemeFont.BodySemibold, this);
        var textSize = TextDraw.Measure(g, Text, font);
        int iconWidth = _glyph.Length == 0 ? 0 : this.Px(16);
        int gap = iconWidth > 0 && Text.Length > 0 ? this.Px(6) : 0;
        int left = (Width - (iconWidth + gap + textSize.Width)) / 2;

        if (iconWidth > 0)
        {
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.IconSmall, this),
                new Rectangle(left, 0, iconWidth, Height), fore, TextDraw.CenterMiddle);
        }

        if (Text.Length > 0)
        {
            TextDraw.Draw(g, Text, font,
                new Rectangle(left + iconWidth + gap, 0, textSize.Width + this.Px(2), Height), fore);
        }
    }
}

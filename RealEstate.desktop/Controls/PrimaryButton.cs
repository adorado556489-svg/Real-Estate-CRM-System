using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Primary action button: #AD5A41 fill, white semibold text, optional leading icon.</summary>
public sealed class PrimaryButton : InteractiveControl
{
    private string _glyph = string.Empty;

    public PrimaryButton()
    {
        BackColor = Theme.Ivory;
        AccessibleRole = AccessibleRole.PushButton;
    }

    /// <summary>Optional Segoe Fluent/MDL2 icon code point shown before the text.</summary>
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

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        var bounds = new RectangleF(0, 0, Width - 1, Height - 1);
        Shapes.FillRounded(g, bounds, this.PxF(Theme.Radius.Control), IsHovered ? Theme.AccentDark : Theme.AccentStrong);

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control), Theme.White);
        }

        var font = Theme.GetFont(ThemeFont.BodySemibold, this);
        var textSize = TextDraw.Measure(g, Text, font);
        int iconWidth = _glyph.Length == 0 ? 0 : this.Px(16);
        int gap = iconWidth > 0 ? this.Px(8) : 0;
        int left = (Width - (iconWidth + gap + textSize.Width)) / 2;

        if (iconWidth > 0)
        {
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.IconSmall, this),
                new Rectangle(left, 0, iconWidth, Height), Theme.White, TextDraw.CenterMiddle);
        }

        TextDraw.Draw(g, Text, font,
            new Rectangle(left + iconWidth + gap, 0, textSize.Width + this.Px(2), Height), Theme.White);
    }
}

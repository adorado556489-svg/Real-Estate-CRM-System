using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Primary action button: Royal Gold (#D4A63B) fill, Midnight (#171717) semibold text, optional leading icon.</summary>
public sealed class PrimaryButton : InteractiveControl
{
    private string _glyph = string.Empty;
    private bool _isPressed;

    public PrimaryButton()
    {
        BackColor = Theme.Canvas;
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
        g.Clear(Parent?.BackColor ?? BackColor);
        if (Width <= 2 || Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        var bounds = new RectangleF(0, 0, Width - 1, Height - 1);
        Color fill = !Enabled
            ? Theme.DisabledBlueFill
            : _isPressed
                ? Theme.BrandBluePressed
                : IsHovered
                    ? Theme.BrandBlueHover
                    : Theme.RoyalGold;
        Shapes.FillRounded(g, bounds, radius, fill);

        if (Enabled && IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius, Theme.FocusBlue);
        }

        Color fore = Enabled ? Theme.PrimaryButtonText : Theme.PrimaryButtonDisabledText;
        var font = Theme.GetFont(ThemeFont.BodySemibold, this);
        var textSize = Text.Length > 0 ? TextDraw.Measure(g, Text, font) : Size.Empty;
        int iconWidth = _glyph.Length == 0 ? 0 : this.Px(16);
        int gap = iconWidth > 0 && Text.Length > 0 ? this.Px(8) : 0;
        int left = Math.Max(this.Px(6), (Width - (iconWidth + gap + textSize.Width)) / 2);

        if (iconWidth > 0)
        {
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.IconSmall, this),
                new Rectangle(left, 0, iconWidth, Height), fore, TextDraw.CenterMiddle);
        }

        if (Text.Length > 0)
        {
            TextDraw.Draw(g, Text, font,
                new Rectangle(left + iconWidth + gap, 0, Math.Max(0, Width - (left + iconWidth + gap) - this.Px(4)), Height),
                fore);
        }
    }
}

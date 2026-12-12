using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Outlined secondary button matching PrimaryButton metrics (Corporate Navy &amp; Royal Blue palette),
/// with an optional Danger style for destructive actions such as Delete.
/// </summary>
public sealed class SecondaryButton : InteractiveControl
{
    private string _glyph = string.Empty;
    private bool _danger;
    private bool _selected;
    private bool _solidSelected;
    private bool _isPressed;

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

    [Category("Appearance"), DefaultValue(false)]
    public bool SolidSelected
    {
        get => _solidSelected;
        set
        {
            _solidSelected = value;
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

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = this.PxF(Theme.Radius.Control);

        Color fill;
        Color border;
        Color fore;

        if (_selected && _solidSelected)
        {
            fill = !Enabled ? Theme.DisabledBlueFill : _isPressed ? Theme.BrandBluePressed : IsHovered ? Theme.BrandBlueHover : Theme.RoyalGold;
            border = !Enabled ? Theme.Border : _isPressed ? Theme.BrandBluePressed : IsHovered ? Theme.BrandBlueHover : Theme.RoyalGold;
            fore = Enabled ? Theme.PrimaryButtonText : Theme.PrimaryButtonDisabledText;
        }
        else if (!Enabled)
        {
            fill = Theme.SurfaceSubtle;
            border = Theme.Divider;
            fore = Theme.TextMuted;
        }
        else if (_selected)
        {
            fill = Theme.SkyTint;
            border = Theme.RoyalGold;
            fore = Theme.AccentStrong;
        }
        else if (_danger)
        {
            fill = _isPressed ? Theme.ErrorPressed : IsHovered ? Theme.ErrorFill : Theme.PureWhite;
            border = (_isPressed || IsHovered) ? Theme.ErrorAccent : Theme.ErrorBorder;
            fore = Theme.ErrorText;
        }
        else
        {
            fill = _isPressed ? Theme.AccentSelection : IsHovered ? Theme.SkyTint : Theme.PureWhite;
            border = _isPressed ? Theme.Bronze : IsHovered ? Theme.RoyalGold : Theme.Border;
            fore = _isPressed ? Theme.Midnight : IsHovered ? Theme.AccentStrong : Theme.TextPrimary;
        }

        using (var path = Shapes.RoundedRect(bounds, radius))
        using (var fillBrush = new SolidBrush(fill))
        using (var borderPen = new Pen(border))
        {
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);
        }

        if (Enabled && IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        var font = Theme.GetFont(ThemeFont.BodySemibold, this);
        var textSize = TextDraw.Measure(g, Text, font);
        int iconWidth = _glyph.Length == 0 ? 0 : this.Px(16);
        int gap = iconWidth > 0 && Text.Length > 0 ? this.Px(6) : 0;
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

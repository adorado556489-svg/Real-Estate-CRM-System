using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Sidebar navigation item: icon, label and optional count pill. Active items get a terracotta tint
/// plus a 3px accent bar; collapsed mode shows the icon only (with a dot for counts).
/// </summary>
public sealed class NavButton : InteractiveControl
{
    private PageInfo? _page;
    private bool _active;
    private bool _collapsed;

    public NavButton()
    {
        BackColor = Theme.Beige;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PageInfo? Page
    {
        get => _page;
        set
        {
            _page = value;
            Text = value?.Title ?? string.Empty;
            UpdateAccessibility();
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
            {
                return;
            }

            _active = value;
            UpdateAccessibility();
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Collapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value)
            {
                return;
            }

            _collapsed = value;
            Invalidate();
        }
    }

    private void UpdateAccessibility()
    {
        if (_page is null)
        {
            AccessibleName = null;
            return;
        }

        AccessibleName = _page.BadgeCount > 0 ? $"{_page.Title}, {_page.BadgeCount} new" : _page.Title;
        AccessibleDescription = _active ? "Current page" : null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        var body = new RectangleF(0, 0, Width - 1, Height - 1);

        if (_active || IsHovered)
        {
            Shapes.FillRounded(g, body, radius, _active ? Theme.AccentTint : Theme.SidebarHover);
        }

        if (_active)
        {
            Shapes.FillRounded(g, new RectangleF(0, this.Px(9), this.Px(3), Height - this.Px(18)), this.PxF(1.5f), Theme.Accent);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        if (_page is null)
        {
            return;
        }

        var iconFont = Theme.GetFont(ThemeFont.Icon, this);
        var iconColor = _active ? Theme.AccentStrong : Theme.TextPrimary;

        if (_collapsed)
        {
            TextDraw.Draw(g, _page.Glyph, iconFont, ClientRectangle, iconColor, TextDraw.CenterMiddle);
            if (_page.BadgeCount > 0)
            {
                int dot = this.Px(7);
                using var dotBrush = new SolidBrush(Theme.AccentStrong);
                g.FillEllipse(dotBrush, Width / 2 + this.Px(6), Height / 2 - this.Px(11), dot, dot);
            }

            return;
        }

        TextDraw.Draw(g, _page.Glyph, iconFont, new Rectangle(this.Px(14), 0, this.Px(24), Height), iconColor, TextDraw.CenterMiddle);

        int right = Width - this.Px(10);
        if (_page.BadgeCount > 0)
        {
            string count = _page.BadgeCount.ToString(CultureInfo.InvariantCulture);
            var badgeFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            var size = TextDraw.Measure(g, count, badgeFont);
            int badgeHeight = this.Px(20);
            int badgeWidth = Math.Max(this.Px(26), size.Width + this.Px(14));
            var badge = new Rectangle(right - badgeWidth, (Height - badgeHeight) / 2, badgeWidth, badgeHeight);
            Shapes.FillRounded(g, badge, radius, _active ? Theme.White : Theme.AvatarBack);
            TextDraw.Draw(g, count, badgeFont, badge, Theme.TextPrimary, TextDraw.CenterMiddle);
            right = badge.Left - this.Px(8);
        }

        int textLeft = this.Px(50);
        TextDraw.Draw(g, _page.Title, Theme.GetFont(_active ? ThemeFont.NavActive : ThemeFont.Nav, this),
            new Rectangle(textLeft, 0, Math.Max(0, right - textLeft), Height), Theme.TextPrimary);
    }
}

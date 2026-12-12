using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Sidebar navigation item: icon, label and optional count pill on the dark navy sidebar gradient.
/// Active items get a subtle warm terracotta container, border, and a 3px left-side terracotta accent bar.
/// </summary>
public sealed class NavButton : InteractiveControl
{
    private PageInfo? _page;
    private bool _active;
    private bool _collapsed;

    public NavButton()
    {
        BackColor = Theme.NavyTop;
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
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var g = e.Graphics;
        int offsetY = Top;
        int hostWidth = Math.Max(Width, Parent?.Width ?? Width);
        int hostHeight = Math.Max(Height, Parent?.Height ?? Height);
        Control? ancestor = Parent;
        while (ancestor is not null and not SidebarControl)
        {
            offsetY += ancestor.Top;
            ancestor = ancestor.Parent;
        }

        if (ancestor is SidebarControl)
        {
            hostWidth = Math.Max(Width, ancestor.Width);
            hostHeight = Math.Max(Height, ancestor.Height);
        }

        var gradRect = new Rectangle(0, -offsetY, hostWidth, hostHeight);
        using (var bgBrush = new LinearGradientBrush(gradRect, Theme.NavyTop, Theme.NavyBottom, LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, ClientRectangle);
        }

        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        var body = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);

        if (_active)
        {
            using var path = Shapes.RoundedRect(body, radius);
            using (var fill = new SolidBrush(Theme.SidebarItemActive))
            {
                g.FillPath(fill, path);
            }
            using (var border = new Pen(Theme.SidebarItemActiveBorder, 1f))
            {
                g.DrawPath(border, path);
            }

            Shapes.FillRounded(
                g,
                new RectangleF(this.PxF(1f), this.PxF(8f), this.PxF(3f), Math.Max(4f, Height - this.PxF(16f))),
                this.PxF(1.5f),
                Theme.SidebarAccentBar);
        }
        else if (IsHovered)
        {
            Shapes.FillRounded(g, body, radius, Theme.SidebarItemHover);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius, Theme.SidebarAccentBar);
        }

        if (_page is null)
        {
            return;
        }

        var iconFont = Theme.GetFont(ThemeFont.Icon, this);
        var iconColor = _active
            ? Theme.SidebarActiveIcon
            : IsHovered
                ? Theme.White
                : Theme.SidebarTextMuted;
        var textColor = (_active || IsHovered) ? Theme.White : Theme.SidebarText;

        if (_collapsed)
        {
            TextDraw.Draw(g, _page.Glyph, iconFont, ClientRectangle, iconColor, TextDraw.CenterMiddle);
            if (_page.BadgeCount > 0)
            {
                int dot = this.Px(7);
                using var dotBrush = new SolidBrush(Theme.SidebarAccentBar);
                g.FillEllipse(dotBrush, Width / 2 + this.Px(6), Height / 2 - this.Px(11), dot, dot);
            }

            return;
        }

        TextDraw.Draw(g, _page.Glyph, iconFont, new Rectangle(this.Px(12), 0, this.Px(22), Height), iconColor, TextDraw.CenterMiddle);

        int right = Width - this.Px(10);
        if (_page.BadgeCount > 0)
        {
            string count = _page.BadgeCount.ToString(CultureInfo.InvariantCulture);
            var badgeFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            var size = TextDraw.Measure(g, count, badgeFont);
            int badgeHeight = this.Px(20);
            int badgeWidth = Math.Max(this.Px(24), size.Width + this.Px(12));
            var badge = new Rectangle(right - badgeWidth, (Height - badgeHeight) / 2, badgeWidth, badgeHeight);
            Shapes.FillRounded(g, badge, this.PxF(Theme.Radius.Small), _active ? Theme.SidebarAccentBar : Theme.SidebarDivider);
            TextDraw.Draw(g, count, badgeFont, badge, _active ? Theme.Midnight : Theme.White, TextDraw.CenterMiddle);
            right = badge.Left - this.Px(6);
        }

        int textLeft = this.Px(44);
        TextDraw.Draw(g, _page.Title, Theme.GetFont(_active ? ThemeFont.NavActive : ThemeFont.Nav, this),
            new Rectangle(textLeft, 0, Math.Max(0, right - textLeft), Height), textColor);
    }

    public bool IsLabelTruncated()
    {
        if (_page is null || _collapsed || Width <= 0)
        {
            return false;
        }

        int right = Width - this.Px(10);
        if (_page.BadgeCount > 0)
        {
            string count = _page.BadgeCount.ToString(CultureInfo.InvariantCulture);
            var badgeSize = TextDraw.Measure(count, Theme.GetFont(ThemeFont.SmallSemibold, this));
            int badgeWidth = Math.Max(this.Px(24), badgeSize.Width + this.Px(12));
            right -= badgeWidth + this.Px(6);
        }

        int avail = Math.Max(0, right - this.Px(44));
        var font = Theme.GetFont(_active ? ThemeFont.NavActive : ThemeFont.Nav, this);
        return TextDraw.Measure(_page.Title, font).Width > avail;
    }
}

using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Bell icon button with an unread count badge.</summary>
public sealed class NotificationBell : InteractiveControl
{
    private int _unreadCount;

    public NotificationBell()
    {
        BackColor = Theme.Ivory;
        AccessibleRole = AccessibleRole.PushButton;
        UpdateAccessibleName();
    }

    [Category("Behavior"), DefaultValue(0)]
    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            _unreadCount = Math.Max(0, value);
            UpdateAccessibleName();
            Invalidate();
        }
    }

    private void UpdateAccessibleName() =>
        AccessibleName = _unreadCount > 0 ? $"Notifications, {_unreadCount} unread" : "Notifications";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var background = Parent?.BackColor ?? BackColor;
        g.Clear(background);
        GraphicsQuality.Apply(g);

        if (IsHovered)
        {
            using var hover = new SolidBrush(Theme.Beige);
            g.FillEllipse(hover, 0, 0, Width - 1, Height - 1);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, Width / 2f);
        }

        TextDraw.Draw(g, Glyphs.Notifications, Theme.GetFont(ThemeFont.Icon, this), ClientRectangle,
            Theme.TextPrimary, TextDraw.CenterMiddle);

        if (_unreadCount <= 0)
        {
            return;
        }

        string text = _unreadCount > 9 ? "9+" : _unreadCount.ToString(CultureInfo.InvariantCulture);
        var font = Theme.GetFont(ThemeFont.Micro, this);
        var size = TextDraw.Measure(g, text, font);
        int height = this.Px(16);
        int width = Math.Max(height, size.Width + this.Px(8));
        var badge = new Rectangle(Width / 2 + this.Px(1), this.Px(5), width, height);

        int ring = this.Px(2);
        Shapes.FillRounded(g, Rectangle.Inflate(badge, ring, ring), (height + ring * 2) / 2f, IsHovered ? Theme.Beige : background);
        Shapes.FillRounded(g, badge, height / 2f, Theme.AccentStrong);
        TextDraw.Draw(g, text, font, badge, Theme.White, TextDraw.CenterMiddle);
    }
}

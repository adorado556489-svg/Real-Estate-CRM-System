using RealEstate.desktop.Common;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Top bar: search (left), notifications and profile (right). Page titles live in the page content.
/// </summary>
public sealed class HeaderControl : UserControl
{
    private readonly SearchBox _search = new() { TabIndex = 0 };
    private readonly NotificationBell _notifications = new() { TabIndex = 1, UnreadCount = 1 };
    private readonly ProfileBadge _profile = new()
    {
        TabIndex = 2,
        DisplayName = AppInfo.UserDisplayName,
        Role = AppInfo.UserRole,
    };

    private int _separatorX = -1;

    public HeaderControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;
        AccessibleRole = AccessibleRole.ToolBar;
        AccessibleName = "Top bar";

        Controls.Add(_search);
        Controls.Add(_notifications);
        Controls.Add(_profile);
    }

    /// <summary>Moves keyboard focus to the search field (Ctrl+K).</summary>
    public void FocusSearch() => _search.FocusInput();

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);

        int centerY = Height / 2;
        int right = Width - this.Px(Theme.Spacing.Page);

        _profile.Size = new Size(this.Px(184), this.Px(44));
        _profile.Location = new Point(right - _profile.Width, centerY - _profile.Height / 2);
        right = _profile.Left - this.Px(14);

        _separatorX = right;
        right -= this.Px(14);

        _notifications.Size = new Size(this.Px(40), this.Px(40));
        _notifications.Location = new Point(right - _notifications.Width, centerY - _notifications.Height / 2);

        int searchLeft = this.Px(Theme.Spacing.Page);
        int maxSearchWidth = _notifications.Left - this.Px(24) - searchLeft;
        int searchWidth = Math.Min(Math.Clamp((int)(Width * 0.42f), this.Px(240), this.Px(440)), Math.Max(0, maxSearchWidth));
        _search.Bounds = new Rectangle(searchLeft, centerY - this.Px(20), searchWidth, this.Px(40));

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var pen = new Pen(Theme.Border);
        int centerY = Height / 2;

        if (_separatorX > 0)
        {
            g.DrawLine(pen, _separatorX, centerY - this.Px(14), _separatorX, centerY + this.Px(14));
        }

        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PerformLayout();
    }
}

using RealEstate.desktop.Services;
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
    private readonly ContextMenuStrip _profileMenu = new();
    private readonly ToolStripMenuItem _menuAccountItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _menuSignOutItem = new("Sign Out");

    private int _separatorX = -1;

    public HeaderControl()
    {
        SuspendLayout();
        try
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Theme.White;
            AccessibleRole = AccessibleRole.ToolBar;
            AccessibleName = "Top bar";

            _menuSignOutItem.Click += (_, _) => SignOutRequested?.Invoke(this, EventArgs.Empty);
            _profileMenu.Items.Add(_menuAccountItem);
            _profileMenu.Items.Add(new ToolStripSeparator());
            _profileMenu.Items.Add(_menuSignOutItem);

            _profile.Click += (_, _) =>
                _profileMenu.Show(_profile, new Point(0, _profile.Height));

            Controls.Add(_search);
            Controls.Add(_notifications);
            Controls.Add(_profile);
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    /// <summary>Raised when the user selects Sign Out from the profile menu.</summary>
    public event EventHandler? SignOutRequested;

    /// <summary>Updates the header badge with the active signed-in user's name and role.</summary>
    public void SetUser(string displayName, string role)
    {
        _profile.DisplayName = displayName;
        _profile.Role = role;
        _menuAccountItem.Text = string.IsNullOrWhiteSpace(role)
            ? displayName
            : $"{displayName} ({role})";
        PerformLayout();
    }

    /// <summary>Moves keyboard focus to the search field (Ctrl+K).</summary>
    public void FocusSearch() => _search.FocusInput();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _profileMenu.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_profile is null || _notifications is null || _search is null || Width <= 0 || Height <= 0)
        {
            return;
        }

        int centerY = Height / 2;
        int right = Width - this.Px(Theme.Spacing.Page);

        int profileW = Math.Min(_profile.GetRecommendedWidth(), Math.Max(this.Px(180), Width / 3));
        _profile.Size = new Size(profileW, this.Px(44));
        _profile.Location = new Point(right - _profile.Width, centerY - _profile.Height / 2);
        right = _profile.Left - this.Px(14);

        _separatorX = right;
        right -= this.Px(14);

        _notifications.Size = new Size(this.Px(40), this.Px(40));
        _notifications.Location = new Point(right - _notifications.Width, centerY - _notifications.Height / 2);

        int logoSize = this.Px(26);
        int logoLeft = this.Px(Theme.Spacing.Page);
        int searchLeft = logoLeft + logoSize + this.Px(12);
        int maxSearchWidth = _notifications.Left - this.Px(24) - searchLeft;
        int searchWidth = Math.Min(Math.Clamp((int)(Width * 0.42f), this.Px(240), this.Px(440)), Math.Max(0, maxSearchWidth));
        _search.Bounds = new Rectangle(searchLeft, centerY - this.Px(20), searchWidth, this.Px(40));

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int logoSize = this.Px(26);
        int logoLeft = this.Px(Theme.Spacing.Page);
        BrandLogo.Draw(g, new RectangleF(logoLeft, (Height - logoSize) / 2f, logoSize, logoSize));

        using var pen = new Pen(Theme.Divider);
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

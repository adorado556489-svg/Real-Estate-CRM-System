using System.ComponentModel;
using System.Drawing.Drawing2D;
using RealEstate.desktop.Services;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Left navigation organized in 3 zones: brand header with collapse toggle,
/// independently scrollable Workspace / Management / Insights groups,
/// and a fixed bottom System section (Settings + signed-in user &amp; Sign Out).
/// </summary>
public sealed class SidebarControl : UserControl
{
    private readonly List<NavButton> _buttons = [];
    private readonly List<(string Text, Rectangle Bounds)> _sectionHeaders = [];
    private readonly ToolTip _toolTip = new();

    private readonly BufferedPanel _navViewport = new();
    private readonly BufferedPanel _navCanvas = new();
    private readonly SidebarScrollBar _navScrollBar = new();
    private readonly SidebarIconButton _btnToggleCollapse = new();
    private readonly SidebarIconButton _btnSignOut = new();

    private bool _collapsed;
    private AppPage? _activePage;
    private string _userDisplayName = AppInfo.UserDisplayName;
    private string _userRole = AppInfo.UserRole;
    private string? _companyCode;
    private string _footerText = AppInfo.ApplicationName;

    private int _headerDividerY = -1;
    private int _bottomDividerY = -1;
    private int _accountRowTop = -1;
    private int _scrollOffset;
    private bool _layingOut;

    public SidebarControl()
    {
        SuspendLayout();
        try
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Theme.NavyTop;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "Main navigation";

            _btnToggleCollapse.Glyph = Glyphs.ChevronLeft;
            _btnToggleCollapse.AccessibleName = "Collapse navigation sidebar";
            _btnToggleCollapse.Click += (_, _) => CollapseToggled?.Invoke(this, EventArgs.Empty);

            _btnSignOut.Glyph = Glyphs.SignOut;
            _btnSignOut.AccessibleName = "Sign Out";
            _btnSignOut.Click += (_, _) => SignOutRequested?.Invoke(this, EventArgs.Empty);

            _navViewport.BackColor = Theme.NavyTop;
            _navViewport.Resize += (_, _) => UpdateScrollRange();
            _navViewport.MouseWheel += OnNavMouseWheel;

            _navCanvas.BackColor = Theme.NavyTop;
            _navCanvas.Location = Point.Empty;
            _navCanvas.Paint += OnNavCanvasPaint;
            _navCanvas.MouseWheel += OnNavMouseWheel;

            _navScrollBar.Visible = false;
            _navScrollBar.ValueChanged += (_, _) => SetScrollOffset(_navScrollBar.Value);

            _navViewport.Controls.Add(_navCanvas);
            _navViewport.Controls.Add(_navScrollBar);
            _navScrollBar.BringToFront();

            Controls.Add(_btnToggleCollapse);
            Controls.Add(_navViewport);
            Controls.Add(_btnSignOut);

            BuildButtons(PageCatalog.All);
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    /// <summary>Raised when the user activates a navigation item.</summary>
    public event EventHandler<AppPage>? NavigationRequested;

    /// <summary>Raised when the user clicks the sidebar collapse/expand button.</summary>
    public event EventHandler? CollapseToggled;

    /// <summary>Raised when the user activates Sign Out from the bottom account footer.</summary>
    public event EventHandler? SignOutRequested;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<AppPage> VisiblePages =>
        _buttons.Where(b => b.Page is not null).Select(b => b.Page!.Page).ToArray();

    /// <summary>Icon-only mode for narrow windows or manual collapse.</summary>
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
            PerformLayout();
            Invalidate(true);
        }
    }

    /// <summary>Rebuilds navigation items strictly for the authenticated user's role.</summary>
    public void ConfigureForRole(string? role)
    {
        BuildButtons(PageCatalog.GetForRole(role));
        if (_activePage.HasValue)
        {
            SetActive(_activePage.Value);
        }

        _scrollOffset = 0;
        PerformLayout();
        Invalidate(true);
    }

    /// <summary>Updates the signed-in user identity displayed near the bottom Sign Out action.</summary>
    public void SetUserInfo(string displayName, string role, string? companyCode = null)
    {
        _userDisplayName = string.IsNullOrWhiteSpace(displayName) ? AppInfo.UserDisplayName : displayName.Trim();
        _userRole = string.IsNullOrWhiteSpace(role) ? AppInfo.UserRole : role.Trim();
        _companyCode = string.IsNullOrWhiteSpace(companyCode) ? null : companyCode.Trim();
        UpdateFooterTooltips();
        Invalidate();
    }

    /// <summary>Sets the muted footer status line shown when the sidebar is expanded.</summary>
    public void SetSessionFooter(string text)
    {
        _footerText = string.IsNullOrWhiteSpace(text) ? AppInfo.ApplicationName : text;
        Invalidate();
    }

    public void SetActive(AppPage page)
    {
        _activePage = page;
        foreach (var button in _buttons)
        {
            bool isActive = button.Page?.Page == page;
            button.Active = isActive;
            if (isActive && button.Page is { PinnedToBottom: false })
            {
                EnsureButtonVisible(button);
            }
        }
    }

    private void BuildButtons(IReadOnlyList<PageInfo> pages)
    {
        SuspendLayout();
        try
        {
            foreach (var existing in _buttons)
            {
                _toolTip.SetToolTip(existing, null);
                existing.MouseWheel -= OnNavMouseWheel;
                existing.GotFocus -= OnNavButtonGotFocus;
                existing.Parent?.Controls.Remove(existing);
                existing.Dispose();
            }

            _buttons.Clear();

            int tabIndex = 1;
            foreach (var page in pages)
            {
                var button = new NavButton { Page = page, TabIndex = tabIndex++ };
                button.Click += (_, _) => NavigationRequested?.Invoke(this, page.Page);
                button.MouseWheel += OnNavMouseWheel;
                button.GotFocus += OnNavButtonGotFocus;
                _buttons.Add(button);

                if (page.PinnedToBottom)
                {
                    Controls.Add(button);
                }
                else
                {
                    _navCanvas.Controls.Add(button);
                }
            }

            _btnSignOut.TabIndex = tabIndex + 1;
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void OnNavButtonGotFocus(object? sender, EventArgs e)
    {
        if (sender is NavButton btn && btn.Page is { PinnedToBottom: false })
        {
            EnsureButtonVisible(btn);
        }
    }

    private void EnsureButtonVisible(Control control)
    {
        int viewportH = _navViewport.Height;
        if (viewportH <= 0)
        {
            return;
        }

        int pad = this.Px(6);
        int topInViewport = control.Top - _scrollOffset;
        int bottomInViewport = control.Bottom - _scrollOffset;

        if (topInViewport < pad)
        {
            SetScrollOffset(Math.Max(0, control.Top - pad));
        }
        else if (bottomInViewport > viewportH - pad)
        {
            SetScrollOffset(control.Bottom + pad - viewportH);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        OnNavMouseWheel(this, e);
    }

    private void OnNavMouseWheel(object? sender, MouseEventArgs e)
    {
        if (_navScrollBar.Maximum <= 0 || e.Delta == 0)
        {
            return;
        }

        int step = this.Px(36) * Math.Max(1, Math.Abs(e.Delta) / 120);
        int next = e.Delta < 0 ? _scrollOffset + step : _scrollOffset - step;
        SetScrollOffset(next);
    }

    private void SetScrollOffset(int offset)
    {
        int clamped = Math.Clamp(offset, 0, _navScrollBar.Maximum);
        if (clamped == _scrollOffset && _navCanvas.Top == -clamped)
        {
            return;
        }

        _scrollOffset = clamped;
        _navScrollBar.Value = clamped;
        _navCanvas.Top = -clamped;
        _navCanvas.Invalidate(true);
    }

    private void UpdateScrollRange()
    {
        int viewportH = _navViewport.Height;
        int contentH = _navCanvas.Height;
        _navScrollBar.Configure(contentH, viewportH);

        bool needScroll = _navScrollBar.Maximum > 0;
        if (_navScrollBar.Visible != needScroll)
        {
            _navScrollBar.Visible = needScroll;
        }

        _scrollOffset = Math.Clamp(_scrollOffset, 0, _navScrollBar.Maximum);
        _navScrollBar.Value = _scrollOffset;
        _navCanvas.Top = -_scrollOffset;
    }

    private void UpdateFooterTooltips()
    {
        _toolTip.SetToolTip(_btnToggleCollapse, _collapsed ? "Expand sidebar" : "Collapse sidebar");
        _toolTip.SetToolTip(
            _btnSignOut,
            _collapsed ? $"Sign Out \u2014 {_userDisplayName} ({_userRole})" : "Sign Out");

        if (_collapsed || _accountRowTop <= 0)
        {
            _toolTip.SetToolTip(this, null);
            return;
        }

        string secondaryLine = !string.IsNullOrWhiteSpace(_companyCode)
            ? $"{_userRole} \u00B7 {_companyCode}"
            : _footerText;
        string summary = string.IsNullOrWhiteSpace(secondaryLine)
            ? _userDisplayName
            : $"{_userDisplayName}\n{secondaryLine}";
        _toolTip.SetToolTip(this, summary);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_layingOut || Width <= 0 || Height <= 0)
        {
            return;
        }

        _layingOut = true;
        try
        {
            // Zone 1: Top Brand Header & Collapse Toggle
            int toggleSize = this.Px(28);
            int headerH;
            if (_collapsed)
            {
                headerH = this.Px(88);
                _btnToggleCollapse.Glyph = Glyphs.ChevronRight;
                _btnToggleCollapse.AccessibleName = "Expand navigation sidebar";
                _btnToggleCollapse.Bounds = new Rectangle((Width - toggleSize) / 2, this.Px(52), toggleSize, toggleSize);
            }
            else
            {
                headerH = this.Px(74);
                _btnToggleCollapse.Glyph = Glyphs.ChevronLeft;
                _btnToggleCollapse.AccessibleName = "Collapse navigation sidebar";
                _btnToggleCollapse.Bounds = new Rectangle(Math.Max(0, Width - this.Px(14) - toggleSize), this.Px(23), toggleSize, toggleSize);
            }

            _headerDividerY = headerH;

            // Zone 3: Fixed Bottom System Section (Settings + Signed-in User + Sign Out)
            int inset = this.Px(_collapsed ? 10 : 14);
            int fixedWidth = Math.Max(0, Width - 1 - inset * 2);
            int itemHeight = this.Px(40);
            int itemStep = this.Px(44);

            var pinned = _buttons.Where(b => b.Page is { PinnedToBottom: true }).ToList();
            int accountH = this.Px(_collapsed ? 48 : 54);
            int pinnedTotalH = pinned.Count > 0 ? pinned.Count * itemStep : 0;
            int bottomPad = this.Px(8);

            int bottomDividerCandidate = Height - bottomPad - accountH - this.Px(4) - pinnedTotalH - this.Px(8);
            _bottomDividerY = Math.Max(_headerDividerY + this.Px(4), bottomDividerCandidate);
            int pinnedStartY = _bottomDividerY + this.Px(8);
            _accountRowTop = pinnedStartY + pinnedTotalH + this.Px(4);

            int py = pinnedStartY;
            foreach (var button in pinned)
            {
                button.Bounds = new Rectangle(inset, py, fixedWidth, itemHeight);
                py += itemStep;
            }

            if (_collapsed)
            {
                int signOutSize = this.Px(34);
                _btnSignOut.Bounds = new Rectangle(
                    (Width - 1 - signOutSize) / 2,
                    _accountRowTop + (accountH - signOutSize) / 2,
                    signOutSize,
                    signOutSize);
            }
            else
            {
                int signOutSize = this.Px(30);
                _btnSignOut.Bounds = new Rectangle(
                    Math.Max(inset, Width - 1 - inset - signOutSize),
                    _accountRowTop + (accountH - signOutSize) / 2,
                    signOutSize,
                    signOutSize);
            }

            // Zone 2: Independently Scrollable Navigation List
            int viewportTop = _headerDividerY + this.Px(2);
            int viewportBottom = Math.Max(viewportTop, _bottomDividerY - this.Px(2));
            int viewportW = Math.Max(0, Width - 1);
            int viewportH = Math.Max(0, viewportBottom - viewportTop);
            _navViewport.Bounds = new Rectangle(0, viewportTop, viewportW, viewportH);

            int scrollBarW = this.Px(7);
            _navScrollBar.Bounds = new Rectangle(Math.Max(0, viewportW - scrollBarW - this.Px(2)), 0, scrollBarW, viewportH);

            LayoutNavCanvas(viewportW, viewportH, inset, itemHeight, itemStep, scrollBarW);

            foreach (var button in _buttons)
            {
                button.Collapsed = _collapsed;
                string? tip = _collapsed
                    ? button.Page?.Title
                    : (button.IsLabelTruncated() ? button.Page?.Title : null);
                _toolTip.SetToolTip(button, tip);
            }

            UpdateFooterTooltips();
            Invalidate();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private void LayoutNavCanvas(
        int viewportW,
        int viewportH,
        int inset,
        int itemHeight,
        int itemStep,
        int scrollBarW)
    {
        var mainButtons = _buttons.Where(b => b.Page is { PinnedToBottom: false }).ToList();

        int measureHeight = ComputeNavCanvasHeight(mainButtons, itemStep);
        bool willNeedScroll = measureHeight > viewportH;
        int rightReserve = willNeedScroll ? scrollBarW + this.Px(2) : 0;
        int buttonW = Math.Max(0, viewportW - inset * 2 - rightReserve);

        _sectionHeaders.Clear();
        int y = this.Px(8);
        int sectionHeaderH = this.Px(_collapsed ? 14 : 22);
        int sectionTextH = this.Px(_collapsed ? 10 : 18);
        int sectionGap = this.Px(_collapsed ? 8 : 16);
        string? currentSection = null;

        foreach (var button in mainButtons)
        {
            var page = button.Page!;
            if (!string.Equals(page.Section, currentSection, StringComparison.Ordinal))
            {
                if (currentSection is not null)
                {
                    y += sectionGap;
                }

                currentSection = page.Section;
                int headerLeft = _collapsed ? inset : inset + this.Px(8);
                int headerWidth = Math.Max(0, _collapsed ? buttonW : buttonW - this.Px(8));
                _sectionHeaders.Add((
                    Theme.Track(currentSection.ToUpperInvariant()),
                    new Rectangle(headerLeft, y, headerWidth, sectionTextH)));
                y += sectionHeaderH;
            }

            button.Bounds = new Rectangle(inset, y, buttonW, itemHeight);
            y += itemStep;
        }

        int finalHeight = Math.Max(viewportH, y + this.Px(6));
        _navCanvas.Bounds = new Rectangle(0, -_scrollOffset, viewportW, finalHeight);
        UpdateScrollRange();
        _navCanvas.Invalidate();
    }

    private int ComputeNavCanvasHeight(List<NavButton> mainButtons, int itemStep)
    {
        int y = this.Px(8);
        int sectionHeaderH = this.Px(_collapsed ? 14 : 22);
        int sectionGap = this.Px(_collapsed ? 8 : 16);
        string? currentSection = null;

        foreach (var button in mainButtons)
        {
            var page = button.Page!;
            if (!string.Equals(page.Section, currentSection, StringComparison.Ordinal))
            {
                if (currentSection is not null)
                {
                    y += sectionGap;
                }

                currentSection = page.Section;
                y += sectionHeaderH;
            }

            y += itemStep;
        }

        return y + this.Px(6);
    }

    private void PaintVerticalNavyGradient(Graphics g, Control target, int offsetY)
    {
        int totalW = Math.Max(1, Width);
        int totalH = Math.Max(1, Height);
        var gradRect = new Rectangle(0, -offsetY, totalW, totalH);
        using var gradient = new LinearGradientBrush(gradRect, Theme.NavyTop, Theme.NavyBottom, LinearGradientMode.Vertical);
        g.FillRectangle(gradient, target.ClientRectangle);
    }

    private void OnNavCanvasPaint(object? sender, PaintEventArgs e)
    {
        if (_navCanvas.Width <= 0 || _navCanvas.Height <= 0)
        {
            return;
        }

        var g = e.Graphics;
        int offsetY = _navViewport.Top + _navCanvas.Top;
        PaintVerticalNavyGradient(g, _navCanvas, offsetY);
        GraphicsQuality.Apply(g);

        using var dividerPen = new Pen(Theme.SidebarDivider);
        var captionFont = Theme.GetFont(ThemeFont.Micro, this);

        foreach (var (text, bounds) in _sectionHeaders)
        {
            if (_collapsed)
            {
                int midY = bounds.Top + bounds.Height / 2;
                int halfSpan = this.Px(12);
                int centerX = bounds.Left + bounds.Width / 2;
                g.DrawLine(dividerPen, centerX - halfSpan, midY, centerX + halfSpan, midY);
            }
            else
            {
                TextDraw.Draw(g, text, captionFont, bounds, Theme.SidebarTextMuted);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var g = e.Graphics;
        PaintVerticalNavyGradient(g, this, offsetY: 0);

        base.OnPaint(e);
        GraphicsQuality.Apply(g);

        // Brand emblem & copy
        int markSize = this.Px(_collapsed ? 30 : 32);
        int markLeft = _collapsed ? (Width - markSize) / 2 : this.Px(16);
        int markTop = _collapsed ? this.Px(14) : this.Px(21);
        BrandMark.Draw(g, this, new RectangleF(markLeft, markTop, markSize, markSize), Theme.BrandBlue, Theme.White);

        if (!_collapsed)
        {
            int brandLeft = this.Px(58);
            int brandRight = Math.Max(brandLeft, _btnToggleCollapse.Left - this.Px(6));
            int brandWidth = Math.Max(0, brandRight - brandLeft);
            TextDraw.Draw(g, AppInfo.BrandName, Theme.GetFont(ThemeFont.TableSemibold, this),
                new Rectangle(brandLeft, this.Px(19), brandWidth, this.Px(20)), Theme.White);
            TextDraw.Draw(g, AppInfo.BrandTagline, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(brandLeft, this.Px(39), brandWidth, this.Px(18)), Theme.SidebarTextMuted);
        }

        using var dividerPen = new Pen(Theme.SidebarDivider);
        int dividerInset = this.Px(_collapsed ? 12 : 16);

        if (_headerDividerY > 0)
        {
            g.DrawLine(dividerPen, dividerInset, _headerDividerY, Width - 1 - dividerInset, _headerDividerY);
        }

        if (_bottomDividerY > 0)
        {
            g.DrawLine(dividerPen, dividerInset, _bottomDividerY, Width - 1 - dividerInset, _bottomDividerY);
        }

        // Fixed bottom signed-in account summary (expanded)
        if (!_collapsed && _accountRowTop > 0)
        {
            int inset = this.Px(14);
            int badgeSize = this.Px(32);
            int badgeTop = _accountRowTop + (this.Px(54) - badgeSize) / 2;
            var badgeRect = new RectangleF(inset, badgeTop, badgeSize, badgeSize);

            using (var badgeBrush = new SolidBrush(Theme.SidebarItemActive))
            {
                g.FillEllipse(badgeBrush, badgeRect);
            }
            using (var ringPen = new Pen(Theme.SidebarAccentBar, 1f))
            {
                g.DrawEllipse(ringPen, badgeRect);
            }

            string initials = ExtractInitials(_userDisplayName);
            TextDraw.Draw(g, initials, Theme.GetFont(ThemeFont.SmallSemibold, this),
                Rectangle.Round(badgeRect), Theme.SidebarActiveIcon, TextDraw.CenterMiddle);

            int textLeft = inset + badgeSize + this.Px(10);
            int textRight = Math.Max(textLeft, _btnSignOut.Left - this.Px(6));
            int textW = Math.Max(0, textRight - textLeft);

            TextDraw.Draw(g, _userDisplayName, Theme.GetFont(ThemeFont.SmallSemibold, this),
                new Rectangle(textLeft, _accountRowTop + this.Px(8), textW, this.Px(18)), Theme.White);

            string secondaryLine = !string.IsNullOrWhiteSpace(_companyCode)
                ? $"{_userRole} \u00B7 {_companyCode}"
                : _footerText;
            TextDraw.Draw(g, secondaryLine, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(textLeft, _accountRowTop + this.Px(27), textW, this.Px(18)), Theme.SidebarTextMuted);
        }

        using var edgePen = new Pen(Theme.BrandNavy);
        g.DrawLine(edgePen, Width - 1, 0, Width - 1, Height);
    }

    private static string ExtractInitials(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "U";
        }

        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2)
        {
            return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
        }

        return char.ToUpperInvariant(parts[0][0]).ToString();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PerformLayout();
        Invalidate(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var existing in _buttons)
            {
                existing.MouseWheel -= OnNavMouseWheel;
                existing.GotFocus -= OnNavButtonGotFocus;
            }

            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class SidebarIconButton : InteractiveControl
    {
        private string _glyph = string.Empty;

        public SidebarIconButton()
        {
            BackColor = Theme.NavyTop;
            AccessibleRole = AccessibleRole.PushButton;
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Glyph
        {
            get => _glyph;
            set
            {
                _glyph = value ?? string.Empty;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }

            var g = e.Graphics;
            int hostW = Math.Max(Width, Parent?.Width ?? Width);
            int hostH = Math.Max(Height, Parent?.Height ?? Height);
            var gradRect = new Rectangle(-Left, -Top, hostW, hostH);
            using (var bg = new LinearGradientBrush(gradRect, Theme.NavyTop, Theme.NavyBottom, LinearGradientMode.Vertical))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            GraphicsQuality.Apply(g);

            float radius = this.PxF(Theme.Radius.Control);
            if (IsHovered)
            {
                Shapes.FillRounded(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), radius, Theme.SidebarItemHover);
            }

            if (IsFocusVisible)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, radius, Theme.SidebarAccentBar);
            }

            var iconColor = IsHovered ? Theme.White : Theme.SidebarTextMuted;
            TextDraw.Draw(g, _glyph, Theme.GetFont(ThemeFont.IconSmall, this), ClientRectangle, iconColor, TextDraw.CenterMiddle);
        }
    }

    private sealed class SidebarScrollBar : Control
    {
        private int _contentSize;
        private int _viewportSize;
        private int _value;
        private bool _hover;
        private bool _dragging;
        private int _dragOffset;

        public SidebarScrollBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            TabStop = false;
            BackColor = Theme.NavyTop;
            AccessibleRole = AccessibleRole.ScrollBar;
            AccessibleName = "Sidebar scroll";
        }

        public event EventHandler? ValueChanged;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Value
        {
            get => _value;
            set
            {
                int clamped = Math.Clamp(value, 0, Maximum);
                if (clamped != _value)
                {
                    _value = clamped;
                    Invalidate();
                }
            }
        }

        [Browsable(false)]
        public int Maximum => Math.Max(0, _contentSize - _viewportSize);

        public void Configure(int contentSize, int viewportSize)
        {
            _contentSize = Math.Max(0, contentSize);
            _viewportSize = Math.Max(0, viewportSize);
            _value = Math.Clamp(_value, 0, Maximum);
            Invalidate();
        }

        private Rectangle TrackBounds => new(0, this.Px(4), Width, Math.Max(0, Height - this.Px(8)));

        private Rectangle ThumbBounds
        {
            get
            {
                if (Maximum <= 0 || _contentSize <= 0)
                {
                    return Rectangle.Empty;
                }

                var track = TrackBounds;
                int thumbHeight = (int)Math.Min(track.Height, Math.Max(this.Px(28), (long)track.Height * _viewportSize / _contentSize));
                int travel = track.Height - thumbHeight;
                int top = track.Y + (int)((long)travel * _value / Maximum);
                int w = Math.Max(this.Px(4), Width - this.Px(2));
                return new Rectangle((Width - w) / 2, top, w, thumbHeight);
            }
        }

        private void SetValueFromUser(int value)
        {
            int clamped = Math.Clamp(value, 0, Maximum);
            if (clamped == _value)
            {
                return;
            }

            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Maximum <= 0)
            {
                return;
            }

            var thumb = ThumbBounds;
            if (e.Y >= thumb.Top && e.Y <= thumb.Bottom)
            {
                _dragging = true;
                _dragOffset = e.Y - thumb.Top;
                Capture = true;
                Invalidate();
            }
            else
            {
                SetValueFromUser(_value + (e.Y < thumb.Top ? -_viewportSize : _viewportSize));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging)
            {
                return;
            }

            var track = TrackBounds;
            int travel = track.Height - ThumbBounds.Height;
            if (travel > 0)
            {
                int newTop = e.Y - _dragOffset - track.Y;
                SetValueFromUser((int)((long)newTop * Maximum / travel));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0 || Maximum <= 0)
            {
                return;
            }

            var g = e.Graphics;
            int hostTop = Parent?.Top ?? 0;
            int hostH = Math.Max(Height, Parent?.Parent?.Height ?? Height);
            var gradRect = new Rectangle(0, -hostTop, Math.Max(1, Parent?.Width ?? Width), hostH);
            using (var bg = new LinearGradientBrush(gradRect, Theme.NavyTop, Theme.NavyBottom, LinearGradientMode.Vertical))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            var thumb = ThumbBounds;
            if (thumb.Width <= 0 || thumb.Height <= 0)
            {
                return;
            }

            GraphicsQuality.Apply(g);
            Color thumbColor = (_hover || _dragging) ? Theme.SidebarScrollThumbHover : Theme.SidebarScrollThumb;
            Shapes.FillRounded(g, thumb, thumb.Width / 2f, thumbColor);
        }
    }
}

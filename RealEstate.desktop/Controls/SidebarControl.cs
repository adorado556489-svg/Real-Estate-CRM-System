using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Left navigation: brand, sectioned items from <see cref="PageCatalog"/>, Settings pinned to the bottom
/// above the footer. Supports an icon-only collapsed mode.
/// </summary>
public sealed class SidebarControl : UserControl
{
    private readonly List<NavButton> _buttons = [];
    private readonly List<(string Text, Rectangle Bounds)> _sectionHeaders = [];
    private readonly ToolTip _toolTip = new();
    private bool _collapsed;
    private AppPage? _activePage;
    private string _footerText = AppInfo.ApplicationName;
    private int _bottomDividerY = -1;
    private int _footerTop = -1;

    public SidebarControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Beige;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = "Main navigation";

        BuildButtons(PageCatalog.All);
    }

    /// <summary>Raised when the user activates a navigation item.</summary>
    public event EventHandler<AppPage>? NavigationRequested;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<AppPage> VisiblePages =>
        _buttons.Where(b => b.Page is not null).Select(b => b.Page!.Page).ToArray();

    /// <summary>Icon-only mode for narrow windows.</summary>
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
            Invalidate();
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

        PerformLayout();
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
            button.Active = button.Page?.Page == page;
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
                Controls.Remove(existing);
                existing.Dispose();
            }

            _buttons.Clear();

            int tabIndex = 0;
            foreach (var page in pages)
            {
                var button = new NavButton { Page = page, TabIndex = tabIndex++ };
                button.Click += (_, _) => NavigationRequested?.Invoke(this, page.Page);
                _buttons.Add(button);
                Controls.Add(button);
            }
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);

        _sectionHeaders.Clear();
        int inset = this.Px(_collapsed ? 10 : 12);
        int width = Math.Max(0, Width - inset * 2);
        int itemHeight = this.Px(40);
        int step = this.Px(42);
        int y = this.Px(96);
        string? section = null;

        foreach (var button in _buttons.Where(b => b.Page is { PinnedToBottom: false }))
        {
            var page = button.Page!;
            if (page.Section != section)
            {
                if (section is not null)
                {
                    y += this.Px(12);
                }

                section = page.Section;
                _sectionHeaders.Add((Theme.Track(section.ToUpperInvariant()),
                    new Rectangle(inset + this.Px(10), y, Math.Max(0, width - this.Px(10)), this.Px(22))));
                y += this.Px(26);
            }

            button.Bounds = new Rectangle(inset, y, width, itemHeight);
            y += step;
        }

        var pinned = _buttons.Where(b => b.Page is { PinnedToBottom: true }).ToList();
        _footerTop = Height - this.Px(_collapsed ? 12 : 44);
        int pinnedTop = Math.Max(_footerTop - pinned.Count * step - this.Px(4), y + this.Px(22));
        _bottomDividerY = pinnedTop - this.Px(10);

        foreach (var button in pinned)
        {
            button.Bounds = new Rectangle(inset, pinnedTop, width, itemHeight);
            pinnedTop += step;
        }

        foreach (var button in _buttons)
        {
            button.Collapsed = _collapsed;
            _toolTip.SetToolTip(button, _collapsed ? button.Page?.Title : null);
        }

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        // Brand
        int markSize = this.Px(32);
        int markLeft = _collapsed ? (Width - markSize) / 2 : this.Px(18);
        var mark = new Rectangle(markLeft, this.Px(26), markSize, markSize);
        Shapes.FillRounded(g, mark, this.PxF(Theme.Radius.Control), Theme.Accent);
        TextDraw.Draw(g, Glyphs.Properties, Theme.GetFont(ThemeFont.IconSmall, this), mark, Theme.White, TextDraw.CenterMiddle);

        if (!_collapsed)
        {
            int brandLeft = this.Px(62);
            int brandWidth = Math.Max(0, Width - brandLeft - this.Px(12));
            TextDraw.Draw(g, AppInfo.BrandName, Theme.GetFont(ThemeFont.TableSemibold, this),
                new Rectangle(brandLeft, this.Px(24), brandWidth, this.Px(20)), Theme.TextPrimary);
            TextDraw.Draw(g, AppInfo.BrandTagline, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(brandLeft, this.Px(44), brandWidth, this.Px(18)), Theme.TextSecondary);
        }

        using var dividerPen = new Pen(Theme.Border);
        int dividerInset = this.Px(_collapsed ? 12 : 24);
        g.DrawLine(dividerPen, dividerInset, this.Px(80), Width - dividerInset, this.Px(80));

        var captionFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        foreach (var (text, bounds) in _sectionHeaders)
        {
            if (_collapsed)
            {
                int midY = bounds.Top + bounds.Height / 2;
                g.DrawLine(dividerPen, Width / 2 - this.Px(12), midY, Width / 2 + this.Px(12), midY);
            }
            else
            {
                TextDraw.Draw(g, text, captionFont, bounds, Theme.TextSecondary);
            }
        }

        if (_bottomDividerY > 0)
        {
            g.DrawLine(dividerPen, dividerInset, _bottomDividerY, Width - dividerInset, _bottomDividerY);
        }

        if (!_collapsed && _footerTop > 0)
        {
            TextDraw.Draw(g, _footerText, Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(this.Px(30), _footerTop + this.Px(12), Math.Max(0, Width - this.Px(48)), this.Px(20)),
                Theme.TextSecondary);
        }

        g.DrawLine(dividerPen, Width - 1, 0, Width - 1, Height);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PerformLayout();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}

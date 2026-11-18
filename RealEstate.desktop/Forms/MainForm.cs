using RealEstate.desktop.Common;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;
using RealEstate.desktop.Views;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Application shell: sidebar navigation, top bar and a content host that swaps page views.
/// The sidebar collapses to icons on narrow windows; Ctrl+K focuses search.
/// </summary>
public partial class MainForm : Form
{
    private readonly Dictionary<AppPage, Control> _views = [];

    public MainForm()
    {
        InitializeComponent();

        Text = AppInfo.ApplicationName;
        sidebar.NavigationRequested += (_, page) => Navigate(page);

        UpdateResponsiveLayout();
        Navigate(AppPage.Dashboard);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.K))
        {
            header.FocusSearch();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateResponsiveLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateResponsiveLayout();
    }

    private void UpdateResponsiveLayout()
    {
        if (sidebar is null || header is null)
        {
            return;
        }

        bool collapse = ClientSize.Width < this.Px(Theme.Metrics.SidebarCollapseBelow);
        int sidebarWidth = this.Px(collapse ? Theme.Metrics.SidebarCollapsed : Theme.Metrics.SidebarExpanded);
        int headerHeight = this.Px(Theme.Metrics.HeaderHeight);

        sidebar.Collapsed = collapse;
        if (sidebar.Width != sidebarWidth)
        {
            sidebar.Width = sidebarWidth;
        }

        if (header.Height != headerHeight)
        {
            header.Height = headerHeight;
        }
    }

    private void Navigate(AppPage page)
    {
        var info = PageCatalog.Get(page);
        sidebar.SetActive(page);

        if (!_views.TryGetValue(page, out var view))
        {
            view = CreateView(info);
            view.Dock = DockStyle.Fill;
            _views[page] = view;
        }

        if (contentHost.Controls.Count == 1 && contentHost.Controls[0] == view)
        {
            return;
        }

        contentHost.SuspendLayout();
        contentHost.Controls.Clear();
        contentHost.Controls.Add(view);
        contentHost.ResumeLayout(true);
    }

    private Control CreateView(PageInfo info)
    {
        if (info.Page == AppPage.Dashboard)
        {
            var dashboard = new DashboardView();
            dashboard.NavigationRequested += (_, page) => Navigate(page);
            return dashboard;
        }

        return new PlaceholderView { Page = info };
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Cached views that are not currently hosted are not disposed by the form.
        foreach (var view in _views.Values.Where(v => v.Parent is null))
        {
            view.Dispose();
        }

        base.OnFormClosed(e);
    }
}

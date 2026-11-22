using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Services;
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
    private readonly CrmApiClient _apiClient;
    private readonly UserSession _session;
    private string? _configuredSidebarRole;
    private bool _isLoggingOut;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AppPage CurrentPage { get; private set; }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool LogoutRequested { get; private set; }

    public MainForm(CrmApiClient apiClient, UserSession session)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        if (!_session.IsAuthenticated || _session.User is null || _session.Company is null)
        {
            throw new InvalidOperationException("An authenticated user session is required to open MainForm.");
        }

        InitializeComponent();

        ApplySessionHeaderAndSidebar();

        header.SignOutRequested += OnSignOutRequested;
        _session.SessionChanged += OnSessionChanged;
        _session.SessionExpiredOrUnauthorized += OnSessionExpiredOrUnauthorized;
        sidebar.NavigationRequested += (_, page) => Navigate(page);

        UpdateResponsiveLayout();
        Navigate(AppPage.Dashboard);
    }

    private void ApplySessionHeaderAndSidebar()
    {
        if (!_session.IsAuthenticated || _session.User is null || _session.Company is null)
        {
            return;
        }

        Text = $"{AppInfo.ApplicationName} — {_session.Company.CompanyName}";
        string displayName = string.IsNullOrWhiteSpace(_session.User.FullName)
            ? _session.User.Email
            : _session.User.FullName;
        string role = _session.Role ?? string.Empty;

        header.SetUser(displayName, role);
        if (!string.Equals(_configuredSidebarRole, role, StringComparison.OrdinalIgnoreCase))
        {
            sidebar.ConfigureForRole(role);
            _configuredSidebarRole = role;
        }

        sidebar.SetSessionFooter($"{_session.Company.CompanyCode}  ·  {role}");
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

    public bool Navigate(AppPage page)
    {
        if (!PageCatalog.CanAccess(page, _session.Role))
        {
            return false;
        }

        var info = PageCatalog.Get(page);
        CurrentPage = page;
        sidebar.SetActive(page);

        if (!_views.TryGetValue(page, out var view))
        {
            view = CreateView(info);
            view.Dock = DockStyle.Fill;
            _views[page] = view;
        }

        if (contentHost.Controls.Count == 1 && contentHost.Controls[0] == view)
        {
            return true;
        }

        contentHost.SuspendLayout();
        contentHost.Controls.Clear();
        contentHost.Controls.Add(view);
        contentHost.ResumeLayout(true);
        return true;
    }

    private Control CreateView(PageInfo info)
    {
        if (info.Page == AppPage.Dashboard)
        {
            var dashboard = new DashboardView(_apiClient);
            dashboard.NavigationRequested += (_, page) => Navigate(page);
            return dashboard;
        }

        if (info.Page == AppPage.Properties)
        {
            return new PropertiesView(_apiClient);
        }

        if (info.Page == AppPage.Leads)
        {
            return new LeadsView(_apiClient);
        }

        if (info.Page == AppPage.FollowUps)
        {
            return new FollowUpsView(_apiClient);
        }

        if (info.Page == AppPage.Appointments)
        {
            return new AppointmentsView(_apiClient);
        }

        if (info.Page == AppPage.Sales)
        {
            return new SalesView(_apiClient);
        }

        if (info.Page == AppPage.Agents && _session.IsAdmin)
        {
            return new AgentsUsersView(_apiClient);
        }

        if (info.Page == AppPage.Settings)
        {
            var settingsView = new SettingsView(_apiClient);
            settingsView.ReauthenticationRequested += OnSettingsReauthenticationRequested;
            settingsView.ActiveTenantDatabaseChanged += OnActiveTenantDatabaseChanged;
            return settingsView;
        }

        return new PlaceholderView { Page = info };
    }

    private void OnSignOutRequested(object? sender, EventArgs e) => Logout();

    private void OnSettingsReauthenticationRequested(object? sender, EventArgs e) => Logout();

    private void OnActiveTenantDatabaseChanged(object? sender, EventArgs e)
    {
        AppPage[] tenantScopedPages =
        [
            AppPage.Dashboard,
            AppPage.Properties,
            AppPage.Leads,
            AppPage.FollowUps,
            AppPage.Appointments,
            AppPage.Sales,
        ];

        foreach (AppPage page in tenantScopedPages)
        {
            if (_views.Remove(page, out var view))
            {
                if (view.Parent == contentHost)
                {
                    contentHost.Controls.Remove(view);
                }

                view.Dispose();
            }
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || _isLoggingOut || !_session.IsAuthenticated)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed && !_isLoggingOut && _session.IsAuthenticated)
                {
                    ApplySessionHeaderAndSidebar();
                }
            });
            return;
        }

        ApplySessionHeaderAndSidebar();
    }

    private void OnSessionExpiredOrUnauthorized(object? sender, EventArgs e)
    {
        if (IsDisposed || _isLoggingOut)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => HandleExpiredSession());
            return;
        }

        HandleExpiredSession();
    }

    private void HandleExpiredSession()
    {
        if (IsDisposed || _isLoggingOut)
        {
            return;
        }

        _isLoggingOut = true;
        MessageBox.Show(
            this,
            "Your session has expired or is no longer valid. Please sign in again.",
            AppInfo.ApplicationName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);

        _session.Clear();
        LogoutRequested = true;
        Close();
    }

    public void Logout()
    {
        if (_isLoggingOut)
        {
            return;
        }

        _isLoggingOut = true;
        _session.Clear();
        LogoutRequested = true;
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        header.SignOutRequested -= OnSignOutRequested;
        _session.SessionChanged -= OnSessionChanged;
        _session.SessionExpiredOrUnauthorized -= OnSessionExpiredOrUnauthorized;

        if (_views.TryGetValue(AppPage.Settings, out var cachedSettings) && cachedSettings is SettingsView settingsView)
        {
            settingsView.ReauthenticationRequested -= OnSettingsReauthenticationRequested;
            settingsView.ActiveTenantDatabaseChanged -= OnActiveTenantDatabaseChanged;
        }

        // Cached views that are not currently hosted are not disposed by the form.
        foreach (var view in _views.Values.Where(v => v.Parent is null))
        {
            view.Dispose();
        }

        base.OnFormClosed(e);
    }
}

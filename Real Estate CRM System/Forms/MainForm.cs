using System.ComponentModel;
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
    private bool? _userCollapsedPreference;
    private bool? _lastNarrowWindow;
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
        BrandLogo.ApplyWindowIcon(this);
        BackColor = Theme.Canvas;
        contentHost.BackColor = Theme.Canvas;

        ApplySessionHeaderAndSidebar();

        header.SignOutRequested += OnSignOutRequested;
        _session.SessionChanged += OnSessionChanged;
        _session.SessionExpiredOrUnauthorized += OnSessionExpiredOrUnauthorized;
        sidebar.NavigationRequested += OnSidebarNavigationRequested;
        sidebar.CollapseToggled += OnSidebarCollapseToggled;
        sidebar.SignOutRequested += OnSignOutRequested;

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

        if (!PageCatalog.CanAccess(AppPage.Agents, role) && _views.Remove(AppPage.Agents, out var agentsView))
        {
            if (agentsView.Parent == contentHost)
            {
                contentHost.Controls.Remove(agentsView);
            }

            if (!agentsView.IsDisposed)
            {
                agentsView.Dispose();
            }

            if (CurrentPage == AppPage.Agents)
            {
                Navigate(AppPage.Dashboard);
            }
        }

        if (!PageCatalog.CanAccess(AppPage.DocumentReview, role) && _views.Remove(AppPage.DocumentReview, out var docReviewView))
        {
            if (docReviewView.Parent == contentHost)
            {
                contentHost.Controls.Remove(docReviewView);
            }

            if (!docReviewView.IsDisposed)
            {
                docReviewView.Dispose();
            }

            if (CurrentPage == AppPage.DocumentReview)
            {
                Navigate(AppPage.Dashboard);
            }
        }

        if (!PageCatalog.CanAccess(AppPage.AuditLogs, role) && _views.Remove(AppPage.AuditLogs, out var auditLogsView))
        {
            if (auditLogsView.Parent == contentHost)
            {
                contentHost.Controls.Remove(auditLogsView);
            }

            if (!auditLogsView.IsDisposed)
            {
                auditLogsView.Dispose();
            }

            if (CurrentPage == AppPage.AuditLogs)
            {
                Navigate(AppPage.Dashboard);
            }
        }

        sidebar.SetUserInfo(displayName, role, _session.Company.CompanyCode);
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

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ClampBoundsToWorkingArea();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateResponsiveLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ClampBoundsToWorkingArea();
        UpdateResponsiveLayout();
        if (contentHost.Controls.Count == 1)
        {
            contentHost.Controls[0].PerformLayout();
            contentHost.Controls[0].Invalidate(true);
        }
    }

    private void ClampBoundsToWorkingArea()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        if (MinimumSize.Width > wa.Width || MinimumSize.Height > wa.Height)
        {
            MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
        }

        if (WindowState == FormWindowState.Normal && (Width > wa.Width || Height > wa.Height))
        {
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
        }
    }

    private void UpdateResponsiveLayout()
    {
        if (sidebar is null || header is null)
        {
            return;
        }

        bool isNarrow = ClientSize.Width < this.Px(Theme.Metrics.SidebarCollapseBelow);
        if (_lastNarrowWindow != isNarrow)
        {
            _lastNarrowWindow = isNarrow;
            _userCollapsedPreference = isNarrow ? true : null;
        }

        bool collapse = _userCollapsedPreference ?? isNarrow;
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
        if (IsDisposed || Disposing || _isLoggingOut || !_session.IsAuthenticated)
        {
            return false;
        }

        if (!PageCatalog.CanAccess(page, _session.Role))
        {
            return false;
        }

        var info = PageCatalog.Get(page);

        if (!_views.TryGetValue(page, out var view) || view.IsDisposed)
        {
            if (view is DashboardView oldDashboard)
            {
                oldDashboard.NavigationRequested -= OnDashboardNavigationRequested;
            }
            else if (view is LeadsView oldLeads)
            {
                oldLeads.LeadConverted -= OnLeadConverted;
            }
            else if (view is CustomersView oldCustomers)
            {
                oldCustomers.NavigateToLeadRequested -= OnCustomerNavigateToLeadRequested;
            }
            else if (view is ArchivedRecordsView oldArchived)
            {
                oldArchived.RecordRestored -= OnArchivedRecordRestored;
            }
            else if (view is PaymentsView oldPayments)
            {
                oldPayments.PaymentChanged -= OnPaymentChanged;
            }

            view = CreateView(info);
            view.Dock = DockStyle.Fill;
            _views[page] = view;
        }
        else if (view is ArchivedRecordsView existingArchived)
        {
            _ = existingArchived.LoadArchivedRecordsAsync();
        }
        else if (view is CustomersView existingCustomers)
        {
            _ = existingCustomers.LoadCustomersAsync();
        }
        else if (view is PaymentsView existingPayments)
        {
            _ = existingPayments.LoadPaymentsAsync();
        }
        else if (view is CommissionsView existingCommissions)
        {
            _ = existingCommissions.LoadAllAsync();
        }
        else if (view is LoyaltyView existingLoyalty)
        {
            _ = existingLoyalty.LoadActiveTabAsync();
        }
        else if (view is ReportsView existingReports)
        {
            _ = existingReports.LoadReportsAsync();
        }
        else if (view is DocumentReviewView existingDocReview)
        {
            _ = existingDocReview.LoadQueueAsync();
        }
        else if (view is AuditLogsView existingAuditLogs)
        {
            _ = existingAuditLogs.LoadAuditLogsAsync();
        }

        CurrentPage = page;
        sidebar.SetActive(page);

        if (contentHost.Controls.Count == 1 && contentHost.Controls[0] == view)
        {
            return true;
        }

        contentHost.SuspendLayout();
        contentHost.Controls.Clear();
        contentHost.Controls.Add(view);
        view.PerformLayout();
        contentHost.ResumeLayout(true);
        return true;
    }

    private Control CreateView(PageInfo info)
    {
        if (info.Page == AppPage.Dashboard)
        {
            var dashboard = new DashboardView(_apiClient);
            dashboard.NavigationRequested += OnDashboardNavigationRequested;
            return dashboard;
        }

        if (info.Page == AppPage.Properties)
        {
            return new PropertiesView(_apiClient);
        }

        if (info.Page == AppPage.Leads)
        {
            var leadsView = new LeadsView(_apiClient);
            leadsView.LeadConverted += OnLeadConverted;
            return leadsView;
        }

        if (info.Page == AppPage.Customers)
        {
            var customersView = new CustomersView(_apiClient);
            customersView.NavigateToLeadRequested += OnCustomerNavigateToLeadRequested;
            return customersView;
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

        if (info.Page == AppPage.Payments)
        {
            var paymentsView = new PaymentsView(_apiClient);
            paymentsView.PaymentChanged += OnPaymentChanged;
            return paymentsView;
        }

        if (info.Page == AppPage.Commissions)
        {
            return new CommissionsView(_apiClient);
        }

        if (info.Page == AppPage.Loyalty)
        {
            return new LoyaltyView(_apiClient);
        }

        if (info.Page == AppPage.Reports)
        {
            return new ReportsView(_apiClient);
        }

        if (info.Page == AppPage.ArchivedRecords)
        {
            var archivedView = new ArchivedRecordsView(_apiClient);
            archivedView.RecordRestored += OnArchivedRecordRestored;
            return archivedView;
        }

        if (info.Page == AppPage.Agents && _session.IsAdmin)
        {
            return new AgentsUsersView(_apiClient);
        }

        if (info.Page == AppPage.DocumentReview && _session.IsAdmin)
        {
            return new DocumentReviewView(_apiClient);
        }

        if (info.Page == AppPage.AuditLogs && _session.IsAdmin)
        {
            return new AuditLogsView(_apiClient);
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

    private void OnSidebarNavigationRequested(object? sender, AppPage page) => Navigate(page);

    private void OnSidebarCollapseToggled(object? sender, EventArgs e)
    {
        _userCollapsedPreference = !sidebar.Collapsed;
        UpdateResponsiveLayout();
    }

    private void OnDashboardNavigationRequested(object? sender, AppPage page) => Navigate(page);

    private void OnSignOutRequested(object? sender, EventArgs e) => Logout();

    private void OnSettingsReauthenticationRequested(object? sender, EventArgs e) => Logout();

    private void OnArchivedRecordRestored(object? sender, ArchivedRecordRestoredEventArgs e)
    {
        if (IsDisposed || _isLoggingOut || !_session.IsAuthenticated)
        {
            return;
        }

        if (e.Module == ArchivedModules.Properties &&
            _views.TryGetValue(AppPage.Properties, out var propView) &&
            propView is PropertiesView propertiesView &&
            !propertiesView.IsDisposed)
        {
            _ = propertiesView.LoadPropertiesAsync(selectPropertyIdAfterLoad: e.RecordId);
        }
        else if (e.Module == ArchivedModules.Leads &&
            _views.TryGetValue(AppPage.Leads, out var leadViewObj) &&
            leadViewObj is LeadsView leadsView &&
            !leadsView.IsDisposed)
        {
            _ = leadsView.LoadLeadsAsync(selectLeadIdAfterLoad: e.RecordId);
        }
        else if (e.Module == ArchivedModules.SalesOpportunities &&
            _views.TryGetValue(AppPage.Sales, out var salesViewObj) &&
            salesViewObj is SalesView salesView &&
            !salesView.IsDisposed)
        {
            _ = salesView.LoadOpportunitiesAsync(selectOppIdAfterLoad: e.RecordId);
        }
        else if (e.Module == ArchivedModules.Offers &&
            _views.TryGetValue(AppPage.Sales, out var offerSalesObj) &&
            offerSalesObj is SalesView offerSalesView &&
            !offerSalesView.IsDisposed)
        {
            _ = offerSalesView.LoadOpportunitiesAsync(
                selectOppIdAfterLoad: e.ParentRecordId,
                selectOfferIdAfterLoad: e.RecordId);
        }

        if (_views.TryGetValue(AppPage.Dashboard, out var dashObj) &&
            dashObj is DashboardView dashboard &&
            !dashboard.IsDisposed)
        {
            _ = dashboard.LoadDashboardAsync();
        }

        if ((e.Module == ArchivedModules.Leads || e.Module == ArchivedModules.Properties) &&
            _views.TryGetValue(AppPage.Appointments, out var apptObj) &&
            apptObj is AppointmentsView appointments &&
            !appointments.IsDisposed)
        {
            _ = appointments.LoadAppointmentsAsync();
        }

        if (e.Module == ArchivedModules.Leads &&
            _views.TryGetValue(AppPage.FollowUps, out var fuObj) &&
            fuObj is FollowUpsView followUps &&
            !followUps.IsDisposed)
        {
            _ = followUps.LoadAgendaAsync();
        }
    }

    private void OnLeadConverted(object? sender, CustomerDto e)
    {
        if (IsDisposed || _isLoggingOut || !_session.IsAuthenticated)
        {
            return;
        }

        if (_views.TryGetValue(AppPage.Customers, out var custObj) &&
            custObj is CustomersView customersView &&
            !customersView.IsDisposed)
        {
            _ = customersView.LoadCustomersAsync(selectCustomerIdAfterLoad: e.CustomerId);
        }

        if (_views.TryGetValue(AppPage.Dashboard, out var dashObj) &&
            dashObj is DashboardView dashboard &&
            !dashboard.IsDisposed)
        {
            _ = dashboard.LoadDashboardAsync();
        }
    }

    private void OnPaymentChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || _isLoggingOut || !_session.IsAuthenticated)
        {
            return;
        }

        if (_views.TryGetValue(AppPage.Dashboard, out var dashObj) &&
            dashObj is DashboardView dashboard &&
            !dashboard.IsDisposed)
        {
            _ = dashboard.LoadDashboardAsync();
        }
    }

    private void OnCustomerNavigateToLeadRequested(object? sender, int leadId)
    {
        if (IsDisposed || _isLoggingOut || !_session.IsAuthenticated || leadId <= 0)
        {
            return;
        }

        if (Navigate(AppPage.Leads) &&
            _views.TryGetValue(AppPage.Leads, out var leadViewObj) &&
            leadViewObj is LeadsView leadsView &&
            !leadsView.IsDisposed)
        {
            _ = leadsView.LoadLeadsAsync(selectLeadIdAfterLoad: leadId);
        }
    }

    private void OnActiveTenantDatabaseChanged(object? sender, EventArgs e)
    {
        AppPage[] tenantScopedPages =
        [
            AppPage.Dashboard,
            AppPage.Properties,
            AppPage.Leads,
            AppPage.Customers,
            AppPage.FollowUps,
            AppPage.Appointments,
            AppPage.Sales,
            AppPage.Payments,
            AppPage.Commissions,
            AppPage.Reports,
            AppPage.DocumentReview,
            AppPage.ArchivedRecords,
            AppPage.AuditLogs,
        ];

        foreach (AppPage page in tenantScopedPages)
        {
            if (_views.Remove(page, out var view))
            {
                if (view is DashboardView dashboard)
                {
                    dashboard.NavigationRequested -= OnDashboardNavigationRequested;
                }
                else if (view is LeadsView leads)
                {
                    leads.LeadConverted -= OnLeadConverted;
                }
                else if (view is CustomersView customers)
                {
                    customers.NavigateToLeadRequested -= OnCustomerNavigateToLeadRequested;
                }
                else if (view is PaymentsView payments)
                {
                    payments.PaymentChanged -= OnPaymentChanged;
                }
                else if (view is ArchivedRecordsView archived)
                {
                    archived.RecordRestored -= OnArchivedRecordRestored;
                }

                if (view.Parent == contentHost)
                {
                    contentHost.Controls.Remove(view);
                }

                if (!view.IsDisposed)
                {
                    view.Dispose();
                }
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
        sidebar.NavigationRequested -= OnSidebarNavigationRequested;
        sidebar.CollapseToggled -= OnSidebarCollapseToggled;
        sidebar.SignOutRequested -= OnSignOutRequested;
        _session.SessionChanged -= OnSessionChanged;
        _session.SessionExpiredOrUnauthorized -= OnSessionExpiredOrUnauthorized;

        if (_views.TryGetValue(AppPage.Dashboard, out var cachedDashboard) && cachedDashboard is DashboardView dashboardView)
        {
            dashboardView.NavigationRequested -= OnDashboardNavigationRequested;
        }

        if (_views.TryGetValue(AppPage.Leads, out var cachedLeads) && cachedLeads is LeadsView leadsView)
        {
            leadsView.LeadConverted -= OnLeadConverted;
        }

        if (_views.TryGetValue(AppPage.Customers, out var cachedCustomers) && cachedCustomers is CustomersView customersView)
        {
            customersView.NavigateToLeadRequested -= OnCustomerNavigateToLeadRequested;
        }

        if (_views.TryGetValue(AppPage.Payments, out var cachedPayments) && cachedPayments is PaymentsView paymentsView)
        {
            paymentsView.PaymentChanged -= OnPaymentChanged;
        }

        if (_views.TryGetValue(AppPage.ArchivedRecords, out var cachedArchived) && cachedArchived is ArchivedRecordsView archivedView)
        {
            archivedView.RecordRestored -= OnArchivedRecordRestored;
        }

        if (_views.TryGetValue(AppPage.Settings, out var cachedSettings) && cachedSettings is SettingsView settingsView)
        {
            settingsView.ReauthenticationRequested -= OnSettingsReauthenticationRequested;
            settingsView.ActiveTenantDatabaseChanged -= OnActiveTenantDatabaseChanged;
        }

        // Cached views that are not currently hosted are not disposed by the form.
        foreach (var view in _views.Values.Where(v => v.Parent is null && !v.IsDisposed))
        {
            view.Dispose();
        }

        base.OnFormClosed(e);
    }
}

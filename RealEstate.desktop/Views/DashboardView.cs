using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Models;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware CRM Dashboard powered by GET /companies/{companyId}/databases/{companyDatabaseId}/dashboard/summary.
/// Displays company-wide metrics for Admin users and ownership-scoped metrics for Agent users.
/// </summary>
public sealed class DashboardView : UserControl, IScrollHost
{
    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _title = new();
    private readonly SecondaryButton _btnRefresh = new() { Text = "Refresh", Glyph = Glyphs.Refresh };
    private readonly PrimaryButton _btnPrimaryAction = new();

    private readonly Panel _statusBanner = new() { Visible = false };
    private readonly Label _lblStatus = new();
    private readonly SecondaryButton _btnRetry = new() { Text = "Retry", Visible = false };

    private readonly BufferedTableLayoutPanel _kpiTable = new();
    private readonly List<KpiCard> _kpiCards = [];

    private readonly CardPanel _portfolioCard = new() { ContentInset = Theme.Metrics.CardInset };
    private readonly CardPanel _pipelineCard = new() { ContentInset = Theme.Metrics.CardInset };
    private readonly BreakdownListControl _portfolioBreakdown = new();
    private readonly BreakdownListControl _pipelineBreakdown = new();

    private readonly CardPanel _interactionsCard = new() { ContentInset = 12 };
    private readonly CardPanel _viewingsCard = new() { ContentInset = 12 };
    private readonly Label _lblInteractionsEmpty = CreateEmptyLabel("No recent customer interactions recorded.");
    private readonly Label _lblViewingsEmpty = CreateEmptyLabel("No upcoming viewing appointments scheduled.");
    private readonly List<ActivityRow> _interactionRows = [];
    private readonly List<AppointmentRow> _appointmentRows = [];

    private DashboardSummaryDto? _lastSummary;
    private int _kpiColumns;
    private bool _layingOut;
    private bool _isLoading;
    private int _scrollOffset;

    public DashboardView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        SuspendLayout();

        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;
        AutoScroll = false;
        DoubleBuffered = true;
        AccessibleName = "Dashboard";

        _viewport.Dock = DockStyle.Fill;
        _viewport.BackColor = Theme.Ivory;
        _viewport.Resize += (_, _) => SyncCanvasToViewport();

        _scrollBar.Dock = DockStyle.Right;
        _scrollBar.Width = this.Px(12);
        _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

        _canvas.Location = Point.Empty;
        _canvas.BackColor = Theme.Ivory;
        _canvas.Layout += (_, _) => LayoutCanvas();

        BuildTitleAndActions();
        BuildStatusBanner();
        BuildKpis();
        BuildBreakdownCards();
        BuildActivityAndViewingsCards();

        _canvas.Controls.AddRange([
            _title,
            _btnRefresh,
            _btnPrimaryAction,
            _statusBanner,
            _kpiTable,
            _portfolioCard,
            _pipelineCard,
            _interactionsCard,
            _viewingsCard,
        ]);

        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport);
        Controls.Add(_scrollBar);
        AttachFocusTracking(_canvas);

        ResumeLayout(false);

        ApplyLoadingPlaceholders();
    }

    /// <summary>Raised when a dashboard element asks to open another page.</summary>
    public event EventHandler<AppPage>? NavigationRequested;

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadDashboardAsync();
        }
    }

    public async Task LoadDashboardAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        _btnRefresh.Enabled = false;
        _btnRetry.Enabled = false;
        ShowStatusBanner("Loading dashboard summary...", isError: false, showRetry: false);

        try
        {
            var summary = await _api.GetDashboardSummaryAsync(_viewCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _lastSummary = summary;
            HideStatusBanner();
            ApplyDashboardSummary(summary);
            LayoutCanvas();
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View is being disposed; ignore cancellation.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (_lastSummary is null)
            {
                ApplyUnavailablePlaceholders();
            }

            ShowStatusBanner(ex.Message, isError: true, showRetry: true);
        }
        catch (Exception)
        {
            if (_lastSummary is null)
            {
                ApplyUnavailablePlaceholders();
            }

            ShowStatusBanner(
                "An unexpected error occurred while loading the dashboard. Please retry.",
                isError: true,
                showRetry: true);
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnRetry.Enabled = true;
            }
        }
    }

    /// <inheritdoc />
    public void ScrollByWheel(int wheelDelta)
    {
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines <= 0
            ? _viewport.ClientSize.Height
            : lines * this.Px(20);
        SetScrollOffset(_scrollOffset - (int)(wheelDelta / 120f * step));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollByWheel(e.Delta);
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _scrollBar.Width = this.Px(12);
        _canvas.PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _viewCts.Cancel();
            _viewCts.Dispose();
            ClearInteractionRows();
            ClearAppointmentRows();
        }

        base.Dispose(disposing);
    }

    private void Navigate(AppPage page) => NavigationRequested?.Invoke(this, page);

    private void BuildTitleAndActions()
    {
        bool isAdmin = _api.Session.IsAdmin;
        var user = _api.Session.User;

        string firstName = !string.IsNullOrWhiteSpace(user?.FirstName)
            ? user.FirstName.Trim()
            : (!string.IsNullOrWhiteSpace(user?.FullName)
                ? user.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]
                : (user?.Email ?? "User"));

        string companyName = _api.Session.Company?.CompanyName ?? "Company Workspace";
        string roleScope = isAdmin ? "Company Overview (Admin)" : "My Workspace (Agent)";

        _title.Title = $"{GetGreeting()}, {firstName}.";
        _title.Subtitle = $"{Formatters.LongDay(DateTime.Today)}  ·  {companyName}  ·  {roleScope}";

        _btnRefresh.TabIndex = 0;
        _btnRefresh.Click += async (_, _) => await LoadDashboardAsync();

        if (isAdmin)
        {
            _btnPrimaryAction.Text = "Properties";
            _btnPrimaryAction.Glyph = Glyphs.Properties;
            _btnPrimaryAction.Click += (_, _) => Navigate(AppPage.Properties);
        }
        else
        {
            _btnPrimaryAction.Text = "My Leads";
            _btnPrimaryAction.Glyph = Glyphs.Leads;
            _btnPrimaryAction.Click += (_, _) => Navigate(AppPage.Leads);
        }

        _btnPrimaryAction.TabIndex = 1;
    }

    private void BuildStatusBanner()
    {
        _lblStatus.AutoSize = false;
        _lblStatus.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblStatus.BackColor = Color.Transparent;

        _btnRetry.Click += async (_, _) => await LoadDashboardAsync();

        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);
    }

    private void BuildKpis()
    {
        _kpiTable.BackColor = Theme.Ivory;
        _kpiTable.Margin = Padding.Empty;
        _kpiTable.AccessibleName = "Key metrics";

        bool isAdmin = _api.Session.IsAdmin;
        AppPage[] targets = isAdmin
            ? [
                AppPage.Properties,
                AppPage.Leads,
                AppPage.Sales,
                AppPage.Sales,
                AppPage.FollowUps,
                AppPage.Appointments,
            ]
            : [
                AppPage.Leads,
                AppPage.Sales,
                AppPage.Sales,
                AppPage.FollowUps,
                AppPage.Appointments,
                AppPage.Properties,
            ];

        for (int i = 0; i < targets.Length; i++)
        {
            AppPage target = targets[i];
            var card = new KpiCard
            {
                Dock = DockStyle.Fill,
                TabIndex = i + 2,
                DeltaDirection = DeltaDirection.Neutral,
            };
            card.Click += (_, _) => Navigate(target);
            _kpiCards.Add(card);
        }

        SetKpiColumns(3);
    }

    private void BuildBreakdownCards()
    {
        bool isAdmin = _api.Session.IsAdmin;

        _portfolioCard.Title = isAdmin ? "Portfolio & Lead Breakdown" : "Available Listings & My Leads";
        _portfolioCard.Subtitle = isAdmin
            ? "Active properties by listing status and leads by status"
            : "Approved listings and active leads assigned to you";
        _portfolioCard.ActionText = "View leads";
        _portfolioCard.ActionClicked += (_, _) => Navigate(AppPage.Leads);
        _portfolioBreakdown.Dock = DockStyle.Fill;
        _portfolioCard.Controls.Add(_portfolioBreakdown);

        _pipelineCard.Title = isAdmin ? "Sales Pipeline & Follow-Ups" : "My Pipeline & Follow-Ups";
        _pipelineCard.Subtitle = isAdmin
            ? "Opportunity stages, deal outcomes, and pending follow-ups"
            : "Your sales opportunities, closed outcomes, and follow-up workload";
        _pipelineCard.ActionText = "Open agenda";
        _pipelineCard.ActionClicked += (_, _) => Navigate(AppPage.FollowUps);
        _pipelineBreakdown.Dock = DockStyle.Fill;
        _pipelineCard.Controls.Add(_pipelineBreakdown);
    }

    private void BuildActivityAndViewingsCards()
    {
        bool isAdmin = _api.Session.IsAdmin;

        _interactionsCard.Title = isAdmin ? "Recent Customer Interactions" : "My Recent Interactions";
        _interactionsCard.Subtitle = isAdmin
            ? "Latest interactions across active company leads"
            : "Latest interactions for your assigned leads";
        _interactionsCard.ActionText = "View leads";
        _interactionsCard.ActionClicked += (_, _) => Navigate(AppPage.Leads);
        _lblInteractionsEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
        _lblInteractionsEmpty.Dock = DockStyle.Fill;
        _interactionsCard.Controls.Add(_lblInteractionsEmpty);

        _viewingsCard.Title = isAdmin ? "Upcoming Appointments" : "My Upcoming Appointments";
        _viewingsCard.Subtitle = isAdmin
            ? "Next scheduled company property viewings"
            : "Your next scheduled property viewings";
        _viewingsCard.ActionText = "View schedule";
        _viewingsCard.ActionClicked += (_, _) => Navigate(AppPage.Appointments);
        _lblViewingsEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
        _lblViewingsEmpty.Dock = DockStyle.Fill;
        _viewingsCard.Controls.Add(_lblViewingsEmpty);
    }

    private void ApplyLoadingPlaceholders() => ApplyEmptyStatusPlaceholders("Loading...", "Loading summary breakdown...");

    private void ApplyUnavailablePlaceholders() => ApplyEmptyStatusPlaceholders("Unavailable", "Summary unavailable.");

    private void ApplyEmptyStatusPlaceholders(string kpiStatus, string breakdownStatus)
    {
        bool isAdmin = _api.Session.IsAdmin;

        if (isAdmin)
        {
            SetCard(0, "Total Properties", "—", string.Empty, kpiStatus, Glyphs.Properties);
            SetCard(1, "Total Leads", "—", string.Empty, kpiStatus, Glyphs.Leads);
            SetCard(2, "Active Opportunities", "—", string.Empty, kpiStatus, Glyphs.Sales);
            SetCard(3, "Won Sales Value", "—", string.Empty, kpiStatus, Glyphs.Commissions);
            SetCard(4, "Pending Follow-Ups", "—", string.Empty, kpiStatus, Glyphs.FollowUps);
            SetCard(5, "Upcoming Appointments", "—", string.Empty, kpiStatus, Glyphs.Appointments);
        }
        else
        {
            SetCard(0, "My Leads", "—", string.Empty, kpiStatus, Glyphs.Leads);
            SetCard(1, "My Opportunities", "—", string.Empty, kpiStatus, Glyphs.Sales);
            SetCard(2, "My Won Sales Value", "—", string.Empty, kpiStatus, Glyphs.Commissions);
            SetCard(3, "My Pending Follow-Ups", "—", string.Empty, kpiStatus, Glyphs.FollowUps);
            SetCard(4, "My Appointments", "—", string.Empty, kpiStatus, Glyphs.Appointments);
            SetCard(5, "Available Properties", "—", string.Empty, kpiStatus, Glyphs.Properties);
        }

        _portfolioBreakdown.SetPlaceholder(breakdownStatus);
        _pipelineBreakdown.SetPlaceholder(breakdownStatus);
        _lblInteractionsEmpty.Visible = true;
        _lblViewingsEmpty.Visible = true;
    }

    private void ApplyDashboardSummary(DashboardSummaryDto summary)
    {
        bool isAdmin = _api.Session.IsAdmin;
        var properties = summary.Properties ?? new DashboardPropertiesSummaryDto();
        var leads = summary.Leads ?? new DashboardLeadsSummaryDto();
        var opportunities = summary.SalesOpportunities ?? new DashboardSalesOpportunitiesSummaryDto();
        var followUps = summary.FollowUpSummary ?? new DashboardFollowUpSummaryDto();
        var appointments = summary.UpcomingAppointments ?? Array.Empty<DashboardUpcomingAppointmentItemDto>();
        var interactions = summary.RecentInteractions ?? Array.Empty<DashboardRecentInteractionItemDto>();

        string leadTypeFooter = FormatLeadTypeSummary(leads.ByType);
        string opportunityFooter = $"{opportunities.WonCount.ToString("N0", CultureInfo.InvariantCulture)} won  ·  {opportunities.LostCount.ToString("N0", CultureInfo.InvariantCulture)} lost";
        string followUpFooter = $"{followUps.OverduePendingCount.ToString("N0", CultureInfo.InvariantCulture)} overdue  ·  {followUps.DueTodayCount.ToString("N0", CultureInfo.InvariantCulture)} due today";
        string nextApptFooter = appointments.Count > 0
            ? $"Next: {FormatUtcDayTime(appointments[0].ScheduledStartAt)}"
            : "No upcoming scheduled viewings";

        if (isAdmin)
        {
            int pendingApproval = properties.PendingApprovalCount ?? 0;
            SetCard(
                0,
                "Total Properties",
                properties.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                pendingApproval.ToString("N0", CultureInfo.InvariantCulture),
                "pending approval",
                Glyphs.Properties);

            SetCard(
                1,
                "Total Leads",
                leads.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                leadTypeFooter,
                Glyphs.Leads);

            SetCard(
                2,
                "Active Opportunities",
                opportunities.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                opportunityFooter,
                Glyphs.Sales);

            SetCard(
                3,
                "Won Sales Value",
                Formatters.CompactCurrency(opportunities.WonTotalValue),
                opportunities.WonCount.ToString("N0", CultureInfo.InvariantCulture),
                "closed won",
                Glyphs.Commissions);

            SetCard(
                4,
                "Pending Follow-Ups",
                followUps.PendingCount.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                followUpFooter,
                Glyphs.FollowUps);

            SetCard(
                5,
                "Upcoming Appointments",
                appointments.Count.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                nextApptFooter,
                Glyphs.Appointments);
        }
        else
        {
            SetCard(
                0,
                "My Leads",
                leads.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                leadTypeFooter,
                Glyphs.Leads);

            SetCard(
                1,
                "My Opportunities",
                opportunities.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                opportunityFooter,
                Glyphs.Sales);

            SetCard(
                2,
                "My Won Sales Value",
                Formatters.CompactCurrency(opportunities.WonTotalValue),
                opportunities.WonCount.ToString("N0", CultureInfo.InvariantCulture),
                "closed won",
                Glyphs.Commissions);

            SetCard(
                3,
                "My Pending Follow-Ups",
                followUps.PendingCount.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                followUpFooter,
                Glyphs.FollowUps);

            SetCard(
                4,
                "My Appointments",
                appointments.Count.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                nextApptFooter,
                Glyphs.Appointments);

            SetCard(
                5,
                "Available Properties",
                properties.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                FormatListingStatusSummary(properties.ByListingStatus),
                Glyphs.Properties);
        }

        // Populate Breakdown Cards
        var propertyItems = properties.ByListingStatus
            .Select(x => (x.Key, x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        if (isAdmin && properties.PendingApprovalCount.HasValue &&
            !properties.ByListingStatus.Any(x => string.Equals(x.Key, "PendingReview", StringComparison.OrdinalIgnoreCase)))
        {
            propertyItems.Add(("Pending Approval", properties.PendingApprovalCount.Value.ToString("N0", CultureInfo.InvariantCulture)));
        }

        var leadStatusItems = leads.ByStatus
            .Select(x => (x.Key, x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        var leadTypeItems = leads.ByType
            .Select(x => (x.Key, x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        _portfolioBreakdown.SetSections([
            ("PROPERTIES BY LISTING STATUS", propertyItems, "No active properties recorded."),
            ("LEADS BY STATUS", leadStatusItems, isAdmin ? "No active leads recorded." : "No active leads assigned."),
            ("LEADS BY TYPE", leadTypeItems, "No active leads by type."),
        ]);

        var stageItems = opportunities.ByStage
            .Select(x => (x.Key, x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        var outcomeItems = new List<(string Label, string Value)>
        {
            ("Won Opportunities", opportunities.WonCount.ToString("N0", CultureInfo.InvariantCulture)),
            ("Lost Opportunities", opportunities.LostCount.ToString("N0", CultureInfo.InvariantCulture)),
            ("Total Won Value", Formatters.Currency(opportunities.WonTotalValue)),
        };

        var followUpItems = new List<(string Label, string Value)>
        {
            ("Pending", followUps.PendingCount.ToString("N0", CultureInfo.InvariantCulture)),
            ("Overdue Pending (UTC)", followUps.OverduePendingCount.ToString("N0", CultureInfo.InvariantCulture)),
            ("Due Today (UTC)", followUps.DueTodayCount.ToString("N0", CultureInfo.InvariantCulture)),
        };

        _pipelineBreakdown.SetSections([
            ("OPPORTUNITIES BY STAGE", stageItems, "No active sales opportunities."),
            ("DEAL OUTCOMES", outcomeItems, string.Empty),
            ("FOLLOW-UP WORKLOAD", followUpItems, string.Empty),
        ]);

        // Populate Recent Interactions
        BindRecentInteractions(interactions);

        // Populate Upcoming Appointments
        BindUpcomingAppointments(appointments);
    }

    private void BindRecentInteractions(IReadOnlyList<DashboardRecentInteractionItemDto> interactions)
    {
        ClearInteractionRows();

        if (interactions.Count == 0)
        {
            _lblInteractionsEmpty.Visible = true;
            return;
        }

        _lblInteractionsEmpty.Visible = false;
        var localNow = DateTime.Now;

        for (int i = 0; i < interactions.Count; i++)
        {
            var item = interactions[i];
            var row = new ActivityRow
            {
                Dock = DockStyle.Top,
                ShowDivider = i < interactions.Count - 1,
            };

            string leadDisplay = string.IsNullOrWhiteSpace(item.LeadFullName) ? item.LeadCode : item.LeadFullName;
            string detail = BuildInteractionDetail(item);
            row.Bind(leadDisplay, detail, UtcToLocal(item.InteractionDate), item.InteractionType, localNow);
            _interactionRows.Add(row);
        }

        for (int i = _interactionRows.Count - 1; i >= 0; i--)
        {
            _interactionsCard.Controls.Add(_interactionRows[i]);
        }
    }

    private void BindUpcomingAppointments(IReadOnlyList<DashboardUpcomingAppointmentItemDto> appointments)
    {
        ClearAppointmentRows();

        if (appointments.Count == 0)
        {
            _lblViewingsEmpty.Visible = true;
            return;
        }

        _lblViewingsEmpty.Visible = false;

        for (int i = 0; i < appointments.Count; i++)
        {
            var item = appointments[i];
            var row = new AppointmentRow
            {
                Dock = DockStyle.Top,
                ShowDivider = i < appointments.Count - 1,
                TabIndex = i,
            };

            string leadDisplay = string.IsNullOrWhiteSpace(item.LeadFullName) ? item.LeadCode : item.LeadFullName;
            string detail = $"{item.PropertyName} ({item.PropertyCode})  ·  {item.Status}";
            row.BindDetail(UtcToLocal(item.ScheduledStartAt), leadDisplay, detail, emphasize: i == 0);
            row.Click += (_, _) => Navigate(AppPage.Appointments);
            _appointmentRows.Add(row);
        }

        for (int i = _appointmentRows.Count - 1; i >= 0; i--)
        {
            _viewingsCard.Controls.Add(_appointmentRows[i]);
        }
    }

    private void ClearInteractionRows()
    {
        foreach (var row in _interactionRows)
        {
            _interactionsCard.Controls.Remove(row);
            row.Dispose();
        }

        _interactionRows.Clear();
    }

    private void ClearAppointmentRows()
    {
        foreach (var row in _appointmentRows)
        {
            _viewingsCard.Controls.Remove(row);
            row.Dispose();
        }

        _appointmentRows.Clear();
    }

    private void SetCard(
        int index,
        string title,
        string value,
        string deltaText,
        string deltaPeriod,
        string glyph)
    {
        if (index < 0 || index >= _kpiCards.Count)
        {
            return;
        }

        var card = _kpiCards[index];
        card.Title = title;
        card.Value = value;
        card.DeltaText = deltaText;
        card.DeltaPeriod = deltaPeriod;
        card.DeltaDirection = DeltaDirection.Neutral;
        card.Glyph = glyph;
    }

    private void ShowStatusBanner(string message, bool isError, bool showRetry)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Beige;
        _btnRetry.Visible = showRetry;
        _statusBanner.Visible = true;
        LayoutCanvas();
    }

    private void HideStatusBanner()
    {
        if (!_statusBanner.Visible)
        {
            return;
        }

        _statusBanner.Visible = false;
        _btnRetry.Visible = false;
        _lblStatus.Text = string.Empty;
        LayoutCanvas();
    }

    private void SetKpiColumns(int columns)
    {
        if (_kpiColumns == columns || _kpiCards.Count == 0)
        {
            return;
        }

        _kpiColumns = columns;
        int rows = (_kpiCards.Count + columns - 1) / columns;

        _kpiTable.SuspendLayout();
        _kpiTable.Controls.Clear();
        _kpiTable.ColumnStyles.Clear();
        _kpiTable.RowStyles.Clear();
        _kpiTable.ColumnCount = columns;
        _kpiTable.RowCount = rows;

        for (int c = 0; c < columns; c++)
        {
            _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        }

        for (int r = 0; r < rows; r++)
        {
            _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
        }

        for (int i = 0; i < _kpiCards.Count; i++)
        {
            _kpiTable.Controls.Add(_kpiCards[i], i % columns, i / columns);
        }

        _kpiTable.ResumeLayout(true);
    }

    private void LayoutCanvas()
    {
        if (_layingOut)
        {
            return;
        }

        _layingOut = true;
        try
        {
            int pad = this.Px(Theme.Spacing.Page);
            int gap = this.Px(Theme.Spacing.Large);
            int half = gap / 2;
            int width = Math.Max(0, _canvas.ClientSize.Width - pad * 2);
            int x = pad;
            int y = this.Px(24);

            // 1. Title row
            int titleHeight = this.Px(64);
            int primaryWidth = this.Px(140);
            int refreshWidth = this.Px(108);
            int buttonsWidth = primaryWidth + refreshWidth + this.Px(10);
            _title.Bounds = new Rectangle(x, y, Math.Max(0, width - buttonsWidth - gap), titleHeight);
            _btnRefresh.Bounds = new Rectangle(x + width - buttonsWidth, y + this.Px(12), refreshWidth, this.Px(40));
            _btnPrimaryAction.Bounds = new Rectangle(_btnRefresh.Right + this.Px(10), y + this.Px(12), primaryWidth, this.Px(40));
            y += titleHeight + this.Px(14);

            // 2. Status banner (loading / error)
            if (_statusBanner.Visible)
            {
                int bannerH = this.Px(46);
                _statusBanner.Bounds = new Rectangle(x, y, width, bannerH);
                int retryW = _btnRetry.Visible ? this.Px(84) : 0;
                int bannerPad = this.Px(12);
                if (_btnRetry.Visible)
                {
                    _btnRetry.Bounds = new Rectangle(width - bannerPad - retryW, this.Px(7), retryW, this.Px(32));
                }

                _lblStatus.Bounds = new Rectangle(
                    bannerPad,
                    this.Px(4),
                    Math.Max(0, width - bannerPad * 2 - (retryW > 0 ? retryW + this.Px(10) : 0)),
                    bannerH - this.Px(8));
                _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
                y += bannerH + this.Px(14);
            }

            // 3. KPI grid (3 cols wide, 2 cols compact)
            bool compact = width < this.Px(Theme.Metrics.CompactBreakpoint);
            SetKpiColumns(compact ? 2 : 3);
            int kpiRows = (_kpiCards.Count + _kpiColumns - 1) / Math.Max(1, _kpiColumns);
            int kpiHeight = this.Px(124);
            foreach (var card in _kpiCards)
            {
                card.Margin = new Padding(half);
            }

            _kpiTable.Bounds = new Rectangle(x - half, y - half, width + gap, kpiRows * (kpiHeight + gap));
            y += kpiRows * (kpiHeight + gap) + this.Px(4);

            // 4. Portfolio & pipeline breakdown cards
            int cardHeader = this.Px(Theme.Metrics.CardHeader);
            int cardBottom = this.Px(Theme.Metrics.CardBottomInset);
            int portfolioH = cardHeader + _portfolioBreakdown.NaturalHeight + cardBottom;
            int pipelineH = cardHeader + _pipelineBreakdown.NaturalHeight + cardBottom;
            int breakdownHeight = Math.Max(Math.Max(portfolioH, pipelineH), this.Px(220));

            if (compact)
            {
                _portfolioCard.Bounds = new Rectangle(x, y, width, portfolioH);
                y += portfolioH + gap;
                _pipelineCard.Bounds = new Rectangle(x, y, width, pipelineH);
                y += pipelineH + gap;
            }
            else
            {
                int halfWidth = (width - gap) / 2;
                _portfolioCard.Bounds = new Rectangle(x, y, halfWidth, breakdownHeight);
                _pipelineCard.Bounds = new Rectangle(x + halfWidth + gap, y, width - halfWidth - gap, breakdownHeight);
                y += breakdownHeight + gap;
            }

            // 5. Recent interactions & upcoming appointments
            int rowHeight = this.Px(Theme.Metrics.ListRowHeight);
            foreach (var row in _interactionRows)
            {
                row.Height = rowHeight;
            }

            foreach (var row in _appointmentRows)
            {
                row.Height = rowHeight;
            }

            int interactionsBodyH = Math.Max(this.Px(110), _interactionRows.Count * rowHeight);
            int viewingsBodyH = Math.Max(this.Px(110), _appointmentRows.Count * rowHeight);
            int listCardHeight = cardHeader + Math.Max(interactionsBodyH, viewingsBodyH) + cardBottom;

            if (compact)
            {
                int h1 = cardHeader + interactionsBodyH + cardBottom;
                int h2 = cardHeader + viewingsBodyH + cardBottom;
                _interactionsCard.Bounds = new Rectangle(x, y, width, h1);
                y += h1 + gap;
                _viewingsCard.Bounds = new Rectangle(x, y, width, h2);
                y += h2 + this.Px(Theme.Spacing.Page);
            }
            else
            {
                int halfWidth = (width - gap) / 2;
                _interactionsCard.Bounds = new Rectangle(x, y, halfWidth, listCardHeight);
                _viewingsCard.Bounds = new Rectangle(x + halfWidth + gap, y, width - halfWidth - gap, listCardHeight);
                y += listCardHeight + this.Px(Theme.Spacing.Page);
            }

            if (_canvas.Height != y)
            {
                _canvas.Height = y;
            }

            UpdateScrollRange();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private void SyncCanvasToViewport()
    {
        int width = _viewport.ClientSize.Width;
        if (_canvas.Width != width)
        {
            _canvas.Width = width;
        }

        UpdateScrollRange();
    }

    private void UpdateScrollRange()
    {
        int viewportHeight = _viewport.ClientSize.Height;
        _scrollBar.Configure(_canvas.Height, viewportHeight);
        SetScrollOffset(_scrollOffset);
    }

    private void SetScrollOffset(int offset)
    {
        int maximum = Math.Max(0, _canvas.Height - _viewport.ClientSize.Height);
        _scrollOffset = Math.Clamp(offset, 0, maximum);
        if (_canvas.Top != -_scrollOffset)
        {
            _canvas.Top = -_scrollOffset;
        }

        _scrollBar.Value = _scrollOffset;
    }

    private void AttachFocusTracking(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            child.GotFocus += (sender, _) =>
            {
                if (sender is Control focused)
                {
                    EnsureVisible(focused);
                }
            };
            AttachFocusTracking(child);
        }
    }

    private void EnsureVisible(Control control)
    {
        int top = 0;
        Control? current = control;
        while (current is not null && current != _canvas)
        {
            top += current.Top;
            current = current.Parent;
        }

        if (current is null)
        {
            return;
        }

        int margin = this.Px(16);
        int bottom = top + control.Height;
        int viewportHeight = _viewport.ClientSize.Height;

        if (top - margin < _scrollOffset)
        {
            SetScrollOffset(top - margin);
        }
        else if (bottom + margin > _scrollOffset + viewportHeight)
        {
            SetScrollOffset(Math.Min(top - margin, bottom + margin - viewportHeight));
        }
    }

    private static Label CreateEmptyLabel(string text) => new()
    {
        Text = text,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.TextSecondary,
        BackColor = Theme.White,
        Visible = false,
    };

    private static string BuildInteractionDetail(DashboardRecentInteractionItemDto item)
    {
        string subject = string.IsNullOrWhiteSpace(item.Subject)
            ? item.InteractionType
            : item.Subject.Trim();

        return string.IsNullOrWhiteSpace(item.Outcome)
            ? $"{item.LeadCode}  ·  {subject}"
            : $"{subject}  ·  Outcome: {item.Outcome.Trim()}";
    }

    private static string FormatLeadTypeSummary(IReadOnlyList<DashboardCategoryCountDto> byType)
    {
        if (byType.Count == 0)
        {
            return "No active leads";
        }

        return string.Join("  ·  ", byType.Select(x => $"{x.Count.ToString("N0", CultureInfo.InvariantCulture)} {x.Key}"));
    }

    private static string FormatListingStatusSummary(IReadOnlyList<DashboardCategoryCountDto> byStatus)
    {
        if (byStatus.Count == 0)
        {
            return "No active approved listings";
        }

        return string.Join("  ·  ", byStatus.Select(x => $"{x.Count.ToString("N0", CultureInfo.InvariantCulture)} {x.Key}"));
    }

    private static string FormatUtcDayTime(DateTime utcValue)
    {
        DateTime local = UtcToLocal(utcValue);
        return $"{local.ToString("MMM d", Formatters.Culture)}, {Formatters.Time(local)}";
    }

    private static DateTime UtcToLocal(DateTime utcValue)
    {
        DateTime specified = utcValue.Kind == DateTimeKind.Utc
            ? utcValue
            : DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
        return specified.ToLocalTime();
    }

    private static string GetGreeting() => DateTime.Now.Hour switch
    {
        < 12 => "Good morning",
        < 18 => "Good afternoon",
        _ => "Good evening",
    };

    /// <summary>
    /// Lightweight owner-drawn key/value summary list rendered cleanly inside a Dashboard CardPanel.
    /// </summary>
    private sealed class BreakdownListControl : Control
    {
        private readonly List<(string SectionHeader, List<(string Label, string Value)> Items, string EmptyText)> _sections = [];
        private string _placeholderText = "Loading summary breakdown...";

        public BreakdownListControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            TabStop = false;
            BackColor = Theme.White;
        }

        public int NaturalHeight
        {
            get
            {
                if (_sections.Count == 0)
                {
                    return this.Px(96);
                }

                int total = 0;
                for (int s = 0; s < _sections.Count; s++)
                {
                    if (s > 0)
                    {
                        total += this.Px(12);
                    }

                    total += this.Px(22); // Section caption
                    int rowCount = Math.Max(1, _sections[s].Items.Count);
                    total += rowCount * this.Px(28);
                }

                return total + this.Px(4);
            }
        }

        public void SetPlaceholder(string text)
        {
            _sections.Clear();
            _placeholderText = text ?? string.Empty;
            Invalidate();
        }

        public void SetSections(
            IReadOnlyList<(string SectionHeader, IReadOnlyList<(string Label, string Value)> Items, string EmptyText)> sections)
        {
            _sections.Clear();
            foreach (var (header, items, emptyText) in sections)
            {
                _sections.Add((header, items.ToList(), emptyText));
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);
            GraphicsQuality.Apply(g);

            if (_sections.Count == 0)
            {
                TextDraw.Draw(
                    g,
                    _placeholderText,
                    Theme.GetFont(ThemeFont.Small, this),
                    ClientRectangle,
                    Theme.TextSecondary,
                    TextDraw.CenterMiddle);
                return;
            }

            var captionFont = Theme.GetFont(ThemeFont.Micro, this);
            var labelFont = Theme.GetFont(ThemeFont.Body, this);
            var valueFont = Theme.GetFont(ThemeFont.BodySemibold, this);
            var emptyFont = Theme.GetFont(ThemeFont.Small, this);
            using var dividerPen = new Pen(Theme.Divider);

            int y = 0;
            int headerHeight = this.Px(22);
            int rowHeight = this.Px(28);

            for (int s = 0; s < _sections.Count; s++)
            {
                if (s > 0)
                {
                    y += this.Px(12);
                }

                var section = _sections[s];
                TextDraw.Draw(
                    g,
                    Theme.Track(section.SectionHeader),
                    captionFont,
                    new Rectangle(0, y, Width, headerHeight),
                    Theme.TextSecondary);
                y += headerHeight;

                if (section.Items.Count == 0)
                {
                    TextDraw.Draw(
                        g,
                        section.EmptyText,
                        emptyFont,
                        new Rectangle(0, y, Width, rowHeight),
                        Theme.TextSecondary);
                    y += rowHeight;
                    continue;
                }

                for (int i = 0; i < section.Items.Count; i++)
                {
                    var (label, value) = section.Items[i];
                    var valueSize = TextDraw.Measure(g, value, valueFont);
                    int valueWidth = Math.Min(Width / 2, valueSize.Width + this.Px(8));

                    TextDraw.Draw(
                        g,
                        label,
                        labelFont,
                        new Rectangle(0, y, Math.Max(0, Width - valueWidth - this.Px(8)), rowHeight),
                        Theme.TextPrimary);

                    TextDraw.Draw(
                        g,
                        value,
                        valueFont,
                        new Rectangle(Math.Max(0, Width - valueWidth), y, valueWidth, rowHeight),
                        Theme.TextPrimary,
                        TextDraw.RightMiddle);

                    if (i < section.Items.Count - 1)
                    {
                        g.DrawLine(dividerPen, 0, y + rowHeight - 1, Width, y + rowHeight - 1);
                    }

                    y += rowHeight;
                }
            }
        }
    }
}

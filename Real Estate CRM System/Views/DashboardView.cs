using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware CRM Dashboard powered by GET /companies/{companyId}/databases/{companyDatabaseId}/dashboard/summary.
/// Displays company-wide metrics for Admin users (with optional Agent filtering) and ownership-scoped metrics for Agent users,
/// supporting Date Range, Agent (Admin only), and Property Type filtering.
/// </summary>
public sealed class DashboardView : UserControl, IScrollHost
{
    private sealed record FilterOption<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _title = new();
    private readonly SecondaryButton _btnRefresh = new() { Text = "Refresh", Glyph = Glyphs.Refresh };
    private readonly PrimaryButton _btnPrimaryAction = new();

    private readonly CardPanel _filterCard = new() { Title = "Dashboard Filters", ContentInset = Theme.Metrics.CardInset };
    private readonly Label _lblDateCaption = CreateFilterCaption("Date Range");
    private readonly ComboBox _cmbDatePreset = CreateFilterCombo();
    private readonly Label _lblFromCaption = CreateFilterCaption("From");
    private readonly DateTimePicker _dtpFrom = CreateDatePicker();
    private readonly Label _lblToCaption = CreateFilterCaption("To");
    private readonly DateTimePicker _dtpTo = CreateDatePicker();
    private readonly Label? _lblAgentCaption;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly Label _lblPropertyTypeCaption = CreateFilterCaption("Property Type");
    private readonly ComboBox _cmbPropertyType = CreateFilterCombo();
    private readonly SecondaryButton _btnResetFilters = new() { Text = "Reset" };

    private readonly DashboardBannerPanel _statusBanner = new() { Visible = false };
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

    private readonly List<AgentDirectoryItemDto> _agents = [];
    private readonly HashSet<string> _discoveredPropertyTypes = new(StringComparer.OrdinalIgnoreCase);
    private DashboardSummaryDto? _lastSummary;
    private int _kpiColumns;
    private int _headerDividerY;
    private int _loadSequence;
    private bool _syncingFilters;
    private bool _layingOut;
    private bool _disposed;
    private int _scrollOffset;

    public DashboardView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        if (_api.Session.IsAdmin)
        {
            _lblAgentCaption = CreateFilterCaption("Agent");
            _cmbAgentFilter = CreateFilterCombo();
        }

        SuspendLayout();
        try
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Theme.Canvas;
            AutoScroll = false;
            DoubleBuffered = true;
            AccessibleName = "Dashboard";

            _viewport.Dock = DockStyle.Fill;
            _viewport.BackColor = Theme.Canvas;
            _viewport.Resize += (_, _) => SyncCanvasToViewport();

            _scrollBar.Dock = DockStyle.Right;
            _scrollBar.Width = this.Px(12);
            _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

            _canvas.Location = Point.Empty;
            _canvas.BackColor = Theme.Canvas;
            _canvas.Layout += (_, _) => LayoutCanvas();
            _canvas.Paint += OnCanvasPaint;

            BuildTitleAndActions();
            BuildFiltersCard();
            BuildStatusBanner();
            BuildKpis();
            BuildBreakdownCards();
            BuildActivityAndViewingsCards();

            _canvas.Controls.AddRange([
                _title,
                _btnRefresh,
                _btnPrimaryAction,
                _filterCard,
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

            ApplyLoadingPlaceholders();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    /// <summary>Raised when a dashboard element asks to open another page.</summary>
    public event EventHandler<AppPage>? NavigationRequested;

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await RefreshAllAsync();
        }
    }

    public async Task RefreshAllAsync()
    {
        var agentsTask = LoadAgentDirectorySafeAsync();
        var summaryTask = LoadDashboardAsync();
        await Task.WhenAll(agentsTask, summaryTask);
    }

    public async Task LoadDashboardAsync()
    {
        if (_disposed || IsDisposed || Disposing || !_api.Session.IsAuthenticated)
        {
            return;
        }

        var resolution = ResolveCurrentDateRange();
        UpdateFilterSummaryText(resolution);

        if (!resolution.IsValid)
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            _loadSequence++;
            _btnRefresh.Enabled = true;
            _btnRetry.Enabled = false;
            ShowStatusBanner(resolution.ValidationError!, isError: true, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;
        int requestSeq = ++_loadSequence;

        _btnRefresh.Enabled = false;
        _btnRetry.Enabled = false;
        ShowStatusBanner("Loading dashboard summary...", isError: false, showRetry: false);

        try
        {
            var query = new DashboardFilterQuery
            {
                DateFrom = resolution.DateFrom,
                DateTo = resolution.DateTo,
                AssignedAgentUserId = _api.Session.IsAdmin
                    ? (_cmbAgentFilter?.SelectedItem as FilterOption<string?>)?.Value
                    : null,
                PropertyType = (_cmbPropertyType.SelectedItem as FilterOption<string?>)?.Value,
            };

            var summary = await _api.GetDashboardSummaryAsync(query, cts.Token);
            if (_disposed || IsDisposed || cts.IsCancellationRequested || requestSeq != _loadSequence)
            {
                return;
            }

            if (summary is null)
            {
                _lastSummary = null;
                ApplyUnavailablePlaceholders();
                ShowStatusBanner("Unable to load dashboard summary: server returned an empty response.", isError: true, showRetry: true);
                return;
            }

            _lastSummary = summary;
            MergeDiscoveredPropertyTypes(summary.AvailablePropertyTypes);
            HideStatusBanner();
            ApplyDashboardSummary(summary);
            LayoutCanvas();
        }
        catch (OperationCanceledException) when (_disposed || _viewCts.IsCancellationRequested || cts.IsCancellationRequested)
        {
            // Superseded by newer filter selection or view disposed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (requestSeq != _loadSequence)
            {
                return;
            }

            _lastSummary = null;
            ApplyUnavailablePlaceholders();

            ShowStatusBanner(
                string.IsNullOrWhiteSpace(ex.Message)
                    ? "Failed to load dashboard summary from the server."
                    : ex.Message,
                isError: true,
                showRetry: true);
        }
        catch (Exception)
        {
            if (requestSeq != _loadSequence)
            {
                return;
            }

            _lastSummary = null;
            ApplyUnavailablePlaceholders();

            ShowStatusBanner(
                "An unexpected error occurred while loading the dashboard. Please retry.",
                isError: true,
                showRetry: true);
        }
        finally
        {
            if (requestSeq == _loadSequence && !_disposed && !IsDisposed)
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
        if (_disposed || IsDisposed)
        {
            return;
        }

        _scrollBar.Width = this.Px(12);
        ApplyViewFonts();
        LayoutCanvas();
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
            ClearInteractionRows();
            ClearAppointmentRows();
        }

        base.Dispose(disposing);
    }

    private void Navigate(AppPage page) => NavigationRequested?.Invoke(this, page);

    private void ApplyViewFonts()
    {
        _lblStatus.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        _lblInteractionsEmpty.Font = bodyFont;
        _lblViewingsEmpty.Font = bodyFont;
        _lblDateCaption.Font = smallFont;
        _lblFromCaption.Font = smallFont;
        _lblToCaption.Font = smallFont;
        _lblPropertyTypeCaption.Font = smallFont;
        if (_lblAgentCaption is not null) _lblAgentCaption.Font = smallFont;
        _cmbDatePreset.Font = bodyFont;
        _dtpFrom.Font = bodyFont;
        _dtpTo.Font = bodyFont;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;
        _cmbPropertyType.Font = bodyFont;
    }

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

        _title.Eyebrow = isAdmin
            ? Theme.Track("COMPANY OVERVIEW  ·  ADMIN")
            : Theme.Track("MY WORKSPACE  ·  AGENT");
        _title.Title = $"{GetGreeting()}, {firstName}.";
        _title.Subtitle = $"{Formatters.LongDay(DateTime.Today)}  ·  {companyName}";

        _btnRefresh.TabIndex = 0;
        _btnRefresh.Click += async (_, _) => await RefreshAllAsync();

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

    private void BuildFiltersCard()
    {
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _lblDateCaption.Font = smallFont;
        _lblFromCaption.Font = smallFont;
        _lblToCaption.Font = smallFont;
        _lblPropertyTypeCaption.Font = smallFont;
        _cmbDatePreset.Font = bodyFont;
        _dtpFrom.Font = bodyFont;
        _dtpTo.Font = bodyFont;
        _cmbPropertyType.Font = bodyFont;

        _cmbDatePreset.Items.AddRange(
        [
            new FilterOption<DashboardDatePreset>("All Time", DashboardDatePreset.AllTime),
            new FilterOption<DashboardDatePreset>("Today", DashboardDatePreset.Today),
            new FilterOption<DashboardDatePreset>("Last 7 Days", DashboardDatePreset.Last7Days),
            new FilterOption<DashboardDatePreset>("Last 30 Days", DashboardDatePreset.Last30Days),
            new FilterOption<DashboardDatePreset>("This Month", DashboardDatePreset.ThisMonth),
            new FilterOption<DashboardDatePreset>("Last Month", DashboardDatePreset.LastMonth),
            new FilterOption<DashboardDatePreset>("This Year", DashboardDatePreset.ThisYear),
            new FilterOption<DashboardDatePreset>("Custom Date Range", DashboardDatePreset.Custom),
        ]);

        var utcToday = DateTime.UtcNow.Date;
        _syncingFilters = true;
        try
        {
            _cmbDatePreset.SelectedIndex = 0;
            _dtpFrom.Value = utcToday.AddDays(-29);
            _dtpTo.Value = utcToday;
            _dtpFrom.Enabled = false;
            _dtpTo.Enabled = false;

            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Font = bodyFont;
                _cmbAgentFilter.Items.Add(new FilterOption<string?>("All Agents", null));
                _cmbAgentFilter.SelectedIndex = 0;
            }

            PopulatePropertyTypeOptions(selectedType: null);
        }
        finally
        {
            _syncingFilters = false;
        }

        _cmbDatePreset.SelectedIndexChanged += async (_, _) =>
        {
            if (_syncingFilters) return;
            SyncDatePickersFromPreset();
            await LoadDashboardAsync();
        };

        _dtpFrom.ValueChanged += async (_, _) =>
        {
            if (_syncingFilters) return;
            if (GetSelectedDatePreset() == DashboardDatePreset.Custom)
            {
                await LoadDashboardAsync();
            }
        };

        _dtpTo.ValueChanged += async (_, _) =>
        {
            if (_syncingFilters) return;
            if (GetSelectedDatePreset() == DashboardDatePreset.Custom)
            {
                await LoadDashboardAsync();
            }
        };

        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (_syncingFilters) return;
                await LoadDashboardAsync();
            };
        }

        _cmbPropertyType.SelectedIndexChanged += async (_, _) =>
        {
            if (_syncingFilters) return;
            await LoadDashboardAsync();
        };

        _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

        _filterCard.Controls.AddRange([_lblDateCaption, _cmbDatePreset, _lblFromCaption, _dtpFrom, _lblToCaption, _dtpTo]);
        if (_lblAgentCaption is not null && _cmbAgentFilter is not null)
        {
            _lblAgentCaption.Font = smallFont;
            _filterCard.Controls.Add(_lblAgentCaption);
            _filterCard.Controls.Add(_cmbAgentFilter);
        }

        _filterCard.Controls.AddRange([_lblPropertyTypeCaption, _cmbPropertyType, _btnResetFilters]);
        UpdateFilterSummaryText(ResolveCurrentDateRange());
    }

    private DashboardDatePreset GetSelectedDatePreset() =>
        (_cmbDatePreset.SelectedItem as FilterOption<DashboardDatePreset>)?.Value ?? DashboardDatePreset.AllTime;

    private DashboardDateResolution ResolveCurrentDateRange() =>
        DashboardFilterState.ResolveDateRange(
            GetSelectedDatePreset(),
            DateOnly.FromDateTime(DateTime.UtcNow),
            DateOnly.FromDateTime(_dtpFrom.Value.Date),
            DateOnly.FromDateTime(_dtpTo.Value.Date));

    private void SyncDatePickersFromPreset()
    {
        var preset = GetSelectedDatePreset();
        bool isCustom = preset == DashboardDatePreset.Custom;
        _syncingFilters = true;
        try
        {
            _dtpFrom.Enabled = isCustom;
            _dtpTo.Enabled = isCustom;

            if (!isCustom && preset != DashboardDatePreset.AllTime)
            {
                var resolved = DashboardFilterState.ResolveDateRange(preset, DateOnly.FromDateTime(DateTime.UtcNow));
                if (resolved.DateFrom.HasValue && resolved.DateTo.HasValue)
                {
                    _dtpFrom.Value = resolved.DateFrom.Value.ToDateTime(TimeOnly.MinValue);
                    _dtpTo.Value = resolved.DateTo.Value.ToDateTime(TimeOnly.MinValue);
                }
            }
        }
        finally
        {
            _syncingFilters = false;
        }
    }

    private void UpdateFilterSummaryText(DashboardDateResolution resolution)
    {
        var preset = GetSelectedDatePreset();
        string? agentId = _api.Session.IsAdmin ? (_cmbAgentFilter?.SelectedItem as FilterOption<string?>)?.Value : null;
        string? agentLabel = _api.Session.IsAdmin && !string.IsNullOrWhiteSpace(agentId)
            ? (_cmbAgentFilter?.SelectedItem as FilterOption<string?>)?.Label
            : null;
        string? propertyType = (_cmbPropertyType.SelectedItem as FilterOption<string?>)?.Value;

        _filterCard.Subtitle = DashboardFilterState.BuildActiveFilterSummary(
            preset,
            resolution.DateFrom,
            resolution.DateTo,
            _api.Session.IsAdmin,
            agentLabel,
            propertyType);
        _btnResetFilters.Enabled = DashboardFilterState.HasNonDefaultFilters(
            preset,
            _api.Session.IsAdmin,
            agentId,
            propertyType);
    }

    private async Task ResetFiltersAsync()
    {
        _syncingFilters = true;
        try
        {
            _cmbDatePreset.SelectedIndex = 0;
            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom.Value = utcToday.AddDays(-29);
            _dtpTo.Value = utcToday;
            _dtpFrom.Enabled = false;
            _dtpTo.Enabled = false;

            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0)
            {
                _cmbAgentFilter.SelectedIndex = 0;
            }

            if (_cmbPropertyType.Items.Count > 0)
            {
                _cmbPropertyType.SelectedIndex = 0;
            }
        }
        finally
        {
            _syncingFilters = false;
        }

        await LoadDashboardAsync();
    }

    private async Task LoadAgentDirectorySafeAsync()
    {
        if (!_api.Session.IsAdmin || _cmbAgentFilter is null)
        {
            return;
        }

        try
        {
            var agents = await _api.GetAgentsAsync(includeInactive: true, search: null, _viewCts.Token);
            if (_disposed || IsDisposed)
            {
                return;
            }

            _agents.Clear();
            _agents.AddRange(agents);
            PopulateAgentFilterOptions();
        }
        catch (OperationCanceledException) when (_disposed || _viewCts.IsCancellationRequested)
        {
            // View disposed.
        }
        catch
        {
            // Keep "All Agents" fallback if agent directory cannot be retrieved.
        }
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null)
        {
            return;
        }

        string? selectedId = (_cmbAgentFilter.SelectedItem as FilterOption<string?>)?.Value;
        _syncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            _cmbAgentFilter.Items.Add(new FilterOption<string?>("All Agents", null));
            foreach (var agent in _agents)
            {
                string label = LeadDialogHelper.FormatAgentNameAndEmail(agent);
                if (!agent.IsActive)
                {
                    label = $"{label} (Inactive)";
                }

                _cmbAgentFilter.Items.Add(new FilterOption<string?>(label, agent.Id));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(selectedId))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is FilterOption<string?> opt &&
                        string.Equals(opt.Value, selectedId, StringComparison.Ordinal))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbAgentFilter.SelectedIndex = idx;
        }
        finally
        {
            _syncingFilters = false;
        }

        UpdateFilterSummaryText(ResolveCurrentDateRange());
    }

    private void MergeDiscoveredPropertyTypes(IEnumerable<string>? availableTypes)
    {
        if (availableTypes is null)
        {
            return;
        }

        bool added = false;
        foreach (var raw in availableTypes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (_discoveredPropertyTypes.Add(raw.Trim()))
            {
                added = true;
            }
        }

        if (added)
        {
            string? selectedType = (_cmbPropertyType.SelectedItem as FilterOption<string?>)?.Value;
            PopulatePropertyTypeOptions(selectedType);
        }
    }

    private void PopulatePropertyTypeOptions(string? selectedType)
    {
        var merged = DashboardFilterState.MergePropertyTypes(
            PropertyEditorDialog.PropertyTypeSuggestions,
            _discoveredPropertyTypes);

        bool wasSyncing = _syncingFilters;
        _syncingFilters = true;
        try
        {
            _cmbPropertyType.Items.Clear();
            _cmbPropertyType.Items.Add(new FilterOption<string?>("All Types", null));
            foreach (var typeName in merged)
            {
                _cmbPropertyType.Items.Add(new FilterOption<string?>(typeName, typeName));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(selectedType))
            {
                for (int i = 0; i < _cmbPropertyType.Items.Count; i++)
                {
                    if (_cmbPropertyType.Items[i] is FilterOption<string?> opt &&
                        string.Equals(opt.Value, selectedType, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbPropertyType.SelectedIndex = idx;
        }
        finally
        {
            _syncingFilters = wasSyncing;
        }
    }

    private static Label CreateFilterCaption(string text) => new()
    {
        AutoSize = false,
        Text = text,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static ComboBox CreateFilterCombo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private static DateTimePicker CreateDatePicker() => new()
    {
        Format = DateTimePickerFormat.Short,
    };

    private void BuildStatusBanner()
    {
        _lblStatus.AutoSize = false;
        _lblStatus.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblStatus.BackColor = Theme.SkyTint;
        _lblStatus.ForeColor = Theme.BrandBlueHover;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;

        _btnRetry.Click += async (_, _) => await LoadDashboardAsync();

        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);
    }

    private void BuildKpis()
    {
        _kpiTable.BackColor = Theme.Canvas;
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

    private void ApplyLoadingPlaceholders()
    {
        ApplyEmptyStatusPlaceholders(
            "Loading...",
            "Loading summary breakdown...",
            "Loading recent interactions...",
            "Loading upcoming appointments...");
    }

    private void ApplyUnavailablePlaceholders()
    {
        ApplyEmptyStatusPlaceholders(
            "Unavailable",
            "Summary unavailable.",
            "Unable to load recent interactions.",
            "Unable to load upcoming appointments.");
    }

    private void ApplyEmptyStatusPlaceholders(
        string kpiStatus,
        string breakdownStatus,
        string interactionsStatus,
        string viewingsStatus)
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
        ClearInteractionRows();
        ClearAppointmentRows();
        _lblInteractionsEmpty.Text = interactionsStatus;
        _lblViewingsEmpty.Text = viewingsStatus;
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

        var byListingStatus = (properties.ByListingStatus ?? Array.Empty<DashboardCategoryCountDto>())
            .Where(x => x is not null)
            .ToList();
        var leadByStatus = (leads.ByStatus ?? Array.Empty<DashboardCategoryCountDto>())
            .Where(x => x is not null)
            .ToList();
        var leadByType = (leads.ByType ?? Array.Empty<DashboardCategoryCountDto>())
            .Where(x => x is not null)
            .ToList();
        var byStage = (opportunities.ByStage ?? Array.Empty<DashboardCategoryCountDto>())
            .Where(x => x is not null)
            .ToList();
        var appointments = (summary.UpcomingAppointments ?? Array.Empty<DashboardUpcomingAppointmentItemDto>())
            .Where(x => x is not null)
            .ToList();
        var interactions = (summary.RecentInteractions ?? Array.Empty<DashboardRecentInteractionItemDto>())
            .Where(x => x is not null)
            .ToList();

        string leadTypeFooter = FormatLeadTypeSummary(leadByType);
        string opportunityFooter = $"{opportunities.WonCount.ToString("N0", CultureInfo.InvariantCulture)} won  ·  {opportunities.LostCount.ToString("N0", CultureInfo.InvariantCulture)} lost";
        string followUpFooter = $"{followUps.OverduePendingCount.ToString("N0", CultureInfo.InvariantCulture)} overdue  ·  {followUps.DueTodayCount.ToString("N0", CultureInfo.InvariantCulture)} due today";
        string nextApptFooter = appointments.Count > 0
            ? $"Next: {FormatUtcDayTime(appointments[0].ScheduledStartAt)}"
            : "No upcoming scheduled viewings";
        int totalUpcomingAppointments = summary.UpcomingAppointmentsTotalCount ?? appointments.Count;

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
                totalUpcomingAppointments.ToString("N0", CultureInfo.InvariantCulture),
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
                totalUpcomingAppointments.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                nextApptFooter,
                Glyphs.Appointments);

            SetCard(
                5,
                "Available Properties",
                properties.TotalActive.ToString("N0", CultureInfo.InvariantCulture),
                string.Empty,
                FormatListingStatusSummary(byListingStatus),
                Glyphs.Properties);
        }

        _viewingsCard.Subtitle = totalUpcomingAppointments > appointments.Count
            ? $"Showing next {appointments.Count} of {totalUpcomingAppointments.ToString("N0", CultureInfo.InvariantCulture)} upcoming viewings"
            : (isAdmin ? "Next scheduled company property viewings" : "Your next scheduled property viewings");

        // Populate Breakdown Cards
        var propertyItems = byListingStatus
            .Select(x => (FormatCategoryLabel(x.Key), x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        if (isAdmin && properties.PendingApprovalCount.HasValue &&
            !byListingStatus.Any(x => string.Equals(x.Key, "PendingReview", StringComparison.OrdinalIgnoreCase)))
        {
            propertyItems.Add(("Pending Approval", properties.PendingApprovalCount.Value.ToString("N0", CultureInfo.InvariantCulture)));
        }

        var leadStatusItems = leadByStatus
            .Select(x => (FormatCategoryLabel(x.Key), x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        var leadTypeItems = leadByType
            .Select(x => (FormatCategoryLabel(x.Key), x.Count.ToString("N0", CultureInfo.InvariantCulture)))
            .ToList();

        bool hasFilters = DashboardFilterState.HasNonDefaultFilters(
            GetSelectedDatePreset(),
            isAdmin,
            isAdmin ? (_cmbAgentFilter?.SelectedItem as FilterOption<string?>)?.Value : null,
            (_cmbPropertyType.SelectedItem as FilterOption<string?>)?.Value);

        _portfolioBreakdown.SetSections([
            ("PROPERTIES BY LISTING STATUS", propertyItems, hasFilters ? "No properties match the active filters." : "No active properties recorded."),
            ("LEADS BY STATUS", leadStatusItems, hasFilters ? "No leads match the active filters." : (isAdmin ? "No active leads recorded." : "No active leads assigned.")),
            ("LEADS BY TYPE", leadTypeItems, hasFilters ? "No leads match the active filters." : "No active leads by type."),
        ]);

        var stageItems = byStage
            .Select(x => (FormatCategoryLabel(x.Key), x.Count.ToString("N0", CultureInfo.InvariantCulture)))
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
            ("OPPORTUNITIES BY STAGE", stageItems, hasFilters ? "No sales opportunities match the active filters." : "No active sales opportunities."),
            ("DEAL OUTCOMES", outcomeItems, string.Empty),
            ("FOLLOW-UP WORKLOAD", followUpItems, string.Empty),
        ]);

        // Populate Recent Interactions
        BindRecentInteractions(interactions, hasFilters);

        // Populate Upcoming Appointments
        BindUpcomingAppointments(appointments, hasFilters);
    }

    private void BindRecentInteractions(IReadOnlyList<DashboardRecentInteractionItemDto> interactions, bool hasFilters = false)
    {
        ClearInteractionRows();
        _lblInteractionsEmpty.Text = hasFilters
            ? "No customer interactions match the active filters."
            : "No recent customer interactions recorded.";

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

            string leadDisplay = string.IsNullOrWhiteSpace(item.LeadFullName)
                ? (item.LeadCode ?? string.Empty)
                : item.LeadFullName;
            string detail = BuildInteractionDetail(item);
            row.Bind(leadDisplay, detail, UtcToLocal(item.InteractionDate), item.InteractionType ?? string.Empty, localNow);
            _interactionRows.Add(row);
        }

        for (int i = _interactionRows.Count - 1; i >= 0; i--)
        {
            _interactionsCard.Controls.Add(_interactionRows[i]);
        }
    }

    private void BindUpcomingAppointments(IReadOnlyList<DashboardUpcomingAppointmentItemDto> appointments, bool hasFilters = false)
    {
        ClearAppointmentRows();
        _lblViewingsEmpty.Text = hasFilters
            ? "No upcoming viewing appointments match the active filters."
            : "No upcoming viewing appointments scheduled.";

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

            string leadDisplay = string.IsNullOrWhiteSpace(item.LeadFullName)
                ? (item.LeadCode ?? string.Empty)
                : item.LeadFullName;
            string propertyName = string.IsNullOrWhiteSpace(item.PropertyName) ? "Property" : item.PropertyName.Trim();
            string propertyCode = item.PropertyCode ?? string.Empty;
            string status = FormatCategoryLabel(item.Status);
            string detail = string.IsNullOrWhiteSpace(propertyCode)
                ? $"{propertyName}  ·  {status}"
                : $"{propertyName} ({propertyCode})  ·  {status}";
            row.BindDetail(UtcToLocal(item.ScheduledStartAt), leadDisplay, detail, emphasize: i == 0);
            row.Click += (_, _) => Navigate(AppPage.Appointments);
            row.GotFocus += OnTrackedControlGotFocus;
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
            row.GotFocus -= OnTrackedControlGotFocus;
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
        _lblStatus.ForeColor = isError ? Theme.ErrorText : Theme.BrandBlueHover;
        _lblStatus.BackColor = isError ? Theme.ErrorFill : Theme.SkyTint;
        _statusBanner.SetTone(isError);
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

    private void OnCanvasPaint(object? sender, PaintEventArgs e)
    {
        if (_headerDividerY <= 0)
        {
            return;
        }

        int pad = this.Px(Theme.Spacing.Page);
        int right = Math.Max(pad, _canvas.ClientSize.Width - pad);
        if (right <= pad)
        {
            return;
        }

        using var dividerPen = new Pen(Theme.Divider);
        e.Graphics.DrawLine(dividerPen, pad, _headerDividerY, right, _headerDividerY);
    }

    private void LayoutCanvas()
    {
        if (_layingOut || _disposed || IsDisposed)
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
            int y = this.Px(22);

            // 1. Title & action row (wraps buttons cleanly on narrow widths)
            int titleHeight = this.Px(74);
            int primaryWidth = this.Px(140);
            int refreshWidth = this.Px(108);
            int buttonGap = this.Px(10);
            int buttonsWidth = primaryWidth + refreshWidth + buttonGap;

            if (width >= this.Px(640))
            {
                _title.Bounds = new Rectangle(x, y, Math.Max(0, width - buttonsWidth - gap), titleHeight);
                _btnRefresh.Bounds = new Rectangle(x + width - buttonsWidth, y + this.Px(17), refreshWidth, this.Px(40));
                _btnPrimaryAction.Bounds = new Rectangle(_btnRefresh.Right + buttonGap, y + this.Px(17), primaryWidth, this.Px(40));
                y += titleHeight;
            }
            else
            {
                _title.Bounds = new Rectangle(x, y, width, titleHeight);
                int btnY = _title.Bottom + this.Px(10);
                _btnRefresh.Bounds = new Rectangle(x, btnY, refreshWidth, this.Px(38));
                _btnPrimaryAction.Bounds = new Rectangle(_btnRefresh.Right + buttonGap, btnY, primaryWidth, this.Px(38));
                y = _btnPrimaryAction.Bottom;
            }

            _headerDividerY = y + this.Px(14);
            y = _headerDividerY + this.Px(16);

            // 1b. Responsive filter bar card
            LayoutFilterCard(x, y, width);
            y = _filterCard.Bottom + this.Px(14);

            // 2. Status banner (loading / error)
            if (_statusBanner.Visible)
            {
                int accentW = this.Px(4);
                int bannerPadX = this.Px(12);
                int bannerPadY = this.Px(9);
                int retryW = _btnRetry.Visible ? this.Px(84) : 0;
                int retryGap = retryW > 0 ? this.Px(10) : 0;
                int textAvail = Math.Max(this.Px(120), width - accentW - bannerPadX * 2 - retryW - retryGap);
                int measuredH = MeasureWrappedHeight(_lblStatus.Text, _lblStatus.Font, textAvail, this.Px(22));
                int bannerH = Math.Max(this.Px(46), measuredH + bannerPadY * 2);

                _statusBanner.Bounds = new Rectangle(x, y, width, bannerH);
                if (_btnRetry.Visible)
                {
                    int retryH = this.Px(30);
                    _btnRetry.Bounds = new Rectangle(width - bannerPadX - retryW, (bannerH - retryH) / 2, retryW, retryH);
                }

                _lblStatus.Bounds = new Rectangle(
                    accentW + bannerPadX,
                    bannerPadY,
                    textAvail,
                    Math.Max(this.Px(22), bannerH - bannerPadY * 2));
                y += bannerH + this.Px(16);
            }

            // 3. KPI grid (3 cols wide, 2 cols compact)
            bool compact = width < this.Px(Theme.Metrics.CompactBreakpoint);
            SetKpiColumns(compact ? 2 : 3);
            int kpiRows = (_kpiCards.Count + _kpiColumns - 1) / Math.Max(1, _kpiColumns);
            int kpiHeight = this.Px(134);
            foreach (var card in _kpiCards)
            {
                card.Margin = new Padding(half);
            }

            _kpiTable.Bounds = new Rectangle(x - half, y - half, width + gap, kpiRows * (kpiHeight + gap));
            y += kpiRows * (kpiHeight + gap) + this.Px(6);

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

            _canvas.Invalidate();
            UpdateScrollRange();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private void LayoutFilterCard(int left, int top, int width)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerLeft = inset;
        int innerW = Math.Max(this.Px(220), width - inset * 2);

        int captionH = this.Px(18);
        int capGap = this.Px(3);
        int ctrlH = this.Px(30);
        int fieldH = captionH + capGap + ctrlH;
        int colGap = this.Px(12);
        int rowGap = this.Px(10);

        int curX = innerLeft;
        int curY = headerH;

        void PlaceField(Label caption, Control input, int desiredLogicalW)
        {
            int itemW = Math.Min(this.Px(desiredLogicalW), innerW);
            if (curX > innerLeft && curX + itemW > innerLeft + innerW)
            {
                curX = innerLeft;
                curY += fieldH + rowGap;
            }

            caption.Bounds = new Rectangle(curX, curY, itemW, captionH);
            input.Bounds = new Rectangle(curX, curY + captionH + capGap, itemW, ctrlH);
            curX += itemW + colGap;
        }

        PlaceField(_lblDateCaption, _cmbDatePreset, 180);
        PlaceField(_lblFromCaption, _dtpFrom, 130);
        PlaceField(_lblToCaption, _dtpTo, 130);
        if (_lblAgentCaption is not null && _cmbAgentFilter is not null)
        {
            PlaceField(_lblAgentCaption, _cmbAgentFilter, 220);
        }

        PlaceField(_lblPropertyTypeCaption, _cmbPropertyType, 180);

        int resetW = Math.Min(this.Px(92), innerW);
        if (curX > innerLeft && curX + resetW > innerLeft + innerW)
        {
            curX = innerLeft;
            curY += fieldH + rowGap;
        }

        _btnResetFilters.Bounds = new Rectangle(curX, curY + captionH + capGap, resetW, ctrlH);
        int totalH = curY + fieldH + bottomPad;
        _filterCard.Bounds = new Rectangle(left, top, width, totalH);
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
            child.GotFocus += OnTrackedControlGotFocus;
            AttachFocusTracking(child);
        }
    }

    private void OnTrackedControlGotFocus(object? sender, EventArgs e)
    {
        if (sender is Control focused)
        {
            EnsureVisible(focused);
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

    private int MeasureWrappedHeight(string text, Font font, int width, int minimumHeight)
    {
        if (string.IsNullOrWhiteSpace(text) || width <= 0)
        {
            return minimumHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(1, width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);

        return Math.Max(minimumHeight, measured.Height + this.Px(2));
    }

    private static Label CreateEmptyLabel(string text) => new()
    {
        Text = text,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.TextMuted,
        BackColor = Theme.White,
        Visible = false,
    };

    private static string BuildInteractionDetail(DashboardRecentInteractionItemDto item)
    {
        string typeLabel = FormatCategoryLabel(item.InteractionType);
        string subject = string.IsNullOrWhiteSpace(item.Subject)
            ? typeLabel
            : item.Subject.Trim();

        string leadCode = item.LeadCode ?? string.Empty;
        return string.IsNullOrWhiteSpace(item.Outcome)
            ? (string.IsNullOrWhiteSpace(leadCode) ? subject : $"{leadCode}  ·  {subject}")
            : $"{subject}  ·  Outcome: {item.Outcome.Trim()}";
    }

    private static string FormatLeadTypeSummary(IReadOnlyList<DashboardCategoryCountDto>? byType)
    {
        if (byType is null || byType.Count == 0)
        {
            return "No active leads";
        }

        return string.Join("  ·  ", byType.Where(x => x is not null)
            .Select(x => $"{x.Count.ToString("N0", CultureInfo.InvariantCulture)} {FormatCategoryLabel(x.Key)}"));
    }

    private static string FormatListingStatusSummary(IReadOnlyList<DashboardCategoryCountDto>? byStatus)
    {
        if (byStatus is null || byStatus.Count == 0)
        {
            return "No active approved listings";
        }

        return string.Join("  ·  ", byStatus.Where(x => x is not null)
            .Select(x => $"{x.Count.ToString("N0", CultureInfo.InvariantCulture)} {FormatCategoryLabel(x.Key)}"));
    }

    private static string FormatCategoryLabel(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return "Unknown";
        }

        string trimmed = rawKey.Trim();
        if (string.Equals(trimmed, "PendingReview", StringComparison.OrdinalIgnoreCase)) return "Pending Review";
        if (string.Equals(trimmed, "OnHold", StringComparison.OrdinalIgnoreCase)) return "On Hold";
        if (string.Equals(trimmed, "NoShow", StringComparison.OrdinalIgnoreCase)) return "No-Show";
        if (string.Equals(trimmed, "SiteVisit", StringComparison.OrdinalIgnoreCase)) return "Site Visit";

        if (trimmed.Contains(' ') || trimmed.Contains('-'))
        {
            return trimmed;
        }

        var sb = new StringBuilder(trimmed.Length + 4);
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(trimmed[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(c);
        }

        return sb.ToString();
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

    private sealed class DashboardBannerPanel : BufferedPanel
    {
        private bool _isError;

        public DashboardBannerPanel()
        {
            BackColor = Theme.SkyTint;
        }

        public void SetTone(bool isError)
        {
            _isError = isError;
            BackColor = isError ? Theme.ErrorFill : Theme.SkyTint;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Canvas);
            Color fill = _isError ? Theme.ErrorFill : Theme.SkyTint;
            Color border = _isError ? Theme.ErrorBorder : Theme.InfoBorder;
            Color accent = _isError ? Theme.ErrorAccent : Theme.BrandBlue;
            StatusBannerDraw.Paint(e.Graphics, this, ClientRectangle, fill, border, accent);
        }
    }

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
                        total += this.Px(18);
                    }

                    total += this.Px(26); // Section caption
                    int rowCount = Math.Max(1, _sections[s].Items.Count);
                    total += rowCount * this.Px(36);
                }

                return total + this.Px(10);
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
            if (Width <= 2 || Height <= 2)
            {
                return;
            }

            GraphicsQuality.Apply(g);

            if (_sections.Count == 0)
            {
                TextDraw.Draw(
                    g,
                    _placeholderText,
                    Theme.GetFont(ThemeFont.Small, this),
                    ClientRectangle,
                    Theme.TextMuted,
                    TextDraw.CenterMiddle);
                return;
            }

            var captionFont = Theme.GetFont(ThemeFont.Micro, this);
            var labelFont = Theme.GetFont(ThemeFont.Body, this);
            var valueFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            var emptyFont = Theme.GetFont(ThemeFont.Small, this);
            using var dividerPen = new Pen(Theme.Divider);

            int y = 0;
            int headerHeight = this.Px(26);
            int rowHeight = this.Px(36);
            int pillHeight = this.Px(24);
            int pillPadX = this.Px(11);
            int dotSize = this.Px(6);
            int dotGap = this.Px(8);
            float pillRadius = this.PxF(Theme.Radius.Small);

            for (int s = 0; s < _sections.Count; s++)
            {
                if (s > 0)
                {
                    y += this.Px(18);
                }

                var section = _sections[s];
                TextDraw.Draw(
                    g,
                    Theme.Track(section.SectionHeader),
                    captionFont,
                    new Rectangle(0, y, Width, headerHeight),
                    Theme.BrandBlue);
                y += headerHeight;

                if (section.Items.Count == 0)
                {
                    TextDraw.Draw(
                        g,
                        section.EmptyText,
                        emptyFont,
                        new Rectangle(0, y, Width, rowHeight),
                        Theme.TextMuted);
                    y += rowHeight;
                    continue;
                }

                for (int i = 0; i < section.Items.Count; i++)
                {
                    var (label, value) = section.Items[i];
                    var valueSize = TextDraw.Measure(g, value, valueFont);
                    int pillWidth = Math.Min(Width / 2, Math.Max(this.Px(30), valueSize.Width + pillPadX * 2));
                    var pillBounds = new Rectangle(Math.Max(0, Width - pillWidth), y + (rowHeight - pillHeight) / 2, pillWidth, pillHeight);

                    bool emphasizePill = value.Contains('\u20B1') ||
                                         label.StartsWith("Won", StringComparison.OrdinalIgnoreCase);

                    Shapes.FillRounded(g, pillBounds, pillRadius, emphasizePill ? Theme.SkyTint : Theme.SurfaceSubtle);
                    using (var pillPath = Shapes.RoundedRect(
                               new RectangleF(pillBounds.X + 0.5f, pillBounds.Y + 0.5f, Math.Max(1f, pillBounds.Width - 1f), Math.Max(1f, pillBounds.Height - 1f)),
                               pillRadius))
                    using (var pillBorder = new Pen(emphasizePill ? Theme.InfoBorder : Theme.Divider))
                    {
                        g.DrawPath(pillBorder, pillPath);
                    }

                    var valueRect = new Rectangle(
                        pillBounds.X + pillPadX,
                        pillBounds.Y,
                        Math.Max(0, pillBounds.Width - pillPadX * 2),
                        pillBounds.Height);
                    TextDraw.Draw(
                        g,
                        value,
                        valueFont,
                        valueRect,
                        emphasizePill ? Theme.BrandBlue : Theme.TextPrimary,
                        UiAlignment.GetTextDrawFlags(UiValueKind.Numeric));

                    int labelLeft = 0;
                    if (TryGetStatusDotColor(label, out var dotColor))
                    {
                        using var dotBrush = new SolidBrush(dotColor);
                        g.FillEllipse(dotBrush, 0f, y + (rowHeight - dotSize) / 2f, dotSize, dotSize);
                        labelLeft = dotSize + dotGap;
                    }

                    TextDraw.Draw(
                        g,
                        label,
                        labelFont,
                        new Rectangle(labelLeft, y, Math.Max(0, pillBounds.Left - labelLeft - this.Px(10)), rowHeight),
                        Theme.TextPrimary);

                    if (i < section.Items.Count - 1)
                    {
                        g.DrawLine(dividerPen, 0, y + rowHeight - 1, Width, y + rowHeight - 1);
                    }

                    y += rowHeight;
                }
            }
        }

        private static bool TryGetStatusDotColor(string label, out Color dotColor)
        {
            string normalized = (label ?? string.Empty).Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "pending approval":
                case "due today (utc)":
                    dotColor = Theme.GetBadgeColors("pending").Fore;
                    return true;
                case "won opportunities":
                    dotColor = Theme.GetBadgeColors("won").Fore;
                    return true;
                case "lost opportunities":
                case "overdue pending (utc)":
                    dotColor = Theme.GetBadgeColors("overdue").Fore;
                    return true;
                case "total won value":
                    dotColor = Theme.BrandBlue;
                    return true;
                default:
                    dotColor = Theme.GetBadgeColors(label).Fore;
                    return true;
            }
        }
    }
}

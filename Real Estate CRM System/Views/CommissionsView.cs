using System.Globalization;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Commission Management workspace backed by RealEstate.api (/commissions &amp; /commission-rules).
/// Admin sees two tabs (Commission Records &amp; Company Commission Settings);
/// Agent sees My Earned Commissions with a read-only active company commission rate banner.
/// </summary>
public sealed class CommissionsView : UserControl, IScrollHost
{
    private enum AdminTab
    {
        Records,
        Settings,
    }

    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private static readonly GridColumnSpec[] CommissionColumnSpecs =
    [
        new("CommissionCode", 122, 92f),
        new("EarnedDate", 118, 90f),
        new("Deal", 205, 185f),
        new("CreditedAgent", 148, 124f),
        new("BasisAmount", 132, 108f),
        new("AppliedRate", 102, 82f),
        new("CommissionAmount", 138, 114f),
        new("PaymentProgress", 138, 114f),
        new("Status", 112, 88f),
    ];

    private static readonly GridColumnSpec[] HistoryRateColumnSpecs =
    [
        new("Name", 210, 185f),
        new("Description", 250, 230f),
        new("RatePercent", 112, 90f),
        new("Usage", 120, 98f),
        new("Status", 106, 84f),
        new("LastUpdated", 156, 128f),
    ];

    private readonly CommissionsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnPrimaryCta;

    private readonly BufferedPanel? _tabStrip;
    private readonly SecondaryButton? _btnTabRecords;
    private readonly SecondaryButton? _btnTabSettings;

    private readonly BufferedTableLayoutPanel _kpiTable = new();
    private readonly List<KpiCard> _kpiCards = [];

    private readonly Panel _rateInfoBanner;
    private readonly Label _lblRateInfo;
    private readonly SecondaryButton? _btnManageSettings;

    private readonly CardPanel _card;
    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly CheckBox _chkDateFilter;
    private readonly DateTimePicker _dtpFrom;
    private readonly DateTimePicker _dtpTo;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnApprove;
    private readonly SecondaryButton? _btnMarkPaid;
    private readonly SecondaryButton? _btnCancelCommission;

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly DataGridView _grid = new();
    private readonly Label _lblEmptyState = new();

    private readonly BufferedPanel _paginationPanel = new();
    private readonly Label _lblPageSummary = new();
    private readonly Label _lblPageSizeCaption = new();
    private readonly ComboBox _cmbPageSize = new();
    private readonly SecondaryButton _btnPrevPage = new();
    private readonly SecondaryButton _btnNextPage = new();

    // Admin-only Company Commission Settings & Previous Commission Rates cards
    private readonly CardPanel? _settingsCard;
    private readonly Panel? _settingsBanner;
    private readonly Label? _lblSettingsBanner;
    private readonly SecondaryButton? _btnSettingsRetry;
    private readonly BufferedPanel? _activeHeroPanel;
    private readonly Label? _lblHeroEyebrow;
    private readonly Label? _lblHeroRuleName;
    private readonly Label? _lblHeroDescription;
    private readonly Label? _lblHeroRateValue;
    private readonly Label? _lblHeroStatus;
    private readonly List<(Label KeyLabel, Label ValueLabel, bool WrapText)> _settingsDetailRows = [];
    private readonly Dictionary<string, Label> _settingsDetailValues = new(StringComparer.Ordinal);
    private readonly PrimaryButton? _btnConfigureOrChangeRate;
    private readonly SecondaryButton? _btnEditActiveDetails;
    private readonly SecondaryButton? _btnSettingsRefresh;

    private readonly CardPanel? _historyCard;
    private readonly BufferedPanel? _historyActionPanel;
    private readonly Label? _lblHistoryActionHint;
    private readonly SecondaryButton? _btnActivateHistoryRate;
    private readonly DataGridView? _historyGrid;
    private readonly Label? _lblHistoryEmptyState;

    private AdminTab _activeTab = AdminTab.Records;
    private PaginatedAgentCommissionsDto? _lastCommissionPage;
    private List<AgentCommissionDto> _commissionItems = [];
    private CommissionRuleDto? _activeAdminRule;
    private List<CommissionRuleDto> _inactiveRuleItems = [];
    private ActiveCommissionRuleResponseDto? _activeRuleSnapshot;

    private int _currentPage = CommissionsQuery.DefaultPage;
    private int _pageSize = CommissionsQuery.DefaultPageSize;
    private bool _isLoading;
    private bool _hasLoadError;
    private bool _hasSettingsLoadError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;
    private bool IsShowingSettingsTab => IsAdmin && _activeTab == AdminTab.Settings;

    public CommissionsView(CrmApiClient api)
    {
        _controller = new CommissionsController(api ?? throw new ArgumentNullException(nameof(api)));

        _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 320 };
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            await ResetPageAndLoadAsync();
        };

        SuspendLayout();
        try
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Theme.Canvas;

            _viewport.Dock = DockStyle.Fill;
            _viewport.BackColor = Theme.Canvas;
            _viewport.Resize += (_, _) => SyncCanvasToViewport();

            _scrollBar.Dock = DockStyle.Right;
            _scrollBar.Width = this.Px(12);
            _scrollBar.Visible = false;
            _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

            _canvas.BackColor = Theme.Canvas;

            _pageTitle = new PageTitle
            {
                Eyebrow = "Management",
                Title = IsAdmin ? "Commissions" : "My Commissions",
                Subtitle = IsAdmin
                    ? "Manage company commission settings and track earned agent commissions."
                    : "View the active company commission rate and track your earned commissions and payout status.",
            };

            if (IsAdmin)
            {
                _btnPrimaryCta = new PrimaryButton { Text = "+ Create Commission" };
                _btnPrimaryCta.Click += async (_, _) => await HandlePrimaryCtaAsync();

                _tabStrip = new BufferedPanel { BackColor = Theme.Canvas };
                _btnTabRecords = new SecondaryButton { Text = "Commission Records", SolidSelected = true };
                _btnTabRecords.Click += async (_, _) => await SwitchAdminTabAsync(AdminTab.Records);

                _btnTabSettings = new SecondaryButton { Text = "Company Commission Settings", SolidSelected = true };
                _btnTabSettings.Click += async (_, _) => await SwitchAdminTabAsync(AdminTab.Settings);

                _tabStrip.Controls.Add(_btnTabRecords);
                _tabStrip.Controls.Add(_btnTabSettings);
            }

            _kpiTable.ColumnCount = 4;
            _kpiTable.RowCount = 1;
            _kpiTable.BackColor = Theme.Canvas;
            for (int i = 0; i < 4; i++)
            {
                _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
                var kpi = new KpiCard { Dock = DockStyle.Fill, Margin = new Padding(i == 0 ? 0 : 6, 0, i == 3 ? 0 : 6, 0) };
                _kpiCards.Add(kpi);
                _kpiTable.Controls.Add(kpi, i, 0);
            }
            _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _rateInfoBanner = new Panel
            {
                BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.08f),
                Padding = new Padding(this.Px(14), this.Px(8), this.Px(14), this.Px(8)),
            };
            _lblRateInfo = new Label
            {
                AutoSize = false,
                ForeColor = Theme.BrandNavy,
                Text = "Loading active company commission rate...",
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _rateInfoBanner.Controls.Add(_lblRateInfo);
            if (IsAdmin)
            {
                _btnManageSettings = new SecondaryButton { Text = "Company Settings" };
                _btnManageSettings.Click += async (_, _) => await SwitchAdminTabAsync(AdminTab.Settings);
                _rateInfoBanner.Controls.Add(_btnManageSettings);
            }

            _card = new CardPanel
            {
                Title = IsAdmin ? "Company Commission Records" : "My Earned Commissions",
                Subtitle = IsAdmin
                    ? "Calculated from Accepted Offer / Won Opportunity amounts with immutable rate snapshots."
                    : "Personal commissions credited to your account.",
                ContentInset = Theme.Metrics.CardInset,
            };

            _txtSearch = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                PlaceholderText = "Search code, deal, property, or reference...",
            };
            _txtSearch.TextChanged += (_, _) =>
            {
                if (_isSyncingFilters || IsShowingSettingsTab) return;
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            };

            _cmbStatusFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            PopulateStatusOptions();
            GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);
            _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            if (IsAdmin)
            {
                _cmbAgentFilter = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = Theme.White,
                    ForeColor = Theme.TextPrimary,
                };
                PopulateAgentOptions();
                GridStyler.ConfigureAutoDropDownWidth(_cmbAgentFilter, this);
                _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
                {
                    if (!_isSyncingFilters) await ResetPageAndLoadAsync();
                };
            }

            _chkDateFilter = new CheckBox
            {
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Text = "Earned Date",
                Checked = false,
            };
            _chkDateFilter.CheckedChanged += async (_, _) =>
            {
                if (_isSyncingFilters) return;
                SyncDatePickerEnabledState();
                await ResetPageAndLoadAsync();
            };

            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = utcToday.AddDays(-30), Enabled = false };
            _dtpTo = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = utcToday, Enabled = false };
            _dtpFrom.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };
            _dtpTo.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await LoadAllAsync();

            _actionPanel = new BufferedPanel { BackColor = Theme.SurfaceSubtle };
            _lblActionHint = new Label
            {
                AutoSize = false,
                BackColor = Theme.SurfaceSubtle,
                ForeColor = Theme.TextSecondary,
                Text = "Select a commission record to inspect details.",
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _btnDetails = new SecondaryButton { Text = "View Details" };
            _btnDetails.Click += (_, _) => OpenSelectedDetails();
            _actionPanel.Controls.Add(_lblActionHint);
            _actionPanel.Controls.Add(_btnDetails);

            if (IsAdmin)
            {
                _btnApprove = new SecondaryButton { Text = "Approve" };
                _btnApprove.Click += async (_, _) => await ApproveSelectedAsync();

                _btnMarkPaid = new SecondaryButton { Text = "Mark Paid" };
                _btnMarkPaid.Click += async (_, _) => await MarkSelectedPaidAsync();

                _btnCancelCommission = new SecondaryButton { Text = "Cancel Commission", Danger = true };
                _btnCancelCommission.Click += async (_, _) => await CancelSelectedAsync();

                _actionPanel.Controls.AddRange(
                [
                    _btnApprove,
                    _btnMarkPaid,
                    _btnCancelCommission,
                ]);
            }

            _banner = new Panel { Visible = false, Padding = new Padding(12, 8, 12, 8) };
            _lblBanner = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
            _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
            _btnRetry.Click += async (_, _) => await LoadAllAsync();
            _banner.Controls.Add(_lblBanner);
            _banner.Controls.Add(_btnRetry);

            GridStyler.Apply(_grid, this);
            GridStyler.EnableScrollForwarding(_grid);
            _grid.SelectionChanged += (_, _) => { if (!_isBindingGrid) UpdateActionState(); };
            _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenSelectedDetails(); };

            _lblEmptyState.Visible = false;
            _lblEmptyState.AutoSize = false;
            _lblEmptyState.BackColor = Theme.White;
            _lblEmptyState.ForeColor = Theme.TextSecondary;
            _lblEmptyState.TextAlign = ContentAlignment.MiddleCenter;

            _paginationPanel.BackColor = Theme.White;
            _lblPageSummary.AutoSize = false;
            _lblPageSummary.BackColor = Theme.White;
            _lblPageSummary.ForeColor = Theme.TextSecondary;
            _lblPageSummary.TextAlign = ContentAlignment.MiddleLeft;

            _lblPageSizeCaption.AutoSize = false;
            _lblPageSizeCaption.BackColor = Theme.White;
            _lblPageSizeCaption.ForeColor = Theme.TextSecondary;
            _lblPageSizeCaption.Text = "Rows";
            UiAlignment.ApplyText(_lblPageSizeCaption, middleVertical: true);

            _cmbPageSize.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbPageSize.BackColor = Theme.White;
            _cmbPageSize.ForeColor = Theme.TextPrimary;
            _cmbPageSize.Items.AddRange(["10", "25", "50", "100"]);
            _cmbPageSize.SelectedItem = "25";
            _cmbPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingFilters) return;
                if (int.TryParse(_cmbPageSize.SelectedItem?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int size))
                {
                    _pageSize = size;
                    await ResetPageAndLoadAsync();
                }
            };

            _btnPrevPage.Text = "Previous";
            _btnPrevPage.Click += async (_, _) =>
            {
                if (_currentPage > 1 && !_isLoading)
                {
                    _currentPage--;
                    await LoadCommissionsAsync();
                }
            };
            _btnNextPage.Text = "Next";
            _btnNextPage.Click += async (_, _) =>
            {
                if (_lastCommissionPage is not null && _currentPage < _lastCommissionPage.TotalPages && !_isLoading)
                {
                    _currentPage++;
                    await LoadCommissionsAsync();
                }
            };
            _paginationPanel.Controls.AddRange([_lblPageSummary, _lblPageSizeCaption, _cmbPageSize, _btnPrevPage, _btnNextPage]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbStatusFilter,
                _chkDateFilter,
                _dtpFrom,
                _dtpTo,
                _btnResetFilters,
                _btnRefresh,
                _actionPanel,
                _banner,
                _grid,
                _lblEmptyState,
                _paginationPanel,
            ]);
            if (_cmbAgentFilter is not null)
            {
                _card.Controls.Add(_cmbAgentFilter);
            }

            if (IsAdmin)
            {
                _settingsCard = new CardPanel
                {
                    Title = "Company Commission Settings",
                    Subtitle = "Company default commission percentage applied to newly created commissions from Accepted Offers. Changing the rate never modifies existing commission records.",
                    ContentInset = Theme.Metrics.CardInset,
                    Visible = false,
                };

                _settingsBanner = new Panel { Visible = false, Padding = new Padding(12, 8, 12, 8) };
                _lblSettingsBanner = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
                _btnSettingsRetry = new SecondaryButton { Text = "Retry", Visible = false };
                _btnSettingsRetry.Click += async (_, _) => await LoadSettingsAsync();
                _settingsBanner.Controls.Add(_lblSettingsBanner);
                _settingsBanner.Controls.Add(_btnSettingsRetry);

                _activeHeroPanel = new BufferedPanel { BackColor = Theme.SurfaceSubtle };
                _activeHeroPanel.Paint += OnPaintSettingsHero;

                _lblHeroEyebrow = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.TextSecondary,
                    Text = "DEFAULT COMPANY COMMISSION RATE",
                    TextAlign = ContentAlignment.MiddleLeft,
                };
                _lblHeroRuleName = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.BrandNavy,
                    Text = "Loading...",
                    TextAlign = ContentAlignment.MiddleLeft,
                };
                _lblHeroDescription = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.TextSecondary,
                    Text = "Checking current company commission rate...",
                    TextAlign = ContentAlignment.TopLeft,
                };
                _lblHeroRateValue = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.BrandNavy,
                    Text = "—",
                    TextAlign = ContentAlignment.MiddleRight,
                };
                _lblHeroStatus = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.TextSecondary,
                    Text = "Checking",
                };
                UiAlignment.ApplyText(_lblHeroStatus, middleVertical: true);
                _activeHeroPanel.Controls.AddRange(
                [
                    _lblHeroEyebrow,
                    _lblHeroRuleName,
                    _lblHeroDescription,
                    _lblHeroRateValue,
                    _lblHeroStatus,
                ]);

                AddSettingDetailRow("Name", "Rule Name");
                AddSettingDetailRow("Rate", "Active Commission Rate", alignRight: true);
                AddSettingDetailRow("Status", "Status");
                AddSettingDetailRow("Description", "Short Description", wrapText: true);
                AddSettingDetailRow("Updated", "Last Updated");
                AddSettingDetailRow("Usage", "Commissions Using This Rate", alignRight: true);

                _btnConfigureOrChangeRate = new PrimaryButton { Text = "Set Commission Rate" };
                _btnConfigureOrChangeRate.Click += async (_, _) => await ConfigureOrChangeRateAsync();

                _btnEditActiveDetails = new SecondaryButton { Text = "Edit Details", Visible = false };
                _btnEditActiveDetails.Click += async (_, _) => await EditActiveSettingDetailsAsync();

                _btnSettingsRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
                _btnSettingsRefresh.Click += async (_, _) => await LoadSettingsAsync();

                _settingsCard.Controls.Add(_settingsBanner);
                _settingsCard.Controls.Add(_activeHeroPanel);
                foreach (var (k, v, _) in _settingsDetailRows)
                {
                    _settingsCard.Controls.Add(k);
                    _settingsCard.Controls.Add(v);
                }
                _settingsCard.Controls.AddRange([_btnConfigureOrChangeRate, _btnEditActiveDetails, _btnSettingsRefresh]);

                _historyCard = new CardPanel
                {
                    Title = "Previous Commission Rates",
                    Subtitle = "Inactive company commission rates retained for historical commission records. Select a previous rate if you want to make it active again.",
                    ContentInset = Theme.Metrics.CardInset,
                    Visible = false,
                };

                _historyActionPanel = new BufferedPanel { BackColor = Theme.SurfaceSubtle };
                _lblHistoryActionHint = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.SurfaceSubtle,
                    ForeColor = Theme.TextSecondary,
                    Text = "Select a previous commission rate to make it active.",
                    TextAlign = ContentAlignment.MiddleLeft,
                };
                _btnActivateHistoryRate = new SecondaryButton { Text = "Activate Selected Rate", Enabled = false };
                _btnActivateHistoryRate.Click += async (_, _) => await ActivateSelectedHistoryRateAsync();
                _historyActionPanel.Controls.AddRange([_btnActivateHistoryRate, _lblHistoryActionHint]);

                _historyGrid = new DataGridView();
                GridStyler.Apply(_historyGrid, this);
                GridStyler.EnableScrollForwarding(_historyGrid);
                _historyGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
                _historyGrid.SelectionChanged += (_, _) => { if (!_isBindingGrid) UpdateActionState(); };
                _historyGrid.Columns.AddRange(
                [
                    new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Rule Name" },
                    new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description" },
                    RightCol("RatePercent", "Rate (%)"),
                    RightCol("Usage", "Commissions"),
                    new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" },
                    new DataGridViewTextBoxColumn { Name = "LastUpdated", HeaderText = "Last Updated" },
                ]);

                _lblHistoryEmptyState = new Label
                {
                    Visible = false,
                    AutoSize = false,
                    BackColor = Theme.White,
                    ForeColor = Theme.TextSecondary,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Text = "No previous commission rates on record yet.",
                };

                _historyCard.Controls.AddRange([_historyActionPanel, _historyGrid, _lblHistoryEmptyState]);
            }

            _canvas.Controls.Add(_pageTitle);
            if (_btnPrimaryCta is not null) _canvas.Controls.Add(_btnPrimaryCta);
            if (_tabStrip is not null) _canvas.Controls.Add(_tabStrip);
            _canvas.Controls.AddRange([_kpiTable, _rateInfoBanner, _card]);
            if (_settingsCard is not null) _canvas.Controls.Add(_settingsCard);
            if (_historyCard is not null) _canvas.Controls.Add(_historyCard);

            _viewport.Controls.Add(_canvas);
            Controls.Add(_viewport);
            Controls.Add(_scrollBar);

            _isInitialized = true;
            ConfigureCommissionGrid();
            UpdateTabVisibility();
            UpdateTabButtonStyles();
            ApplyKpiPlaceholders();
            UpdateActionState();
            SyncCanvasToViewport();
            LayoutCanvas();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void AddSettingDetailRow(string key, string caption, bool alignRight = false, bool wrapText = false)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Text = caption,
            TextAlign = ContentAlignment.TopLeft,
        };
        var valueLabel = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "—",
            TextAlign = alignRight ? ContentAlignment.TopRight : ContentAlignment.TopLeft,
        };
        _settingsDetailRows.Add((keyLabel, valueLabel, wrapText));
        _settingsDetailValues[key] = valueLabel;
    }

    private void OnPaintSettingsHero(object? sender, PaintEventArgs e)
    {
        if (_activeHeroPanel is null) return;
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, _activeHeroPanel.Width - 1), Math.Max(0, _activeHeroPanel.Height - 1));
    }

    private void PopulateStatusOptions()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbStatusFilter.Items.Clear();
            _cmbStatusFilter.Items.Add(new CommissionDropdownOption("All Statuses", null));
            foreach (var status in AgentCommissionStatuses.All)
            {
                _cmbStatusFilter.Items.Add(new CommissionDropdownOption(status, status));
            }
            _cmbStatusFilter.SelectedIndex = 0;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void PopulateAgentOptions()
    {
        if (_cmbAgentFilter is null) return;

        var prev = _cmbAgentFilter.SelectedItem as CommissionDropdownOption;
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            foreach (var option in _controller.BuildAgentFilterOptions())
            {
                _cmbAgentFilter.Items.Add(option);
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.ApiValue))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is CommissionDropdownOption opt &&
                        string.Equals(opt.ApiValue, prev.ApiValue, StringComparison.Ordinal))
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
            _isSyncingFilters = false;
        }
    }

    private void ConfigureCommissionGrid()
    {
        _grid.SuspendLayout();
        try
        {
            _grid.Rows.Clear();
            _grid.Columns.Clear();

            _card.Title = IsAdmin ? "Company Commission Records" : "My Earned Commissions";
            _card.Subtitle = IsAdmin
                ? "Calculated from Accepted Offer / Won Opportunity amounts with immutable rate snapshots."
                : "Personal commissions credited to your account.";
            _grid.Columns.AddRange(
            [
                new DataGridViewTextBoxColumn { Name = "CommissionCode", HeaderText = "Code" },
                new DataGridViewTextBoxColumn { Name = "EarnedDate", HeaderText = "Earned Date" },
                new DataGridViewTextBoxColumn { Name = "Deal", HeaderText = "Opportunity / Property" },
                new DataGridViewTextBoxColumn { Name = "CreditedAgent", HeaderText = "Credited Agent" },
                RightCol("BasisAmount", "Basis (₱)"),
                RightCol("AppliedRate", "Rate (%)"),
                RightCol("CommissionAmount", "Commission (₱)"),
                new DataGridViewTextBoxColumn { Name = "PaymentProgress", HeaderText = "Payment Progress" },
                new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" },
            ]);
        }
        finally
        {
            _grid.ResumeLayout(false);
        }
    }

    private static DataGridViewTextBoxColumn RightCol(string name, string header)
    {
        var col = new DataGridViewTextBoxColumn { Name = name, HeaderText = header };
        GridStyler.AlignRight(col);
        return col;
    }

    private void UpdateTabVisibility()
    {
        bool settings = IsShowingSettingsTab;
        if (_btnPrimaryCta is not null) _btnPrimaryCta.Visible = !settings;
        _kpiTable.Visible = !settings;
        _rateInfoBanner.Visible = !settings;
        _card.Visible = !settings;
        if (_settingsCard is not null) _settingsCard.Visible = settings;
        if (_historyCard is not null) _historyCard.Visible = settings;
    }

    private void UpdateTabButtonStyles()
    {
        if (!IsAdmin || _btnTabRecords is null || _btnTabSettings is null) return;
        _btnTabRecords.Selected = _activeTab == AdminTab.Records;
        _btnTabSettings.Selected = _activeTab == AdminTab.Settings;
    }

    private async Task SwitchAdminTabAsync(AdminTab tab)
    {
        if (!IsAdmin || _activeTab == tab || _isLoading) return;

        _activeTab = tab;
        SetScrollOffset(0);
        UpdateTabVisibility();
        UpdateTabButtonStyles();
        UpdateActionState();
        LayoutCanvas();
        await LoadCurrentTabAsync();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadAllAsync();
        }
    }

    public async Task LoadAllAsync()
    {
        if (IsDisposed || !_controller.IsAuthenticated || !_controller.HasActiveDatabase)
        {
            return;
        }

        var tasks = new List<Task>
        {
            LoadActiveRuleBannerSafeAsync(),
            LoadCurrentTabAsync(),
        };
        if (IsAdmin)
        {
            tasks.Add(LoadAgentsSafeAsync());
        }

        await Task.WhenAll(tasks);
    }

    private Task LoadCurrentTabAsync() =>
        IsShowingSettingsTab ? LoadSettingsAsync() : LoadCommissionsAsync();

    private async Task LoadAgentsSafeAsync()
    {
        if (await _controller.LoadAgentsSafeAsync(_viewCts.Token) && !IsDisposed)
        {
            PopulateAgentOptions();
        }
    }

    private async Task LoadActiveRuleBannerSafeAsync()
    {
        var snapshot = await _controller.LoadActiveRuleSafeAsync(_viewCts.Token);
        if (IsDisposed) return;

        if (snapshot is not null)
        {
            _activeRuleSnapshot = snapshot;
            UpdateRateInfoBanner();
        }
        else if (_activeRuleSnapshot is null)
        {
            _lblRateInfo.Text = "Active company commission rate is currently unavailable.";
        }
    }

    private void UpdateRateInfoBanner()
    {
        if (_activeRuleSnapshot is null)
        {
            _rateInfoBanner.BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.08f);
            _lblRateInfo.ForeColor = Theme.BrandNavy;
            _lblRateInfo.Text = "Loading active company commission rate...";
            if (_btnManageSettings is not null) _btnManageSettings.Text = "Company Settings";
            return;
        }

        if (_activeRuleSnapshot.HasActiveRule && _activeRuleSnapshot.ActiveRule is { } rule)
        {
            _rateInfoBanner.BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.08f);
            _lblRateInfo.ForeColor = Theme.BrandNavy;
            if (IsAdmin)
            {
                _lblRateInfo.Text = $"Company Default Commission Rate: {rule.RatePercent:0.####}%  •  {rule.Name} (Active)";
                if (_btnManageSettings is not null) _btnManageSettings.Text = "Company Settings";
            }
            else
            {
                _lblRateInfo.Text = !string.IsNullOrWhiteSpace(rule.Description)
                    ? $"Active Company Commission Rate: {rule.RatePercent:0.####}%  •  {rule.Name} — {rule.Description} (Read-only)"
                    : $"Active Company Commission Rate: {rule.RatePercent:0.####}%  •  {rule.Name} (Default company rate — Read-only)";
            }
        }
        else
        {
            _rateInfoBanner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f);
            _lblRateInfo.ForeColor = Theme.NegativeDelta;
            if (IsAdmin)
            {
                _lblRateInfo.Text = "No active company commission rate is configured. Set a default rate in Company Commission Settings before creating commissions.";
                if (_btnManageSettings is not null) _btnManageSettings.Text = "Set Commission Rate";
            }
            else
            {
                _lblRateInfo.Text = "Active Company Commission Rate: Not currently configured.";
            }
        }
    }

    private async Task LoadCommissionsAsync(int? selectIdAfterLoad = null, string? successBannerMessage = null)
    {
        if (IsDisposed || !_controller.IsAuthenticated || !_controller.HasActiveDatabase)
        {
            return;
        }

        if (_chkDateFilter.Checked && _dtpFrom.Value.Date > _dtpTo.Value.Date)
        {
            ShowBanner("The 'From' date cannot be after the 'To' date.", BannerKind.Error, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        _hasLoadError = false;
        UpdateActionState();
        UpdatePaginationControls();

        try
        {
            var query = _controller.BuildQuery(
                search: _txtSearch.Text,
                status: (_cmbStatusFilter.SelectedItem as CommissionDropdownOption)?.ApiValue,
                creditedAgentUserId: IsAdmin ? (_cmbAgentFilter?.SelectedItem as CommissionDropdownOption)?.ApiValue : null,
                dateFilterEnabled: _chkDateFilter.Checked,
                fromDate: _dtpFrom.Value.Date,
                toDate: _dtpTo.Value.Date,
                page: _currentPage,
                pageSize: _pageSize);

            var result = await _controller.LoadCommissionsAsync(query, includeActiveRuleBanner: false, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded && result.Page is not null)
            {
                _currentPage = result.EffectivePage;
                _lastCommissionPage = result.Page;
                _commissionItems = result.Page.Items.ToList();
                _hasLoadError = false;
                if (!string.IsNullOrWhiteSpace(successBannerMessage))
                {
                    ShowBanner(successBannerMessage, BannerKind.Success, showRetry: false);
                }
                else
                {
                    HideBanner();
                }

                BindCommissionKpis(result.Page);
                BindCommissionGrid(selectIdAfterLoad);
            }
            else
            {
                _hasLoadError = true;
                _lastCommissionPage = null;
                _commissionItems = [];
                ApplyKpiUnavailable();
                BindCommissionGrid(null);
                ShowBanner(result.ErrorMessage ?? "Unable to load commissions.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoading = false;
                if (!IsDisposed)
                {
                    UpdateActionState();
                    UpdatePaginationControls();
                    UpdateEmptyOverlay();
                    LayoutCanvas();
                }
            }
        }
    }

    private async Task LoadSettingsAsync(int? selectHistoryRuleId = null, string? successBannerMessage = null)
    {
        if (!IsAdmin || IsDisposed || !_controller.IsAuthenticated || !_controller.HasActiveDatabase)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        _hasSettingsLoadError = false;
        UpdateActionState();

        try
        {
            var result = await _controller.LoadSettingsAsync(cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded)
            {
                _activeAdminRule = result.ActiveRule;
                _inactiveRuleItems = result.AllRules.Where(r => !r.IsActive).ToList();
                _activeRuleSnapshot = result.ActiveSnapshot ?? new ActiveCommissionRuleResponseDto
                {
                    HasActiveRule = _activeAdminRule is not null,
                    ActiveRule = _activeAdminRule,
                };
                UpdateRateInfoBanner();

                if (!string.IsNullOrWhiteSpace(successBannerMessage))
                {
                    ShowSettingsBanner(successBannerMessage, BannerKind.Success, showRetry: false);
                }
                else
                {
                    HideSettingsBanner();
                }

                BindSettingsView();
                BindHistoryGrid(selectHistoryRuleId);
            }
            else
            {
                _hasSettingsLoadError = true;
                _activeAdminRule = null;
                _inactiveRuleItems = [];
                BindSettingsView();
                BindHistoryGrid(null);
                ShowSettingsBanner(result.ErrorMessage ?? "Failed to load company commission settings.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoading = false;
                if (!IsDisposed)
                {
                    UpdateActionState();
                    UpdateHistoryEmptyOverlay();
                    LayoutCanvas();
                }
            }
        }
    }

    private void ApplyKpiPlaceholders()
    {
        string prefix = IsAdmin ? "" : "My ";
        SetKpi(0, $"{prefix}Pending Commissions", "—", string.Empty, "Loading...", DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(1, $"{prefix}Approved Commissions", "—", string.Empty, "Loading...", DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(2, $"{prefix}Paid Commissions", "—", string.Empty, "Loading...", DeltaDirection.Neutral, Glyphs.Payments);
        SetKpi(3, IsAdmin ? "Total Active Commissions" : "Total Earned", "—", string.Empty, "Loading...", DeltaDirection.Neutral, Glyphs.Sales);
    }

    private void ApplyKpiUnavailable()
    {
        string prefix = IsAdmin ? "" : "My ";
        SetKpi(0, $"{prefix}Pending Commissions", "—", string.Empty, "Unavailable", DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(1, $"{prefix}Approved Commissions", "—", string.Empty, "Unavailable", DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(2, $"{prefix}Paid Commissions", "—", string.Empty, "Unavailable", DeltaDirection.Neutral, Glyphs.Payments);
        SetKpi(3, IsAdmin ? "Total Active Commissions" : "Total Earned", "—", string.Empty, "Unavailable", DeltaDirection.Neutral, Glyphs.Sales);
    }

    private void BindCommissionKpis(PaginatedAgentCommissionsDto page)
    {
        string prefix = IsAdmin ? "" : "My ";
        SetKpi(0, $"{prefix}Pending Commissions", Formatters.CurrencyExact(page.TotalPendingAmount),
            string.Empty, "Awaiting approval", DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(1, $"{prefix}Approved Commissions", Formatters.CurrencyExact(page.TotalApprovedAmount),
            string.Empty, "Ready for payout", page.TotalApprovedAmount > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Commissions);
        SetKpi(2, $"{prefix}Paid Commissions", Formatters.CurrencyExact(page.TotalPaidAmount),
            string.Empty, "Completed payouts", page.TotalPaidAmount > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Payments);
        SetKpi(3, IsAdmin ? "Total Active Commissions" : "Total Earned", Formatters.CurrencyExact(page.TotalActiveAmount),
            $"{page.ActiveCount} active record(s)", "Excludes Cancelled", DeltaDirection.Neutral, Glyphs.Sales);
    }

    private void SetKpi(int index, string title, string value, string deltaText, string period, DeltaDirection dir, string glyph)
    {
        if (index < 0 || index >= _kpiCards.Count) return;
        var card = _kpiCards[index];
        card.Title = title;
        card.Value = value;
        card.DeltaText = deltaText;
        card.DeltaPeriod = period;
        card.DeltaDirection = dir;
        card.Glyph = glyph;
    }

    private void BindCommissionGrid(int? selectId)
    {
        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int rowToSelect = _commissionItems.Count > 0 ? 0 : -1;
            for (int i = 0; i < _commissionItems.Count; i++)
            {
                var c = _commissionItems[i];
                string dateText = DateOnly.TryParse(c.EarnedDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? d.ToString("MMM d, yyyy", Formatters.Culture)
                    : c.EarnedDate;

                int idx = _grid.Rows.Add(
                    c.CommissionCode,
                    dateText,
                    $"{c.OpportunityCode} — {c.PropertyName}",
                    c.CreditedAgentFullName ?? c.CreditedAgentUserId,
                    Formatters.CurrencyExact(c.BasisAmount),
                    $"{c.AppliedRatePercent:0.####}%",
                    Formatters.CurrencyExact(c.CommissionAmount),
                    c.DealPaymentProgressDisplay,
                    c.Status);

                _grid.Rows[idx].Tag = c;
                if (selectId.HasValue && c.AgentCommissionId == selectId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _grid.ClearSelection();
            if (rowToSelect >= 0)
            {
                _grid.Rows[rowToSelect].Selected = true;
                _grid.CurrentCell = _grid.Rows[rowToSelect].Cells[0];
            }

            _grid.ResumeLayout();
        }
        finally
        {
            _isBindingGrid = false;
        }

        GridStyler.ApplyResponsiveColumns(_grid, this, CommissionColumnSpecs);
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyOverlay();
    }

    private void BindSettingsView()
    {
        if (!IsAdmin || _lblHeroRuleName is null || _lblHeroDescription is null || _lblHeroRateValue is null || _lblHeroStatus is null)
        {
            return;
        }

        if (_hasSettingsLoadError)
        {
            _lblHeroRuleName.Text = "Settings Unavailable";
            _lblHeroDescription.Text = "Unable to load company commission settings. Use Retry below to try again.";
            _lblHeroRateValue.Text = "—";
            _lblHeroStatus.Text = "Unavailable";
            _lblHeroStatus.ForeColor = Theme.NegativeDelta;
            foreach (var v in _settingsDetailValues.Values) v.Text = "—";
            UiAlignment.Apply(_settingsDetailValues["Rate"], UiValueKind.Numeric);
            if (_btnConfigureOrChangeRate is not null) _btnConfigureOrChangeRate.Text = "Set Commission Rate";
            if (_btnEditActiveDetails is not null) _btnEditActiveDetails.Visible = false;
            return;
        }

        if (_activeAdminRule is { } active)
        {
            string desc = string.IsNullOrWhiteSpace(active.Description)
                ? "No description provided."
                : active.Description.Trim();
            string updatedText = active.UpdatedAt.HasValue
                ? LeadDialogHelper.FormatTimestamp(active.UpdatedAt.Value)
                : $"{LeadDialogHelper.FormatTimestamp(active.CreatedAt)} (Created)";
            int refCount = active.ReferencedCommissionCount ?? 0;

            _lblHeroRuleName.Text = active.Name;
            _lblHeroDescription.Text = desc;
            _lblHeroRateValue.Text = $"{active.RatePercent:0.####}%";
            _lblHeroStatus.Text = "Active";
            _lblHeroStatus.ForeColor = Theme.PositiveDelta;

            _settingsDetailValues["Name"].Text = active.Name;
            _settingsDetailValues["Rate"].Text = $"{active.RatePercent:0.####}%";
            UiAlignment.Apply(_settingsDetailValues["Rate"], UiValueKind.Numeric);
            _settingsDetailValues["Status"].Text = "Active (Company Default)";
            _settingsDetailValues["Description"].Text = desc;
            _settingsDetailValues["Updated"].Text = updatedText;
            _settingsDetailValues["Usage"].Text = refCount.ToString("N0", Formatters.Culture);

            if (_btnConfigureOrChangeRate is not null) _btnConfigureOrChangeRate.Text = "Change Commission Rate";
            if (_btnEditActiveDetails is not null) _btnEditActiveDetails.Visible = true;
        }
        else
        {
            _lblHeroRuleName.Text = "No Active Commission Rate Configured";
            _lblHeroDescription.Text = "Set an initial company commission percentage to enable commission previews and creation.";
            _lblHeroRateValue.Text = "—";
            _lblHeroStatus.Text = "Not Configured";
            _lblHeroStatus.ForeColor = Theme.NegativeDelta;

            _settingsDetailValues["Name"].Text = "Not configured";
            _settingsDetailValues["Rate"].Text = "Not configured";
            UiAlignment.Apply(_settingsDetailValues["Rate"], UiValueKind.Text);
            _settingsDetailValues["Status"].Text = "Inactive / Not Configured";
            _settingsDetailValues["Description"].Text = "No active default commission rate has been set yet.";
            _settingsDetailValues["Updated"].Text = "—";
            _settingsDetailValues["Usage"].Text = "0";

            if (_btnConfigureOrChangeRate is not null) _btnConfigureOrChangeRate.Text = "Set Commission Rate";
            if (_btnEditActiveDetails is not null) _btnEditActiveDetails.Visible = false;
        }
    }

    private void BindHistoryGrid(int? selectRuleId)
    {
        if (!IsAdmin || _historyGrid is null) return;

        _isBindingGrid = true;
        try
        {
            _historyGrid.SuspendLayout();
            _historyGrid.Rows.Clear();

            int rowToSelect = _inactiveRuleItems.Count > 0 ? 0 : -1;
            for (int i = 0; i < _inactiveRuleItems.Count; i++)
            {
                var r = _inactiveRuleItems[i];
                int refCount = r.ReferencedCommissionCount ?? 0;
                string desc = string.IsNullOrWhiteSpace(r.Description) ? "—" : r.Description.Trim();
                string lastUpdated = LeadDialogHelper.FormatTimestamp(r.UpdatedAt ?? r.CreatedAt);

                int idx = _historyGrid.Rows.Add(
                    r.Name,
                    desc,
                    $"{r.RatePercent:0.####}%",
                    refCount.ToString("N0", Formatters.Culture),
                    "Inactive",
                    lastUpdated);

                _historyGrid.Rows[idx].Tag = r;
                if (selectRuleId.HasValue && r.CommissionRuleId == selectRuleId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _historyGrid.ClearSelection();
            if (rowToSelect >= 0)
            {
                _historyGrid.Rows[rowToSelect].Selected = true;
                _historyGrid.CurrentCell = _historyGrid.Rows[rowToSelect].Cells[0];
            }

            _historyGrid.ResumeLayout();
        }
        finally
        {
            _isBindingGrid = false;
        }

        GridStyler.ApplyResponsiveColumns(_historyGrid, this, HistoryRateColumnSpecs);
        UpdateActionState();
        UpdateHistoryEmptyOverlay();
    }

    private AgentCommissionDto? GetSelectedCommission() =>
        !IsShowingSettingsTab && _grid.SelectedRows.Count > 0
            ? _grid.SelectedRows[0].Tag as AgentCommissionDto
            : null;

    private CommissionRuleDto? GetSelectedHistoryRule() =>
        IsShowingSettingsTab && _historyGrid is not null && _historyGrid.SelectedRows.Count > 0
            ? _historyGrid.SelectedRows[0].Tag as CommissionRuleDto
            : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedCommission();
        var historyRule = GetSelectedHistoryRule();
        var actionState = _controller.EvaluateActionState(
            selected,
            historyRule,
            IsShowingSettingsTab,
            _isLoading,
            _chkDateFilter.Checked,
            _activeAdminRule is not null);

        _cmbStatusFilter.Enabled = !_isLoading;
        _btnResetFilters.Enabled = !_isLoading;
        _btnRefresh.Enabled = actionState.CanRefresh;
        _txtSearch.Enabled = actionState.CanFilter;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Enabled = actionState.CanFilter;
        _chkDateFilter.Enabled = actionState.CanFilter;
        SyncDatePickerEnabledState();
        if (_btnPrimaryCta is not null) _btnPrimaryCta.Enabled = actionState.CanCreateCommission;
        if (_btnTabRecords is not null) _btnTabRecords.Enabled = !_isLoading;
        if (_btnTabSettings is not null) _btnTabSettings.Enabled = !_isLoading;
        if (_btnManageSettings is not null) _btnManageSettings.Enabled = !_isLoading;
        UpdateTabButtonStyles();

        if (IsShowingSettingsTab)
        {
            if (_btnConfigureOrChangeRate is not null) _btnConfigureOrChangeRate.Enabled = actionState.CanConfigureOrChangeRate;
            if (_btnEditActiveDetails is not null) _btnEditActiveDetails.Enabled = actionState.CanEditActiveSettingDetails;
            if (_btnSettingsRefresh is not null) _btnSettingsRefresh.Enabled = actionState.CanRefresh;

            if (_btnActivateHistoryRate is not null)
            {
                _btnActivateHistoryRate.Enabled = actionState.CanActivateSelectedHistoryRate;
            }
            if (_lblHistoryActionHint is not null)
            {
                _lblHistoryActionHint.Text = historyRule is null
                    ? "Select a previous commission rate to make it active."
                    : $"{historyRule.Name} ({historyRule.RatePercent:0.####}%)  •  {historyRule.ReferencedCommissionCount ?? 0} commission(s) recorded at this rate";
            }
            return;
        }

        _btnDetails.Enabled = actionState.CanViewDetails;
        if (_btnApprove is not null) _btnApprove.Enabled = actionState.CanApprove;
        if (_btnMarkPaid is not null) _btnMarkPaid.Enabled = actionState.CanMarkPaid;
        if (_btnCancelCommission is not null) _btnCancelCommission.Enabled = actionState.CanCancel;

        _lblActionHint.Text = actionState.ActionHint;
    }

    private void SyncDatePickerEnabledState()
    {
        bool enabled = !_isLoading && !IsShowingSettingsTab && _chkDateFilter.Checked;
        _dtpFrom.Enabled = enabled;
        _dtpTo.Enabled = enabled;
    }

    private void UpdatePaginationControls()
    {
        if (IsShowingSettingsTab) return;

        if (_hasLoadError)
        {
            _lblPageSummary.Text = "Unable to load commissions.";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            return;
        }

        if (_lastCommissionPage is null)
        {
            _lblPageSummary.Text = _isLoading ? "Loading commissions from API..." : "Showing 0 commission record(s).";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            return;
        }

        int total = _lastCommissionPage.TotalCount;
        int start = total == 0 ? 0 : ((_lastCommissionPage.Page - 1) * _lastCommissionPage.PageSize) + 1;
        int end = total == 0 ? 0 : Math.Min(total, start + _commissionItems.Count - 1);
        _lblPageSummary.Text = $"Showing {start}–{end} of {total} record(s)  •  Page {_lastCommissionPage.Page} of {Math.Max(1, _lastCommissionPage.TotalPages)}";
        _btnPrevPage.Enabled = !_isLoading && _lastCommissionPage.Page > 1;
        _btnNextPage.Enabled = !_isLoading && _lastCommissionPage.Page < _lastCommissionPage.TotalPages;
        _cmbPageSize.Enabled = !_isLoading;
    }

    private void UpdateEmptyOverlay()
    {
        bool empty = _grid.Rows.Count == 0;
        if (!empty)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        _lblEmptyState.Text = _isLoading
            ? "Loading data from API..."
            : _hasLoadError
                ? "Unable to load data. Use Retry above to try again."
                : IsAdmin
                    ? "No commission records match the active filters."
                    : "You have no commission records matching the active filters.";
        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private void UpdateHistoryEmptyOverlay()
    {
        if (_historyGrid is null || _lblHistoryEmptyState is null) return;

        bool empty = _historyGrid.Rows.Count == 0;
        if (!empty)
        {
            _lblHistoryEmptyState.Visible = false;
            return;
        }

        _lblHistoryEmptyState.Text = _isLoading
            ? "Loading previous commission rates..."
            : _hasSettingsLoadError
                ? "Unable to load previous commission rates."
                : "No previous commission rates on record yet.";
        _lblHistoryEmptyState.Visible = true;
        _lblHistoryEmptyState.BringToFront();
    }

    private async Task ResetPageAndLoadAsync()
    {
        _currentPage = CommissionsQuery.DefaultPage;
        await LoadCurrentTabAsync();
    }

    private async Task ResetFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _searchDebounceTimer.Stop();
            _txtSearch.Text = string.Empty;
            if (_cmbStatusFilter.Items.Count > 0) _cmbStatusFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _chkDateFilter.Checked = false;
            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom.Value = utcToday.AddDays(-30);
            _dtpTo.Value = utcToday;
            _currentPage = CommissionsQuery.DefaultPage;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        SyncDatePickerEnabledState();
        UpdateTabButtonStyles();
        await LoadCurrentTabAsync();
    }

    private async Task HandlePrimaryCtaAsync()
    {
        if (!IsAdmin || _isLoading) return;

        using var createDlg = new CreateCommissionDialog(_controller);
        if (createDlg.ShowDialog(FindForm()) == DialogResult.OK && createDlg.CreatedCommission is not null)
        {
            await LoadCommissionsAsync(
                createDlg.CreatedCommission.AgentCommissionId,
                $"Commission '{createDlg.CreatedCommission.CommissionCode}' created.");
        }
    }

    private void OpenSelectedDetails()
    {
        var selected = GetSelectedCommission();
        if (selected is null) return;

        using var dlg = new CommissionDetailsDialog(_controller, selected);
        dlg.ShowDialog(FindForm());
    }

    private async Task ApproveSelectedAsync()
    {
        var selected = GetSelectedCommission();
        if (!IsAdmin || selected is null || _isLoading || IsDisposed) return;

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm Commission Approval — {selected.CommissionCode}",
            HeaderTitle = "Approve Agent Commission",
            HeaderSubtitle = $"{selected.CommissionCode}  •  {Formatters.CurrencyExact(selected.CommissionAmount)}",
            BadgeText = selected.Status,
            SummaryTitle = "Commission Record to Approve",
            SummarySubtitle = "Review credited agent and calculation details before approving.",
            Rows =
            [
                ("Commission", selected.CommissionCode, UiValueKind.Text),
                ("Credited Agent", selected.CreditedAgentFullName ?? selected.CreditedAgentUserId, UiValueKind.Text),
                ("Deal", $"{selected.OpportunityCode} — {selected.PropertyCode}", UiValueKind.Text),
                ("Basis & Rate", $"{Formatters.CurrencyExact(selected.BasisAmount)} @ {selected.AppliedRatePercent:0.####}%", UiValueKind.Numeric),
                ("Commission Amount", Formatters.CurrencyExact(selected.CommissionAmount), UiValueKind.Numeric),
                ("Status Transition", $"{selected.Status} -> Approved", UiValueKind.Text),
            ],
            ImpactMessage = "Approving moves this commission from Pending to Approved (one-way from Pending). Once Approved, it can be marked Paid or Cancelled.",
            ConfirmButtonText = "Yes, Approve",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = false,
        });

        if (!confirmed || IsDisposed || _isLoading) return;

        AgentCommissionDto? updated = null;
        _isLoading = true;
        UpdateActionState();
        UpdatePaginationControls();

        try
        {
            var result = await _controller.ApproveCommissionAsync(selected.AgentCommissionId, _viewCts.Token);
            if (result.WasCanceled || result.SessionExpired) return;
            if (!result.Succeeded || result.Data is null)
            {
                if (!IsDisposed) ShowBanner(result.ErrorMessage ?? "Failed to approve commission.", BannerKind.Error, showRetry: false);
                return;
            }

            updated = result.Data;
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
                UpdatePaginationControls();
            }
        }

        if (!IsDisposed && updated is not null)
        {
            await LoadCommissionsAsync(
                updated.AgentCommissionId,
                $"Commission '{updated.CommissionCode}' approved.");
        }
    }

    private async Task MarkSelectedPaidAsync()
    {
        var selected = GetSelectedCommission();
        if (!IsAdmin || selected is null || _isLoading) return;

        using var dlg = new MarkCommissionPaidDialog(_controller, selected);
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.UpdatedCommission is not null)
        {
            await LoadCommissionsAsync(
                dlg.UpdatedCommission.AgentCommissionId,
                $"Commission '{dlg.UpdatedCommission.CommissionCode}' marked as Paid.");
        }
    }

    private async Task CancelSelectedAsync()
    {
        var selected = GetSelectedCommission();
        if (!IsAdmin || selected is null || _isLoading) return;

        using var dlg = new CancelCommissionDialog(_controller, selected);
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.UpdatedCommission is not null)
        {
            await LoadCommissionsAsync(
                dlg.UpdatedCommission.AgentCommissionId,
                $"Commission '{dlg.UpdatedCommission.CommissionCode}' cancelled.");
        }
    }

    private async Task ConfigureOrChangeRateAsync()
    {
        if (!IsAdmin || _isLoading || IsDisposed) return;

        var mode = _activeAdminRule is null
            ? CommissionSettingDialogMode.ConfigureInitial
            : CommissionSettingDialogMode.ChangeRate;

        using var dlg = new CommissionRuleEditorDialog(_controller, mode, _activeAdminRule);
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.SavedRule is not null)
        {
            string msg = mode == CommissionSettingDialogMode.ConfigureInitial
                ? $"Company commission rate set to {dlg.SavedRule.RatePercent:0.####}% ({dlg.SavedRule.Name})."
                : $"Company commission rate updated to {dlg.SavedRule.RatePercent:0.####}% ({dlg.SavedRule.Name}). Existing commission records retain their original rate.";
            await LoadSettingsAsync(successBannerMessage: msg);
        }
    }

    private async Task EditActiveSettingDetailsAsync()
    {
        if (!IsAdmin || _activeAdminRule is null || _isLoading || IsDisposed) return;

        using var dlg = new CommissionRuleEditorDialog(_controller, CommissionSettingDialogMode.EditDetails, _activeAdminRule);
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.SavedRule is not null)
        {
            await LoadSettingsAsync(
                successBannerMessage: $"Company commission setting '{dlg.SavedRule.Name}' ({dlg.SavedRule.RatePercent:0.####}%) updated.");
        }
    }

    private async Task ActivateSelectedHistoryRateAsync()
    {
        var selected = GetSelectedHistoryRule();
        if (!IsAdmin || selected is null || _isLoading || IsDisposed) return;

        string currentActiveText = _activeAdminRule is not null
            ? $"{_activeAdminRule.Name} ({_activeAdminRule.RatePercent:0.####}%)"
            : "None";

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = "Activate Company Commission Rate",
            HeaderTitle = "Activate Historical Commission Rate",
            HeaderSubtitle = $"{selected.Name} ({selected.RatePercent:0.####}%)",
            BadgeText = "Rate Change",
            SummaryTitle = "Commission Rate Switch",
            SummarySubtitle = "Switching the active company rate applies to future commissions only.",
            Rows =
            [
                ("Selected Rate", $"{selected.Name} ({selected.RatePercent:0.####}%)", UiValueKind.Text),
                ("Rule Code", selected.RuleCode, UiValueKind.Text),
                ("Current Active Rate", currentActiveText, UiValueKind.Text),
            ],
            ImpactMessage = "Activating this historical rate immediately makes it the company-wide active rate and deactivates any currently active rate. Existing commission records always retain their original snapshotted rate.",
            ConfirmButtonText = "Yes, Activate Rate",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Warning,
            DangerConfirmButton = false,
        });

        if (!confirmed || IsDisposed || _isLoading)
        {
            return;
        }

        CommissionRuleDto? updated = null;
        _isLoading = true;
        UpdateActionState();

        try
        {
            var result = await _controller.SetCommissionRuleStatusAsync(selected.CommissionRuleId, isActive: true, _viewCts.Token);
            if (result.WasCanceled || result.SessionExpired) return;
            if (!result.Succeeded || result.Data is null)
            {
                if (!IsDisposed) ShowSettingsBanner(result.ErrorMessage ?? "Failed to activate commission rate.", BannerKind.Error, showRetry: false);
                return;
            }

            updated = result.Data;
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }

        if (!IsDisposed && updated is not null)
        {
            await LoadSettingsAsync(
                successBannerMessage: $"Active company commission rate switched to {updated.RatePercent:0.####}% ({updated.Name}).");
        }
    }

    private void ShowSettingsBanner(string message, BannerKind kind, bool showRetry)
    {
        if (_settingsBanner is null || _lblSettingsBanner is null || _btnSettingsRetry is null) return;

        _lblSettingsBanner.Text = message;
        ApplyBannerStyle(_settingsBanner, _lblSettingsBanner, kind);
        _btnSettingsRetry.Visible = showRetry;
        _settingsBanner.Visible = true;
        LayoutCanvas();
    }

    private void HideSettingsBanner()
    {
        if (_settingsBanner is null || _btnSettingsRetry is null) return;
        if (_settingsBanner.Visible)
        {
            _settingsBanner.Visible = false;
            _btnSettingsRetry.Visible = false;
            LayoutCanvas();
        }
    }

    private static void ApplyBannerStyle(Panel panel, Label label, BannerKind kind)
    {
        switch (kind)
        {
            case BannerKind.Success:
                panel.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.12f);
                label.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                panel.BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.10f);
                label.ForeColor = Theme.BrandNavy;
                break;
            default:
                panel.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.NegativeDelta;
                break;
        }
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        _lblBanner.Text = message;
        switch (kind)
        {
            case BannerKind.Success:
                _banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.12f);
                _lblBanner.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                _banner.BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.10f);
                _lblBanner.ForeColor = Theme.BrandNavy;
                break;
            default:
                _banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                _lblBanner.ForeColor = Theme.NegativeDelta;
                break;
        }

        _btnRetry.Visible = showRetry;
        _banner.Visible = true;
        LayoutCanvas();
    }

    private void HideBanner()
    {
        if (_banner.Visible)
        {
            _banner.Visible = false;
            _btnRetry.Visible = false;
            LayoutCanvas();
        }
    }

    public void ScrollByWheel(int wheelDelta)
    {
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines <= 0 ? _viewport.ClientSize.Height : lines * this.Px(20);
        SetScrollOffset(_scrollOffset - (int)(wheelDelta / 120f * step));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollByWheel(e.Delta);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        if (!IsDisposed)
        {
            _scrollBar.Width = this.Px(12);
            SyncCanvasToViewport();
            LayoutCanvas();
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        SyncCanvasToViewport();
        LayoutCanvas();
    }

    private void SyncCanvasToViewport()
    {
        int width = _viewport.ClientSize.Width;
        if (width > 0 && _canvas.Width != width)
        {
            _canvas.Width = width;
        }
        UpdateScrollRange();
    }

    private void UpdateScrollRange()
    {
        _scrollBar.Configure(_canvas.Height, _viewport.ClientSize.Height);
        SetScrollOffset(_scrollOffset);
    }

    private void SetScrollOffset(int offset)
    {
        int maximum = Math.Max(0, _canvas.Height - _viewport.ClientSize.Height);
        _scrollOffset = Math.Clamp(offset, 0, maximum);
        if (_canvas.Top != -_scrollOffset) _canvas.Top = -_scrollOffset;
        _scrollBar.Value = _scrollOffset;
    }

    private void LayoutCanvas()
    {
        if (!_isInitialized || _layingOutCanvas || IsDisposed) return;

        int hostWidth = _viewport.ClientSize.Width;
        int hostHeight = _viewport.ClientSize.Height;
        if (hostWidth <= 0 || hostHeight <= 0) return;

        _layingOutCanvas = true;
        try
        {
            if (_canvas.Width != hostWidth) _canvas.Width = hostWidth;

            int pad = this.Px(Theme.Spacing.Page);
            int width = Math.Max(this.Px(620), hostWidth - pad * 2);

            int titleH = this.Px(PageTitle.RecommendedLogicalHeight(hasEyebrow: true));
            if (_btnPrimaryCta is not null && !IsShowingSettingsTab)
            {
                int ctaW = GridStyler.MeasureButtonWidth(this, _btnPrimaryCta, 148);
                int ctaH = this.Px(38);
                _btnPrimaryCta.Bounds = new Rectangle(pad + width - ctaW, pad + (titleH - ctaH) / 2, ctaW, ctaH);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(240), _btnPrimaryCta.Left - pad - this.Px(12)), titleH);
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, titleH);
            }

            int y = _pageTitle.Bottom + this.Px(12);

            if (_tabStrip is not null && _btnTabRecords is not null && _btnTabSettings is not null)
            {
                int btnH = this.Px(GridStyler.ToolbarButtonHeight);
                _tabStrip.Bounds = new Rectangle(pad, y, width, btnH);
                int w1 = GridStyler.MeasureButtonWidth(this, _btnTabRecords, 152);
                int w2 = GridStyler.MeasureButtonWidth(this, _btnTabSettings, 210);
                _btnTabRecords.Bounds = new Rectangle(0, 0, w1, btnH);
                _btnTabSettings.Bounds = new Rectangle(w1 + this.Px(8), 0, w2, btnH);
                y = _tabStrip.Bottom + this.Px(12);
            }

            int totalH;
            if (IsShowingSettingsTab)
            {
                LayoutSettingsCard(pad, y, width);
                int historyTop = (_settingsCard?.Bottom ?? y) + this.Px(14);
                LayoutHistoryCard(pad, historyTop, width);
                totalH = (_historyCard?.Bottom ?? _settingsCard?.Bottom ?? y) + pad;
            }
            else
            {
                bool kpiTwoByTwo = width < this.Px(880);
                int kpiCols = kpiTwoByTwo ? 2 : 4;
                int kpiRows = kpiTwoByTwo ? 2 : 1;
                if (_kpiTable.ColumnCount != kpiCols || _kpiTable.RowCount != kpiRows)
                {
                    _kpiTable.SuspendLayout();
                    _kpiTable.ColumnStyles.Clear();
                    _kpiTable.RowStyles.Clear();
                    _kpiTable.ColumnCount = kpiCols;
                    _kpiTable.RowCount = kpiRows;
                    for (int c = 0; c < kpiCols; c++)
                    {
                        _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / kpiCols));
                    }
                    for (int r = 0; r < kpiRows; r++)
                    {
                        _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / kpiRows));
                    }
                    for (int i = 0; i < _kpiCards.Count; i++)
                    {
                        int col = i % kpiCols;
                        int row = i / kpiCols;
                        _kpiTable.SetCellPosition(_kpiCards[i], new TableLayoutPanelCellPosition(col, row));
                        _kpiCards[i].Margin = new Padding(col == 0 ? 0 : this.Px(6), row == 0 ? 0 : this.Px(6), col == kpiCols - 1 ? 0 : this.Px(6), row == kpiRows - 1 ? 0 : this.Px(6));
                    }
                    _kpiTable.ResumeLayout(true);
                }

                int singleKpiH = this.Px(KpiCard.RecommendedMinimumLogicalHeight);
                _kpiTable.Bounds = new Rectangle(pad, y, width, kpiTwoByTwo ? singleKpiH * 2 + this.Px(12) : singleKpiH);
                y = _kpiTable.Bottom + this.Px(12);

                _lblRateInfo.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
                int actionBtnW = _btnManageSettings is not null
                    ? GridStyler.MeasureButtonWidth(this, _btnManageSettings, 142)
                    : 0;
                int bannerTextW = Math.Max(
                    this.Px(220),
                    width - this.Px(28) - (actionBtnW > 0 ? actionBtnW + this.Px(12) : 0));
                int rateH = LeadDialogHelper.MeasureHeight(this, _lblRateInfo.Text, _lblRateInfo.Font, bannerTextW, this.Px(42), 14);
                _rateInfoBanner.Bounds = new Rectangle(pad, y, width, rateH);
                if (_btnManageSettings is not null)
                {
                    int bH = this.Px(30);
                    _btnManageSettings.Bounds = new Rectangle(
                        _rateInfoBanner.Width - this.Px(12) - actionBtnW,
                        (_rateInfoBanner.Height - bH) / 2,
                        actionBtnW,
                        bH);
                    _lblRateInfo.Bounds = new Rectangle(
                        this.Px(14),
                        this.Px(4),
                        bannerTextW,
                        _rateInfoBanner.Height - this.Px(8));
                }
                else
                {
                    _lblRateInfo.Bounds = new Rectangle(
                        this.Px(14),
                        this.Px(4),
                        _rateInfoBanner.Width - this.Px(28),
                        _rateInfoBanner.Height - this.Px(8));
                }

                y = _rateInfoBanner.Bottom + this.Px(12);
                LayoutMainCard(pad, y, width);
                totalH = _card.Bottom + pad;
            }

            if (_canvas.Height != totalH) _canvas.Height = totalH;
            UpdateScrollRange();
        }
        finally
        {
            _layingOutCanvas = false;
        }
    }

    private void LayoutMainCard(int left, int top, int width)
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        _txtSearch.Font = bodyFont;
        _cmbStatusFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;
        _chkDateFilter.Font = smallFont;
        _dtpFrom.Font = bodyFont;
        _dtpTo.Font = bodyFont;
        _lblActionHint.Font = smallFont;
        _lblPageSummary.Font = smallFont;
        _lblPageSizeCaption.Font = smallFont;
        _cmbPageSize.Font = bodyFont;

        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int innerW = Math.Max(this.Px(300), width - inset * 2);
        int ctrlH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int gap = this.Px(GridStyler.ToolbarGap);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);

        int y = headerH;
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);

        int statusW = this.Px(156);
        int agentW = _cmbAgentFilter is not null ? this.Px(188) : 0;
        int minSearchW = this.Px(180);
        int filtersW = statusW + (agentW > 0 ? gap + agentW : 0);
        int btnsW = refreshW + gap + resetW;

        if (innerW - filtersW - btnsW - gap * 2 >= minSearchW)
        {
            int searchW = innerW - filtersW - btnsW - gap * 2;
            _txtSearch.Bounds = new Rectangle(inset, y + (btnH - ctrlH) / 2, searchW, ctrlH);
            int fx = _txtSearch.Right + gap;
            _cmbStatusFilter.Bounds = new Rectangle(fx, _txtSearch.Top, statusW, ctrlH);
            fx = _cmbStatusFilter.Right + gap;
            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Bounds = new Rectangle(fx, _txtSearch.Top, agentW, ctrlH);
            }
            _btnRefresh.Bounds = new Rectangle(inset + innerW - refreshW, y, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, y, resetW, btnH);
            y += btnH + rowGap;
        }
        else if (innerW - filtersW - gap >= minSearchW)
        {
            int searchW = innerW - filtersW - gap;
            _txtSearch.Bounds = new Rectangle(inset, y + (btnH - ctrlH) / 2, searchW, ctrlH);
            int fx = _txtSearch.Right + gap;
            _cmbStatusFilter.Bounds = new Rectangle(fx, _txtSearch.Top, statusW, ctrlH);
            fx = _cmbStatusFilter.Right + gap;
            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Bounds = new Rectangle(fx, _txtSearch.Top, agentW, ctrlH);
            }
            y += btnH + rowGap;
        }
        else
        {
            _txtSearch.Bounds = new Rectangle(inset, y + (btnH - ctrlH) / 2, innerW, ctrlH);
            y += ctrlH + rowGap;
            _cmbStatusFilter.Bounds = new Rectangle(inset, y, statusW, ctrlH);
            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, y, Math.Min(agentW, Math.Max(this.Px(120), innerW - statusW - gap)), ctrlH);
            }
            y += ctrlH + rowGap;
        }

        _chkDateFilter.Bounds = new Rectangle(inset, y + (btnH - ctrlH) / 2, this.Px(104), ctrlH);
        _dtpFrom.Bounds = new Rectangle(_chkDateFilter.Right + this.Px(4), _chkDateFilter.Top, this.Px(122), ctrlH);
        _dtpTo.Bounds = new Rectangle(_dtpFrom.Right + gap, _chkDateFilter.Top, this.Px(122), ctrlH);
        if (innerW - filtersW - btnsW - gap * 2 < minSearchW)
        {
            _btnRefresh.Bounds = new Rectangle(inset + innerW - refreshW, y, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, y, resetW, btnH);
        }
        y += btnH + rowGap;

        // Action strip (responsive wrap via GridStyler)
        var actionButtons = new List<Control> { _btnDetails };
        if (IsAdmin)
        {
            if (_btnApprove is not null) actionButtons.Add(_btnApprove);
            if (_btnMarkPaid is not null) actionButtons.Add(_btnMarkPaid);
            if (_btnCancelCommission is not null) actionButtons.Add(_btnCancelCommission);
        }
        GridStyler.LayoutActionStrip(
            this,
            _actionPanel,
            _lblActionHint,
            actionButtons,
            inset,
            y,
            innerW,
            minInlineHintLogicalWidth: 160,
            detailsLogicalMinWidth: 108,
            defaultButtonLogicalMinWidth: 100);
        y = _actionPanel.Bottom + rowGap;

        if (_banner.Visible)
        {
            var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblBanner.Font = bannerFont;
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int textW = Math.Max(this.Px(160), innerW - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0));
            int bh = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, bannerFont, textW, this.Px(40), 14);
            _banner.Bounds = new Rectangle(inset, y, innerW, bh);
            if (_btnRetry.Visible)
            {
                int retryH = this.Px(28);
                _btnRetry.Bounds = new Rectangle(_banner.Width - this.Px(10) - retryW, (_banner.Height - retryH) / 2, retryW, retryH);
                _lblBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), textW, _banner.Height - this.Px(8));
            }
            else
            {
                _lblBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), _banner.Width - this.Px(24), _banner.Height - this.Px(8));
            }
            y = _banner.Bottom + rowGap;
        }

        GridStyler.Apply(_grid, this);
        int visibleRows = Math.Max(4, Math.Min(12, _grid.Rows.Count));
        int gridH = Math.Max(this.Px(260), _grid.ColumnHeadersHeight + visibleRows * _grid.RowTemplate.Height + this.Px(18));
        _grid.Bounds = new Rectangle(inset, y, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(_grid, this, CommissionColumnSpecs);

        _lblEmptyState.Font = bodyFont;
        _lblEmptyState.Bounds = new Rectangle(
            _grid.Left + this.Px(12),
            _grid.Top + _grid.ColumnHeadersHeight + this.Px(8),
            Math.Max(this.Px(120), _grid.Width - this.Px(24)),
            Math.Max(this.Px(40), _grid.Height - _grid.ColumnHeadersHeight - this.Px(16)));
        if (_lblEmptyState.Visible) _lblEmptyState.BringToFront();

        y = _grid.Bottom + rowGap;

        int pagH = this.Px(GridStyler.PaginationHeight);
        _paginationPanel.Bounds = new Rectangle(inset, y, innerW, pagH);
        int pBtnH = this.Px(30);
        int nextW = GridStyler.MeasureButtonWidth(this, _btnNextPage, 76);
        int prevW = GridStyler.MeasureButtonWidth(this, _btnPrevPage, 84);
        _btnNextPage.Bounds = new Rectangle(innerW - nextW, (pagH - pBtnH) / 2, nextW, pBtnH);
        _btnPrevPage.Bounds = new Rectangle(_btnNextPage.Left - this.Px(8) - prevW, (pagH - pBtnH) / 2, prevW, pBtnH);
        _cmbPageSize.Bounds = new Rectangle(_btnPrevPage.Left - this.Px(12) - this.Px(64), (pagH - ctrlH) / 2, this.Px(64), ctrlH);
        int capW = TextDraw.Measure(_lblPageSizeCaption.Text, smallFont).Width + this.Px(4);
        _lblPageSizeCaption.Bounds = new Rectangle(_cmbPageSize.Left - this.Px(6) - capW, 0, capW, pagH);
        _lblPageSummary.Bounds = new Rectangle(0, 0, Math.Max(this.Px(120), _lblPageSizeCaption.Left - this.Px(8)), pagH);
        y = _paginationPanel.Bottom;

        _card.Bounds = new Rectangle(left, top, width, y + this.Px(Theme.Metrics.CardBottomInset));
    }

    private void LayoutSettingsCard(int left, int top, int width)
    {
        if (_settingsCard is null || _activeHeroPanel is null ||
            _lblHeroEyebrow is null || _lblHeroRuleName is null || _lblHeroDescription is null ||
            _lblHeroRateValue is null || _lblHeroStatus is null ||
            _btnConfigureOrChangeRate is null || _btnEditActiveDetails is null || _btnSettingsRefresh is null)
        {
            return;
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int innerW = Math.Max(this.Px(300), width - inset * 2);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);
        int y = headerH;

        if (_settingsBanner is not null && _lblSettingsBanner is not null && _btnSettingsRetry is not null && _settingsBanner.Visible)
        {
            var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblSettingsBanner.Font = bannerFont;
            int retryW = _btnSettingsRetry.Visible ? this.Px(84) : 0;
            int textW = Math.Max(this.Px(160), innerW - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0));
            int bh = LeadDialogHelper.MeasureHeight(this, _lblSettingsBanner.Text, bannerFont, textW, this.Px(40), 14);
            _settingsBanner.Bounds = new Rectangle(inset, y, innerW, bh);
            if (_btnSettingsRetry.Visible)
            {
                int retryH = this.Px(28);
                _btnSettingsRetry.Bounds = new Rectangle(_settingsBanner.Width - this.Px(10) - retryW, (_settingsBanner.Height - retryH) / 2, retryW, retryH);
                _lblSettingsBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), textW, _settingsBanner.Height - this.Px(8));
            }
            else
            {
                _lblSettingsBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), _settingsBanner.Width - this.Px(24), _settingsBanner.Height - this.Px(8));
            }
            y = _settingsBanner.Bottom + rowGap;
        }

        int heroPadX = this.Px(18);
        int heroPadY = this.Px(16);
        int rateColW = this.Px(170);
        int leftColW = Math.Max(this.Px(220), innerW - heroPadX * 2 - rateColW - this.Px(16));

        _lblHeroEyebrow.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblHeroRuleName.Font = Theme.GetFont(ThemeFont.CardTitle, this);
        _lblHeroDescription.Font = Theme.GetFont(ThemeFont.Small, this);
        _lblHeroRateValue.Font = Theme.GetFont(ThemeFont.KpiValue, this);
        _lblHeroStatus.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _lblHeroEyebrow.Bounds = new Rectangle(heroPadX, heroPadY, leftColW, this.Px(18));
        _lblHeroRuleName.Bounds = new Rectangle(heroPadX, _lblHeroEyebrow.Bottom + this.Px(4), leftColW, this.Px(28));
        int heroDescH = LeadDialogHelper.MeasureHeight(this, _lblHeroDescription.Text, _lblHeroDescription.Font, leftColW, this.Px(22), verticalPadding: 4);
        _lblHeroDescription.Bounds = new Rectangle(heroPadX, _lblHeroRuleName.Bottom + this.Px(4), leftColW, heroDescH);

        int rightX = innerW - heroPadX - rateColW;
        _lblHeroRateValue.Bounds = new Rectangle(rightX, heroPadY, rateColW, this.Px(42));
        _lblHeroStatus.Bounds = new Rectangle(heroPadX, _lblHeroDescription.Bottom + this.Px(4), leftColW, this.Px(20));

        int heroH = Math.Max(_lblHeroStatus.Bottom, _lblHeroRateValue.Bottom) + heroPadY;
        _activeHeroPanel.Bounds = new Rectangle(inset, y, innerW, heroH);
        _activeHeroPanel.Invalidate();
        y = _activeHeroPanel.Bottom + this.Px(16);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);
        int keyW = this.Px(220);
        int valW = Math.Max(this.Px(180), innerW - keyW - this.Px(16));

        foreach (var (keyLabel, valueLabel, wrapText) in _settingsDetailRows)
        {
            keyLabel.Font = keyFont;
            valueLabel.Font = valFont;
            int rowH = wrapText
                ? LeadDialogHelper.MeasureHeight(this, valueLabel.Text, valFont, valW, this.Px(24), verticalPadding: 4)
                : this.Px(24);
            keyLabel.Bounds = new Rectangle(inset, y, keyW, this.Px(22));
            valueLabel.Bounds = new Rectangle(inset + keyW + this.Px(16), y, valW, rowH);
            y += rowH + this.Px(8);
        }

        y += this.Px(6);
        int btnH = this.Px(38);
        int primaryW = GridStyler.MeasureButtonWidth(this, _btnConfigureOrChangeRate, 178);
        int editW = GridStyler.MeasureButtonWidth(this, _btnEditActiveDetails, 118);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnSettingsRefresh, 104);

        _btnConfigureOrChangeRate.Bounds = new Rectangle(inset, y, primaryW, btnH);
        int nextX = _btnConfigureOrChangeRate.Right + this.Px(10);
        if (_btnEditActiveDetails.Visible)
        {
            _btnEditActiveDetails.Bounds = new Rectangle(nextX, y, editW, btnH);
        }
        _btnSettingsRefresh.Bounds = new Rectangle(inset + innerW - refreshW, y, refreshW, btnH);

        y = _btnConfigureOrChangeRate.Bottom;
        _settingsCard.Bounds = new Rectangle(left, top, width, y + this.Px(Theme.Metrics.CardBottomInset));
    }

    private void LayoutHistoryCard(int left, int top, int width)
    {
        if (_historyCard is null || _historyActionPanel is null ||
            _btnActivateHistoryRate is null || _lblHistoryActionHint is null ||
            _historyGrid is null || _lblHistoryEmptyState is null)
        {
            return;
        }

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        _lblHistoryActionHint.Font = smallFont;

        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int innerW = Math.Max(this.Px(300), width - inset * 2);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);
        int y = headerH;

        int stripH = this.Px(52);
        _historyActionPanel.Bounds = new Rectangle(inset, y, innerW, stripH);
        int ax = this.Px(GridStyler.ActionStripPadX);
        int actBtnH = this.Px(GridStyler.ActionButtonHeight);
        int actBtnY = (stripH - actBtnH) / 2;
        int actW = GridStyler.MeasureButtonWidth(this, _btnActivateHistoryRate, 166);
        _btnActivateHistoryRate.Bounds = new Rectangle(ax, actBtnY, actW, actBtnH);
        ax += actW + this.Px(12);
        _lblHistoryActionHint.Bounds = new Rectangle(ax, this.Px(6), Math.Max(this.Px(100), innerW - ax - this.Px(12)), stripH - this.Px(12));
        y = _historyActionPanel.Bottom + rowGap;

        GridStyler.Apply(_historyGrid, this);
        int visibleRows = Math.Max(3, Math.Min(8, _historyGrid.Rows.Count));
        int gridH = Math.Max(this.Px(190), _historyGrid.ColumnHeadersHeight + visibleRows * _historyGrid.RowTemplate.Height + this.Px(18));
        _historyGrid.Bounds = new Rectangle(inset, y, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(_historyGrid, this, HistoryRateColumnSpecs);

        _lblHistoryEmptyState.Font = bodyFont;
        _lblHistoryEmptyState.Bounds = new Rectangle(
            _historyGrid.Left + this.Px(12),
            _historyGrid.Top + _historyGrid.ColumnHeadersHeight + this.Px(8),
            Math.Max(this.Px(120), _historyGrid.Width - this.Px(24)),
            Math.Max(this.Px(40), _historyGrid.Height - _historyGrid.ColumnHeadersHeight - this.Px(16)));
        if (_lblHistoryEmptyState.Visible) _lblHistoryEmptyState.BringToFront();

        y = _historyGrid.Bottom;
        _historyCard.Bounds = new Rectangle(left, top, width, y + this.Px(Theme.Metrics.CardBottomInset));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Dispose();
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

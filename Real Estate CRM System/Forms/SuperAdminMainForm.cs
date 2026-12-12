using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Dedicated platform-level desktop shell for SuperAdmin users.
/// Uses a purpose-built header bar (without unwired SearchBox or NotificationBell, and with
/// a single Sign Out action) and delegates platform workflows to <see cref="PlatformCompaniesController"/>.
/// Provides two sections: Overview &amp; Companies (KPI cards, directory, and recent platform activity)
/// and Global Platform Audit Logs.
/// Strictly separated from company tenant workflows and never displays ServerName or secrets in the directory.
/// </summary>
public sealed class SuperAdminMainForm : Form
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private const int DirectoryHeaderLogicalHeight = 48;
    private const int DirectoryRowLogicalHeight = 54;
    private const int MaxInlineDirectoryRows = 12;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("Code", 122, 12f),
        new("CompanyName", 200, 26f),
        new("Status", 130, 12f),
        new("DatabaseStatus", 165, 16f),
        new("Databases", 104, 10f),
        new("Users", 104, 11f),
        new("Created", 136, 13f),
    ];

    private static readonly GridColumnSpec[] RecentActivityColumnSpecs =
    [
        new("Time", 152, 15f),
        new("Action", 160, 16f),
        new("Target", 168, 19f),
        new("Actor", 164, 18f),
        new("Description", 220, 32f),
    ];

    private static readonly GridColumnSpec[] GlobalAuditColumnSpecs =
    [
        new("Timestamp", 152, 136f),
        new("Actor", 168, 152f),
        new("Company", 148, 132f),
        new("Action", 160, 142f),
        new("EntityType", 128, 112f),
        new("EntityLabel", 162, 146f),
        new("Description", 240, 260f),
    ];

    private readonly UserSession _session;
    private readonly PlatformCompaniesController _controller;
    private readonly CancellationTokenSource _formCts = new();
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _auditLoadCts;

    private readonly BufferedPanel _topBar;
    private readonly Label _lblBrandTitle;
    private readonly ProfileBadge _profileBadge;
    private readonly SecondaryButton _btnSignOut;

    private readonly BufferedPanel _contentHost;
    private readonly BufferedPanel _titleStrip;
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton _btnRegisterCompany;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _tabStrip;
    private readonly SecondaryButton _btnTabOverview;
    private readonly SecondaryButton _btnTabAuditLogs;

    // Overview & Companies Section
    private readonly BufferedPanel _overviewHost;
    private readonly TableLayoutPanel _kpiTable;
    private readonly List<KpiCard> _kpiCards = [];

    private readonly CardPanel _card;
    private readonly BufferedPanel _filterBar;
    private readonly ComboBox _cmbStatusFilter;
    private readonly TextBox _txtSearch;
    private readonly SecondaryButton _btnSearch;
    private readonly SecondaryButton _btnResetFilters;

    private readonly BufferedPanel _actionBar;
    private readonly Label _lblActionHint;
    private readonly Label _lblSelectedCompany;
    private readonly SecondaryButton _btnViewDetails;
    private readonly SecondaryButton _btnActivate;
    private readonly SecondaryButton _btnDeactivate;

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;

    private readonly CardPanel _recentActivityCard;
    private readonly DataGridView _recentActivityGrid;
    private readonly Label _lblRecentActivityEmpty;

    // Global Platform Audit Logs Section
    private readonly BufferedPanel _auditHost;
    private readonly CardPanel _auditCard;
    private readonly BufferedPanel _auditFilterBar;
    private readonly ComboBox _cmbAuditCompany;
    private readonly ComboBox _cmbAuditAction;
    private readonly CheckBox _chkAuditDateRange;
    private readonly DateTimePicker _dtpAuditFrom;
    private readonly DateTimePicker _dtpAuditTo;
    private readonly TextBox _txtAuditSearch;
    private readonly SecondaryButton _btnAuditSearch;
    private readonly SecondaryButton _btnAuditReset;

    private readonly BufferedPanel _auditActionBar;
    private readonly Label _lblAuditActionHint;
    private readonly SecondaryButton _btnAuditViewDetails;
    private readonly Label _lblAuditPageSizeCaption;
    private readonly ComboBox _cmbAuditPageSize;
    private readonly SecondaryButton _btnAuditPrevPage;
    private readonly Label _lblAuditPageSummary;
    private readonly SecondaryButton _btnAuditNextPage;

    private readonly Panel _auditBanner;
    private readonly Label _lblAuditBanner;
    private readonly SecondaryButton _btnAuditRetry;

    private readonly DataGridView _auditGrid;
    private readonly Label _lblAuditEmptyState;

    private List<PlatformCompanySummaryDto> _companies = [];
    private List<PlatformRecentActivityItemModel> _recentActivity = [];
    private List<PlatformAuditLogListItemDto> _auditItems = [];
    private List<PlatformAuditCompanyFilterOption> _auditCompanyOptions = [new("All Companies", null)];

    private int _auditPage = PlatformAuditFilterModel.DefaultPage;
    private int _auditPageSize = PlatformAuditFilterModel.DefaultPageSize;
    private int _auditTotalPages;
    private bool _auditLogsLoaded;

    private bool _isLoading;
    private bool _isMutating;
    private bool _isLoadingAuditLogs;
    private bool _hasLoadError;
    private bool _isBindingGrid;
    private bool _isBindingAuditGrid;
    private bool _isSyncingFilters;
    private bool _isSyncingAuditFilters;
    private bool _isLoggingOut;
    private bool _layingOutOverview;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool LogoutRequested { get; private set; }

    public SuperAdminMainForm(CrmApiClient apiClient, UserSession session)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        _session = session ?? throw new ArgumentNullException(nameof(session));

        if (!_session.IsAuthenticated ||
            !_session.IsSuperAdmin ||
            _session.User is null ||
            _session.Company is not null)
        {
            throw new InvalidOperationException(
                "An authenticated platform SuperAdmin session without company scope is required to open SuperAdminMainForm.");
        }

        _controller = new PlatformCompaniesController(apiClient);

        SuspendLayout();
        try
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            BrandLogo.ApplyWindowIcon(this);
            BackColor = Theme.Canvas;
            ClientSize = new Size(1260, 780);
            MinimumSize = new Size(980, 620);
            Name = "SuperAdminMainForm";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Real Estate CRM — Platform Administration (Super Admin)";

            // Dedicated minimal SuperAdmin header: brand label, profile badge, and ONE Sign Out button.
            _topBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(64),
                BackColor = Theme.White,
                TabIndex = 0,
            };
            _topBar.Paint += (_, e) =>
            {
                int padX = this.Px(24);
                int logoSize = this.Px(28);
                BrandLogo.Draw(e.Graphics, new RectangleF(padX, (_topBar.Height - logoSize) / 2f, logoSize, logoSize));

                using var pen = new Pen(Theme.Divider);
                e.Graphics.DrawLine(pen, 0, _topBar.Height - 1, _topBar.Width, _topBar.Height - 1);
            };

            _lblBrandTitle = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                BackColor = Theme.White,
                ForeColor = Theme.BrandNavy,
                Font = Theme.GetFont(ThemeFont.CardTitle, this),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Real Estate CRM  |  Platform Administration",
            };

            _profileBadge = new ProfileBadge
            {
                DisplayName = BuildDisplayName(_session.User),
                Role = "Super Admin",
                Enabled = false,
                TabStop = false,
            };

            _btnSignOut = new SecondaryButton
            {
                Text = "Sign Out",
                Glyph = Glyphs.SignOut,
                TabIndex = 0,
            };
            _btnSignOut.Click += OnSignOutRequested;

            _topBar.Controls.Add(_lblBrandTitle);
            _topBar.Controls.Add(_profileBadge);
            _topBar.Controls.Add(_btnSignOut);
            _topBar.Layout += (_, _) => LayoutTopBar();

            _contentHost = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Canvas,
                Padding = new Padding(this.Px(18), this.Px(12), this.Px(18), this.Px(16)),
                TabIndex = 1,
            };

            _titleStrip = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(PageTitle.RecommendedLogicalHeight(hasEyebrow: true)),
                BackColor = Theme.Canvas,
                TabIndex = 0,
            };

            _pageTitle = new PageTitle
            {
                Eyebrow = "PLATFORM ADMINISTRATION",
                Title = "Registered Companies",
                Subtitle = "Register companies, inspect readiness and database status, and manage company activation.",
                BackColor = Theme.Canvas,
            };

            _btnRegisterCompany = new PrimaryButton
            {
                Text = "Register Company",
                Glyph = Glyphs.Add,
                TabIndex = 0,
            };
            _btnRegisterCompany.Click += async (_, _) => await RegisterCompanyAsync();

            _btnRefresh = new SecondaryButton
            {
                Text = "Refresh",
                Glyph = Glyphs.Refresh,
                TabIndex = 1,
            };
            _btnRefresh.Click += async (_, _) => await RefreshActiveSectionAsync();

            _titleStrip.Controls.Add(_pageTitle);
            _titleStrip.Controls.Add(_btnRegisterCompany);
            _titleStrip.Controls.Add(_btnRefresh);
            _titleStrip.Layout += (_, _) => LayoutTitleStrip();

            _tabStrip = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(42),
                BackColor = Theme.Canvas,
                TabIndex = 1,
            };

            _btnTabOverview = new SecondaryButton
            {
                Text = "Overview & Companies",
                SolidSelected = true,
            };
            _btnTabOverview.Click += async (_, _) => await SwitchSectionAsync(PlatformAdminSection.OverviewAndCompanies);

            _btnTabAuditLogs = new SecondaryButton
            {
                Text = "Platform Audit Logs",
                Glyph = Glyphs.AuditLogs,
                SolidSelected = true,
            };
            _btnTabAuditLogs.Click += async (_, _) => await SwitchSectionAsync(PlatformAdminSection.AuditLogs);

            _tabStrip.Controls.Add(_btnTabOverview);
            _tabStrip.Controls.Add(_btnTabAuditLogs);
            _tabStrip.Layout += (_, _) => LayoutTabStrip();

            _overviewHost = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Canvas,
                AutoScroll = true,
                TabIndex = 2,
            };
            _overviewHost.Resize += (_, _) => LayoutOverviewHost();

            _kpiTable = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Theme.Canvas,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
            };
            for (int i = 0; i < 4; i++)
            {
                _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
                var kpi = new KpiCard
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(i == 0 ? 0 : this.Px(6), 0, i == 3 ? 0 : this.Px(6), 0),
                };
                _kpiCards.Add(kpi);
                _kpiTable.Controls.Add(kpi, i, 0);
            }
            _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _card = new CardPanel
            {
                Title = "Companies Directory",
                Subtitle = "Loading registered companies...",
                ContentInset = 14,
                TabIndex = 2,
            };

            // Filter Strip
            _filterBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(48),
                BackColor = Theme.White,
                Padding = new Padding(0, this.Px(4), 0, this.Px(10)),
            };

            _cmbStatusFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, this),
            };
            foreach (var opt in PlatformCompaniesController.StatusFilterOptions)
            {
                _cmbStatusFilter.Items.Add(opt);
            }
            _cmbStatusFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);
            _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    await LoadCompaniesAsync();
                }
            };

            _txtSearch = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, this),
                PlaceholderText = "Search by company code or name...",
                MaxLength = 200,
            };
            _txtSearch.KeyDown += async (_, args) =>
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    await LoadCompaniesAsync();
                }
            };

            _btnSearch = new SecondaryButton { Text = "Search" };
            _btnSearch.Click += async (_, _) => await LoadCompaniesAsync();

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

            _filterBar.Controls.AddRange([_cmbStatusFilter, _txtSearch, _btnSearch, _btnResetFilters]);
            _filterBar.Layout += (_, _) => LayoutFilterBar();

            // Action Strip (2-row layout: Row 1 = readiness/status hint, Row 2 = selected company + aligned actions)
            _actionBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(84),
                BackColor = Theme.White,
            };
            _actionBar.Paint += OnPaintActionBar;

            _lblActionHint = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                BackColor = Theme.SurfaceSubtle,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Small, this),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Select a company to view details, activate, or deactivate.",
            };

            _lblSelectedCompany = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                BackColor = Theme.SurfaceSubtle,
                ForeColor = Theme.BrandNavy,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "No company selected",
            };

            _btnViewDetails = new SecondaryButton { Text = "View Details", Enabled = false };
            _btnViewDetails.Click += async (_, _) => await OpenSelectedCompanyDetailsAsync();

            _btnActivate = new SecondaryButton { Text = "Activate", Enabled = false };
            _btnActivate.Click += async (_, _) => await ActivateSelectedCompanyAsync();

            _btnDeactivate = new SecondaryButton { Text = "Deactivate", Danger = true, Enabled = false };
            _btnDeactivate.Click += async (_, _) => await DeactivateSelectedCompanyAsync();

            _actionBar.Controls.AddRange([_lblActionHint, _lblSelectedCompany, _btnViewDetails, _btnActivate, _btnDeactivate]);
            _actionBar.Layout += (_, _) => LayoutActionBar();

            var actionGridSpacer = new Panel
            {
                Dock = DockStyle.Top,
                Height = this.Px(8),
                BackColor = Theme.White,
            };

            // Status / Error Banner
            _banner = new Panel
            {
                Dock = DockStyle.Top,
                Height = this.Px(44),
                Visible = false,
                Padding = new Padding(this.Px(12), this.Px(6), this.Px(12), this.Px(6)),
                BackColor = Theme.ErrorFill,
            };

            _btnRetry = new SecondaryButton
            {
                Text = "Retry",
                Dock = DockStyle.Right,
                Width = this.Px(88),
                Visible = false,
            };
            _btnRetry.Click += async (_, _) => await LoadCompaniesAsync();

            _lblBanner = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                UseMnemonic = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.ErrorText,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _banner.Controls.Add(_lblBanner);
            _banner.Controls.Add(_btnRetry);

            _lblEmptyState = new Label
            {
                Dock = DockStyle.Fill,
                Visible = false,
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Body, this),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "No registered companies match the current filters.",
            };

            _grid = new DataGridView { Dock = DockStyle.Fill };
            BuildColumns();
            ApplyDirectoryGridReadability();
            _grid.SelectionChanged += (_, _) =>
            {
                if (!_isBindingGrid)
                {
                    UpdateActionState();
                }
            };
            _grid.CellDoubleClick += async (_, args) =>
            {
                if (args.RowIndex >= 0)
                {
                    await OpenSelectedCompanyDetailsAsync();
                }
            };
            _grid.CellPainting += OnGridCellPainting;
            _grid.Resize += (_, _) => GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
            _grid.MouseWheel += (_, e) => ForwardMouseWheelToOverviewHost(_grid, e);

            // Dock stacking: Fill controls first, then Top strips in reverse top-to-bottom visual order.
            _card.Controls.Add(_grid);
            _card.Controls.Add(_lblEmptyState);
            _card.Controls.Add(_banner);
            _card.Controls.Add(actionGridSpacer);
            _card.Controls.Add(_actionBar);
            _card.Controls.Add(_filterBar);

            _recentActivityCard = new CardPanel
            {
                Title = "Recent Platform Activity",
                Subtitle = "Latest 10 MasterCRM platform audit events. Double-click an event to inspect details.",
                ActionText = "View All Audit Logs",
                ContentInset = 14,
                TabIndex = 3,
            };
            _recentActivityCard.ActionClicked += async (_, _) => await SwitchSectionAsync(PlatformAdminSection.AuditLogs);

            _recentActivityGrid = new DataGridView { Dock = DockStyle.Fill };
            GridStyler.Apply(_recentActivityGrid, this);
            BuildRecentActivityColumns();
            _recentActivityGrid.CellDoubleClick += (_, args) =>
            {
                if (args.RowIndex >= 0)
                {
                    OpenSelectedRecentActivityDetails();
                }
            };
            _recentActivityGrid.Resize += (_, _) => GridStyler.ApplyResponsiveColumns(_recentActivityGrid, this, RecentActivityColumnSpecs);
            _recentActivityGrid.MouseWheel += (_, e) => ForwardMouseWheelToOverviewHost(_recentActivityGrid, e);

            _lblRecentActivityEmpty = new Label
            {
                Dock = DockStyle.Fill,
                Visible = false,
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Body, this),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "Loading recent platform activity...",
            };
            _recentActivityCard.Controls.Add(_recentActivityGrid);
            _recentActivityCard.Controls.Add(_lblRecentActivityEmpty);

            _overviewHost.Controls.Add(_kpiTable);
            _overviewHost.Controls.Add(_card);
            _overviewHost.Controls.Add(_recentActivityCard);

            // Platform Audit Logs Section
            _auditHost = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Canvas,
                Visible = false,
                TabIndex = 3,
            };

            _auditCard = new CardPanel
            {
                Dock = DockStyle.Fill,
                Title = "Global Platform Audit Trail",
                Subtitle = "Filter MasterCRM company registration, database lifecycle, and activation events (max 50 per page).",
            };

            _auditFilterBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(46),
                BackColor = Theme.White,
                Padding = new Padding(0, this.Px(4), 0, this.Px(6)),
            };

            _cmbAuditCompany = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, this),
            };
            _cmbAuditCompany.Items.Add(new PlatformAuditCompanyFilterOption("All Companies", null));
            _cmbAuditCompany.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbAuditCompany, this);
            _cmbAuditCompany.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingAuditFilters)
                {
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _cmbAuditAction = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, this),
            };
            foreach (var actionOpt in PlatformCompaniesController.AuditActionFilterOptions)
            {
                _cmbAuditAction.Items.Add(actionOpt);
            }
            _cmbAuditAction.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbAuditAction, this);
            _cmbAuditAction.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingAuditFilters)
                {
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _chkAuditDateRange = new CheckBox
            {
                Text = "Dates",
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
                Checked = false,
            };
            _chkAuditDateRange.CheckedChanged += async (_, _) =>
            {
                SyncAuditDatePickerEnabledState();
                if (!_isSyncingAuditFilters)
                {
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _dtpAuditFrom = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Font = Theme.GetFont(ThemeFont.Small, this),
                Value = DateTime.Today.AddDays(-30),
                Enabled = false,
            };
            _dtpAuditFrom.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingAuditFilters && _chkAuditDateRange.Checked)
                {
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _dtpAuditTo = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Font = Theme.GetFont(ThemeFont.Small, this),
                Value = DateTime.Today,
                Enabled = false,
            };
            _dtpAuditTo.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingAuditFilters && _chkAuditDateRange.Checked)
                {
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _txtAuditSearch = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, this),
                PlaceholderText = "Search actor, entity, description...",
                MaxLength = PlatformAuditFilterModel.MaxSearchLength,
            };
            _txtAuditSearch.KeyDown += async (_, args) =>
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _btnAuditSearch = new SecondaryButton { Text = "Search" };
            _btnAuditSearch.Click += async (_, _) =>
            {
                _auditPage = 1;
                await LoadAuditLogsAsync();
            };

            _btnAuditReset = new SecondaryButton { Text = "Reset" };
            _btnAuditReset.Click += async (_, _) => await ResetAuditFiltersAsync();

            _auditFilterBar.Controls.AddRange(
            [
                _cmbAuditCompany,
                _cmbAuditAction,
                _chkAuditDateRange,
                _dtpAuditFrom,
                _dtpAuditTo,
                _txtAuditSearch,
                _btnAuditSearch,
                _btnAuditReset,
            ]);
            _auditFilterBar.Layout += (_, _) => LayoutAuditFilterBar();

            _auditActionBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = this.Px(46),
                BackColor = Theme.SurfaceSubtle,
                Padding = new Padding(this.Px(12), this.Px(6), this.Px(12), this.Px(6)),
            };
            _auditActionBar.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Divider);
                e.Graphics.DrawLine(pen, 0, _auditActionBar.Height - 1, _auditActionBar.Width, _auditActionBar.Height - 1);
            };

            _lblAuditActionHint = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Small, this),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Select or double-click any audit event to inspect OldValues / NewValues.",
            };

            _btnAuditViewDetails = new SecondaryButton { Text = "View Details", Enabled = false };
            _btnAuditViewDetails.Click += (_, _) => OpenSelectedGlobalAuditDetails();

            _lblAuditPageSizeCaption = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Small, this),
                TextAlign = ContentAlignment.MiddleRight,
                Text = "Rows:",
            };

            _cmbAuditPageSize = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Small, this),
            };
            foreach (int size in PlatformAuditFilterModel.PageSizeOptions)
            {
                _cmbAuditPageSize.Items.Add(size);
            }
            _cmbAuditPageSize.SelectedItem = PlatformAuditFilterModel.DefaultPageSize;
            _cmbAuditPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingAuditFilters && _cmbAuditPageSize.SelectedItem is int selectedSize)
                {
                    _auditPageSize = selectedSize;
                    _auditPage = 1;
                    await LoadAuditLogsAsync();
                }
            };

            _btnAuditPrevPage = new SecondaryButton { Text = "Prev", Enabled = false };
            _btnAuditPrevPage.Click += async (_, _) =>
            {
                if (_auditPage > 1)
                {
                    _auditPage--;
                    await LoadAuditLogsAsync();
                }
            };

            _lblAuditPageSummary = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "Page 0 of 0 (0)",
            };

            _btnAuditNextPage = new SecondaryButton { Text = "Next", Enabled = false };
            _btnAuditNextPage.Click += async (_, _) =>
            {
                if (_auditPage < _auditTotalPages)
                {
                    _auditPage++;
                    await LoadAuditLogsAsync();
                }
            };

            _auditActionBar.Controls.AddRange(
            [
                _lblAuditActionHint,
                _btnAuditViewDetails,
                _lblAuditPageSizeCaption,
                _cmbAuditPageSize,
                _btnAuditPrevPage,
                _lblAuditPageSummary,
                _btnAuditNextPage,
            ]);
            _auditActionBar.Layout += (_, _) => LayoutAuditActionBar();

            _auditBanner = new Panel
            {
                Dock = DockStyle.Top,
                Height = this.Px(44),
                Visible = false,
                Padding = new Padding(this.Px(12), this.Px(6), this.Px(12), this.Px(6)),
                BackColor = Theme.ErrorFill,
            };

            _btnAuditRetry = new SecondaryButton
            {
                Text = "Retry",
                Dock = DockStyle.Right,
                Width = this.Px(88),
                Visible = false,
            };
            _btnAuditRetry.Click += async (_, _) => await LoadAuditLogsAsync();

            _lblAuditBanner = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                UseMnemonic = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.ErrorText,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _auditBanner.Controls.Add(_lblAuditBanner);
            _auditBanner.Controls.Add(_btnAuditRetry);

            _lblAuditEmptyState = new Label
            {
                Dock = DockStyle.Fill,
                Visible = false,
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.Body, this),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "No platform audit events match the current filters.",
            };

            _auditGrid = new DataGridView { Dock = DockStyle.Fill };
            GridStyler.Apply(_auditGrid, this);
            BuildGlobalAuditColumns();
            _auditGrid.SelectionChanged += (_, _) =>
            {
                if (!_isBindingAuditGrid)
                {
                    UpdateAuditActionState();
                }
            };
            _auditGrid.CellDoubleClick += (_, args) =>
            {
                if (args.RowIndex >= 0)
                {
                    OpenSelectedGlobalAuditDetails();
                }
            };
            _auditGrid.Resize += (_, _) => GridStyler.ApplyResponsiveColumns(_auditGrid, this, GlobalAuditColumnSpecs);

            _auditCard.Controls.Add(_auditGrid);
            _auditCard.Controls.Add(_lblAuditEmptyState);
            _auditCard.Controls.Add(_auditBanner);
            _auditCard.Controls.Add(_auditActionBar);
            _auditCard.Controls.Add(_auditFilterBar);
            _auditHost.Controls.Add(_auditCard);

            _contentHost.Controls.Add(_overviewHost);
            _contentHost.Controls.Add(_auditHost);
            _contentHost.Controls.Add(_tabStrip);
            _contentHost.Controls.Add(_titleStrip);

            Controls.Add(_contentHost);
            Controls.Add(_topBar);

            UpdateSectionChrome();
            ApplyDashboardSummary(null, isLoading: true, hasError: false);

            _session.SessionExpiredOrUnauthorized += OnSessionExpiredOrUnauthorized;
            Shown += async (_, _) => await LoadCompaniesAsync();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void LayoutTopBar()
    {
        if (_topBar.Width <= 0)
        {
            return;
        }

        int padX = this.Px(24);
        int centerY = _topBar.Height / 2;
        int signOutW = GridStyler.MeasureButtonWidth(this, _btnSignOut, 108);
        int signOutH = this.Px(34);
        int badgeW = Math.Min(_profileBadge.GetRecommendedWidth(), Math.Max(this.Px(160), _topBar.Width / 4));
        int badgeH = this.Px(44);
        int gap = this.Px(14);

        int logoSize = this.Px(28);
        int titleLeft = padX + logoSize + this.Px(12);
        _btnSignOut.Bounds = new Rectangle(_topBar.Width - padX - signOutW, centerY - signOutH / 2, signOutW, signOutH);
        _profileBadge.Bounds = new Rectangle(_btnSignOut.Left - gap - badgeW, centerY - badgeH / 2, badgeW, badgeH);
        _lblBrandTitle.Bounds = new Rectangle(titleLeft, 0, Math.Max(this.Px(140), _profileBadge.Left - titleLeft - gap), _topBar.Height);
    }

    private void LayoutTitleStrip()
    {
        if (_titleStrip.Width <= 0)
        {
            return;
        }

        int gap = this.Px(10);
        int btnH = this.Px(36);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 108);
        int registerW = GridStyler.MeasureButtonWidth(this, _btnRegisterCompany, 168);

        int right = _titleStrip.Width;
        _btnRefresh.Bounds = new Rectangle(right - refreshW, this.Px(10), refreshW, btnH);
        _btnRegisterCompany.Bounds = new Rectangle(_btnRefresh.Left - gap - registerW, this.Px(10), registerW, btnH);

        int titleWidth = Math.Max(0, _btnRegisterCompany.Left - this.Px(16));
        _pageTitle.Bounds = new Rectangle(0, 0, titleWidth, _titleStrip.Height);
    }

    private void LayoutTabStrip()
    {
        if (_tabStrip.Width <= 0)
        {
            return;
        }

        int btnH = this.Px(34);
        int top = this.Px(4);
        int gap = this.Px(8);
        int overviewW = GridStyler.MeasureButtonWidth(this, _btnTabOverview, 184);
        int auditW = GridStyler.MeasureButtonWidth(this, _btnTabAuditLogs, 184);

        _btnTabOverview.Bounds = new Rectangle(0, top, overviewW, btnH);
        _btnTabAuditLogs.Bounds = new Rectangle(_btnTabOverview.Right + gap, top, auditW, btnH);
    }

    private void LayoutOverviewHost()
    {
        if (_layingOutOverview || _overviewHost.ClientSize.Width <= 0 || _overviewHost.ClientSize.Height <= 0)
        {
            return;
        }

        _layingOutOverview = true;
        try
        {
            int clientW = _overviewHost.ClientSize.Width;
            int clientH = _overviewHost.ClientSize.Height;
            int gap = this.Px(12);

            // Reflow the 4 KPI cards into 2x2 when horizontal space gets tight so values never clip.
            bool twoByTwo = clientW < this.Px(880);
            int targetCols = twoByTwo ? 2 : 4;
            int targetRows = twoByTwo ? 2 : 1;
            if (_kpiTable.ColumnCount != targetCols || _kpiTable.RowCount != targetRows)
            {
                _kpiTable.SuspendLayout();
                _kpiTable.ColumnStyles.Clear();
                _kpiTable.RowStyles.Clear();
                _kpiTable.ColumnCount = targetCols;
                _kpiTable.RowCount = targetRows;
                float pct = 100f / targetCols;
                for (int c = 0; c < targetCols; c++)
                {
                    _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, pct));
                }

                float rowPct = 100f / targetRows;
                for (int r = 0; r < targetRows; r++)
                {
                    _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, rowPct));
                }

                for (int i = 0; i < _kpiCards.Count; i++)
                {
                    int col = i % targetCols;
                    int row = i / targetCols;
                    _kpiTable.SetCellPosition(_kpiCards[i], new TableLayoutPanelCellPosition(col, row));
                    _kpiCards[i].Margin = new Padding(
                        col == 0 ? 0 : this.Px(6),
                        row == 0 ? 0 : this.Px(6),
                        col == targetCols - 1 ? 0 : this.Px(6),
                        row == targetRows - 1 ? 0 : this.Px(6));
                }

                _kpiTable.ResumeLayout(true);
            }

            int singleKpiH = this.Px(KpiCard.RecommendedMinimumLogicalHeight);
            int kpiH = twoByTwo ? singleKpiH * 2 + this.Px(12) : singleKpiH;

            // Size the directory card to fit rows without a nested vertical scrollbar (up to MaxInlineDirectoryRows).
            int visibleDirRows = Math.Clamp(_companies.Count, 4, MaxInlineDirectoryRows);
            _grid.ScrollBars = _companies.Count > MaxInlineDirectoryRows
                ? ScrollBars.Both
                : ScrollBars.Horizontal;

            int gridH = this.Px(DirectoryHeaderLogicalHeight) +
                        (visibleDirRows * this.Px(DirectoryRowLogicalHeight)) +
                        this.Px(6);
            int cardChromeH = this.Px(Theme.Metrics.CardHeader) + this.Px(Theme.Metrics.CardBottomInset);
            int bannerH = _banner.Visible ? _banner.Height : 0;
            int dirH = cardChromeH + _filterBar.Height + _actionBar.Height + this.Px(8) + bannerH + gridH;

            // Size Recent Activity card to fit its rows without a nested vertical scrollbar.
            int visibleRecentRows = Math.Clamp(_recentActivity.Count, 3, 10);
            _recentActivityGrid.ScrollBars = ScrollBars.Horizontal;
            int recentGridH = this.Px(GridStyler.HeaderHeight) +
                              (visibleRecentRows * this.Px(GridStyler.RowHeight)) +
                              this.Px(6);
            int recentH = cardChromeH + recentGridH;

            int totalH = kpiH + gap + dirH + gap + recentH;
            int desiredMinH = totalH + this.Px(8);
            int w = Math.Max(this.Px(360), clientW - this.Px(2));

            int scrollY = _overviewHost.AutoScrollPosition.Y;
            int y = scrollY;

            _kpiTable.Bounds = new Rectangle(0, y, w, kpiH);
            y += kpiH + gap;

            _card.Bounds = new Rectangle(0, y, w, dirH);
            y += dirH + gap;

            _recentActivityCard.Bounds = new Rectangle(0, y, w, recentH);

            if (_overviewHost.AutoScrollMinSize.Height != desiredMinH)
            {
                _overviewHost.AutoScrollMinSize = new Size(0, desiredMinH);
            }

            GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
            GridStyler.ApplyResponsiveColumns(_recentActivityGrid, this, RecentActivityColumnSpecs);
        }
        finally
        {
            _layingOutOverview = false;
        }
    }

    private void ForwardMouseWheelToOverviewHost(DataGridView grid, MouseEventArgs e)
    {
        if (e.Delta == 0 || !_overviewHost.Visible)
        {
            return;
        }

        if (grid.ScrollBars is ScrollBars.Both or ScrollBars.Vertical)
        {
            bool canGridScroll = e.Delta > 0
                ? grid.FirstDisplayedScrollingRowIndex > 0
                : grid.RowCount > 0 &&
                  grid.FirstDisplayedScrollingRowIndex + grid.DisplayedRowCount(false) < grid.RowCount;

            if (canGridScroll)
            {
                return;
            }
        }

        int maxScroll = Math.Max(0, _overviewHost.AutoScrollMinSize.Height - _overviewHost.ClientSize.Height);
        if (maxScroll <= 0)
        {
            return;
        }

        int currentY = -_overviewHost.AutoScrollPosition.Y;
        int step = (e.Delta / 120) * this.Px(54);
        int nextY = Math.Clamp(currentY - step, 0, maxScroll);

        _overviewHost.AutoScrollPosition = new Point(0, nextY);
        LayoutOverviewHost();

        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    private void LayoutAuditFilterBar()
    {
        if (_auditFilterBar.Width <= 0)
        {
            return;
        }

        int gap = this.Px(8);
        int ctrlH = this.Px(30);
        int top = this.Px(6);

        int companyW = this.Px(176);
        int actionW = this.Px(168);
        int chkW = this.Px(74);
        int dtpW = this.Px(116);
        int searchBtnW = GridStyler.MeasureButtonWidth(this, _btnAuditSearch, 86);
        int resetW = GridStyler.MeasureButtonWidth(this, _btnAuditReset, 82);
        int minSearchW = this.Px(140);
        int singleLineNeeded = companyW + gap + actionW + gap + chkW + this.Px(4) + dtpW + this.Px(4) + dtpW + gap + minSearchW + gap + searchBtnW + gap + resetW;

        if (_auditFilterBar.Width >= singleLineNeeded)
        {
            int targetH = this.Px(46);
            if (_auditFilterBar.Height != targetH)
            {
                _auditFilterBar.Height = targetH;
            }

            int x = 0;
            _cmbAuditCompany.Bounds = new Rectangle(x, top, companyW, ctrlH);
            x = _cmbAuditCompany.Right + gap;

            _cmbAuditAction.Bounds = new Rectangle(x, top, actionW, ctrlH);
            x = _cmbAuditAction.Right + gap;

            _chkAuditDateRange.Bounds = new Rectangle(x, top, chkW, ctrlH);
            x = _chkAuditDateRange.Right + this.Px(4);

            _dtpAuditFrom.Bounds = new Rectangle(x, top + this.Px(2), dtpW, ctrlH);
            x = _dtpAuditFrom.Right + this.Px(4);

            _dtpAuditTo.Bounds = new Rectangle(x, top + this.Px(2), dtpW, ctrlH);

            _btnAuditReset.Bounds = new Rectangle(_auditFilterBar.Width - resetW, top, resetW, ctrlH);
            _btnAuditSearch.Bounds = new Rectangle(_btnAuditReset.Left - gap - searchBtnW, top, searchBtnW, ctrlH);

            int searchLeft = _dtpAuditTo.Right + gap;
            int searchW = Math.Max(minSearchW, _btnAuditSearch.Left - gap - searchLeft);
            _txtAuditSearch.Bounds = new Rectangle(searchLeft, top, searchW, ctrlH);
        }
        else
        {
            int targetH = this.Px(84);
            if (_auditFilterBar.Height != targetH)
            {
                _auditFilterBar.Height = targetH;
            }

            // Row 1: Company, Action, Search
            int x = 0;
            _cmbAuditCompany.Bounds = new Rectangle(x, top, companyW, ctrlH);
            x = _cmbAuditCompany.Right + gap;

            _cmbAuditAction.Bounds = new Rectangle(x, top, actionW, ctrlH);
            x = _cmbAuditAction.Right + gap;

            int searchW = Math.Max(this.Px(120), _auditFilterBar.Width - x);
            _txtAuditSearch.Bounds = new Rectangle(x, top, searchW, ctrlH);

            // Row 2: Dates toggle + pickers + Search / Reset buttons
            int row2Top = top + ctrlH + this.Px(8);
            int rx = 0;
            _chkAuditDateRange.Bounds = new Rectangle(rx, row2Top, chkW, ctrlH);
            rx = _chkAuditDateRange.Right + this.Px(4);

            _dtpAuditFrom.Bounds = new Rectangle(rx, row2Top + this.Px(2), dtpW, ctrlH);
            rx = _dtpAuditFrom.Right + this.Px(4);

            _dtpAuditTo.Bounds = new Rectangle(rx, row2Top + this.Px(2), dtpW, ctrlH);

            _btnAuditReset.Bounds = new Rectangle(_auditFilterBar.Width - resetW, row2Top, resetW, ctrlH);
            _btnAuditSearch.Bounds = new Rectangle(_btnAuditReset.Left - gap - searchBtnW, row2Top, searchBtnW, ctrlH);
        }
    }

    private void LayoutAuditActionBar()
    {
        if (_auditActionBar.Width <= 0)
        {
            return;
        }

        int padX = this.Px(12);
        int gap = this.Px(8);
        int btnH = this.Px(32);
        int top = (_auditActionBar.Height - btnH) / 2;

        int nextW = GridStyler.MeasureButtonWidth(this, _btnAuditNextPage, 76);
        int prevW = GridStyler.MeasureButtonWidth(this, _btnAuditPrevPage, 76);
        int detailsW = GridStyler.MeasureButtonWidth(this, _btnAuditViewDetails, 118);
        int summaryW = Math.Max(this.Px(140), TextDraw.Measure(_lblAuditPageSummary.Text, _lblAuditPageSummary.Font).Width + this.Px(16));
        int pageSizeW = this.Px(68);
        int pageCapW = Math.Max(this.Px(46), TextDraw.Measure(_lblAuditPageSizeCaption.Text, _lblAuditPageSizeCaption.Font).Width + this.Px(6));

        int right = _auditActionBar.Width - padX;
        _btnAuditNextPage.Bounds = new Rectangle(right - nextW, top, nextW, btnH);
        right = _btnAuditNextPage.Left - gap;

        _lblAuditPageSummary.Bounds = new Rectangle(right - summaryW, 0, summaryW, _auditActionBar.Height);
        right = _lblAuditPageSummary.Left - gap;

        _btnAuditPrevPage.Bounds = new Rectangle(right - prevW, top, prevW, btnH);
        right = _btnAuditPrevPage.Left - this.Px(12);

        _cmbAuditPageSize.Bounds = new Rectangle(right - pageSizeW, top + this.Px(2), pageSizeW, this.Px(28));
        right = _cmbAuditPageSize.Left - this.Px(4);

        _lblAuditPageSizeCaption.Bounds = new Rectangle(right - pageCapW, 0, pageCapW, _auditActionBar.Height);
        right = _lblAuditPageSizeCaption.Left - this.Px(12);

        _btnAuditViewDetails.Bounds = new Rectangle(right - detailsW, top, detailsW, btnH);

        int hintW = Math.Max(0, _btnAuditViewDetails.Left - padX - gap);
        _lblAuditActionHint.Visible = hintW >= this.Px(90);
        _lblAuditActionHint.Bounds = new Rectangle(padX, 0, hintW, _auditActionBar.Height);
    }

    private void LayoutFilterBar()
    {
        if (_filterBar.Width <= 0)
        {
            return;
        }

        int gap = this.Px(10);
        int statusW = this.Px(176);
        int searchBtnW = GridStyler.MeasureButtonWidth(this, _btnSearch, 96);
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 86);
        int ctrlH = this.Px(32);
        int top = this.Px(4);

        _cmbStatusFilter.Bounds = new Rectangle(0, top, statusW, ctrlH);
        _btnResetFilters.Bounds = new Rectangle(_filterBar.Width - resetW, top, resetW, ctrlH);
        _btnSearch.Bounds = new Rectangle(_btnResetFilters.Left - gap - searchBtnW, top, searchBtnW, ctrlH);

        int searchLeft = _cmbStatusFilter.Right + gap;
        int searchWidth = Math.Max(this.Px(120), _btnSearch.Left - gap - searchLeft);
        _txtSearch.Bounds = new Rectangle(searchLeft, top, searchWidth, ctrlH);
    }

    private void OnPaintActionBar(object? sender, PaintEventArgs e)
    {
        GridStyler.PaintActionStrip(e.Graphics, _actionBar);
        if (_actionBar.Width <= this.Px(28))
        {
            return;
        }

        int padX = this.Px(14);
        int dividerY = this.Px(39);
        using var dividerPen = new Pen(Theme.Divider, 1f);
        e.Graphics.DrawLine(dividerPen, padX, dividerY, _actionBar.Width - padX, dividerY);
    }

    private void LayoutActionBar()
    {
        if (_actionBar.Width <= 0)
        {
            return;
        }

        int padX = this.Px(14);
        int gap = this.Px(10);
        int innerW = Math.Max(this.Px(200), _actionBar.Width - padX * 2);

        // Row 1: Full-width status / readiness explanation message separated from buttons
        _lblActionHint.Bounds = new Rectangle(padX, this.Px(8), innerW, this.Px(24));

        // Row 2: Selected company label on left; aligned action buttons on right
        int btnH = this.Px(32);
        int btnTop = this.Px(45);

        int deactivateW = GridStyler.MeasureButtonWidth(this, _btnDeactivate, 114);
        int activateW = GridStyler.MeasureButtonWidth(this, _btnActivate, 106);
        int detailsW = GridStyler.MeasureButtonWidth(this, _btnViewDetails, 124);

        int right = _actionBar.Width - padX;
        _btnDeactivate.Bounds = new Rectangle(right - deactivateW, btnTop, deactivateW, btnH);
        right = _btnDeactivate.Left - gap;

        _btnActivate.Bounds = new Rectangle(right - activateW, btnTop, activateW, btnH);
        right = _btnActivate.Left - gap;

        _btnViewDetails.Bounds = new Rectangle(right - detailsW, btnTop, detailsW, btnH);

        int selectedWidth = Math.Max(this.Px(100), _btnViewDetails.Left - padX - gap);
        _lblSelectedCompany.Bounds = new Rectangle(padX, btnTop, selectedWidth, btnH);
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Company Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "CompanyName", HeaderText = "Company Name" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Company Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DatabaseStatus", HeaderText = "Database Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Databases", HeaderText = "Databases" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Users", HeaderText = "Users" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Created", HeaderText = "Created Date" });

        foreach (DataGridViewColumn col in _grid.Columns)
        {
            GridStyler.AlignLeft(col);
        }

        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void ApplyDirectoryGridReadability()
    {
        GridStyler.Apply(_grid, this);

        int headerH = this.Px(DirectoryHeaderLogicalHeight);
        int rowH = this.Px(DirectoryRowLogicalHeight);
        var cellPadding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8));

        _grid.ColumnHeadersHeight = headerH;
        _grid.ColumnHeadersDefaultCellStyle.Padding = cellPadding;
        _grid.DefaultCellStyle.Padding = cellPadding;
        _grid.RowTemplate.Height = rowH;

        for (int i = 0; i < _grid.Rows.Count; i++)
        {
            if (_grid.Rows[i].Height != rowH)
            {
                _grid.Rows[i].Height = rowH;
            }
        }
    }

    private void BuildRecentActivityColumns()
    {
        _recentActivityGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = "Timestamp (Local)" });
        _recentActivityGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action" });
        _recentActivityGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Target", HeaderText = "Target" });
        _recentActivityGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actor", HeaderText = "Actor" });
        _recentActivityGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description" });
        GridStyler.ApplyResponsiveColumns(_recentActivityGrid, this, RecentActivityColumnSpecs);
    }

    private void BuildGlobalAuditColumns()
    {
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Timestamp", HeaderText = "Timestamp (Local)" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actor", HeaderText = "Actor" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Company", HeaderText = "Company" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "EntityType", HeaderText = "Entity Type" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "EntityLabel", HeaderText = "Entity Label" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description" });
        GridStyler.ApplyResponsiveColumns(_auditGrid, this, GlobalAuditColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName == "Status" || colName == "DatabaseStatus")
        {
            string label = e.Value as string ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(label))
            {
                GridStyler.PaintBadgeCell(_grid, this, e, label);
            }
        }
    }

    private PlatformCompanySummaryDto? GetSelectedCompany()
    {
        if (_grid.CurrentRow is null || _grid.CurrentRow.Index < 0 || _grid.CurrentRow.Index >= _companies.Count)
        {
            return null;
        }

        return _companies[_grid.CurrentRow.Index];
    }

    private void UpdateActionState()
    {
        var selected = GetSelectedCompany();
        var state = _controller.EvaluateActions(selected, _isLoading || _isMutating);

        _btnRefresh.Enabled = _controller.ActiveSection == PlatformAdminSection.OverviewAndCompanies
            ? state.CanRefresh
            : !_isLoadingAuditLogs;
        _btnRegisterCompany.Enabled = state.CanRegister;
        _btnViewDetails.Enabled = state.CanViewDetails;
        _btnActivate.Enabled = state.CanActivate;
        _btnDeactivate.Enabled = state.CanDeactivate;
        _cmbStatusFilter.Enabled = !(_isLoading || _isMutating);
        _txtSearch.Enabled = !(_isLoading || _isMutating);
        _btnSearch.Enabled = !(_isLoading || _isMutating);
        _btnResetFilters.Enabled = !(_isLoading || _isMutating);

        _lblSelectedCompany.Text = selected is null
            ? "No company selected"
            : $"Selected: {selected.CompanyCode} — {selected.CompanyName}";
        _lblActionHint.Text = state.ActionHint;
        _lblActionHint.ForeColor = selected is { IsActive: false, CanActivate: false }
            ? Theme.GetBadgeColors("pending").Fore
            : Theme.TextSecondary;
    }

    private async Task SwitchSectionAsync(PlatformAdminSection section)
    {
        if (_controller.ActiveSection == section || IsDisposed || _isLoggingOut)
        {
            return;
        }

        _controller.SelectSection(section);
        UpdateSectionChrome();

        if (section == PlatformAdminSection.AuditLogs && !_auditLogsLoaded && !_isLoadingAuditLogs)
        {
            await LoadAuditLogsAsync();
        }
    }

    private async Task RefreshActiveSectionAsync()
    {
        if (_controller.ActiveSection == PlatformAdminSection.AuditLogs)
        {
            await LoadAuditLogsAsync();
        }
        else
        {
            await LoadCompaniesAsync();
        }
    }

    private void UpdateSectionChrome()
    {
        var section = _controller.ActiveSection;
        var header = PlatformCompaniesController.GetSectionHeader(section);

        _pageTitle.Eyebrow = header.Eyebrow;
        _pageTitle.Title = header.Title;
        _pageTitle.Subtitle = header.Subtitle;

        bool isOverview = section == PlatformAdminSection.OverviewAndCompanies;
        _btnTabOverview.Selected = isOverview;
        _btnTabAuditLogs.Selected = !isOverview;
        _overviewHost.Visible = isOverview;
        _auditHost.Visible = !isOverview;
        _btnRegisterCompany.Visible = isOverview;

        if (isOverview)
        {
            LayoutOverviewHost();
            UpdateActionState();
        }
        else
        {
            UpdateAuditActionState();
        }
    }

    private async Task LoadCompaniesAsync(int? selectCompanyId = null, bool preserveBanner = false)
    {
        if (IsDisposed || _isLoggingOut)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(_formCts.Token);
        var ct = _loadCts.Token;

        _isLoading = true;
        _hasLoadError = false;
        UpdateActionState();
        if (!preserveBanner)
        {
            HideBanner();
        }
        _card.Subtitle = "Loading registered companies...";
        ApplyDashboardSummary(null, isLoading: true, hasError: false);
        SetRecentActivityStatus("Loading recent platform activity...");

        string? statusFilter = (_cmbStatusFilter.SelectedItem as PlatformStatusFilterOption)?.ApiValue;
        string? search = string.IsNullOrWhiteSpace(_txtSearch.Text) ? null : _txtSearch.Text.Trim();

        try
        {
            var result = await _controller.LoadCompaniesAsync(statusFilter, search, ct);
            if (IsDisposed || _isLoggingOut || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Response is not null)
            {
                BindCompanies(result.Response, selectCompanyId);
                return;
            }

            _hasLoadError = true;
            ShowBanner(
                result.ErrorMessage ?? "Unable to load registered companies from MasterCRM.",
                BannerKind.Error,
                showRetry: !result.SessionExpired);
            _card.Subtitle = "Unable to load registered companies.";
            ApplyDashboardSummary(null, isLoading: false, hasError: true);
            SetRecentActivityStatus("Unable to load recent platform activity.");
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private void BindCompanies(PlatformCompaniesResponseDto response, int? selectCompanyId = null)
    {
        _companies = response.Items.ToList();
        _isBindingGrid = true;
        try
        {
            _grid.Rows.Clear();

            foreach (var company in _companies)
            {
                string status = company.IsActive ? "Active" : "Inactive";
                string dbStatus = PlatformCompaniesController.FormatDatabaseStatusLabel(company.DatabaseRegistrationStatus);
                string dbSummary = company.TotalDatabaseCount == 0
                    ? "0 configured"
                    : $"{company.ValidActiveDatabaseCount}/{company.TotalDatabaseCount} ready";
                string usersSummary = $"{company.ActiveUserCount} / {company.UserCount} active";
                string created = company.CreatedAt == default
                    ? string.Empty
                    : SpecifyUtc(company.CreatedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

                _grid.Rows.Add(
                    company.CompanyCode,
                    company.CompanyName,
                    status,
                    dbStatus,
                    dbSummary,
                    usersSummary,
                    created);
            }

            bool hasRows = _companies.Count > 0;
            _grid.Visible = hasRows;
            _lblEmptyState.Visible = !hasRows;
            ApplyDirectoryGridReadability();
            GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

            if (hasRows && _grid.Rows.Count > 0)
            {
                int targetIndex = 0;
                if (selectCompanyId.HasValue)
                {
                    int found = _companies.FindIndex(c => c.CompanyId == selectCompanyId.Value);
                    if (found >= 0)
                    {
                        targetIndex = found;
                    }
                }

                _grid.ClearSelection();
                _grid.Rows[targetIndex].Selected = true;
                _grid.CurrentCell = _grid.Rows[targetIndex].Cells[0];
            }
        }
        finally
        {
            _isBindingGrid = false;
        }

        ApplyDashboardSummary(response, isLoading: false, hasError: false);
        BindRecentActivity(response.RecentAuditEvents);
        PopulateAuditCompanyOptions(response.Items);

        string refreshedAt = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        _card.Subtitle =
            $"Showing {response.Items.Count} of {response.TotalCompanies} companies ({response.ActiveCompanies} active, {response.InactiveCompanies} inactive)  •  Last Refreshed: {refreshedAt}  •  Safe metadata only";

        LayoutOverviewHost();
        UpdateActionState();
    }

    private void ApplyDashboardSummary(
        PlatformCompaniesResponseDto? response,
        bool isLoading,
        bool hasError)
    {
        if (response is null)
        {
            var placeholder = PlatformCompaniesController.BuildDashboardSummary(null);
            for (int i = 0; i < _kpiCards.Count && i < placeholder.Cards.Count; i++)
            {
                var card = _kpiCards[i];
                var model = placeholder.Cards[i];
                card.Title = model.Title;
                card.Value = isLoading ? "..." : (hasError ? "—" : "0");
                card.DeltaText = isLoading
                    ? "Loading metrics..."
                    : (hasError ? "Unavailable" : model.DeltaText);
                card.DeltaPeriod = string.Empty;
                card.DeltaDirection = DeltaDirection.Neutral;
                card.Glyph = GetKpiGlyph(i);
            }

            return;
        }

        var summary = PlatformCompaniesController.BuildDashboardSummary(response);
        for (int i = 0; i < _kpiCards.Count && i < summary.Cards.Count; i++)
        {
            var card = _kpiCards[i];
            var model = summary.Cards[i];
            card.Title = model.Title;
            card.Value = model.Value;
            card.DeltaText = model.DeltaText;
            card.DeltaPeriod = model.DeltaPeriod;
            card.DeltaDirection = model.UsePositiveDelta ? DeltaDirection.Up : DeltaDirection.Neutral;
            card.Glyph = GetKpiGlyph(i);
        }
    }

    private static string GetKpiGlyph(int index) =>
        index switch
        {
            0 => Glyphs.Properties,
            1 => Glyphs.Plug,
            2 => Glyphs.Dashboard,
            _ => Glyphs.Agents,
        };

    private void BindRecentActivity(IReadOnlyList<PlatformCompanyAuditEntryDto>? entries)
    {
        _recentActivity = PlatformCompaniesController.MapRecentActivity(entries).ToList();
        _recentActivityGrid.Rows.Clear();

        foreach (var item in _recentActivity)
        {
            _recentActivityGrid.Rows.Add(
                item.TimestampDisplay,
                item.ActionLabel,
                item.TargetDisplay,
                item.ActorDisplay,
                item.Description);
        }

        bool hasRows = _recentActivity.Count > 0;
        _recentActivityGrid.Visible = hasRows;
        _lblRecentActivityEmpty.Visible = !hasRows;
        if (!hasRows)
        {
            _lblRecentActivityEmpty.Text = "No platform audit activity has been recorded yet.";
        }
        GridStyler.ApplyResponsiveColumns(_recentActivityGrid, this, RecentActivityColumnSpecs);
    }

    private void SetRecentActivityStatus(string message)
    {
        _recentActivity = [];
        _recentActivityGrid.Rows.Clear();
        _recentActivityGrid.Visible = false;
        _lblRecentActivityEmpty.Text = message;
        _lblRecentActivityEmpty.Visible = true;
    }

    private void PopulateAuditCompanyOptions(IReadOnlyList<PlatformCompanySummaryDto> loadedCompanies)
    {
        int? selectedCompanyId = (_cmbAuditCompany.SelectedItem as PlatformAuditCompanyFilterOption)?.CompanyId;

        var existingById = _auditCompanyOptions
            .Where(o => o.CompanyId.HasValue)
            .ToDictionary(o => o.CompanyId!.Value, o => o);

        foreach (var company in loadedCompanies)
        {
            existingById[company.CompanyId] = new PlatformAuditCompanyFilterOption(
                $"{company.CompanyCode} — {company.CompanyName}",
                company.CompanyId);
        }

        _auditCompanyOptions =
        [
            new PlatformAuditCompanyFilterOption("All Companies", null),
            .. existingById.Values.OrderBy(o => o.Label, StringComparer.OrdinalIgnoreCase),
        ];

        _isSyncingAuditFilters = true;
        try
        {
            _cmbAuditCompany.Items.Clear();
            foreach (var option in _auditCompanyOptions)
            {
                _cmbAuditCompany.Items.Add(option);
            }

            int idx = selectedCompanyId.HasValue
                ? _auditCompanyOptions.FindIndex(o => o.CompanyId == selectedCompanyId.Value)
                : 0;
            _cmbAuditCompany.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _isSyncingAuditFilters = false;
        }
    }

    private void OpenSelectedRecentActivityDetails()
    {
        if (_recentActivityGrid.CurrentRow is null ||
            _recentActivityGrid.CurrentRow.Index < 0 ||
            _recentActivityGrid.CurrentRow.Index >= _recentActivity.Count ||
            IsDisposed)
        {
            return;
        }

        var selected = _recentActivity[_recentActivityGrid.CurrentRow.Index];
        using var dialog = new PlatformAuditLogDetailsDialog(
            selected.Source,
            companyText: selected.TargetDisplay);
        dialog.ShowDialog(this);
    }

    private async Task ResetFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbStatusFilter.SelectedIndex = 0;
            _txtSearch.Text = string.Empty;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadCompaniesAsync();
    }

    private async Task RegisterCompanyAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        using var dialog = new RegisterCompanyDialog(_controller);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.CreatedCompany is { } created && !IsDisposed)
        {
            _auditLogsLoaded = false;
            await LoadCompaniesAsync(selectCompanyId: created.CompanyId, preserveBanner: true);
            if (!_hasLoadError && !IsDisposed)
            {
                ShowBanner(
                    $"Registered new inactive company '{created.CompanyCode}' ({created.CompanyName}).",
                    BannerKind.Success,
                    showRetry: false);
            }
        }
    }

    private async Task OpenSelectedCompanyDetailsAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedCompany();
        if (selected is null)
        {
            return;
        }

        using var dialog = new CompanyDetailsDialog(_controller, selected);
        dialog.ShowDialog(this);
        if (dialog.HasChanges && !IsDisposed && !_isLoggingOut)
        {
            _auditLogsLoaded = false;
            await LoadCompaniesAsync(selectCompanyId: selected.CompanyId, preserveBanner: true);
        }
    }

    private async Task ActivateSelectedCompanyAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedCompany();
        if (selected is null || selected.IsActive || !selected.CanActivate)
        {
            return;
        }

        using var confirm = new WorkflowConfirmationDialog(new WorkflowConfirmationRequest
        {
            WindowTitle = "Confirm Company Activation",
            HeaderTitle = $"Activate {selected.CompanyCode}",
            HeaderSubtitle = "Enables company authentication and tenant database access for existing company staff.",
            BadgeText = "Activate",
            SummaryTitle = "Company Activation Summary",
            SummarySubtitle = "Verified ready tenant database configuration:",
            Rows =
            [
                ("Company Code", selected.CompanyCode, UiValueKind.Text),
                ("Company Name", selected.CompanyName, UiValueKind.Text),
                ("Database Status", PlatformCompaniesController.FormatDatabaseStatusLabel(selected.DatabaseRegistrationStatus), UiValueKind.Text),
                ("Ready Databases", $"{selected.ValidActiveDatabaseCount} of {selected.TotalDatabaseCount}", UiValueKind.Numeric),
            ],
            ImpactMessage = "Company status will change to Active and a PlatformAuditLogs entry will be recorded. Previously invalidated JWTs remain rejected; company staff must sign in cleanly.",
            ConfirmButtonText = "Yes, Activate Company",
            CancelButtonText = "Cancel",
            Severity = WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = false,
        });

        if (confirm.ShowDialog(this) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await ExecuteLifecycleTransitionAsync(
            $"Activating '{selected.CompanyCode}'...",
            selected.CompanyId,
            () => _controller.ActivateCompanyAsync(selected.CompanyId, _formCts.Token));
    }

    private async Task DeactivateSelectedCompanyAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedCompany();
        if (selected is null || !selected.IsActive)
        {
            return;
        }

        using var confirm = new WorkflowConfirmationDialog(new WorkflowConfirmationRequest
        {
            WindowTitle = "Confirm Company Deactivation",
            HeaderTitle = $"Deactivate {selected.CompanyCode}",
            HeaderSubtitle = "Immediately suspends all logins and revokes every active company user session.",
            BadgeText = "Deactivate",
            SummaryTitle = "Company Deactivation Summary",
            SummarySubtitle = "Review the company impact before proceeding:",
            Rows =
            [
                ("Company Code", selected.CompanyCode, UiValueKind.Text),
                ("Company Name", selected.CompanyName, UiValueKind.Text),
                ("Active Users Affected", $"{selected.ActiveUserCount} / {selected.UserCount}", UiValueKind.Numeric),
                ("Registered Databases", $"{selected.TotalDatabaseCount}", UiValueKind.Numeric),
            ],
            ImpactMessage = "Sets Company.isActive = false, preserves each user's IsActive flag, rotates every company user's SecurityStamp atomically, and records PlatformAuditLogs. Existing tokens remain invalid even after future reactivation.",
            ConfirmButtonText = "Yes, Deactivate Company",
            CancelButtonText = "Cancel",
            Severity = WorkflowConfirmationSeverity.Warning,
            DangerConfirmButton = true,
        });

        if (confirm.ShowDialog(this) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await ExecuteLifecycleTransitionAsync(
            $"Deactivating '{selected.CompanyCode}'...",
            selected.CompanyId,
            () => _controller.DeactivateCompanyAsync(selected.CompanyId, _formCts.Token));
    }

    private async Task ExecuteLifecycleTransitionAsync(
        string progressText,
        int companyId,
        Func<Task<PlatformCompanyMutationResult>> operation)
    {
        _isMutating = true;
        UpdateActionState();
        ShowBanner(progressText, BannerKind.Info, showRetry: false);

        try
        {
            var result = await operation();
            if (IsDisposed || _isLoggingOut || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Detail is not null)
            {
                _auditLogsLoaded = false;
                await LoadCompaniesAsync(selectCompanyId: companyId, preserveBanner: true);
                if (!_hasLoadError && !IsDisposed)
                {
                    ShowBanner(
                        result.SuccessMessage ?? $"Updated company '{result.Detail.CompanyCode}'.",
                        BannerKind.Success,
                        showRetry: false);
                }

                return;
            }

            ShowBanner(
                result.ErrorMessage ?? "Company lifecycle update failed.",
                BannerKind.Error,
                showRetry: false);
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        _lblBanner.Text = string.IsNullOrWhiteSpace(message) ? "Ready." : message;
        _btnRetry.Visible = showRetry;

        switch (kind)
        {
            case BannerKind.Success:
                _banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.12f);
                _lblBanner.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                _banner.BackColor = Theme.SkyTint;
                _lblBanner.ForeColor = Theme.BrandBlue;
                break;
            default:
                _banner.BackColor = Theme.ErrorFill;
                _lblBanner.ForeColor = Theme.ErrorText;
                break;
        }

        int avail = Math.Max(this.Px(200), _card.ClientSize.Width - this.Px(36) - (showRetry ? _btnRetry.Width + this.Px(12) : 0));
        _banner.Height = GridStyler.MeasureWrappedHeight(this, _lblBanner.Text, _lblBanner.Font, avail, 32, 12);
        _banner.Visible = true;
        LayoutOverviewHost();
    }

    private void HideBanner()
    {
        if (!_banner.Visible)
        {
            return;
        }

        _banner.Visible = false;
        _btnRetry.Visible = false;
        _lblBanner.Text = string.Empty;
        LayoutOverviewHost();
    }

    private PlatformAuditFilterModel BuildCurrentAuditFilter() =>
        new()
        {
            Page = _auditPage,
            PageSize = _auditPageSize,
            CompanyId = (_cmbAuditCompany.SelectedItem as PlatformAuditCompanyFilterOption)?.CompanyId,
            Action = (_cmbAuditAction.SelectedItem as PlatformAuditActionFilterOption)?.ApiValue,
            UseDateRange = _chkAuditDateRange.Checked,
            DateFrom = _chkAuditDateRange.Checked ? DateOnly.FromDateTime(_dtpAuditFrom.Value.Date) : null,
            DateTo = _chkAuditDateRange.Checked ? DateOnly.FromDateTime(_dtpAuditTo.Value.Date) : null,
            Search = string.IsNullOrWhiteSpace(_txtAuditSearch.Text) ? null : _txtAuditSearch.Text.Trim(),
        };

    private async Task LoadAuditLogsAsync()
    {
        if (IsDisposed || _isLoggingOut)
        {
            return;
        }

        _auditLoadCts?.Cancel();
        _auditLoadCts?.Dispose();
        _auditLoadCts = CancellationTokenSource.CreateLinkedTokenSource(_formCts.Token);
        var ct = _auditLoadCts.Token;

        _isLoadingAuditLogs = true;
        UpdateAuditActionState();
        HideAuditBanner();

        try
        {
            var filter = BuildCurrentAuditFilter();
            var result = await _controller.LoadAuditLogsAsync(filter, ct);
            if (IsDisposed || _isLoggingOut || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Response is not null)
            {
                _auditLogsLoaded = true;
                BindAuditLogs(result.Response);
                return;
            }

            ShowAuditBanner(
                result.ErrorMessage ?? "Unable to load platform audit logs.",
                showRetry: !result.SessionExpired);
        }
        finally
        {
            _isLoadingAuditLogs = false;
            if (!IsDisposed)
            {
                UpdateAuditActionState();
            }
        }
    }

    private void BindAuditLogs(PlatformAuditLogListResponseDto response)
    {
        _auditPage = response.Page;
        _auditTotalPages = response.TotalPages;
        _auditItems = response.Items.ToList();

        _isBindingAuditGrid = true;
        try
        {
            _auditGrid.Rows.Clear();
            foreach (var item in _auditItems)
            {
                string companyText = !string.IsNullOrWhiteSpace(item.CompanyCode)
                    ? item.CompanyCode.Trim()
                    : (item.TargetCompanyId.HasValue ? $"Company #{item.TargetCompanyId.Value}" : "Platform");

                _auditGrid.Rows.Add(
                    PlatformCompaniesController.FormatUtcToLocalTimestamp(item.CreatedAtUtc),
                    PlatformCompaniesController.FormatActorDisplay(item.ActorDisplayName, item.ActorEmail),
                    companyText,
                    PlatformCompaniesController.FormatAuditActionLabel(item.Action),
                    PlatformCompaniesController.FormatAuditEntityTypeLabel(item.EntityType),
                    string.IsNullOrWhiteSpace(item.EntityDisplayLabel) ? item.EntityId : item.EntityDisplayLabel,
                    item.Description);
            }

            bool hasRows = _auditItems.Count > 0;
            _auditGrid.Visible = hasRows;
            _lblAuditEmptyState.Visible = !hasRows;
            GridStyler.ApplyResponsiveColumns(_auditGrid, this, GlobalAuditColumnSpecs);

            if (hasRows && _auditGrid.Rows.Count > 0)
            {
                _auditGrid.ClearSelection();
                _auditGrid.Rows[0].Selected = true;
                _auditGrid.CurrentCell = _auditGrid.Rows[0].Cells[0];
            }
        }
        finally
        {
            _isBindingAuditGrid = false;
        }

        _lblAuditPageSummary.Text = response.TotalCount == 0
            ? "Page 0 of 0 (0 total)"
            : $"Page {response.Page} of {response.TotalPages} ({response.TotalCount} total)";

        UpdateAuditActionState();
    }

    private async Task ResetAuditFiltersAsync()
    {
        _isSyncingAuditFilters = true;
        try
        {
            _cmbAuditCompany.SelectedIndex = 0;
            _cmbAuditAction.SelectedIndex = 0;
            _chkAuditDateRange.Checked = false;
            _dtpAuditFrom.Value = DateTime.Today.AddDays(-30);
            _dtpAuditTo.Value = DateTime.Today;
            SyncAuditDatePickerEnabledState();
            _txtAuditSearch.Text = string.Empty;
            _auditPage = PlatformAuditFilterModel.DefaultPage;
            _auditPageSize = PlatformAuditFilterModel.DefaultPageSize;
            _cmbAuditPageSize.SelectedItem = PlatformAuditFilterModel.DefaultPageSize;
        }
        finally
        {
            _isSyncingAuditFilters = false;
        }

        await LoadAuditLogsAsync();
    }

    private void SyncAuditDatePickerEnabledState()
    {
        bool enabled = _chkAuditDateRange.Checked && !_isLoadingAuditLogs;
        _dtpAuditFrom.Enabled = enabled;
        _dtpAuditTo.Enabled = enabled;
    }

    private PlatformAuditLogListItemDto? GetSelectedGlobalAuditItem()
    {
        if (_auditGrid.CurrentRow is null ||
            _auditGrid.CurrentRow.Index < 0 ||
            _auditGrid.CurrentRow.Index >= _auditItems.Count)
        {
            return null;
        }

        return _auditItems[_auditGrid.CurrentRow.Index];
    }

    private void OpenSelectedGlobalAuditDetails()
    {
        var selected = GetSelectedGlobalAuditItem();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new PlatformAuditLogDetailsDialog(selected);
        dialog.ShowDialog(this);
    }

    private void UpdateAuditActionState()
    {
        bool hasSelection = GetSelectedGlobalAuditItem() is not null;
        bool busy = _isLoadingAuditLogs;

        if (_controller.ActiveSection == PlatformAdminSection.AuditLogs)
        {
            _btnRefresh.Enabled = !busy;
        }

        _cmbAuditCompany.Enabled = !busy;
        _cmbAuditAction.Enabled = !busy;
        _chkAuditDateRange.Enabled = !busy;
        SyncAuditDatePickerEnabledState();
        _txtAuditSearch.Enabled = !busy;
        _btnAuditSearch.Enabled = !busy;
        _btnAuditReset.Enabled = !busy;
        _cmbAuditPageSize.Enabled = !busy;

        _btnAuditViewDetails.Enabled = !busy && hasSelection;
        _btnAuditPrevPage.Enabled = !busy && _auditPage > 1;
        _btnAuditNextPage.Enabled = !busy && _auditPage < _auditTotalPages;
    }

    private void ShowAuditBanner(string message, bool showRetry)
    {
        _lblAuditBanner.Text = string.IsNullOrWhiteSpace(message)
            ? "Unable to load platform audit logs."
            : message;
        _btnAuditRetry.Visible = showRetry;
        int avail = Math.Max(this.Px(200), _auditCard.ClientSize.Width - this.Px(36) - (showRetry ? _btnAuditRetry.Width + this.Px(12) : 0));
        _auditBanner.Height = GridStyler.MeasureWrappedHeight(this, _lblAuditBanner.Text, _lblAuditBanner.Font, avail, 32, 12);
        _auditBanner.Visible = true;
    }

    private void HideAuditBanner()
    {
        _auditBanner.Visible = false;
        _btnAuditRetry.Visible = false;
        _lblAuditBanner.Text = string.Empty;
    }

    private static string BuildDisplayName(AuthenticatedUserDto user)
    {
        var fullName = string.Join(
            " ",
            new[] { user.FirstName, user.LastName }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim()));

        return string.IsNullOrWhiteSpace(fullName)
            ? (string.IsNullOrWhiteSpace(user.Email) ? "Super Admin" : user.Email.Trim())
            : fullName;
    }

    private static DateTime SpecifyUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private void OnSignOutRequested(object? sender, EventArgs e)
    {
        PerformSignOut();
    }

    private void OnSessionExpiredOrUnauthorized(object? sender, EventArgs e)
    {
        if (IsDisposed || _isLoggingOut)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(PerformSignOut);
            }
            catch (ObjectDisposedException)
            {
                // Form is already closing.
            }

            return;
        }

        PerformSignOut();
    }

    private void PerformSignOut()
    {
        if (_isLoggingOut || IsDisposed)
        {
            return;
        }

        _isLoggingOut = true;
        _session.Clear();
        LogoutRequested = true;
        Close();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ClampBoundsToWorkingArea();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (!IsDisposed)
        {
            ClampBoundsToWorkingArea();
            _topBar.Height = this.Px(64);
            _titleStrip.Height = this.Px(PageTitle.RecommendedLogicalHeight(hasEyebrow: true));
            _tabStrip.Height = this.Px(46);
            ApplyDirectoryGridReadability();
            GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
            GridStyler.Apply(_recentActivityGrid, this);
            GridStyler.ApplyResponsiveColumns(_recentActivityGrid, this, RecentActivityColumnSpecs);
            GridStyler.Apply(_auditGrid, this);
            GridStyler.ApplyResponsiveColumns(_auditGrid, this, GlobalAuditColumnSpecs);
            LayoutTopBar();
            LayoutTitleStrip();
            LayoutTabStrip();
            LayoutFilterBar();
            LayoutActionBar();
            LayoutAuditFilterBar();
            LayoutAuditActionBar();
            LayoutOverviewHost();
        }
    }

    private void ClampBoundsToWorkingArea()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        if (MinimumSize.Width > wa.Width || MinimumSize.Height > wa.Height)
        {
            MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
        }

        if (Width > wa.Width || Height > wa.Height)
        {
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _btnSignOut.Click -= OnSignOutRequested;
        _session.SessionExpiredOrUnauthorized -= OnSessionExpiredOrUnauthorized;

        _formCts.Cancel();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _auditLoadCts?.Cancel();
        _auditLoadCts?.Dispose();
        _formCts.Dispose();

        base.OnFormClosed(e);
    }
}

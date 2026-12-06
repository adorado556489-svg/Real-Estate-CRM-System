using System.Globalization;
using System.Text;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Reports &amp; Business Intelligence workspace backed by RealEstate.api (/reports/*).
/// Displays live database-derived KPIs, monthly trends, horizontal distribution charts,
/// Agent performance scorecards, and exportable detail tables scoped to the authenticated company and role.
/// </summary>
public sealed class ReportsView : UserControl, IScrollHost
{
    public enum ReportSection
    {
        Overview,
        Properties,
        LeadsCustomers,
        Sales,
        AgentPerformance,
        Activity,
    }

    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record DropdownOption(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _retentionCts;
    private readonly ToolTip _toolTip = new()
    {
        AutoPopDelay = 12000,
        InitialDelay = 250,
        ReshowDelay = 100,
    };

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly SecondaryButton _btnExportCsv;
    private readonly SecondaryButton _btnRefresh;

    private readonly CardPanel _filterCard;
    private readonly BufferedPanel _sectionStrip;
    private readonly Dictionary<ReportSection, SecondaryButton> _sectionButtons = [];
    private readonly Label _lblDateRange;
    private readonly ComboBox _cmbDatePreset;
    private readonly DateTimePicker _dtpFrom;
    private readonly DateTimePicker _dtpTo;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly ComboBox _cmbDetailFilter1;
    private readonly ComboBox _cmbDetailFilter2;
    private readonly SecondaryButton _btnApply;
    private readonly SecondaryButton _btnReset;
    private readonly Label _lblGeneratedAt;

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly BufferedTableLayoutPanel _kpiTable = new();
    private readonly List<KpiCard> _kpiCards = [];
    private readonly CardPanel _retentionCard;
    private readonly Label _lblRetentionPeriodCaption = new();
    private readonly ComboBox _cmbRetentionPeriod;
    private readonly Label _lblRetentionStart = new();
    private readonly DateTimePicker _dtpRetentionStart;
    private readonly Label _lblRetentionEnd = new();
    private readonly DateTimePicker _dtpRetentionEnd;
    private readonly SecondaryButton _btnRetentionApply;
    private readonly Label _lblRetentionStatus = new();
    private readonly SecondaryButton _btnRetentionRetry;
    private readonly Label _lblRetentionRate = new();
    private readonly Label _lblRetentionCount = new();
    private readonly RetentionProgressBar _retentionProgressBar = new();
    private readonly Label _lblRetentionSecondary = new();
    private readonly Label _lblRetentionSource = new();
    private readonly LinkLabel _lnkRetentionHow = new();
    private readonly Panel _retentionExplainPanel = new();
    private readonly Label _lblRetentionExplain = new();

    private readonly CardPanel _trendCard;
    private readonly SalesBarChart _salesBarChart = new();

    private readonly CardPanel _primaryChartCard;
    private readonly HorizontalBarChart _primaryBarChart = new();

    private readonly CardPanel _secondaryChartCard;
    private readonly HorizontalBarChart _secondaryBarChart = new();
    private readonly DoughnutChart _secondaryDoughnutChart = new();

    private readonly CardPanel _overviewCard4;
    private readonly HorizontalBarChart _overviewBarChart4 = new();

    private readonly CardPanel _overviewCard5;
    private readonly HorizontalBarChart _overviewBarChart5 = new();

    private readonly CardPanel _overviewCard6;
    private readonly DoughnutChart _overviewDoughnutChart6 = new();

    private readonly CardPanel _tableCard;
    private readonly DataGridView _grid = new();
    private readonly Label _lblTableEmpty = new();

    private List<AgentDirectoryItemDto> _agents = [];
    private readonly HashSet<string> _discoveredPropertyTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppliedReportFilterTracker _appliedFilters = new();
    private ReportsOverviewDto? _overview;
    private PropertyInventoryReportDto? _propertiesReport;
    private LeadsCustomersReportDto? _leadsReport;
    private SalesPerformanceReportDto? _salesReport;
    private AgentPerformanceReportDto? _agentPerfReport;
    private ActivityReportDto? _activityReport;

    private ReportSection _activeSection = ReportSection.Overview;
    private ReportGraphId _trendGraphId = ReportGraphId.MonthlyWonRevenueTrend;
    private ReportGraphId _primaryGraphId = ReportGraphId.SalesPipelineByStage;
    private ReportGraphId _secondaryGraphId = ReportGraphId.PropertyInventoryByListingStatus;
    private GridColumnSpec[] _currentColumnSpecs = [];
    private bool _isLoading;
    private bool _isLoadingRetention;
    private bool _isSyncingFilters;
    private bool _isSyncingRetentionControls;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;
    private DateOnly? _appliedCustomRetentionStart;
    private DateOnly? _appliedCustomRetentionEnd;

    private bool IsAdmin => _api.Session.IsAdmin;

    public ReportsView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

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
            _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

            _canvas.Location = Point.Empty;
            _canvas.BackColor = Theme.Canvas;
            _canvas.Layout += (_, _) => LayoutCanvas();

            _pageTitle = new PageTitle { Title = "Reports & BI" };
            UpdateSubtitle();

            _btnExportCsv = new SecondaryButton { Text = "Export CSV" };
            _btnExportCsv.Click += (_, _) => ExportActiveTableCsv();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await RefreshAllAsync();

            _filterCard = new CardPanel
            {
                Title = "Report Filters & Scope",
                Subtitle = IsAdmin
                    ? "Analyze live company-wide database records across custom date ranges and agents."
                    : "Analyze live CRM performance metrics scoped to your assigned portfolio.",
                ContentInset = Theme.Metrics.CardInset,
            };

            _sectionStrip = new BufferedPanel { BackColor = Theme.White };
            AddSectionButton(ReportSection.Overview, "Overview");
            AddSectionButton(ReportSection.Properties, "Properties");
            AddSectionButton(ReportSection.LeadsCustomers, "Leads & Conversion");
            AddSectionButton(ReportSection.Sales, "Sales Performance");
            AddSectionButton(ReportSection.AgentPerformance, "Agent Performance");
            AddSectionButton(ReportSection.Activity, "Activity");

            _lblDateRange = new Label
            {
                Text = "Period:",
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
            };

            _cmbDatePreset = CreateFilterDropdown();
            _cmbDatePreset.Items.AddRange(
            [
                new DropdownOption("All Time", "all"),
                new DropdownOption("Last 30 Days", "30d"),
                new DropdownOption("Last 90 Days", "90d"),
                new DropdownOption("Year to Date", "ytd"),
                new DropdownOption("Custom Range", "custom"),
            ]);
            _cmbDatePreset.SelectedIndex = 0;
            _cmbDatePreset.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingFilters) return;
                ApplyDatePresetSelection();
                await LoadReportsAsync();
            };

            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = utcToday.AddDays(-30),
                Enabled = false,
            };
            _dtpFrom.ValueChanged += (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    SelectCustomPresetWithoutReload();
                }
            };

            _dtpTo = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = utcToday,
                Enabled = false,
            };
            _dtpTo.ValueChanged += (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    SelectCustomPresetWithoutReload();
                }
            };

            if (IsAdmin)
            {
                _cmbAgentFilter = CreateFilterDropdown();
                PopulateAgentFilterOptions();
                _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
                {
                    if (!_isSyncingFilters) await LoadReportsAsync();
                };
            }

            _cmbDetailFilter1 = CreateFilterDropdown();
            _cmbDetailFilter1.Visible = false;
            _cmbDetailFilter1.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await LoadReportsAsync();
            };

            _cmbDetailFilter2 = CreateFilterDropdown();
            _cmbDetailFilter2.Visible = false;
            _cmbDetailFilter2.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await LoadReportsAsync();
            };

            _btnApply = new SecondaryButton { Text = "Apply Filters" };
            _btnApply.Click += async (_, _) => await LoadReportsAsync();

            _btnReset = new SecondaryButton { Text = "Reset" };
            _btnReset.Click += async (_, _) => await ResetAllFiltersAsync();

            _lblGeneratedAt = new Label
            {
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Ready.",
            };

            _filterCard.Controls.AddRange(
            [
                _sectionStrip,
                _lblDateRange,
                _cmbDatePreset,
                _dtpFrom,
                _dtpTo,
                _cmbDetailFilter1,
                _cmbDetailFilter2,
                _btnApply,
                _btnReset,
                _lblGeneratedAt,
            ]);
            if (_cmbAgentFilter is not null)
            {
                _filterCard.Controls.Add(_cmbAgentFilter);
            }

            _banner = new Panel
            {
                Visible = false,
                Padding = new Padding(12, 8, 12, 8),
                BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            };
            _lblBanner = new Label
            {
                AutoSize = false,
                ForeColor = Theme.NegativeDelta,
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
            _btnRetry.Click += async (_, _) => await LoadReportsAsync();
            _banner.Controls.Add(_lblBanner);
            _banner.Controls.Add(_btnRetry);

            _kpiTable.ColumnCount = 4;
            _kpiTable.RowCount = 1;
            _kpiTable.BackColor = Theme.Canvas;
            for (int i = 0; i < 4; i++)
            {
                _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
                var card = new KpiCard { Dock = DockStyle.Fill, Margin = new Padding(i == 0 ? 0 : 6, 0, i == 3 ? 0 : 6, 0) };
                _kpiCards.Add(card);
                _kpiTable.Controls.Add(card, i, 0);
            }
            _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _retentionCard = new CardPanel
            {
                Title = "Customer Retention Rate",
                Subtitle = "Reporting Period: Last 90 Days",
                ContentInset = Theme.Metrics.CardInset,
                Visible = true,
            };

            _lblRetentionPeriodCaption.Text = "Reporting Period:";
            _lblRetentionPeriodCaption.AutoSize = false;
            _lblRetentionPeriodCaption.BackColor = Theme.White;
            _lblRetentionPeriodCaption.ForeColor = Theme.TextSecondary;
            _lblRetentionPeriodCaption.TextAlign = ContentAlignment.MiddleLeft;

            _cmbRetentionPeriod = CreateFilterDropdown();
            _cmbRetentionPeriod.Items.AddRange(
            [
                new DropdownOption("Last 30 Days", "30d"),
                new DropdownOption("Last 90 Days", "90d"),
                new DropdownOption("Last 6 Months", "6m"),
                new DropdownOption("Last 1 Year", "1y"),
                new DropdownOption("Custom Date Range", "custom"),
            ]);
            _cmbRetentionPeriod.SelectedIndex = 1; // Default: Last 90 Days
            _cmbRetentionPeriod.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingRetentionControls) return;
                await HandleRetentionPresetChangedAsync();
            };

            _lblRetentionStart.Text = "Start:";
            _lblRetentionStart.AutoSize = false;
            _lblRetentionStart.BackColor = Theme.White;
            _lblRetentionStart.ForeColor = Theme.TextSecondary;
            _lblRetentionStart.TextAlign = ContentAlignment.MiddleLeft;
            _lblRetentionStart.Visible = false;

            DateTime reportingTodayDate = RetentionPeriodHelper.GetReportingToday().ToDateTime(TimeOnly.MinValue);
            _dtpRetentionStart = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = reportingTodayDate.AddDays(-89),
                Visible = false,
            };

            _lblRetentionEnd.Text = "End:";
            _lblRetentionEnd.AutoSize = false;
            _lblRetentionEnd.BackColor = Theme.White;
            _lblRetentionEnd.ForeColor = Theme.TextSecondary;
            _lblRetentionEnd.TextAlign = ContentAlignment.MiddleLeft;
            _lblRetentionEnd.Visible = false;

            _dtpRetentionEnd = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = reportingTodayDate,
                Visible = false,
            };

            _btnRetentionApply = new SecondaryButton
            {
                Text = "Apply",
                Visible = false,
            };
            _btnRetentionApply.Click += async (_, _) => await ApplyCustomRetentionRangeAsync();

            _lblRetentionStatus.AutoSize = false;
            _lblRetentionStatus.BackColor = Theme.White;
            _lblRetentionStatus.ForeColor = Theme.TextSecondary;
            _lblRetentionStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblRetentionStatus.Visible = false;

            _btnRetentionRetry = new SecondaryButton
            {
                Text = "Retry",
                Visible = false,
            };
            _btnRetentionRetry.Click += async (_, _) => await RefreshRetentionAsync();

            _lblRetentionRate.AutoSize = false;
            _lblRetentionRate.BackColor = Theme.White;
            _lblRetentionRate.ForeColor = Theme.TextPrimary;
            _lblRetentionRate.TextAlign = ContentAlignment.MiddleLeft;
            _lblRetentionRate.Text = "—";

            _lblRetentionCount.AutoSize = false;
            _lblRetentionCount.BackColor = Theme.White;
            _lblRetentionCount.ForeColor = Theme.TextSecondary;
            _lblRetentionCount.TextAlign = ContentAlignment.MiddleLeft;

            _lblRetentionSecondary.AutoSize = false;
            _lblRetentionSecondary.BackColor = Theme.White;
            _lblRetentionSecondary.ForeColor = Theme.TextSecondary;
            _lblRetentionSecondary.TextAlign = ContentAlignment.MiddleLeft;

            _lblRetentionSource.AutoSize = false;
            _lblRetentionSource.BackColor = Theme.White;
            _lblRetentionSource.ForeColor = Theme.TextMuted;
            _lblRetentionSource.TextAlign = ContentAlignment.MiddleLeft;
            _lblRetentionSource.Text = RetentionPeriodHelper.SourceCaption;

            _lnkRetentionHow.AutoSize = false;
            _lnkRetentionHow.BackColor = Theme.White;
            _lnkRetentionHow.LinkColor = Theme.BrandBlue;
            _lnkRetentionHow.ActiveLinkColor = Theme.BrandNavy;
            _lnkRetentionHow.VisitedLinkColor = Theme.BrandBlue;
            _lnkRetentionHow.LinkBehavior = LinkBehavior.HoverUnderline;
            _lnkRetentionHow.Text = "How is this calculated?";
            _lnkRetentionHow.TextAlign = ContentAlignment.MiddleRight;
            _lnkRetentionHow.LinkClicked += (_, _) =>
            {
                _retentionExplainPanel.Visible = !_retentionExplainPanel.Visible;
                _lnkRetentionHow.Text = _retentionExplainPanel.Visible
                    ? "Hide calculation details"
                    : "How is this calculated?";
                LayoutCanvas();
            };

            _retentionExplainPanel.BackColor = Theme.SurfaceSubtle;
            _retentionExplainPanel.Visible = false;
            _retentionExplainPanel.Paint += (_, e) =>
            {
                if (_retentionExplainPanel.Width <= 2 || _retentionExplainPanel.Height <= 2)
                {
                    return;
                }

                using var borderPen = new Pen(Theme.Divider);
                e.Graphics.DrawRectangle(borderPen, 0, 0, _retentionExplainPanel.Width - 1, _retentionExplainPanel.Height - 1);
                using var accentBrush = new SolidBrush(Theme.PositiveDelta);
                e.Graphics.FillRectangle(accentBrush, 0, 0, this.Px(3), _retentionExplainPanel.Height);
            };

            _lblRetentionExplain.AutoSize = false;
            _lblRetentionExplain.BackColor = Theme.SurfaceSubtle;
            _lblRetentionExplain.ForeColor = Theme.TextSecondary;
            _lblRetentionExplain.Text = string.Join(
                Environment.NewLine,
                RetentionPeriodHelper.GetCalculationExplanationPoints().Select(p => $"\u2022  {p}"));
            _retentionExplainPanel.Controls.Add(_lblRetentionExplain);

            _retentionCard.Controls.AddRange(
            [
                _lblRetentionPeriodCaption,
                _cmbRetentionPeriod,
                _lblRetentionStart,
                _dtpRetentionStart,
                _lblRetentionEnd,
                _dtpRetentionEnd,
                _btnRetentionApply,
                _lblRetentionStatus,
                _btnRetentionRetry,
                _lblRetentionRate,
                _lblRetentionCount,
                _retentionProgressBar,
                _lblRetentionSecondary,
                _lblRetentionSource,
                _lnkRetentionHow,
                _retentionExplainPanel,
            ]);

            _trendCard = new CardPanel
            {
                Title = "Monthly Won Revenue",
                Subtitle = "Closed Won sales value over active trend window.",
                ActionText = "View Details",
                ContentInset = Theme.Metrics.CardInset,
            };
            _salesBarChart.Interactive = true;
            _salesBarChart.ChartClicked += (_, idx) => OpenGraphDetailDialog(_trendGraphId, idx);
            _trendCard.ActionClicked += (_, _) => OpenGraphDetailDialog(_trendGraphId, null);
            _trendCard.Controls.Add(_salesBarChart);

            _primaryChartCard = new CardPanel
            {
                Title = "Pipeline & Status Distribution",
                Subtitle = "Counts across current stage or status.",
                ActionText = "View Details",
                ContentInset = Theme.Metrics.CardInset,
            };
            _primaryBarChart.Interactive = true;
            _primaryBarChart.ChartClicked += (_, idx) => OpenGraphDetailDialog(_primaryGraphId, idx);
            _primaryChartCard.ActionClicked += (_, _) => OpenGraphDetailDialog(_primaryGraphId, null);
            _primaryChartCard.Controls.Add(_primaryBarChart);

            _secondaryChartCard = new CardPanel
            {
                Title = "Secondary Breakdown",
                Subtitle = "Supporting distribution derived from filtered database records.",
                ActionText = "View Details",
                ContentInset = Theme.Metrics.CardInset,
            };
            _secondaryBarChart.Interactive = true;
            _secondaryBarChart.ChartClicked += (_, idx) => OpenGraphDetailDialog(_secondaryGraphId, idx);
            _secondaryDoughnutChart.Interactive = true;
            _secondaryDoughnutChart.Visible = false;
            _secondaryDoughnutChart.ChartClicked += (_, idx) => OpenGraphDetailDialog(_secondaryGraphId, idx);
            _secondaryChartCard.ActionClicked += (_, _) => OpenGraphDetailDialog(_secondaryGraphId, null);
            _secondaryChartCard.Controls.Add(_secondaryBarChart);
            _secondaryChartCard.Controls.Add(_secondaryDoughnutChart);

            _overviewCard4 = CreateInteractiveOverviewCard(
                "Leads by Funnel Status",
                "Active lead pipeline stages and separate final outcomes.",
                _overviewBarChart4,
                ReportGraphId.LeadsByFunnelStatus);

            _overviewCard5 = CreateInteractiveOverviewCard(
                "Won Revenue by Agent",
                IsAdmin
                    ? "Ranked Closed Won revenue and won deals across active agents."
                    : "Your Closed Won revenue and won deals for the active period.",
                _overviewBarChart5,
                ReportGraphId.WonRevenueByAgent);

            _overviewCard6 = CreateInteractiveOverviewChartCard(
                "Viewing Appointments by Status",
                "Total viewing volume and status share breakdown.",
                _overviewDoughnutChart6,
                () =>
                {
                    _overviewDoughnutChart6.Interactive = true;
                    _overviewDoughnutChart6.ChartClicked += (_, idx) => OpenGraphDetailDialog(ReportGraphId.ViewingAppointmentsByStatus, idx);
                },
                ReportGraphId.ViewingAppointmentsByStatus);

            _tableCard = new CardPanel
            {
                Title = "Detailed Breakdown",
                Subtitle = "Exact figures calculated from live database queries.",
                ContentInset = Theme.Metrics.CardInset,
            };

            GridStyler.Apply(_grid, this);
            GridStyler.EnableScrollForwarding(_grid);
            _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;

            _lblTableEmpty.Visible = false;
            _lblTableEmpty.AutoSize = false;
            _lblTableEmpty.BackColor = Theme.White;
            _lblTableEmpty.ForeColor = Theme.TextSecondary;
            _lblTableEmpty.TextAlign = ContentAlignment.MiddleCenter;

            _tableCard.Controls.Add(_grid);
            _tableCard.Controls.Add(_lblTableEmpty);

            _canvas.Controls.AddRange(
            [
                _pageTitle,
                _btnExportCsv,
                _btnRefresh,
                _filterCard,
                _banner,
                _kpiTable,
                _retentionCard,
                _trendCard,
                _primaryChartCard,
                _secondaryChartCard,
                _overviewCard4,
                _overviewCard5,
                _overviewCard6,
                _tableCard,
            ]);

            _viewport.Controls.Add(_canvas);
            Controls.Add(_viewport);
            Controls.Add(_scrollBar);

            _isInitialized = true;
            ConfigureSectionFilters();
            UpdateSectionButtonStyles();
            ApplyPlaceholderView();
            SyncCanvasToViewport();
            LayoutCanvas();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void AddSectionButton(ReportSection section, string text)
    {
        var btn = new SecondaryButton { Text = text, SolidSelected = true };
        btn.Click += async (_, _) =>
        {
            if (_activeSection == section || _isLoading)
            {
                return;
            }

            _activeSection = section;
            ConfigureSectionFilters();
            UpdateSectionButtonStyles();
            LayoutCanvas();
            await LoadReportsAsync();
        };
        _sectionButtons[section] = btn;
        _sectionStrip.Controls.Add(btn);
    }

    private static ComboBox CreateFilterDropdown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private void UpdateSectionButtonStyles()
    {
        foreach (var (section, btn) in _sectionButtons)
        {
            bool active = section == _activeSection;
            btn.Selected = active;
            btn.AccessibleDescription = active ? "Selected section" : string.Empty;
            btn.Font = Theme.GetFont(active ? ThemeFont.SmallSemibold : ThemeFont.Small, this);
        }
    }

    private void ConfigureSectionFilters()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbDetailFilter1.Items.Clear();
            _cmbDetailFilter2.Items.Clear();

            switch (_activeSection)
            {
                case ReportSection.Properties:
                    _cmbDetailFilter1.Items.Add(new DropdownOption("All Listing Statuses", null));
                    string[] listingStatuses = IsAdmin
                        ?
                        [
                            PropertyListingStatuses.Draft,
                            PropertyListingStatuses.PendingReview,
                            PropertyListingStatuses.Approved,
                            PropertyListingStatuses.Rejected,
                            PropertyListingStatuses.Published,
                            PropertyListingStatuses.Unpublished,
                        ]
                        :
                        [
                            PropertyListingStatuses.Approved,
                            PropertyListingStatuses.Published,
                        ];

                    foreach (var s in listingStatuses)
                    {
                        _cmbDetailFilter1.Items.Add(new DropdownOption(FormatEnumLabel(s), s));
                    }
                    _cmbDetailFilter1.SelectedIndex = 0;
                    _cmbDetailFilter1.Visible = true;

                    PopulatePropertyTypeFilterOptions(preserveSelection: false);
                    _cmbDetailFilter2.Visible = true;
                    break;

                case ReportSection.LeadsCustomers:
                    _cmbDetailFilter1.Items.Add(new DropdownOption("All Lead Types", null));
                    foreach (var t in LeadTypes.All)
                    {
                        _cmbDetailFilter1.Items.Add(new DropdownOption(t, t));
                    }
                    _cmbDetailFilter1.SelectedIndex = 0;
                    _cmbDetailFilter1.Visible = true;

                    _cmbDetailFilter2.Items.Add(new DropdownOption("All Lead Statuses", null));
                    foreach (var st in LeadStatuses.All)
                    {
                        _cmbDetailFilter2.Items.Add(new DropdownOption(st, st));
                    }
                    _cmbDetailFilter2.SelectedIndex = 0;
                    _cmbDetailFilter2.Visible = true;
                    break;

                case ReportSection.Sales:
                    _cmbDetailFilter1.Items.Add(new DropdownOption("All Pipeline Stages", null));
                    foreach (var st in SalesOpportunityStages.All)
                    {
                        _cmbDetailFilter1.Items.Add(new DropdownOption(FormatEnumLabel(st), st));
                    }
                    _cmbDetailFilter1.SelectedIndex = 0;
                    _cmbDetailFilter1.Visible = true;
                    _cmbDetailFilter2.Visible = false;
                    break;

                case ReportSection.Activity:
                    _cmbDetailFilter1.Items.Add(new DropdownOption("All Follow-Up Statuses", null));
                    foreach (var st in FollowUpStatuses.All)
                    {
                        _cmbDetailFilter1.Items.Add(new DropdownOption(st, st));
                    }
                    _cmbDetailFilter1.SelectedIndex = 0;
                    _cmbDetailFilter1.Visible = true;

                    _cmbDetailFilter2.Items.Add(new DropdownOption("All Viewing Statuses", null));
                    foreach (var st in ViewingAppointmentStatuses.All)
                    {
                        _cmbDetailFilter2.Items.Add(new DropdownOption(FormatEnumLabel(st), st));
                    }
                    _cmbDetailFilter2.SelectedIndex = 0;
                    _cmbDetailFilter2.Visible = true;
                    break;

                default:
                    _cmbDetailFilter1.Visible = false;
                    _cmbDetailFilter2.Visible = false;
                    break;
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void ApplyDatePresetSelection()
    {
        var preset = (_cmbDatePreset.SelectedItem as DropdownOption)?.Value ?? "all";
        var utcToday = DateTime.UtcNow.Date;
        _isSyncingFilters = true;
        try
        {
            switch (preset)
            {
                case "30d":
                    _dtpFrom.Value = utcToday.AddDays(-29);
                    _dtpTo.Value = utcToday;
                    _dtpFrom.Enabled = false;
                    _dtpTo.Enabled = false;
                    break;
                case "90d":
                    _dtpFrom.Value = utcToday.AddDays(-89);
                    _dtpTo.Value = utcToday;
                    _dtpFrom.Enabled = false;
                    _dtpTo.Enabled = false;
                    break;
                case "ytd":
                    _dtpFrom.Value = new DateTime(utcToday.Year, 1, 1);
                    _dtpTo.Value = utcToday;
                    _dtpFrom.Enabled = false;
                    _dtpTo.Enabled = false;
                    break;
                case "custom":
                    _dtpFrom.Enabled = !_isLoading;
                    _dtpTo.Enabled = !_isLoading;
                    break;
                default:
                    _dtpFrom.Enabled = false;
                    _dtpTo.Enabled = false;
                    break;
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void SelectCustomPresetWithoutReload()
    {
        _isSyncingFilters = true;
        try
        {
            for (int i = 0; i < _cmbDatePreset.Items.Count; i++)
            {
                if (_cmbDatePreset.Items[i] is DropdownOption opt && opt.Value == "custom")
                {
                    _cmbDatePreset.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private (DateOnly? DateFrom, DateOnly? DateTo) GetEffectiveDateRange()
    {
        var preset = (_cmbDatePreset.SelectedItem as DropdownOption)?.Value ?? "all";
        if (preset == "all")
        {
            return (null, null);
        }

        return (DateOnly.FromDateTime(_dtpFrom.Value.Date), DateOnly.FromDateTime(_dtpTo.Value.Date));
    }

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
        var reportsTask = LoadReportsAsync();
        await Task.WhenAll(agentsTask, reportsTask);
    }

    private async Task LoadAgentDirectorySafeAsync()
    {
        if (!IsAdmin)
        {
            return;
        }

        try
        {
            var agents = await _api.GetAgentsAsync(includeInactive: true, search: null, _viewCts.Token);
            if (IsDisposed) return;

            _agents = agents;
            PopulateAgentFilterOptions();
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // Disposed.
        }
        catch
        {
            // Agent dropdown stays with All Agents if directory fails.
        }
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null) return;

        var prev = _cmbAgentFilter.SelectedItem as DropdownOption;
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            _cmbAgentFilter.Items.Add(new DropdownOption("All Company Agents", null));
            foreach (var agent in _agents)
            {
                string label = LeadDialogHelper.FormatAgentNameAndEmail(agent);
                if (!agent.IsActive) label = $"{label} (Inactive)";
                _cmbAgentFilter.Items.Add(new DropdownOption(label, agent.Id));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.Value))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is DropdownOption opt &&
                        string.Equals(opt.Value, prev.Value, StringComparison.Ordinal))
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

    private void MergeDiscoveredPropertyTypes(IEnumerable<ReportCategoryMetricDto>? items)
    {
        if (items is null) return;

        bool added = false;
        foreach (var item in items)
        {
            string? key = item.Key?.Trim();
            if (string.IsNullOrWhiteSpace(key) ||
                string.Equals(key, "Unspecified", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_discoveredPropertyTypes.Add(key))
            {
                added = true;
            }
        }

        if (added && _activeSection == ReportSection.Properties)
        {
            PopulatePropertyTypeFilterOptions(preserveSelection: true);
        }
    }

    private void PopulatePropertyTypeFilterOptions(bool preserveSelection)
    {
        var prev = preserveSelection ? _cmbDetailFilter2.SelectedItem as DropdownOption : null;
        bool wasSyncing = _isSyncingFilters;
        _isSyncingFilters = true;
        try
        {
            _cmbDetailFilter2.Items.Clear();
            _cmbDetailFilter2.Items.Add(new DropdownOption("All Property Types", null));

            var propertyTypes = PropertyEditorDialog.PropertyTypeSuggestions
                .Concat(_discoveredPropertyTypes)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);

            foreach (var propertyType in propertyTypes)
            {
                _cmbDetailFilter2.Items.Add(new DropdownOption(propertyType, propertyType));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.Value))
            {
                for (int i = 0; i < _cmbDetailFilter2.Items.Count; i++)
                {
                    if (_cmbDetailFilter2.Items[i] is DropdownOption opt &&
                        string.Equals(opt.Value, prev.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbDetailFilter2.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = wasSyncing;
        }
    }

    public async Task LoadReportsAsync()
    {
        if (IsDisposed || !_api.Session.IsAuthenticated)
        {
            return;
        }

        if (!_api.Session.ActiveCompanyDatabaseId.HasValue)
        {
            ClearActiveSectionCache();
            ApplyUnavailableView();
            UpdateToolbarState();
            ShowBanner("No active company database is selected for this session.", BannerKind.Error, showRetry: true);
            return;
        }

        var (dateFrom, dateTo) = GetEffectiveDateRange();
        if (dateFrom.HasValue && dateTo.HasValue && dateFrom.Value > dateTo.Value)
        {
            ShowBanner("The 'From' date cannot be after the 'To' date.", BannerKind.Error, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _retentionCts?.Cancel();
        _retentionCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        UpdateToolbarState();
        ApplyPlaceholderView();
        ShowBanner("Generating live business intelligence report...", BannerKind.Info, showRetry: false);

        ReportSection targetSection = _activeSection;
        string sectionKey = targetSection.ToString();
        AppliedReportFilterSnapshot pendingSnapshot = CaptureCurrentFilterSnapshot(targetSection);
        long loadRequestId = _appliedFilters.BeginLoad(sectionKey);

        try
        {
            UpdateSubtitle();
            var (retentionDateFrom, retentionDateTo) = GetEffectiveRetentionDateRange(dateFrom, dateTo);
            var query = new ReportQuery
            {
                DateFrom = dateFrom,
                DateTo = dateTo,
                RetentionDateFrom = retentionDateFrom,
                RetentionDateTo = retentionDateTo,
                AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as DropdownOption)?.Value : null,
            };

            PropertyInventoryReportDto? loadedProperties = null;
            LeadsCustomersReportDto? loadedLeads = null;
            SalesPerformanceReportDto? loadedSales = null;
            AgentPerformanceReportDto? loadedAgents = null;
            ActivityReportDto? loadedActivity = null;
            ReportsOverviewDto? loadedOverview = null;

            switch (targetSection)
            {
                case ReportSection.Properties:
                    query.ListingStatus = (_cmbDetailFilter1.SelectedItem as DropdownOption)?.Value;
                    query.PropertyType = (_cmbDetailFilter2.SelectedItem as DropdownOption)?.Value;
                    loadedProperties = await _api.GetPropertyInventoryReportAsync(query, cts.Token);
                    break;

                case ReportSection.LeadsCustomers:
                    query.LeadType = (_cmbDetailFilter1.SelectedItem as DropdownOption)?.Value;
                    query.LeadStatus = (_cmbDetailFilter2.SelectedItem as DropdownOption)?.Value;
                    loadedLeads = await _api.GetLeadsCustomersReportAsync(query, cts.Token);
                    break;

                case ReportSection.Sales:
                    query.Stage = (_cmbDetailFilter1.SelectedItem as DropdownOption)?.Value;
                    loadedSales = await _api.GetSalesPerformanceReportAsync(query, cts.Token);
                    break;

                case ReportSection.AgentPerformance:
                    loadedAgents = await _api.GetAgentPerformanceReportAsync(query, cts.Token);
                    break;

                case ReportSection.Activity:
                    query.FollowUpStatus = (_cmbDetailFilter1.SelectedItem as DropdownOption)?.Value;
                    query.AppointmentStatus = (_cmbDetailFilter2.SelectedItem as DropdownOption)?.Value;
                    loadedActivity = await _api.GetActivityReportAsync(query, cts.Token);
                    break;

                default:
                    loadedOverview = await _api.GetReportsOverviewAsync(query, cts.Token);
                    break;
            }

            if (IsDisposed || cts.IsCancellationRequested)
            {
                _appliedFilters.CancelLoad(sectionKey, loadRequestId);
                return;
            }

            if (!_appliedFilters.CommitLoad(sectionKey, loadRequestId, pendingSnapshot))
            {
                return;
            }

            switch (targetSection)
            {
                case ReportSection.Properties:
                    _propertiesReport = loadedProperties;
                    if (loadedProperties is not null) MergeDiscoveredPropertyTypes(loadedProperties.ByPropertyType);
                    break;
                case ReportSection.LeadsCustomers:
                    _leadsReport = loadedLeads;
                    break;
                case ReportSection.Sales:
                    _salesReport = loadedSales;
                    break;
                case ReportSection.AgentPerformance:
                    _agentPerfReport = loadedAgents;
                    break;
                case ReportSection.Activity:
                    _activityReport = loadedActivity;
                    break;
                default:
                    _overview = loadedOverview;
                    if (loadedOverview is not null) MergeDiscoveredPropertyTypes(loadedOverview.PropertyInventory.ByPropertyType);
                    break;
            }

            HideBanner();
            RenderActiveSection();
            LayoutCanvas();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            _appliedFilters.CancelLoad(sectionKey, loadRequestId);
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _appliedFilters.FailLoad(sectionKey, loadRequestId);
                ClearActiveSectionCache();
                ApplyUnavailableView();
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _appliedFilters.FailLoad(sectionKey, loadRequestId);
                ClearActiveSectionCache();
                ApplyUnavailableView();
                ShowBanner("Unable to load the report right now. Please try again.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoading = false;
                if (!IsDisposed)
                {
                    UpdateToolbarState();
                }
            }
        }
    }

    private void ClearActiveSectionCache()
    {
        _appliedFilters.ClearSection(_activeSection.ToString());
        switch (_activeSection)
        {
            case ReportSection.Properties:
                _propertiesReport = null;
                break;
            case ReportSection.LeadsCustomers:
                _leadsReport = null;
                break;
            case ReportSection.Sales:
                _salesReport = null;
                break;
            case ReportSection.AgentPerformance:
                _agentPerfReport = null;
                break;
            case ReportSection.Activity:
                _activityReport = null;
                break;
            default:
                _overview = null;
                break;
        }
    }

    private void ApplyPlaceholderView() => ApplyStatusView(
        deltaPeriod: "Loading...",
        chartEmptyText: "Loading chart...",
        tableEmptyText: "Loading report data...",
        generatedAtText: "Loading report...");

    private void ApplyUnavailableView()
    {
        ApplyStatusView(
            deltaPeriod: "Unavailable",
            chartEmptyText: "Report data unavailable.",
            tableEmptyText: "Unable to load report data. Use Retry to try again.",
            generatedAtText: "Report unavailable.");
        LayoutCanvas();
    }

    private void ApplyStatusView(
        string deltaPeriod,
        string chartEmptyText,
        string tableEmptyText,
        string generatedAtText)
    {
        for (int i = 0; i < _kpiCards.Count; i++)
        {
            _kpiCards[i].Title = "Report Metric";
            _kpiCards[i].Value = "—";
            _kpiCards[i].DeltaText = string.Empty;
            _kpiCards[i].DeltaPeriod = deltaPeriod;
            _kpiCards[i].DeltaDirection = DeltaDirection.Neutral;
            _kpiCards[i].Glyph = Glyphs.Reports;
            _toolTip.SetToolTip(_kpiCards[i], string.Empty);
        }

        bool showsRetention = _activeSection is ReportSection.Overview or ReportSection.LeadsCustomers;
        _retentionCard.Visible = showsRetention;
        if (showsRetention)
        {
            var preset = GetSelectedRetentionPreset();
            string pendingPeriod = preset == RetentionPeriodPreset.Custom &&
                                   _appliedCustomRetentionStart.HasValue &&
                                   _appliedCustomRetentionEnd.HasValue
                ? $"{_appliedCustomRetentionStart.Value:MMM d, yyyy} \u2013 {_appliedCustomRetentionEnd.Value:MMM d, yyyy}"
                : preset switch
                {
                    RetentionPeriodPreset.Last30Days => "Last 30 Days",
                    RetentionPeriodPreset.Last6Months => "Last 6 Months",
                    RetentionPeriodPreset.Last1Year => "Last 1 Year",
                    _ => "Last 90 Days",
                };

            _retentionCard.Title = "Customer Retention Rate";
            _retentionCard.Subtitle = $"Reporting Period: {pendingPeriod}";
            _lblRetentionRate.Text = "—";
            _lblRetentionRate.ForeColor = Theme.TextSecondary;
            _lblRetentionCount.Text = chartEmptyText;
            _retentionProgressBar.SetValue(0m, hasBaseline: false);
            _lblRetentionSecondary.Text = string.Empty;
            _lblRetentionStatus.Visible = false;
            _btnRetentionRetry.Visible = false;
            _toolTip.SetToolTip(_retentionCard, string.Empty);
        }

        _salesBarChart.SetData(null, null);
        _primaryBarChart.SetData(null, chartEmptyText);
        _secondaryBarChart.Visible = true;
        _secondaryBarChart.SetData(null, chartEmptyText);
        _secondaryDoughnutChart.Visible = false;
        _secondaryDoughnutChart.SetData(null, chartEmptyText, "Appointments");
        _overviewBarChart4.SetData(null, chartEmptyText);
        _overviewBarChart5.SetData(null, chartEmptyText);
        _overviewDoughnutChart6.SetData(null, chartEmptyText, "Appointments");

        bool isOverview = _activeSection == ReportSection.Overview;
        _overviewCard4.Visible = isOverview;
        _overviewCard5.Visible = isOverview;
        _overviewCard6.Visible = isOverview;

        _grid.SuspendLayout();
        try
        {
            _grid.Rows.Clear();
            _grid.Columns.Clear();
            _currentColumnSpecs = [];
        }
        finally
        {
            _grid.ResumeLayout(false);
        }

        _lblTableEmpty.Text = tableEmptyText;
        _lblTableEmpty.Visible = true;
        _lblTableEmpty.BringToFront();
        _lblGeneratedAt.Text = generatedAtText;
    }

    private void RenderActiveSection()
    {
        _retentionCard.Visible = _activeSection is ReportSection.Overview or ReportSection.LeadsCustomers;

        switch (_activeSection)
        {
            case ReportSection.Properties when _propertiesReport is not null:
                RenderPropertiesSection(_propertiesReport);
                break;

            case ReportSection.LeadsCustomers when _leadsReport is not null:
                RenderLeadsSection(_leadsReport);
                break;

            case ReportSection.Sales when _salesReport is not null:
                RenderSalesSection(_salesReport);
                break;

            case ReportSection.AgentPerformance when _agentPerfReport is not null:
                RenderAgentPerformanceSection(_agentPerfReport);
                break;

            case ReportSection.Activity when _activityReport is not null:
                RenderActivitySection(_activityReport);
                break;

            case ReportSection.Overview when _overview is not null:
                RenderOverviewSection(_overview);
                break;
        }
    }

    private void RenderOverviewSection(ReportsOverviewDto overview)
    {
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(overview.GeneratedAtUtc)}  •  Scope: {overview.Scope}";

        SetKpi(0, "Active Inventory", overview.PropertyInventory.TotalActiveProperties.ToString("N0", Formatters.Culture),
            Formatters.CompactCurrency(overview.PropertyInventory.TotalInventoryValue),
            $"{overview.PropertyInventory.PublishedCount} published", DeltaDirection.Neutral, Glyphs.Properties);

        SetKpi(1, "Lead Conversion", $"{overview.LeadsAndCustomers.ConversionRatePercent:0.##}%",
            $"{overview.LeadsAndCustomers.ConvertedLeadsCount}/{overview.LeadsAndCustomers.TotalActiveLeads}",
            $"Avg {overview.LeadsAndCustomers.AverageDaysToConvert:0.#} days",
            overview.LeadsAndCustomers.ConversionRatePercent > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Leads);

        SetKpi(2, "Won Sales Revenue", Formatters.CompactCurrency(overview.SalesPerformance.TotalWonValue),
            $"{overview.SalesPerformance.WinRatePercent:0.##}% win",
            $"Collected: {Formatters.CompactCurrency(overview.SalesPerformance.TotalCompletedPaymentsCollected)}",
            overview.SalesPerformance.TotalWonValue > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Sales);

        SetKpi(3, "Activity Completion", $"{overview.ActivitySummary.FollowUpCompletionRatePercent:0.##}%",
            $"{overview.ActivitySummary.CompletedViewingsCount} viewings",
            $"{overview.ActivitySummary.OverdueFollowUpsCount} overdue follow-ups",
            overview.ActivitySummary.OverdueFollowUpsCount > 0 ? DeltaDirection.Down : DeltaDirection.Up, Glyphs.Appointments);

        RenderRetentionSummaryCard(overview.LeadsAndCustomers.CustomerRetention);

        _trendCard.Visible = true;
        _trendGraphId = ReportGraphId.MonthlyWonRevenueTrend;
        _trendCard.Title = "Monthly Won Revenue Trend";
        _trendCard.Subtitle = "Closed Won sales value by month from live SalesOpportunities records.";
        BindMonthlySalesChart(overview.SalesPerformance.MonthlyWonSales);

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.SalesPipelineByStage;
        _primaryChartCard.Title = "Sales Pipeline by Stage";
        _primaryChartCard.Subtitle = "Opportunity counts and valuation ordered across pipeline stages.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.SalesPipelineByStage, null)!);

        _secondaryChartCard.Visible = true;
        _secondaryGraphId = ReportGraphId.PropertyInventoryByListingStatus;
        _secondaryChartCard.Title = "Property Inventory by Listing Status";
        _secondaryChartCard.Subtitle = IsAdmin
            ? "Active company properties grouped across workflow listing statuses."
            : "Approved and Published listings visible to your role.";
        SetSecondaryChartMode(isDoughnut: false);
        BindHorizontalChartFromAnalysis(
            _secondaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.PropertyInventoryByListingStatus, null)!);

        _overviewCard4.Visible = true;
        _overviewCard4.Title = "Leads by Funnel Status";
        _overviewCard4.Subtitle = "Active funnel progression separated from Closed and Lost outcomes.";
        BindHorizontalChartFromAnalysis(
            _overviewBarChart4,
            BuildAnalysisForGraph(ReportGraphId.LeadsByFunnelStatus, null)!);

        _overviewCard5.Visible = true;
        _overviewCard5.Title = "Won Revenue by Agent";
        _overviewCard5.Subtitle = IsAdmin
            ? "Ranked Closed Won revenue and won deals across active agents."
            : "Your Closed Won revenue and won deals for the active period.";
        BindHorizontalChartFromAnalysis(
            _overviewBarChart5,
            BuildAnalysisForGraph(ReportGraphId.WonRevenueByAgent, null)!);

        _overviewCard6.Visible = true;
        _overviewCard6.Title = "Viewing Appointments by Status";
        _overviewCard6.Subtitle = "Total viewing volume and status share breakdown.";
        BindDoughnutChartFromAnalysis(
            _overviewDoughnutChart6,
            BuildAnalysisForGraph(ReportGraphId.ViewingAppointmentsByStatus, null)!);

        _tableCard.Title = IsAdmin ? "Top Performing Agents & Summary Leaderboard" : "Your Performance Summary";
        _tableCard.Subtitle = "Calculated from live Leads, Customers, Sales Opportunities, Payments, Follow-Ups, and Viewings.";
        BindAgentPerformanceTable(overview.AgentPerformance.Agents);
    }

    private void RenderPropertiesSection(PropertyInventoryReportDto r)
    {
        _overviewCard4.Visible = false;
        _overviewCard5.Visible = false;
        _overviewCard6.Visible = false;
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(r.GeneratedAtUtc)}  •  Scope: {r.Scope}";

        SetKpi(0, "Active Properties", r.TotalActiveProperties.ToString("N0", Formatters.Culture),
            $"{r.PublishedCount} published",
            r.ArchivedPropertiesCount.HasValue ? $"{r.ArchivedPropertiesCount.Value} archived" : "Active portfolio",
            DeltaDirection.Neutral, Glyphs.Properties);

        SetKpi(1, "Total Portfolio Value", Formatters.CompactCurrency(r.TotalInventoryValue),
            $"Avg {Formatters.CompactCurrency(r.AveragePropertyPrice)}",
            "Across filtered inventory", DeltaDirection.Neutral, Glyphs.Sales);

        SetKpi(2, "Published Value", Formatters.CompactCurrency(r.PublishedInventoryValue),
            $"{r.PublishedCount} listings",
            "Active market listings", r.PublishedCount > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Listing);

        SetKpi(3, r.PendingReviewCount.HasValue ? "Pending Approval" : "Visible Inventory",
            r.PendingReviewCount.HasValue
                ? r.PendingReviewCount.Value.ToString("N0", Formatters.Culture)
                : r.TotalActiveProperties.ToString("N0", Formatters.Culture),
            string.Empty,
            r.PendingReviewCount.HasValue ? "Awaiting Admin review" : "Approved & Published",
            r.PendingReviewCount is > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Properties);

        _trendCard.Visible = false;

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.PropertyInventoryByListingStatus;
        _primaryChartCard.Title = "Inventory by Listing Status";
        _primaryChartCard.Subtitle = "Distribution of property count and valuation by workflow status.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.PropertyInventoryByListingStatus, null)!);

        _secondaryChartCard.Visible = true;
        _secondaryGraphId = ReportGraphId.PropertyInventoryByType;
        _secondaryChartCard.Title = "Inventory by Property Type";
        _secondaryChartCard.Subtitle = "Property counts and total valuation by type.";
        SetSecondaryChartMode(isDoughnut: false);
        BindHorizontalChartFromAnalysis(
            _secondaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.PropertyInventoryByType, null)!);

        _tableCard.Title = "Property Inventory Breakdown by Type & Status";
        _tableCard.Subtitle = "Counts and exact valuation per category.";

        var specs = new GridColumnSpec[]
        {
            new("Category", 160, 140f),
            new("Group", 180, 180f),
            new("Count", 96, 80f),
            new("TotalValue", 150, 130f),
        };
        ConfigureGrid(specs,
        [
            ("Category", "Dimension", false),
            ("Group", "Status / Property Type", false),
            ("Count", "Properties", true),
            ("TotalValue", "Total Value (₱)", true),
        ]);

        foreach (var item in r.ByListingStatus)
        {
            _grid.Rows.Add("Listing Status", FormatEnumLabel(item.Key), item.Count.ToString("N0", Formatters.Culture), Formatters.CurrencyExact(item.TotalValue ?? 0m));
        }

        foreach (var item in r.ByPropertyType)
        {
            _grid.Rows.Add("Property Type", item.Key, item.Count.ToString("N0", Formatters.Culture), Formatters.CurrencyExact(item.TotalValue ?? 0m));
        }

        FinalizeGridBinding(specs, "No property inventory data matches your current filters.");
    }

    private void RenderLeadsSection(LeadsCustomersReportDto r)
    {
        _overviewCard4.Visible = false;
        _overviewCard5.Visible = false;
        _overviewCard6.Visible = false;
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(r.GeneratedAtUtc)}  •  Scope: {r.Scope}";

        SetKpi(0, "Active Leads", r.TotalActiveLeads.ToString("N0", Formatters.Culture),
            $"{r.BuyerLeadsCount} buyer / {r.SellerLeadsCount} seller",
            $"{r.UnconvertedLeadsCount} open for conversion", DeltaDirection.Neutral, Glyphs.Leads);

        SetKpi(1, "Converted Customers", r.TotalCustomersCount.ToString("N0", Formatters.Culture),
            $"{r.ActiveCustomersCount} active",
            $"{r.BuyerCustomersCount} buyer / {r.SellerCustomersCount} seller",
            r.TotalCustomersCount > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Customers);

        SetKpi(2, "Conversion Rate", $"{r.ConversionRatePercent:0.##}%",
            $"{r.ConvertedLeadsCount} converted",
            $"Avg {r.AverageDaysToConvert:0.#} d to convert",
            r.ConversionRatePercent > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Convert);

        var retention = r.CustomerRetention;
        SetKpi(3, "Customer Retention",
            retention.HasSufficientBaseline ? $"{retention.RetentionRatePercent:0.##}%" : "N/A",
            retention.HasSufficientBaseline
                ? $"{retention.RetainedCustomersCount}/{retention.CustomersAtPeriodStart} retained"
                : "0 prior cohort",
            FormatRetentionShortPeriod(retention),
            retention.HasSufficientBaseline && retention.RetentionRatePercent > 0m ? DeltaDirection.Up : DeltaDirection.Neutral,
            Glyphs.Customers,
            BuildRetentionTooltip(retention));

        RenderRetentionSummaryCard(retention);

        _trendCard.Visible = false;

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.LeadsByFunnelStatus;
        _primaryChartCard.Title = "Leads by Funnel Status";
        _primaryChartCard.Subtitle = "Active funnel stages separated from Closed and Lost final outcomes.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.LeadsByFunnelStatus, null)!);

        _secondaryChartCard.Visible = true;
        _secondaryGraphId = ReportGraphId.ConversionByLeadSource;
        _secondaryChartCard.Title = "Conversion by Lead Source";
        _secondaryChartCard.Subtitle = "Lead volume, converted count, and conversion rate per acquisition source.";
        SetSecondaryChartMode(isDoughnut: false);
        BindHorizontalChartFromAnalysis(
            _secondaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.ConversionByLeadSource, null)!);

        _tableCard.Title = "Lead Source Conversion & Monthly Trend";
        _tableCard.Subtitle = "Source attribution performance and monthly lead/conversion totals.";

        var specs = new GridColumnSpec[]
        {
            new("Category", 130, 120f),
            new("Label", 180, 180f),
            new("LeadsCount", 104, 90f),
            new("ConvertedCount", 110, 96f),
            new("ConversionRate", 120, 110f),
        };
        ConfigureGrid(specs,
        [
            ("Category", "Breakdown", false),
            ("Label", "Source / Month", false),
            ("LeadsCount", "Leads", true),
            ("ConvertedCount", "Converted", true),
            ("ConversionRate", "Conversion Rate", true),
        ]);

        foreach (var src in r.ByLeadSource)
        {
            _grid.Rows.Add("Source", src.Source, src.LeadsCount.ToString("N0", Formatters.Culture), src.ConvertedCount.ToString("N0", Formatters.Culture), $"{src.ConversionRatePercent:0.##}%");
        }

        foreach (var m in r.MonthlyTrend)
        {
            decimal rate = m.NewLeadsCount > 0
                ? decimal.Round((decimal)m.ConvertedCount * 100m / m.NewLeadsCount, 2, MidpointRounding.AwayFromZero)
                : 0m;
            _grid.Rows.Add("Monthly Trend", m.Label, m.NewLeadsCount.ToString("N0", Formatters.Culture), m.ConvertedCount.ToString("N0", Formatters.Culture), $"{rate:0.##}%");
        }

        _grid.Rows.Add(
            "Customer Retention",
            $"{FormatRetentionShortPeriod(retention)} (Cohort: {retention.CustomersAtPeriodStart:N0}, New Excl.: {retention.NewCustomersInPeriod:N0})",
            retention.CustomersAtPeriodStart.ToString("N0", Formatters.Culture),
            retention.RetainedCustomersCount.ToString("N0", Formatters.Culture),
            retention.HasSufficientBaseline ? $"{retention.RetentionRatePercent:0.##}%" : "N/A");

        FinalizeGridBinding(specs, "No lead or customer conversion records found.");
    }

    private void RenderSalesSection(SalesPerformanceReportDto r)
    {
        _overviewCard4.Visible = false;
        _overviewCard5.Visible = false;
        _overviewCard6.Visible = false;
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(r.GeneratedAtUtc)}  •  Scope: {r.Scope}";

        SetKpi(0, "Won Revenue", Formatters.CompactCurrency(r.TotalWonValue),
            $"{r.WonOpportunitiesCount} won / {r.LostOpportunitiesCount} lost",
            $"Avg deal: {Formatters.CompactCurrency(r.AverageWonDealValue)}",
            r.WonOpportunitiesCount > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Sales);

        SetKpi(1, "Win Rate", $"{r.WinRatePercent:0.##}%",
            $"{r.OpenOpportunitiesCount} open deals",
            $"Pipeline: {Formatters.CompactCurrency(r.TotalOpenPipelineValue)}",
            r.WinRatePercent >= 50m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Opportunity);

        SetKpi(2, "Payments Collected", Formatters.CompactCurrency(r.TotalCompletedPaymentsCollected),
            $"{r.CollectionRatePercent:0.##}% of won value",
            "Completed payments only",
            r.TotalCompletedPaymentsCollected > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Payments);

        SetKpi(3, "Accepted Offers", r.AcceptedOffersCount.ToString("N0", Formatters.Culture),
            $"Avg {Formatters.CompactCurrency(r.AverageAcceptedOfferAmount)}",
            $"{r.TotalActiveOpportunities} total active deals", DeltaDirection.Neutral, Glyphs.Listing);

        _trendCard.Visible = true;
        _trendGraphId = ReportGraphId.MonthlyWonRevenueTrend;
        _trendCard.Title = "Monthly Closed Won Sales";
        _trendCard.Subtitle = "Monthly closed revenue across active Won opportunities.";
        BindMonthlySalesChart(r.MonthlyWonSales);

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.SalesPipelineByStage;
        _primaryChartCard.Title = "Sales Pipeline by Stage";
        _primaryChartCard.Subtitle = "Opportunity counts and valuation ordered across pipeline stages.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.SalesPipelineByStage, null)!);

        SetSecondaryChartMode(isDoughnut: false);
        _secondaryChartCard.Visible = false;

        _tableCard.Title = "Sales Stage & Monthly Performance";
        _tableCard.Subtitle = "Stage counts, deal values, and monthly won deal breakdown.";

        var specs = new GridColumnSpec[]
        {
            new("Category", 130, 120f),
            new("Label", 180, 170f),
            new("Count", 96, 84f),
            new("Value", 150, 140f),
        };
        ConfigureGrid(specs,
        [
            ("Category", "Group", false),
            ("Label", "Stage / Month", false),
            ("Count", "Deals", true),
            ("Value", "Total Value (₱)", true),
        ]);

        foreach (var stage in r.ByStage)
        {
            _grid.Rows.Add("Stage", ReportGraphAnalytics.FormatEnumLabel(stage.Key), stage.Count.ToString("N0", Formatters.Culture), Formatters.CurrencyExact(stage.TotalValue ?? 0m));
        }

        foreach (var m in r.MonthlyWonSales)
        {
            string label = m.IsMonthToDate ? $"{m.Label} (MTD)" : m.Label;
            _grid.Rows.Add("Monthly Won", label, m.WonCount.ToString("N0", Formatters.Culture), Formatters.CurrencyExact(m.WonValue));
        }

        FinalizeGridBinding(specs, "No sales performance records match the current filters.");
    }

    private void RenderAgentPerformanceSection(AgentPerformanceReportDto r)
    {
        _overviewCard4.Visible = false;
        _overviewCard5.Visible = false;
        _overviewCard6.Visible = false;
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(r.GeneratedAtUtc)}  •  Scope: {r.Scope}";

        SetKpi(0, "Agents Tracked", r.AgentCount.ToString("N0", Formatters.Culture),
            string.Empty,
            IsAdmin ? "Company CRM agents" : "Your performance scorecard", DeltaDirection.Neutral, Glyphs.Agents);

        SetKpi(1, "Total Won Revenue", Formatters.CompactCurrency(r.TotalWonValue),
            string.Empty,
            "Across displayed agents", r.TotalWonValue > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Sales);

        SetKpi(2, "Payments Collected", Formatters.CompactCurrency(r.TotalPaymentsCollected),
            string.Empty,
            "Completed payments attributed", r.TotalPaymentsCollected > 0m ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Payments);

        SetKpi(3, "Converted Customers", r.TotalConvertedCustomers.ToString("N0", Formatters.Culture),
            string.Empty,
            "Converted leads attributed", r.TotalConvertedCustomers > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Customers);

        _trendCard.Visible = false;

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.WonRevenueByAgent;
        _primaryChartCard.Title = "Won Revenue by Agent";
        _primaryChartCard.Subtitle = IsAdmin
            ? "Ranked Closed Won revenue and won deals across active agents."
            : "Your Closed Won revenue and won deals for the active period.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.WonRevenueByAgent, null)!);

        _secondaryChartCard.Visible = true;
        _secondaryGraphId = ReportGraphId.ConvertedCustomersByAgent;
        _secondaryChartCard.Title = "Converted Customers by Agent";
        _secondaryChartCard.Subtitle = IsAdmin
            ? "Customer conversions and conversion rate by agent."
            : "Your converted customers and lead conversion rate.";
        SetSecondaryChartMode(isDoughnut: false);
        BindHorizontalChartFromAnalysis(
            _secondaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.ConvertedCustomersByAgent, null)!);

        _tableCard.Title = "Agent Performance Scorecard";
        _tableCard.Subtitle = "Complete agent breakdown across Leads, Customers, Deals, Payments, Follow-Ups, and Viewings.";
        BindAgentPerformanceTable(r.Agents);
    }

    private void RenderActivitySection(ActivityReportDto r)
    {
        _overviewCard4.Visible = false;
        _overviewCard5.Visible = false;
        _overviewCard6.Visible = false;
        _lblGeneratedAt.Text = $"Generated {LeadDialogHelper.FormatTimestamp(r.GeneratedAtUtc)}  •  Scope: {r.Scope}";

        SetKpi(0, "Follow-Ups", r.TotalFollowUps.ToString("N0", Formatters.Culture),
            $"{r.FollowUpCompletionRatePercent:0.##}% done",
            $"{r.PendingFollowUpsCount} pending / {r.OverdueFollowUpsCount} overdue",
            r.OverdueFollowUpsCount > 0 ? DeltaDirection.Down : DeltaDirection.Up, Glyphs.FollowUps);

        SetKpi(1, "Overdue Follow-Ups", r.OverdueFollowUpsCount.ToString("N0", Formatters.Culture),
            string.Empty,
            "Pending past UTC due time",
            r.OverdueFollowUpsCount > 0 ? DeltaDirection.Down : DeltaDirection.Neutral, Glyphs.FollowUps);

        SetKpi(2, "Viewing Appointments", r.TotalViewingAppointments.ToString("N0", Formatters.Culture),
            $"{r.ViewingCompletionRatePercent:0.##}% done",
            $"{r.ViewingNoShowRatePercent:0.##}% no-show ({r.NoShowViewingsCount})",
            r.CompletedViewingsCount > 0 ? DeltaDirection.Up : DeltaDirection.Neutral, Glyphs.Appointments);

        SetKpi(3, "Logged Interactions", r.TotalInteractionsCount.ToString("N0", Formatters.Culture),
            string.Empty,
            "Calls, emails, meetings & visits", DeltaDirection.Neutral, Glyphs.Leads);

        _trendCard.Visible = false;

        _primaryChartCard.Visible = true;
        _primaryGraphId = ReportGraphId.FollowUpActivitiesByStatus;
        _primaryChartCard.Title = "Follow-Up Activities by Status";
        _primaryChartCard.Subtitle = "Follow-up task distribution.";
        BindHorizontalChartFromAnalysis(
            _primaryBarChart,
            BuildAnalysisForGraph(ReportGraphId.FollowUpActivitiesByStatus, null)!);

        _secondaryChartCard.Visible = true;
        _secondaryGraphId = ReportGraphId.ViewingAppointmentsByStatus;
        _secondaryChartCard.Title = "Viewing Appointments by Status";
        _secondaryChartCard.Subtitle = "Total viewing volume and status share breakdown.";
        SetSecondaryChartMode(isDoughnut: true);
        BindDoughnutChartFromAnalysis(
            _secondaryDoughnutChart,
            BuildAnalysisForGraph(ReportGraphId.ViewingAppointmentsByStatus, null)!);

        _tableCard.Title = "Activity & Interaction Breakdown";
        _tableCard.Subtitle = "Follow-Ups, Viewing Appointments, and Customer Interactions grouped by status/type.";

        var specs = new GridColumnSpec[]
        {
            new("Category", 160, 150f),
            new("StatusOrType", 180, 170f),
            new("Count", 104, 90f),
        };
        ConfigureGrid(specs,
        [
            ("Category", "Activity Module", false),
            ("StatusOrType", "Status / Type", false),
            ("Count", "Total Count", true),
        ]);

        foreach (var item in r.ByFollowUpStatus)
        {
            _grid.Rows.Add("Follow-Up Activity", FormatEnumLabel(item.Key), item.Count.ToString("N0", Formatters.Culture));
        }

        foreach (var item in r.ByAppointmentStatus)
        {
            _grid.Rows.Add("Viewing Appointment", FormatEnumLabel(item.Key), item.Count.ToString("N0", Formatters.Culture));
        }

        foreach (var item in r.ByInteractionType)
        {
            _grid.Rows.Add("Customer Interaction", FormatEnumLabel(item.Key), item.Count.ToString("N0", Formatters.Culture));
        }

        FinalizeGridBinding(specs, "No follow-up, viewing appointment, or interaction records found.");
    }

    private void BindMonthlySalesChart(IReadOnlyList<MonthlyWonSalesDto> months)
    {
        var points = months
            .Select(m =>
            {
                var monthDate = DateOnly.TryParse(m.MonthStart, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed.ToDateTime(TimeOnly.MinValue)
                    : DateTime.UtcNow.Date;
                return new MonthlySales(monthDate, m.WonValue, m.IsMonthToDate);
            })
            .ToList();
        var dealCounts = months.Select(m => m.WonCount).ToList();

        _salesBarChart.SetData(points, dealCounts);
    }

    private void BindAgentPerformanceTable(IReadOnlyList<AgentPerformanceRowDto> agents)
    {
        var specs = new GridColumnSpec[]
        {
            new("AgentName", 160, 150f),
            new("ActiveLeads", 82, 74f),
            new("Converted", 86, 78f),
            new("ConvRate", 86, 78f),
            new("OpenOpps", 80, 74f),
            new("WonOpps", 76, 70f),
            new("WinRate", 84, 76f),
            new("WonValue", 124, 114f),
            new("Payments", 124, 114f),
            new("CompletedFollowUps", 84, 76f),
            new("CompletedViewings", 84, 76f),
        };

        ConfigureGrid(specs,
        [
            ("AgentName", "Agent", false),
            ("ActiveLeads", "Leads", true),
            ("Converted", "Converted", true),
            ("ConvRate", "Conv %", true),
            ("OpenOpps", "Open Deals", true),
            ("WonOpps", "Won Deals", true),
            ("WinRate", "Win %", true),
            ("WonValue", "Won Value (₱)", true),
            ("Payments", "Collected (₱)", true),
            ("CompletedFollowUps", "Follow-Ups", true),
            ("CompletedViewings", "Viewings", true),
        ]);

        foreach (var a in agents)
        {
            string name = a.IsActive ? a.AgentFullName : $"{a.AgentFullName} (Inactive)";
            _grid.Rows.Add(
                name,
                a.ActiveLeadsCount.ToString("N0", Formatters.Culture),
                a.ConvertedCustomersCount.ToString("N0", Formatters.Culture),
                $"{a.LeadConversionRatePercent:0.#}%",
                a.OpenOpportunitiesCount.ToString("N0", Formatters.Culture),
                a.WonOpportunitiesCount.ToString("N0", Formatters.Culture),
                $"{a.WinRatePercent:0.#}%",
                Formatters.CurrencyExact(a.TotalWonValue),
                Formatters.CurrencyExact(a.TotalCompletedPaymentsCollected),
                a.CompletedFollowUpsCount.ToString("N0", Formatters.Culture),
                a.CompletedViewingsCount.ToString("N0", Formatters.Culture));
        }

        FinalizeGridBinding(specs, "No agent performance rows available.");
    }

    private void ConfigureGrid(
        GridColumnSpec[] specs,
        IReadOnlyList<(string Name, string HeaderText, bool RightAlign)> columns)
    {
        _grid.SuspendLayout();
        try
        {
            _grid.Rows.Clear();
            _grid.Columns.Clear();
            _currentColumnSpecs = specs;

            foreach (var (name, header, rightAlign) in columns)
            {
                var col = new DataGridViewTextBoxColumn
                {
                    Name = name,
                    HeaderText = header,
                };
                if (rightAlign)
                {
                    GridStyler.AlignRight(col);
                }

                _grid.Columns.Add(col);
            }
        }
        finally
        {
            _grid.ResumeLayout(false);
        }
    }

    private void FinalizeGridBinding(GridColumnSpec[] specs, string emptyText)
    {
        GridStyler.ApplyResponsiveColumns(_grid, this, specs);
        _lblTableEmpty.Text = emptyText;
        _lblTableEmpty.Visible = _grid.Rows.Count == 0;
        if (_lblTableEmpty.Visible)
        {
            _lblTableEmpty.BringToFront();
        }
    }

    private void SetKpi(
        int index,
        string title,
        string value,
        string deltaText,
        string period,
        DeltaDirection direction,
        string glyph,
        string? tooltip = null)
    {
        if (index < 0 || index >= _kpiCards.Count) return;

        var card = _kpiCards[index];
        card.Title = title;
        card.Value = value;
        card.DeltaText = deltaText;
        card.DeltaPeriod = period;
        card.DeltaDirection = direction;
        card.Glyph = glyph;
        _toolTip.SetToolTip(card, tooltip ?? string.Empty);
    }

    private void RenderRetentionSummaryCard(CustomerRetentionReportDto retention)
    {
        string periodText = RetentionPeriodHelper.FormatReportingPeriod(retention.PeriodStart, retention.PeriodEnd);

        _retentionCard.Visible = true;
        _retentionCard.Title = string.IsNullOrWhiteSpace(retention.MetricLabel)
            ? "Customer Retention Rate"
            : retention.MetricLabel;
        _retentionCard.Subtitle = $"Reporting Period: {periodText}";

        _lblRetentionRate.Text = RetentionPeriodHelper.FormatRateHeadline(
            retention.HasSufficientBaseline,
            retention.RetentionRatePercent);
        _lblRetentionRate.ForeColor = retention.HasSufficientBaseline
            ? Theme.TextPrimary
            : Theme.TextSecondary;

        _lblRetentionCount.Text = RetentionPeriodHelper.FormatRetainedSubtitle(
            retention.HasSufficientBaseline,
            retention.RetainedCustomersCount,
            retention.CustomersAtPeriodStart);

        _retentionProgressBar.SetValue(retention.RetentionRatePercent, retention.HasSufficientBaseline);

        _lblRetentionSecondary.Text =
            $"New Customers: {retention.NewCustomersInPeriod:N0}   \u2022   Repeat Customer Rate: {retention.RepeatCustomerRatePercent:0.##}%";

        SetRetentionStatus(null, isError: false, showRetry: false);

        string tooltip = BuildRetentionTooltip(retention);
        _toolTip.SetToolTip(_retentionCard, tooltip);
        _toolTip.SetToolTip(_lblRetentionRate, tooltip);
        _toolTip.SetToolTip(_lblRetentionCount, tooltip);
        _toolTip.SetToolTip(_retentionProgressBar, tooltip);
        _toolTip.SetToolTip(_lblRetentionSecondary, tooltip);
    }

    private RetentionPeriodPreset GetSelectedRetentionPreset()
    {
        var key = (_cmbRetentionPeriod.SelectedItem as DropdownOption)?.Value;
        return RetentionPeriodHelper.ParsePresetKey(key);
    }

    private (DateOnly? RetentionDateFrom, DateOnly? RetentionDateTo) GetEffectiveRetentionDateRange(
        DateOnly? globalDateFrom,
        DateOnly? globalDateTo)
    {
        var preset = GetSelectedRetentionPreset();
        if (preset == RetentionPeriodPreset.Custom)
        {
            if (_appliedCustomRetentionStart.HasValue && _appliedCustomRetentionEnd.HasValue)
            {
                return (_appliedCustomRetentionStart.Value, _appliedCustomRetentionEnd.Value);
            }

            if (globalDateFrom.HasValue || globalDateTo.HasValue)
            {
                var fallback = RetentionPeriodHelper.ResolvePresetRange(
                    RetentionPeriodPreset.Last90Days,
                    RetentionPeriodHelper.GetReportingToday());
                return (fallback.DateFrom, fallback.DateTo);
            }

            return (null, null);
        }

        if (preset == RetentionPeriodPreset.Last90Days && !globalDateFrom.HasValue && !globalDateTo.HasValue)
        {
            return (null, null);
        }

        var resolved = RetentionPeriodHelper.ResolvePresetRange(
            preset,
            RetentionPeriodHelper.GetReportingToday());
        return (resolved.DateFrom, resolved.DateTo);
    }

    private async Task HandleRetentionPresetChangedAsync()
    {
        var preset = GetSelectedRetentionPreset();
        bool isCustom = preset == RetentionPeriodPreset.Custom;
        if (isCustom)
        {
            SetRetentionStatus(null, isError: false, showRetry: false);
            UpdateRetentionControlsState();
            LayoutCanvas();
            return;
        }

        _appliedCustomRetentionStart = null;
        _appliedCustomRetentionEnd = null;
        var resolved = RetentionPeriodHelper.ResolvePresetRange(preset, RetentionPeriodHelper.GetReportingToday());
        if (resolved.DateFrom.HasValue && resolved.DateTo.HasValue)
        {
            _isSyncingRetentionControls = true;
            try
            {
                _dtpRetentionStart.Value = resolved.DateFrom.Value.ToDateTime(TimeOnly.MinValue);
                _dtpRetentionEnd.Value = resolved.DateTo.Value.ToDateTime(TimeOnly.MinValue);
            }
            finally
            {
                _isSyncingRetentionControls = false;
            }
        }

        SetRetentionStatus(null, isError: false, showRetry: false);
        UpdateRetentionControlsState();
        await RefreshRetentionAsync();
    }

    private async Task ApplyCustomRetentionRangeAsync()
    {
        if (_isLoadingRetention || _isLoading)
        {
            return;
        }

        var start = DateOnly.FromDateTime(_dtpRetentionStart.Value.Date);
        var end = DateOnly.FromDateTime(_dtpRetentionEnd.Value.Date);
        var validation = RetentionPeriodHelper.ValidateCustomRange(
            start,
            end,
            RetentionPeriodHelper.GetReportingToday());

        if (!validation.IsValid)
        {
            SetRetentionStatus(validation.ErrorMessage, isError: true, showRetry: false);
            LayoutCanvas();
            return;
        }

        _appliedCustomRetentionStart = start;
        _appliedCustomRetentionEnd = end;
        SetRetentionStatus(null, isError: false, showRetry: false);
        await RefreshRetentionAsync();
    }

    private async Task RefreshRetentionAsync()
    {
        if (IsDisposed || !_api.Session.IsAuthenticated || _isLoadingRetention || _isLoading)
        {
            return;
        }

        if (!_api.Session.ActiveCompanyDatabaseId.HasValue)
        {
            SetRetentionStatus("No active company database is selected for this session.", isError: true, showRetry: true);
            LayoutCanvas();
            return;
        }

        var (globalFrom, globalTo) = GetEffectiveDateRange();
        var (retFrom, retTo) = GetEffectiveRetentionDateRange(globalFrom, globalTo);

        _retentionCts?.Cancel();
        _retentionCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _retentionCts = cts;

        _isLoadingRetention = true;
        UpdateRetentionControlsState();
        SetRetentionStatus("Updating retention metrics...", isError: false, showRetry: false);
        LayoutCanvas();

        try
        {
            var query = new ReportQuery
            {
                DateFrom = globalFrom,
                DateTo = globalTo,
                RetentionDateFrom = retFrom,
                RetentionDateTo = retTo,
                AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as DropdownOption)?.Value : null,
            };

            if (_activeSection == ReportSection.LeadsCustomers)
            {
                query.LeadType = (_cmbDetailFilter1.SelectedItem as DropdownOption)?.Value;
                query.LeadStatus = (_cmbDetailFilter2.SelectedItem as DropdownOption)?.Value;
            }

            LeadsCustomersReportDto loadedLeads = await _api.GetLeadsCustomersReportAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested)
            {
                return;
            }

            if (_overview is not null)
            {
                _overview.LeadsAndCustomers.CustomerRetention = loadedLeads.CustomerRetention;
            }

            if (_leadsReport is not null)
            {
                _leadsReport.CustomerRetention = loadedLeads.CustomerRetention;
            }

            if (_activeSection == ReportSection.LeadsCustomers && _leadsReport is not null)
            {
                RenderLeadsSection(_leadsReport);
            }
            else
            {
                RenderRetentionSummaryCard(loadedLeads.CustomerRetention);
            }

            LayoutCanvas();
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                SetRetentionStatus(ex.Message, isError: true, showRetry: true);
                LayoutCanvas();
            }
        }
        catch (Exception)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                SetRetentionStatus("Unable to update customer retention right now. Please try again.", isError: true, showRetry: true);
                LayoutCanvas();
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingRetention = false;
                if (!IsDisposed)
                {
                    UpdateRetentionControlsState();
                }
            }
        }
    }

    private void SetRetentionStatus(string? message, bool isError, bool showRetry)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            _lblRetentionStatus.Visible = false;
            _lblRetentionStatus.Text = string.Empty;
            _btnRetentionRetry.Visible = false;
            return;
        }

        _lblRetentionStatus.Text = message;
        _lblRetentionStatus.ForeColor = isError ? Theme.ErrorText : Theme.TextSecondary;
        _lblRetentionStatus.Visible = true;
        _btnRetentionRetry.Visible = showRetry;
    }

    private void UpdateRetentionControlsState()
    {
        bool customSelected = GetSelectedRetentionPreset() == RetentionPeriodPreset.Custom;
        bool busy = _isLoading || _isLoadingRetention;

        _cmbRetentionPeriod.Enabled = !busy;
        _lblRetentionStart.Visible = customSelected;
        _dtpRetentionStart.Visible = customSelected;
        _dtpRetentionStart.Enabled = customSelected && !busy;

        _lblRetentionEnd.Visible = customSelected;
        _dtpRetentionEnd.Visible = customSelected;
        _dtpRetentionEnd.Enabled = customSelected && !busy;

        _btnRetentionApply.Visible = customSelected;
        _btnRetentionApply.Enabled = customSelected && !busy;
        _btnRetentionRetry.Enabled = !busy;
        _lnkRetentionHow.Enabled = !busy;
    }

    private static string FormatRetentionShortPeriod(CustomerRetentionReportDto retention)
    {
        if (DateOnly.TryParseExact(retention.PeriodStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(retention.PeriodEnd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            string range = $"{start:MMM dd} – {end:MMM dd, yyyy}";
            return retention.IsDefaultPeriod ? $"{range} (90d)" : range;
        }

        return retention.IsDefaultPeriod ? "Last 90 days" : "Selected period";
    }

    private static string FormatRetentionLongPeriod(CustomerRetentionReportDto retention)
    {
        if (DateOnly.TryParseExact(retention.PeriodStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(retention.PeriodEnd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            string range = $"{start:MMM dd, yyyy} – {end:MMM dd, yyyy}";
            return retention.IsDefaultPeriod ? $"{range} (Default trailing 90 days)" : range;
        }

        return retention.IsDefaultPeriod ? "Default trailing 90 days" : "Selected period";
    }

    private static string BuildRetentionTooltip(CustomerRetentionReportDto retention)
    {
        string period = RetentionPeriodHelper.FormatReportingPeriod(retention.PeriodStart, retention.PeriodEnd);
        string rateDisplay = retention.HasSufficientBaseline
            ? $"{retention.RetentionRatePercent:0.##}% ({retention.RetainedCustomersCount:N0} / {retention.CustomersAtPeriodStart:N0})"
            : "N/A (0 starting cohort)";

        return
            $"Reporting Period: {period}\n" +
            $"Customer Retention Rate: {rateDisplay}\n" +
            $"New Customers: {retention.NewCustomersInPeriod:N0}\n" +
            $"Repeat Customer Rate: {retention.RepeatCustomerRatePercent:0.##}% ({retention.RepeatCustomersCount:N0} / {retention.CustomersWithCompletedBusinessCount:N0})";
    }

    private void UpdateToolbarState()
    {
        bool customPreset = string.Equals((_cmbDatePreset.SelectedItem as DropdownOption)?.Value, "custom", StringComparison.Ordinal);
        _cmbDatePreset.Enabled = !_isLoading;
        _dtpFrom.Enabled = !_isLoading && customPreset;
        _dtpTo.Enabled = !_isLoading && customPreset;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Enabled = !_isLoading;
        _cmbDetailFilter1.Enabled = !_isLoading;
        _cmbDetailFilter2.Enabled = !_isLoading;
        _btnApply.Enabled = !_isLoading;
        _btnReset.Enabled = !_isLoading;
        _btnRefresh.Enabled = !_isLoading;
        _btnExportCsv.Enabled = !_isLoading && HasActiveReportData();
        _btnRetry.Enabled = !_isLoading;
        UpdateRetentionControlsState();

        foreach (var btn in _sectionButtons.Values)
        {
            btn.Enabled = !_isLoading;
        }
        UpdateSectionButtonStyles();
    }

    private async Task ResetAllFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbDatePreset.SelectedIndex = 0;
            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom.Value = utcToday.AddDays(-30);
            _dtpTo.Value = utcToday;
            _dtpFrom.Enabled = false;
            _dtpTo.Enabled = false;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            if (_cmbDetailFilter1.Items.Count > 0) _cmbDetailFilter1.SelectedIndex = 0;
            if (_cmbDetailFilter2.Items.Count > 0) _cmbDetailFilter2.SelectedIndex = 0;

            _isSyncingRetentionControls = true;
            try
            {
                DateTime reportingTodayDate = RetentionPeriodHelper.GetReportingToday().ToDateTime(TimeOnly.MinValue);
                _cmbRetentionPeriod.SelectedIndex = 1; // Default: Last 90 Days
                _dtpRetentionStart.Value = reportingTodayDate.AddDays(-89);
                _dtpRetentionEnd.Value = reportingTodayDate;
                _appliedCustomRetentionStart = null;
                _appliedCustomRetentionEnd = null;
                SetRetentionStatus(null, isError: false, showRetry: false);
            }
            finally
            {
                _isSyncingRetentionControls = false;
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }

        UpdateRetentionControlsState();
        UpdateSectionButtonStyles();
        await LoadReportsAsync();
    }

    private bool HasActiveReportData() => _activeSection switch
    {
        ReportSection.Overview => _overview is not null,
        ReportSection.Properties => _propertiesReport is not null,
        ReportSection.LeadsCustomers => _leadsReport is not null,
        ReportSection.Sales => _salesReport is not null,
        ReportSection.AgentPerformance => _agentPerfReport is not null,
        ReportSection.Activity => _activityReport is not null,
        _ => false,
    };

    private string BuildExportCompanyLabel()
    {
        var company = _api.Session.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _api.Session.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _api.Session.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;
        string? dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : null;

        return string.IsNullOrWhiteSpace(dbText) || string.Equals(dbText, companyText, StringComparison.OrdinalIgnoreCase)
            ? companyText
            : $"{companyText} ({dbText})";
    }

    private CsvExportResult? BuildActiveSectionCsv(DateTime exportedAtUtc)
    {
        switch (_activeSection)
        {
            case ReportSection.Overview when _overview is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_overview.Scope, _overview.GeneratedAtUtc);
                return ReportCsvExporter.BuildOverviewCsv(MapOverviewCsv(_overview), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            case ReportSection.Properties when _propertiesReport is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_propertiesReport.Scope, _propertiesReport.GeneratedAtUtc);
                return ReportCsvExporter.BuildPropertiesCsv(MapPropertyInventoryCsv(_propertiesReport), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            case ReportSection.LeadsCustomers when _leadsReport is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_leadsReport.Scope, _leadsReport.GeneratedAtUtc);
                return ReportCsvExporter.BuildLeadsCustomersCsv(MapLeadsCustomersCsv(_leadsReport), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            case ReportSection.Sales when _salesReport is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_salesReport.Scope, _salesReport.GeneratedAtUtc);
                return ReportCsvExporter.BuildSalesPerformanceCsv(MapSalesPerformanceCsv(_salesReport), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            case ReportSection.AgentPerformance when _agentPerfReport is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_agentPerfReport.Scope, _agentPerfReport.GeneratedAtUtc);
                return ReportCsvExporter.BuildAgentPerformanceCsv(MapAgentPerformanceCsv(_agentPerfReport), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            case ReportSection.Activity when _activityReport is not null:
            {
                ReportFilterContext ctx = BuildFilterContext(_activityReport.Scope, _activityReport.GeneratedAtUtc);
                return ReportCsvExporter.BuildActivityCsv(MapActivityCsv(_activityReport), ctx, ctx.CompanyLabel, exportedAtUtc);
            }

            default:
                return null;
        }
    }

    private void ExportActiveTableCsv()
    {
        if (!HasActiveReportData())
        {
            ShowBanner("There is no loaded report data to export.", BannerKind.Info, showRetry: false);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = "csv",
            FileName = $"CRM_Report_{_activeSection}_{DateTime.Now:yyyyMMdd_HHmm}.csv",
            Title = "Export Active Report CSV",
        };

        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        try
        {
            CsvExportResult? export = BuildActiveSectionCsv(DateTime.UtcNow);
            if (export is null)
            {
                ShowBanner("There is no loaded report data to export.", BannerKind.Info, showRetry: false);
                return;
            }

            File.WriteAllText(sfd.FileName, export.Content, CsvExportWriter.Utf8BomEncoding);
            ShowBanner($"Exported {_activeSection} report ({export.DataRowCount} data row(s)) to CSV.", BannerKind.Success, showRetry: false);
        }
        catch (Exception)
        {
            ShowBanner("Unable to export the report to the selected CSV file.", BannerKind.Error, showRetry: false);
        }
    }

    private CardPanel CreateInteractiveOverviewCard(
        string title,
        string subtitle,
        HorizontalBarChart chart,
        ReportGraphId graphId) =>
        CreateInteractiveOverviewChartCard(
            title,
            subtitle,
            chart,
            () =>
            {
                chart.Interactive = true;
                chart.ChartClicked += (_, idx) => OpenGraphDetailDialog(graphId, idx);
            },
            graphId);

    private CardPanel CreateInteractiveOverviewChartCard(
        string title,
        string subtitle,
        Control chart,
        Action configureChart,
        ReportGraphId graphId)
    {
        var card = new CardPanel
        {
            Title = title,
            Subtitle = subtitle,
            ActionText = "View Details",
            ContentInset = Theme.Metrics.CardInset,
        };
        configureChart();
        card.ActionClicked += (_, _) => OpenGraphDetailDialog(graphId, null);
        card.Controls.Add(chart);
        return card;
    }

    private void SetSecondaryChartMode(bool isDoughnut)
    {
        _secondaryBarChart.Visible = !isDoughnut;
        _secondaryDoughnutChart.Visible = isDoughnut;
    }

    private static void BindHorizontalChartFromAnalysis(HorizontalBarChart chart, ReportGraphAnalysisResult analysis)
    {
        chart.SetData(
            analysis.HorizontalBars.Select(b =>
                new HorizontalBarItem(
                    b.Label,
                    b.Value,
                    b.ValueText,
                    ReportChartPalette.ResolveColor(b.Accent),
                    b.SecondaryText,
                    b.TooltipText,
                    b.GroupLabel,
                    b.Rank)),
            analysis.EmptyMessage);
    }

    private static void BindDoughnutChartFromAnalysis(DoughnutChart chart, ReportGraphAnalysisResult analysis)
    {
        chart.SetData(
            analysis.HorizontalBars.Select(b =>
                new DoughnutSliceItem(
                    b.Label,
                    b.Value,
                    b.ValueText,
                    ReportChartPalette.ResolveColor(b.Accent),
                    b.TooltipText)),
            analysis.EmptyMessage,
            "Appointments");
    }

    private static bool HasActiveDropdownValue(ComboBox? combo) =>
        combo is { Visible: true, SelectedItem: DropdownOption opt } &&
        !string.IsNullOrWhiteSpace(opt.Value);

    private void OpenGraphDetailDialog(ReportGraphId graphId, int? selectedIndex)
    {
        if (IsDisposed || _isLoading)
        {
            return;
        }

        var analysis = BuildAnalysisForGraph(graphId, selectedIndex);
        if (analysis is null)
        {
            return;
        }

        using var dialog = new ReportGraphDetailDialog(analysis);
        dialog.ShowDialog(FindForm());
    }

    private ReportGraphAnalysisResult? BuildAnalysisForGraph(ReportGraphId graphId, int? selectedIndex)
    {
        switch (graphId)
        {
            case ReportGraphId.MonthlyWonRevenueTrend:
            {
                SalesPerformanceReportDto? sales = _activeSection == ReportSection.Sales
                    ? _salesReport
                    : _overview?.SalesPerformance;
                var ctx = BuildFilterContext(
                    sales?.Scope,
                    sales?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildMonthlyWonRevenueTrend(
                    sales is null ? null : MapMonthlyWon(sales.MonthlyWonSales),
                    ctx,
                    isDataAvailable: sales is not null,
                    selectedIndex: selectedIndex,
                    completedPaymentsCollected: sales?.TotalCompletedPaymentsCollected);
            }

            case ReportGraphId.SalesPipelineByStage:
            {
                SalesPerformanceReportDto? sales = _activeSection == ReportSection.Sales
                    ? _salesReport
                    : _overview?.SalesPerformance;
                bool includeAll = _activeSection != ReportSection.Sales || !HasActiveDropdownValue(_cmbDetailFilter1);
                var ctx = BuildFilterContext(
                    sales?.Scope,
                    sales?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildSalesPipelineByStage(
                    sales is null ? null : MapCategories(sales.ByStage),
                    ctx,
                    isDataAvailable: sales is not null,
                    selectedIndex: selectedIndex,
                    includeAllCanonicalCategories: includeAll);
            }

            case ReportGraphId.PropertyInventoryByListingStatus:
            {
                PropertyInventoryReportDto? props = _activeSection == ReportSection.Properties
                    ? _propertiesReport
                    : _overview?.PropertyInventory;
                bool includeAll = _activeSection != ReportSection.Properties || !HasActiveDropdownValue(_cmbDetailFilter1);
                var ctx = BuildFilterContext(
                    props?.Scope,
                    props?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildPropertyInventoryByListingStatus(
                    props is null ? null : MapCategories(props.ByListingStatus),
                    ctx,
                    isDataAvailable: props is not null,
                    selectedIndex: selectedIndex,
                    includeAllCanonicalCategories: includeAll);
            }

            case ReportGraphId.PropertyInventoryByType:
            {
                PropertyInventoryReportDto? props = _activeSection == ReportSection.Properties
                    ? _propertiesReport
                    : _overview?.PropertyInventory;
                var ctx = BuildFilterContext(
                    props?.Scope,
                    props?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildPropertyInventoryByType(
                    props is null ? null : MapCategories(props.ByPropertyType),
                    ctx,
                    isDataAvailable: props is not null,
                    selectedIndex: selectedIndex);
            }

            case ReportGraphId.LeadsByFunnelStatus:
            {
                LeadsCustomersReportDto? leads = _activeSection == ReportSection.LeadsCustomers
                    ? _leadsReport
                    : _overview?.LeadsAndCustomers;
                bool includeAll = _activeSection != ReportSection.LeadsCustomers || !HasActiveDropdownValue(_cmbDetailFilter2);
                var ctx = BuildFilterContext(
                    leads?.Scope,
                    leads?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildLeadsByFunnelStatus(
                    leads is null ? null : MapCategories(leads.ByLeadStatus),
                    ctx,
                    isDataAvailable: leads is not null,
                    selectedIndex: selectedIndex,
                    includeAllCanonicalCategories: includeAll);
            }

            case ReportGraphId.ConversionByLeadSource:
            {
                LeadsCustomersReportDto? leads = _activeSection == ReportSection.LeadsCustomers
                    ? _leadsReport
                    : _overview?.LeadsAndCustomers;
                var ctx = BuildFilterContext(
                    leads?.Scope,
                    leads?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildConversionByLeadSource(
                    leads is null ? null : MapLeadSources(leads.ByLeadSource),
                    ctx,
                    isDataAvailable: leads is not null,
                    selectedIndex: selectedIndex);
            }

            case ReportGraphId.WonRevenueByAgent:
            {
                AgentPerformanceReportDto? agents = _activeSection == ReportSection.AgentPerformance
                    ? _agentPerfReport
                    : _overview?.AgentPerformance;
                var ctx = BuildFilterContext(
                    agents?.Scope,
                    agents?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildWonRevenueByAgent(
                    agents is null ? null : MapAgents(agents.Agents),
                    ctx,
                    isDataAvailable: agents is not null,
                    selectedIndex: selectedIndex);
            }

            case ReportGraphId.ConvertedCustomersByAgent:
            {
                AgentPerformanceReportDto? agents = _activeSection == ReportSection.AgentPerformance
                    ? _agentPerfReport
                    : _overview?.AgentPerformance;
                var ctx = BuildFilterContext(
                    agents?.Scope,
                    agents?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildConvertedCustomersByAgent(
                    agents is null ? null : MapAgents(agents.Agents),
                    ctx,
                    isDataAvailable: agents is not null,
                    selectedIndex: selectedIndex);
            }

            case ReportGraphId.FollowUpActivitiesByStatus:
            {
                ActivityReportDto? activity = _activeSection == ReportSection.Activity
                    ? _activityReport
                    : _overview?.ActivitySummary;
                var ctx = BuildFilterContext(
                    activity?.Scope,
                    activity?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildFollowUpActivitiesByStatus(
                    activity is null ? null : MapCategories(activity.ByFollowUpStatus),
                    ctx,
                    isDataAvailable: activity is not null,
                    selectedIndex: selectedIndex);
            }

            case ReportGraphId.ViewingAppointmentsByStatus:
            {
                ActivityReportDto? activity = _activeSection == ReportSection.Activity
                    ? _activityReport
                    : _overview?.ActivitySummary;
                bool includeAll = _activeSection != ReportSection.Activity || !HasActiveDropdownValue(_cmbDetailFilter2);
                var ctx = BuildFilterContext(
                    activity?.Scope,
                    activity?.GeneratedAtUtc ?? _overview?.GeneratedAtUtc);
                return ReportGraphAnalytics.BuildViewingAppointmentsByStatus(
                    activity is null ? null : MapCategories(activity.ByAppointmentStatus),
                    ctx,
                    isDataAvailable: activity is not null,
                    selectedIndex: selectedIndex,
                    includeAllCanonicalCategories: includeAll);
            }

            default:
                return null;
        }
    }

    private AppliedReportFilterSnapshot CaptureCurrentFilterSnapshot(ReportSection section)
    {
        var (dateFrom, dateTo) = GetEffectiveDateRange();
        string dateRangeLabel = dateFrom.HasValue && dateTo.HasValue
            ? $"{dateFrom.Value:MMM d, yyyy} – {dateTo.Value:MMM d, yyyy}"
            : "All Time";

        string? agentFilterLabel = null;
        if (IsAdmin && _cmbAgentFilter?.SelectedItem is DropdownOption agentOpt &&
            !string.IsNullOrWhiteSpace(agentOpt.Value))
        {
            agentFilterLabel = agentOpt.Label;
        }

        var sectionFilters = new List<string>();
        var (filter1Caption, filter2Caption) = GetSectionFilterCaptions(section);
        AddActiveDropdownFilter(sectionFilters, filter1Caption, _cmbDetailFilter1);
        AddActiveDropdownFilter(sectionFilters, filter2Caption, _cmbDetailFilter2);

        return new AppliedReportFilterSnapshot(
            dateRangeLabel,
            agentFilterLabel,
            sectionFilters,
            BuildExportCompanyLabel());
    }

    private ReportFilterContext BuildFilterContext(string? scopeLabel, DateTime? generatedAtUtc) =>
        _appliedFilters.BuildFilterContext(
            _activeSection.ToString(),
            IsAdmin,
            scopeLabel,
            generatedAtUtc,
            CaptureCurrentFilterSnapshot(_activeSection));

    private static (string Filter1Caption, string Filter2Caption) GetSectionFilterCaptions(ReportSection section) => section switch
    {
        ReportSection.Properties => ("Listing Status", "Property Type"),
        ReportSection.LeadsCustomers => ("Lead Type", "Lead Status"),
        ReportSection.Sales => ("Pipeline Stage", "Filter"),
        ReportSection.Activity => ("Follow-Up Status", "Appointment Status"),
        _ => ("Filter", "Filter"),
    };

    private static void AddActiveDropdownFilter(List<string> target, string caption, ComboBox combo)
    {
        if (!combo.Visible || combo.SelectedItem is not DropdownOption opt ||
            string.IsNullOrWhiteSpace(opt.Value))
        {
            return;
        }

        target.Add($"{caption}: {opt.Label}");
    }

    private static IReadOnlyList<GraphCategoryPoint> MapCategories(IReadOnlyList<ReportCategoryMetricDto> items) =>
        items.Select(x => new GraphCategoryPoint(x.Key, x.Count, x.TotalValue)).ToList();

    private static IReadOnlyList<GraphLeadSourcePoint> MapLeadSources(IReadOnlyList<LeadSourceConversionDto> items) =>
        items.Select(x => new GraphLeadSourcePoint(x.Source, x.LeadsCount, x.ConvertedCount, x.ConversionRatePercent)).ToList();

    private static IReadOnlyList<GraphMonthlyWonPoint> MapMonthlyWon(IReadOnlyList<MonthlyWonSalesDto> items) =>
        items.Select(x => new GraphMonthlyWonPoint(x.MonthStart, x.Label, x.WonCount, x.WonValue, x.IsMonthToDate)).ToList();

    private static IReadOnlyList<GraphAgentPerformancePoint> MapAgents(IReadOnlyList<AgentPerformanceRowDto> items) =>
        items.Select(a => new GraphAgentPerformancePoint(
            a.AgentUserId,
            a.AgentFullName,
            a.AgentEmail,
            a.IsActive,
            a.ActiveLeadsCount,
            a.ConvertedCustomersCount,
            a.LeadConversionRatePercent,
            a.OpenOpportunitiesCount,
            a.WonOpportunitiesCount,
            a.LostOpportunitiesCount,
            a.WinRatePercent,
            a.TotalWonValue,
            a.TotalCompletedPaymentsCollected,
            a.CompletedFollowUpsCount,
            a.OverdueFollowUpsCount,
            a.CompletedViewingsCount)).ToList();

    private static PropertyInventoryCsvInput MapPropertyInventoryCsv(PropertyInventoryReportDto dto) => new(
        dto.TotalActiveProperties,
        dto.ArchivedPropertiesCount,
        dto.PendingReviewCount,
        dto.PublishedCount,
        dto.TotalInventoryValue,
        dto.PublishedInventoryValue,
        dto.AveragePropertyPrice,
        MapCategories(dto.ByListingStatus),
        MapCategories(dto.ByPropertyType));

    private static LeadsCustomersCsvInput MapLeadsCustomersCsv(LeadsCustomersReportDto dto) => new(
        dto.TotalActiveLeads,
        dto.ConvertedLeadsCount,
        dto.UnconvertedLeadsCount,
        dto.ConversionRatePercent,
        dto.BuyerLeadsCount,
        dto.SellerLeadsCount,
        dto.TotalCustomersCount,
        dto.ActiveCustomersCount,
        dto.InactiveCustomersCount,
        dto.BuyerCustomersCount,
        dto.SellerCustomersCount,
        dto.AverageDaysToConvert,
        MapCategories(dto.ByLeadStatus),
        MapCategories(dto.ByLeadType),
        MapLeadSources(dto.ByLeadSource),
        dto.MonthlyTrend.Select(m => new MonthlyLeadTrendPoint(
            m.MonthKey,
            m.Label,
            m.NewLeadsCount,
            m.ConvertedCount)).ToList(),
        new CustomerRetentionCsvInput(
            dto.CustomerRetention.MetricLabel,
            dto.CustomerRetention.FormulaDescription,
            dto.CustomerRetention.PeriodStart,
            dto.CustomerRetention.PeriodEnd,
            dto.CustomerRetention.IsDefaultPeriod,
            dto.CustomerRetention.CustomersAtPeriodStart,
            dto.CustomerRetention.NewCustomersInPeriod,
            dto.CustomerRetention.RetainedCustomersCount,
            dto.CustomerRetention.RetentionRatePercent,
            dto.CustomerRetention.HasSufficientBaseline,
            dto.CustomerRetention.CustomersWithCompletedBusinessCount,
            dto.CustomerRetention.RepeatCustomersCount,
            dto.CustomerRetention.RepeatCustomerRatePercent));

    private static SalesPerformanceCsvInput MapSalesPerformanceCsv(SalesPerformanceReportDto dto) => new(
        dto.TotalActiveOpportunities,
        dto.OpenOpportunitiesCount,
        dto.WonOpportunitiesCount,
        dto.LostOpportunitiesCount,
        dto.CancelledOpportunitiesCount,
        dto.WinRatePercent,
        dto.TotalOpenPipelineValue,
        dto.TotalWonValue,
        dto.AverageWonDealValue,
        dto.AcceptedOffersCount,
        dto.AverageAcceptedOfferAmount,
        dto.TotalCompletedPaymentsCollected,
        dto.CollectionRatePercent,
        MapCategories(dto.ByStage),
        MapMonthlyWon(dto.MonthlyWonSales));

    private static AgentPerformanceCsvInput MapAgentPerformanceCsv(AgentPerformanceReportDto dto) => new(
        dto.AgentCount,
        dto.TotalWonValue,
        dto.TotalPaymentsCollected,
        dto.TotalConvertedCustomers,
        MapAgents(dto.Agents));

    private static ActivityCsvInput MapActivityCsv(ActivityReportDto dto) => new(
        dto.TotalFollowUps,
        dto.PendingFollowUpsCount,
        dto.CompletedFollowUpsCount,
        dto.CancelledFollowUpsCount,
        dto.OverdueFollowUpsCount,
        dto.FollowUpCompletionRatePercent,
        dto.TotalViewingAppointments,
        dto.ScheduledViewingsCount,
        dto.ConfirmedViewingsCount,
        dto.CompletedViewingsCount,
        dto.CancelledViewingsCount,
        dto.NoShowViewingsCount,
        dto.ViewingCompletionRatePercent,
        dto.ViewingNoShowRatePercent,
        dto.TotalInteractionsCount,
        MapCategories(dto.ByFollowUpStatus),
        MapCategories(dto.ByAppointmentStatus),
        MapCategories(dto.ByInteractionType));

    private static OverviewCsvInput MapOverviewCsv(ReportsOverviewDto dto) => new(
        MapPropertyInventoryCsv(dto.PropertyInventory),
        MapLeadsCustomersCsv(dto.LeadsAndCustomers),
        MapSalesPerformanceCsv(dto.SalesPerformance),
        MapAgentPerformanceCsv(dto.AgentPerformance),
        MapActivityCsv(dto.ActivitySummary));

    private static string FormatEnumLabel(string? raw) => ReportGraphAnalytics.FormatEnumLabel(raw);

    private void UpdateSubtitle()
    {
        var company = _api.Session.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _api.Session.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _api.Session.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;
        string dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : dbId.HasValue ? $"Database {dbId.Value}" : "Tenant Database";

        string scope = IsAdmin
            ? "Company-wide BI analytics & agent scorecards"
            : "Personal portfolio analytics & performance metrics";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scope}";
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
        if (!_isInitialized || _layingOutCanvas || IsDisposed)
        {
            return;
        }

        int hostWidth = _viewport.ClientSize.Width;
        int hostHeight = _viewport.ClientSize.Height;
        if (hostWidth <= 0 || hostHeight <= 0)
        {
            return;
        }

        _layingOutCanvas = true;
        try
        {
            if (_canvas.Width != hostWidth) _canvas.Width = hostWidth;

            int pad = this.Px(Theme.Spacing.Page);
            int width = Math.Max(this.Px(580), hostWidth - pad * 2);

            int btnH = this.Px(38);
            int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 104);
            int exportW = GridStyler.MeasureButtonWidth(this, _btnExportCsv, 118);

            _btnRefresh.Bounds = new Rectangle(pad + width - refreshW, pad + (this.Px(64) - btnH) / 2, refreshW, btnH);
            _btnExportCsv.Bounds = new Rectangle(_btnRefresh.Left - this.Px(8) - exportW, _btnRefresh.Top, exportW, btnH);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(240), _btnExportCsv.Left - pad - this.Px(12)), this.Px(64));

            int y = _pageTitle.Bottom + this.Px(12);
            LayoutFilterCard(pad, y, width);
            y = _filterCard.Bottom + this.Px(12);

            if (_banner.Visible)
            {
                var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _lblBanner.Font = bannerFont;
                int retryW = _btnRetry.Visible ? this.Px(84) : 0;
                int textW = Math.Max(this.Px(160), width - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0));
                int bannerH = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, bannerFont, textW, this.Px(40), verticalPadding: 14);
                _banner.Bounds = new Rectangle(pad, y, width, bannerH);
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

                y = _banner.Bottom + this.Px(12);
            }

            int kpiH = this.Px(122);
            _kpiTable.Bounds = new Rectangle(pad, y, width, kpiH);
            y = _kpiTable.Bottom + this.Px(14);

            int gap = this.Px(14);
            int halfW = Math.Max(this.Px(260), (width - gap) / 2);
            int cardHeaderPx = this.Px(Theme.Metrics.CardHeader);
            int cardBottomPx = this.Px(Theme.Metrics.CardBottomInset);
            bool twoColumns = width >= this.Px(720);

            if (_retentionCard.Visible)
            {
                int retentionInset = this.Px(Theme.Metrics.CardInset);
                int retentionInnerW = Math.Max(this.Px(220), width - retentionInset * 2);
                int retCtrlH = this.Px(GridStyler.ControlHeight);
                int retBtnH = this.Px(GridStyler.ToolbarButtonHeight);
                int smallGap = this.Px(8);

                var smallFont = Theme.GetFont(ThemeFont.Small, this);
                var bodyFont = Theme.GetFont(ThemeFont.Body, this);
                var bodySemiboldFont = Theme.GetFont(ThemeFont.BodySemibold, this);
                var rateFont = Theme.GetFont(ThemeFont.KpiValue, this);

                _lblRetentionPeriodCaption.Font = smallFont;
                _cmbRetentionPeriod.Font = bodyFont;
                _lblRetentionStart.Font = smallFont;
                _dtpRetentionStart.Font = bodyFont;
                _lblRetentionEnd.Font = smallFont;
                _dtpRetentionEnd.Font = bodyFont;
                _lblRetentionStatus.Font = smallFont;
                _lblRetentionRate.Font = rateFont;
                _lblRetentionCount.Font = bodySemiboldFont;
                _lblRetentionSecondary.Font = bodyFont;
                _lblRetentionSource.Font = smallFont;
                _lnkRetentionHow.Font = smallFont;
                _lblRetentionExplain.Font = smallFont;

                int cy = cardHeaderPx + this.Px(4);

                // 1. Reporting period selector row (+ optional inline custom date range)
                int captionW = this.Px(106);
                int presetW = this.Px(162);
                int rowTop = cy;
                _lblRetentionPeriodCaption.Bounds = new Rectangle(retentionInset, rowTop + (retBtnH - retCtrlH) / 2, captionW, retCtrlH);
                _cmbRetentionPeriod.Bounds = new Rectangle(_lblRetentionPeriodCaption.Right + this.Px(4), _lblRetentionPeriodCaption.Top, presetW, retCtrlH);
                cy = rowTop + retBtnH;

                if (_dtpRetentionStart.Visible)
                {
                    int startLblW = this.Px(36);
                    int endLblW = this.Px(32);
                    int pickerW = this.Px(116);
                    int applyW = GridStyler.MeasureButtonWidth(this, _btnRetentionApply, 78);
                    int customGroupW = startLblW + pickerW + endLblW + pickerW + applyW + smallGap * 3;

                    int cx = _cmbRetentionPeriod.Right + this.Px(12);
                    int cyCustom = rowTop;
                    if (cx + customGroupW > retentionInset + retentionInnerW)
                    {
                        cx = retentionInset;
                        cyCustom = cy + this.Px(8);
                    }

                    int pickerTop = cyCustom + (retBtnH - retCtrlH) / 2;
                    _lblRetentionStart.Bounds = new Rectangle(cx, pickerTop, startLblW, retCtrlH);
                    _dtpRetentionStart.Bounds = new Rectangle(_lblRetentionStart.Right + this.Px(2), pickerTop, pickerW, retCtrlH);
                    _lblRetentionEnd.Bounds = new Rectangle(_dtpRetentionStart.Right + smallGap, pickerTop, endLblW, retCtrlH);
                    _dtpRetentionEnd.Bounds = new Rectangle(_lblRetentionEnd.Right + this.Px(2), pickerTop, pickerW, retCtrlH);
                    _btnRetentionApply.Bounds = new Rectangle(_dtpRetentionEnd.Right + smallGap, cyCustom, applyW, retBtnH);
                    cy = Math.Max(cy, cyCustom + retBtnH);
                }

                if (_lblRetentionStatus.Visible)
                {
                    cy += this.Px(6);
                    int retryW = _btnRetentionRetry.Visible ? GridStyler.MeasureButtonWidth(this, _btnRetentionRetry, 76) : 0;
                    int statusTextW = _btnRetentionRetry.Visible
                        ? Math.Max(this.Px(120), retentionInnerW - retryW - smallGap)
                        : retentionInnerW;
                    int statusH = LeadDialogHelper.MeasureHeight(this, _lblRetentionStatus.Text, smallFont, statusTextW, this.Px(22), verticalPadding: 4);
                    _lblRetentionStatus.Bounds = new Rectangle(retentionInset, cy, statusTextW, statusH);
                    if (_btnRetentionRetry.Visible)
                    {
                        int retryH = this.Px(28);
                        _btnRetentionRetry.Bounds = new Rectangle(retentionInset + retentionInnerW - retryW, cy + Math.Max(0, (statusH - retryH) / 2), retryW, retryH);
                        cy = Math.Max(_lblRetentionStatus.Bottom, _btnRetentionRetry.Bottom);
                    }
                    else
                    {
                        cy = _lblRetentionStatus.Bottom;
                    }
                }

                // 2. Hero percentage, retained cohort count, and green progress indicator
                cy += this.Px(12);
                int rateH = this.Px(40);
                _lblRetentionRate.Bounds = new Rectangle(retentionInset, cy, retentionInnerW, rateH);
                cy = _lblRetentionRate.Bottom + this.Px(2);

                int countH = LeadDialogHelper.MeasureHeight(this, _lblRetentionCount.Text, bodySemiboldFont, retentionInnerW, this.Px(22), verticalPadding: 2);
                _lblRetentionCount.Bounds = new Rectangle(retentionInset, cy, retentionInnerW, countH);
                cy = _lblRetentionCount.Bottom + this.Px(10);

                int progressH = this.Px(8);
                int progressW = Math.Min(retentionInnerW, this.Px(440));
                _retentionProgressBar.Bounds = new Rectangle(retentionInset, cy, progressW, progressH);
                cy = _retentionProgressBar.Bottom + this.Px(12);

                // 3. Secondary metrics (New Customers & Repeat Customer Rate)
                if (!string.IsNullOrEmpty(_lblRetentionSecondary.Text))
                {
                    int secH = LeadDialogHelper.MeasureHeight(this, _lblRetentionSecondary.Text, bodyFont, retentionInnerW, this.Px(20), verticalPadding: 2);
                    _lblRetentionSecondary.Bounds = new Rectangle(retentionInset, cy, retentionInnerW, secH);
                    _lblRetentionSecondary.Visible = true;
                    cy = _lblRetentionSecondary.Bottom + this.Px(10);
                }
                else
                {
                    _lblRetentionSecondary.Visible = false;
                }

                // 4. Compact data source + collapsible "How is this calculated?" toggle
                int sourceW = TextRenderer.MeasureText(_lblRetentionSource.Text, smallFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                int linkW = TextRenderer.MeasureText(_lnkRetentionHow.Text, smallFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + this.Px(8);
                int footerRowH = this.Px(20);
                if (sourceW + this.Px(12) + linkW <= retentionInnerW)
                {
                    _lblRetentionSource.Bounds = new Rectangle(retentionInset, cy, retentionInnerW - linkW - this.Px(12), footerRowH);
                    _lnkRetentionHow.TextAlign = ContentAlignment.MiddleRight;
                    _lnkRetentionHow.Bounds = new Rectangle(retentionInset + retentionInnerW - linkW, cy, linkW, footerRowH);
                    cy += footerRowH;
                }
                else
                {
                    int srcH = LeadDialogHelper.MeasureHeight(this, _lblRetentionSource.Text, smallFont, retentionInnerW, footerRowH, verticalPadding: 2);
                    _lblRetentionSource.Bounds = new Rectangle(retentionInset, cy, retentionInnerW, srcH);
                    cy += srcH + this.Px(4);
                    _lnkRetentionHow.TextAlign = ContentAlignment.MiddleLeft;
                    _lnkRetentionHow.Bounds = new Rectangle(retentionInset, cy, Math.Min(retentionInnerW, linkW), footerRowH);
                    cy += footerRowH;
                }

                if (_retentionExplainPanel.Visible)
                {
                    cy += this.Px(8);
                    int padL = this.Px(12);
                    int padR = this.Px(10);
                    int padY = this.Px(8);
                    int expTextW = Math.Max(this.Px(160), retentionInnerW - padL - padR);
                    int expH = LeadDialogHelper.MeasureHeight(this, _lblRetentionExplain.Text, smallFont, expTextW, this.Px(20), verticalPadding: 4);
                    _lblRetentionExplain.Bounds = new Rectangle(padL, padY, expTextW, expH);
                    _retentionExplainPanel.Bounds = new Rectangle(retentionInset, cy, retentionInnerW, expH + padY * 2);
                    cy = _retentionExplainPanel.Bottom;
                }

                _retentionCard.Bounds = new Rectangle(pad, y, width, cy + cardBottomPx);
                y = _retentionCard.Bottom + gap;
            }

            int secondaryNaturalH = _secondaryDoughnutChart.Visible
                ? _secondaryDoughnutChart.NaturalHeight
                : _secondaryBarChart.NaturalHeight;

            if (_overviewCard4.Visible)
            {
                int row1H = Math.Max(this.Px(290), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                int row2H = Math.Max(this.Px(260), Math.Max(_secondaryBarChart.NaturalHeight, _overviewBarChart4.NaturalHeight) + cardHeaderPx + cardBottomPx);
                int row3H = Math.Max(this.Px(250), Math.Max(_overviewBarChart5.NaturalHeight, _overviewDoughnutChart6.NaturalHeight) + cardHeaderPx + cardBottomPx);

                if (twoColumns)
                {
                    _trendCard.Bounds = new Rectangle(pad, y, halfW, row1H);
                    _salesBarChart.Bounds = _trendCard.DisplayRectangle;
                    _primaryChartCard.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, row1H);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                    y = _primaryChartCard.Bottom + gap;

                    _secondaryChartCard.Bounds = new Rectangle(pad, y, halfW, row2H);
                    _secondaryBarChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    _secondaryDoughnutChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    _overviewCard4.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, row2H);
                    _overviewBarChart4.Bounds = _overviewCard4.DisplayRectangle;
                    y = _overviewCard4.Bottom + gap;

                    _overviewCard5.Bounds = new Rectangle(pad, y, halfW, row3H);
                    _overviewBarChart5.Bounds = _overviewCard5.DisplayRectangle;
                    _overviewCard6.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, row3H);
                    _overviewDoughnutChart6.Bounds = _overviewCard6.DisplayRectangle;
                    y = _overviewCard6.Bottom + gap;
                }
                else
                {
                    _trendCard.Bounds = new Rectangle(pad, y, width, this.Px(290));
                    _salesBarChart.Bounds = _trendCard.DisplayRectangle;
                    y = _trendCard.Bottom + gap;

                    int p1H = Math.Max(this.Px(240), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _primaryChartCard.Bounds = new Rectangle(pad, y, width, p1H);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                    y = _primaryChartCard.Bottom + gap;

                    int s1H = Math.Max(this.Px(230), secondaryNaturalH + cardHeaderPx + cardBottomPx);
                    _secondaryChartCard.Bounds = new Rectangle(pad, y, width, s1H);
                    _secondaryBarChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    _secondaryDoughnutChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    y = _secondaryChartCard.Bottom + gap;

                    int o4H = Math.Max(this.Px(230), _overviewBarChart4.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _overviewCard4.Bounds = new Rectangle(pad, y, width, o4H);
                    _overviewBarChart4.Bounds = _overviewCard4.DisplayRectangle;
                    y = _overviewCard4.Bottom + gap;

                    int o5H = Math.Max(this.Px(230), _overviewBarChart5.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _overviewCard5.Bounds = new Rectangle(pad, y, width, o5H);
                    _overviewBarChart5.Bounds = _overviewCard5.DisplayRectangle;
                    y = _overviewCard5.Bottom + gap;

                    int o6H = Math.Max(this.Px(250), _overviewDoughnutChart6.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _overviewCard6.Bounds = new Rectangle(pad, y, width, o6H);
                    _overviewDoughnutChart6.Bounds = _overviewCard6.DisplayRectangle;
                    y = _overviewCard6.Bottom + gap;
                }
            }
            else if (_trendCard.Visible && _secondaryChartCard.Visible)
            {
                int chartH = Math.Max(this.Px(290), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                _trendCard.Bounds = new Rectangle(pad, y, halfW, chartH);
                _salesBarChart.Bounds = _trendCard.DisplayRectangle;

                _primaryChartCard.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, chartH);
                _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                y = _primaryChartCard.Bottom + gap;

                int secH = Math.Max(this.Px(220), secondaryNaturalH + cardHeaderPx + cardBottomPx);
                _secondaryChartCard.Bounds = new Rectangle(pad, y, width, secH);
                _secondaryBarChart.Bounds = _secondaryChartCard.DisplayRectangle;
                _secondaryDoughnutChart.Bounds = _secondaryChartCard.DisplayRectangle;
                y = _secondaryChartCard.Bottom + gap;
            }
            else if (_trendCard.Visible)
            {
                if (twoColumns)
                {
                    int chartH = Math.Max(this.Px(290), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _trendCard.Bounds = new Rectangle(pad, y, halfW, chartH);
                    _salesBarChart.Bounds = _trendCard.DisplayRectangle;

                    _primaryChartCard.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, chartH);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                    y = _primaryChartCard.Bottom + gap;
                }
                else
                {
                    _trendCard.Bounds = new Rectangle(pad, y, width, this.Px(290));
                    _salesBarChart.Bounds = _trendCard.DisplayRectangle;
                    y = _trendCard.Bottom + gap;

                    int chartH = Math.Max(this.Px(240), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _primaryChartCard.Bounds = new Rectangle(pad, y, width, chartH);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                    y = _primaryChartCard.Bottom + gap;
                }
            }
            else if (_secondaryChartCard.Visible)
            {
                if (twoColumns)
                {
                    int rowChartH = Math.Max(
                        this.Px(250),
                        Math.Max(_primaryBarChart.NaturalHeight, secondaryNaturalH) + cardHeaderPx + cardBottomPx);

                    _primaryChartCard.Bounds = new Rectangle(pad, y, halfW, rowChartH);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;

                    _secondaryChartCard.Bounds = new Rectangle(pad + halfW + gap, y, width - halfW - gap, rowChartH);
                    _secondaryBarChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    _secondaryDoughnutChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    y = _secondaryChartCard.Bottom + gap;
                }
                else
                {
                    int primH = Math.Max(this.Px(230), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                    _primaryChartCard.Bounds = new Rectangle(pad, y, width, primH);
                    _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                    y = _primaryChartCard.Bottom + gap;

                    int secH = Math.Max(this.Px(230), secondaryNaturalH + cardHeaderPx + cardBottomPx);
                    _secondaryChartCard.Bounds = new Rectangle(pad, y, width, secH);
                    _secondaryBarChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    _secondaryDoughnutChart.Bounds = _secondaryChartCard.DisplayRectangle;
                    y = _secondaryChartCard.Bottom + gap;
                }
            }
            else
            {
                int chartH = Math.Max(this.Px(220), _primaryBarChart.NaturalHeight + cardHeaderPx + cardBottomPx);
                _primaryChartCard.Bounds = new Rectangle(pad, y, width, chartH);
                _primaryBarChart.Bounds = _primaryChartCard.DisplayRectangle;
                y = _primaryChartCard.Bottom + gap;
            }

            GridStyler.Apply(_grid, this);
            int rowCount = Math.Max(3, Math.Min(12, _grid.Rows.Count));
            int gridH = _grid.ColumnHeadersHeight + rowCount * _grid.RowTemplate.Height + this.Px(18);
            gridH = Math.Max(this.Px(220), gridH);

            int cardHeader = this.Px(Theme.Metrics.CardHeader);
            int cardBottom = this.Px(Theme.Metrics.CardBottomInset);
            _tableCard.Bounds = new Rectangle(pad, y, width, cardHeader + gridH + cardBottom);
            _grid.Bounds = _tableCard.DisplayRectangle;
            if (_currentColumnSpecs.Length > 0)
            {
                GridStyler.ApplyResponsiveColumns(_grid, this, _currentColumnSpecs);
            }

            _lblTableEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
            _lblTableEmpty.Bounds = new Rectangle(
                _grid.Left + this.Px(12),
                _grid.Top + _grid.ColumnHeadersHeight + this.Px(8),
                Math.Max(this.Px(120), _grid.Width - this.Px(24)),
                Math.Max(this.Px(40), _grid.Height - _grid.ColumnHeadersHeight - this.Px(16)));
            if (_lblTableEmpty.Visible) _lblTableEmpty.BringToFront();

            int totalCanvasHeight = _tableCard.Bottom + pad;
            if (_canvas.Height != totalCanvasHeight) _canvas.Height = totalCanvasHeight;

            UpdateScrollRange();
        }
        finally
        {
            _layingOutCanvas = false;
        }
    }

    private void LayoutFilterCard(int left, int top, int width)
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        _lblDateRange.Font = smallFont;
        _cmbDatePreset.Font = bodyFont;
        _dtpFrom.Font = bodyFont;
        _dtpTo.Font = bodyFont;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;
        _cmbDetailFilter1.Font = bodyFont;
        _cmbDetailFilter2.Font = bodyFont;
        _lblGeneratedAt.Font = smallFont;

        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int innerW = Math.Max(this.Px(300), width - inset * 2);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int ctrlH = this.Px(GridStyler.ControlHeight);
        int gap = this.Px(GridStyler.ToolbarGap);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);

        _sectionStrip.Bounds = new Rectangle(inset, headerH, innerW, btnH);
        int sx = 0;
        foreach (var btn in _sectionButtons.Values)
        {
            int w = GridStyler.MeasureButtonWidth(this, btn, 92);
            btn.Bounds = new Rectangle(sx, 0, w, btnH);
            sx += w + this.Px(6);
        }

        int row2Y = _sectionStrip.Bottom + rowGap;
        int lblW = this.Px(52);
        int presetW = this.Px(136);
        int dateW = this.Px(114);
        int agentW = _cmbAgentFilter is not null ? this.Px(172) : 0;

        _lblDateRange.Bounds = new Rectangle(inset, row2Y + (btnH - ctrlH) / 2, lblW, ctrlH);
        _cmbDatePreset.Bounds = new Rectangle(_lblDateRange.Right + this.Px(4), _lblDateRange.Top, presetW, ctrlH);
        _dtpFrom.Bounds = new Rectangle(_cmbDatePreset.Right + gap, _lblDateRange.Top, dateW, ctrlH);
        _dtpTo.Bounds = new Rectangle(_dtpFrom.Right + gap, _lblDateRange.Top, dateW, ctrlH);

        int nextX = _dtpTo.Right + gap;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Bounds = new Rectangle(nextX, _lblDateRange.Top, agentW, ctrlH);
            nextX = _cmbAgentFilter.Right + gap;
        }

        int rowBottom = row2Y + btnH;
        int filterW = this.Px(164);

        if (_cmbDetailFilter1.Visible || _cmbDetailFilter2.Visible)
        {
            int row3Y = rowBottom + rowGap;
            int fx = inset;
            if (_cmbDetailFilter1.Visible)
            {
                _cmbDetailFilter1.Bounds = new Rectangle(fx, row3Y + (btnH - ctrlH) / 2, filterW, ctrlH);
                fx = _cmbDetailFilter1.Right + gap;
            }

            if (_cmbDetailFilter2.Visible)
            {
                _cmbDetailFilter2.Bounds = new Rectangle(fx, row3Y + (btnH - ctrlH) / 2, filterW, ctrlH);
                fx = _cmbDetailFilter2.Right + gap;
            }

            int applyW = GridStyler.MeasureButtonWidth(this, _btnApply, 108);
            int resetW = GridStyler.MeasureButtonWidth(this, _btnReset, 78);
            _btnReset.Bounds = new Rectangle(inset + innerW - resetW, row3Y, resetW, btnH);
            _btnApply.Bounds = new Rectangle(_btnReset.Left - gap - applyW, row3Y, applyW, btnH);
            _lblGeneratedAt.Bounds = new Rectangle(fx, row3Y, Math.Max(this.Px(120), _btnApply.Left - fx - gap), btnH);
            rowBottom = row3Y + btnH;
        }
        else
        {
            int applyW = GridStyler.MeasureButtonWidth(this, _btnApply, 108);
            int resetW = GridStyler.MeasureButtonWidth(this, _btnReset, 78);
            int neededRight = applyW + gap + resetW;
            if (nextX + neededRight <= inset + innerW)
            {
                _btnReset.Bounds = new Rectangle(inset + innerW - resetW, row2Y, resetW, btnH);
                _btnApply.Bounds = new Rectangle(_btnReset.Left - gap - applyW, row2Y, applyW, btnH);
                int row3Y = rowBottom + rowGap;
                _lblGeneratedAt.Bounds = new Rectangle(inset, row3Y, innerW, this.Px(22));
                rowBottom = row3Y + this.Px(22);
            }
            else
            {
                int row3Y = rowBottom + rowGap;
                _btnReset.Bounds = new Rectangle(inset + innerW - resetW, row3Y, resetW, btnH);
                _btnApply.Bounds = new Rectangle(_btnReset.Left - gap - applyW, row3Y, applyW, btnH);
                _lblGeneratedAt.Bounds = new Rectangle(inset, row3Y, Math.Max(this.Px(120), _btnApply.Left - inset - gap), btnH);
                rowBottom = row3Y + btnH;
            }
        }

        _filterCard.Bounds = new Rectangle(left, top, width, rowBottom + this.Px(Theme.Metrics.CardBottomInset));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _retentionCts?.Cancel();
            _retentionCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class RetentionProgressBar : Control
    {
        private decimal _percent;
        private bool _hasBaseline;

        public RetentionProgressBar()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            DoubleBuffered = true;
            TabStop = false;
            BackColor = Theme.White;
            AccessibleRole = AccessibleRole.ProgressBar;
            AccessibleName = "Customer retention rate progress";
        }

        public void SetValue(decimal percent, bool hasBaseline)
        {
            decimal clamped = hasBaseline ? Math.Clamp(percent, 0m, 100m) : 0m;
            if (_percent == clamped && _hasBaseline == hasBaseline)
            {
                return;
            }

            _percent = clamped;
            _hasBaseline = hasBaseline;
            AccessibleDescription = hasBaseline ? $"{clamped:0.##}%" : "N/A";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }

            var g = e.Graphics;
            GraphicsQuality.Apply(g);

            float radius = Height / 2f;
            var trackRect = new RectangleF(0, 0, Width, Height);
            Shapes.FillRounded(g, trackRect, radius, Theme.Divider);

            if (_hasBaseline && _percent > 0m)
            {
                float fillW = Math.Max(Height, Width * (float)(_percent / 100m));
                fillW = Math.Min(Width, fillW);
                Shapes.FillRounded(g, new RectangleF(0, 0, fillW, Height), radius, Theme.PositiveDelta);
            }
        }
    }
}

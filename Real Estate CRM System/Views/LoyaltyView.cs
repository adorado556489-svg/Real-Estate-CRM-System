using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Workspace page for Loyalty Tier Benefits, Promotional Campaigns, Redemptions Ledger,
/// and Admin-only Tier Threshold Configuration / Recalculation.
/// </summary>
public sealed class LoyaltyView : UserControl, IScrollHost
{
    private enum BannerKind { Info, Success, Error }

    private static readonly GridColumnSpec[] BenefitColumns =
    [
        new("BenefitCode", 118, 96f),
        new("Tier", 148, 108f),
        new("HigherTiers", 118, 98f),
        new("Title", 220, 175f),
        new("Category", 160, 128f),
        new("Limit", 140, 112f),
        new("Window", 190, 150f),
        new("Order", 64, 54f),
        new("Status", 104, 86f),
    ];

    private static readonly GridColumnSpec[] PromotionColumns =
    [
        new("PromotionCode", 122, 96f),
        new("Title", 210, 168f),
        new("Category", 145, 115f),
        new("Audience", 180, 142f),
        new("Window", 195, 155f),
        new("Usage", 120, 96f),
        new("PerCust", 100, 82f),
        new("Status", 104, 86f),
    ];

    private static readonly GridColumnSpec[] RedemptionColumns =
    [
        new("RedemptionCode", 136, 108f),
        new("Customer", 180, 145f),
        new("SourceType", 132, 106f),
        new("OfferTitle", 210, 168f),
        new("TierSnapshot", 148, 108f),
        new("Status", 108, 88f),
        new("Recorded", 170, 138f),
        new("Fulfilled", 170, 138f),
        new("Notes", 185, 145f),
    ];

    private static readonly GridColumnSpec[] TierColumns =
    [
        new("TierCode", 150, 110f),
        new("TierName", 150, 120f),
        new("Rank", 72, 60f),
        new("MinPurchases", 155, 125f),
        new("MinValue", 185, 150f),
        new("Status", 104, 86f),
        new("Updated", 170, 140f),
    ];

    private readonly LoyaltyController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly BufferedPanel _tabStrip = new();
    private readonly SecondaryButton _btnTabBenefits;
    private readonly SecondaryButton _btnTabPromotions;
    private readonly SecondaryButton _btnTabRedemptions;
    private readonly SecondaryButton _btnTabTiers;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbFilter1;
    private readonly ComboBox _cmbFilter2;
    private readonly ComboBox _cmbFilter3;
    private readonly CheckBox _chkToggleFilter;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly PrimaryButton _btnPrimaryAction;
    private readonly SecondaryButton _btnSecondaryAction1;
    private readonly SecondaryButton _btnSecondaryAction2;
    private readonly SecondaryButton _btnSecondaryAction3;
    private readonly SecondaryButton _btnDangerAction;
    private readonly Control[] _actionButtons;

    private readonly Panel _banner = new();
    private readonly Label _lblBanner = new();
    private readonly SecondaryButton _btnRetry;

    private readonly Label _lblTierSummaryBanner = new();
    private readonly BufferedPanel _tierBreakdownPanel = new() { Visible = false, BackColor = Theme.White };
    private readonly DataGridView _grid = new();
    private readonly Label _lblEmptyState = new();

    private readonly BufferedPanel _paginationPanel = new();
    private readonly Label _lblPageSummary = new();
    private readonly SecondaryButton _btnPrevPage;
    private readonly SecondaryButton _btnNextPage;

    private int _activeTab;
    private int _promoPage = 1;
    private int _redemptionPage = 1;
    private bool _isLoading;
    private bool _hasError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private List<LoyaltyTierBenefitDto> _benefits = [];
    private PaginatedPromotionsResponseDto? _promotionsPage;
    private List<PromotionDto> _promotions = [];
    private PaginatedRedemptionsResponseDto? _redemptionsPage;
    private List<CustomerBenefitRedemptionDto> _redemptions = [];
    private List<LoyaltyTierConfigDto> _tiers = [];
    private CustomerLoyaltySummaryResponseDto? _summary;

    public LoyaltyView(CrmApiClient api)
        : this(new LoyaltyController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public LoyaltyView(LoyaltyController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 320 };
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            await ResetAndLoadAsync();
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
            _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

            _canvas.Location = Point.Empty;
            _canvas.BackColor = Theme.Canvas;
            _canvas.Layout += (_, _) => LayoutCanvas();

            _pageTitle = new PageTitle
            {
                Title = "Loyalty & Promotions",
                Subtitle = _controller.BuildHeaderSubtitle(),
            };

            _tabStrip.BackColor = Theme.Canvas;
            _btnTabBenefits = new SecondaryButton { Text = "Loyalty Benefits" };
            _btnTabBenefits.Click += async (_, _) => await SwitchTabAsync(0);

            _btnTabPromotions = new SecondaryButton { Text = "Promotions" };
            _btnTabPromotions.Click += async (_, _) => await SwitchTabAsync(1);

            _btnTabRedemptions = new SecondaryButton { Text = "Redemptions" };
            _btnTabRedemptions.Click += async (_, _) => await SwitchTabAsync(2);

            _btnTabTiers = new SecondaryButton { Text = "Tier Config & Summary", Visible = _controller.CanManageTierConfig };
            _btnTabTiers.Click += async (_, _) => await SwitchTabAsync(3);

            _tabStrip.Controls.AddRange([_btnTabBenefits, _btnTabPromotions, _btnTabRedemptions, _btnTabTiers]);

            _card = new CardPanel
            {
                Title = "Loyalty Benefits Catalog",
                Subtitle = _controller.CanManageCatalogs
                    ? "Manage tier benefits, cumulative inheritance, limits, and active availability."
                    : "Browse active loyalty benefits available to qualifying buyer tiers.",
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search benefits...",
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _txtSearch.TextChanged += (_, _) =>
            {
                if (_isSyncingFilters) return;
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            };

            _cmbFilter1 = CreateDropdown();
            _cmbFilter1.SelectedIndexChanged += async (_, _) => { if (!_isSyncingFilters) await ResetAndLoadAsync(); };

            _cmbFilter2 = CreateDropdown();
            _cmbFilter2.SelectedIndexChanged += async (_, _) => { if (!_isSyncingFilters) await ResetAndLoadAsync(); };

            _cmbFilter3 = CreateDropdown();
            _cmbFilter3.SelectedIndexChanged += async (_, _) => { if (!_isSyncingFilters) await ResetAndLoadAsync(); };

            _chkToggleFilter = new CheckBox
            {
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                Text = "Include inactive",
            };
            _chkToggleFilter.CheckedChanged += async (_, _) => { if (!_isSyncingFilters) await ResetAndLoadAsync(); };

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await LoadActiveTabAsync();

            _actionPanel = new BufferedPanel
            {
                BackColor = Theme.White,
                Padding = new Padding(
                    this.Px(GridStyler.ActionStripPadX),
                    this.Px(GridStyler.ActionStripPadY),
                    this.Px(GridStyler.ActionStripPadX),
                    this.Px(GridStyler.ActionStripPadY)),
            };
            _actionPanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _actionPanel);

            _lblActionHint = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                BackColor = Theme.SurfaceSubtle,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
            };

            _btnPrimaryAction = new PrimaryButton { Text = "+ New Benefit" };
            _btnPrimaryAction.Click += async (_, _) => await HandlePrimaryActionAsync();

            _btnSecondaryAction1 = new SecondaryButton { Text = "Edit" };
            _btnSecondaryAction1.Click += async (_, _) => await HandleSecondaryAction1Async();

            _btnSecondaryAction2 = new SecondaryButton { Text = "Activate" };
            _btnSecondaryAction2.Click += async (_, _) => await HandleSecondaryAction2Async();

            _btnSecondaryAction3 = new SecondaryButton { Text = "Pause" };
            _btnSecondaryAction3.Click += async (_, _) => await HandleSecondaryAction3Async();

            _btnDangerAction = new SecondaryButton { Text = "Void", Danger = true };
            _btnDangerAction.Click += async (_, _) => await HandleDangerActionAsync();

            _actionButtons = [_btnPrimaryAction, _btnSecondaryAction1, _btnSecondaryAction2, _btnSecondaryAction3, _btnDangerAction];
            _actionPanel.Controls.Add(_lblActionHint);
            _actionPanel.Controls.AddRange(_actionButtons);

            _banner.Visible = false;
            _banner.Padding = new Padding(12, 8, 12, 8);
            _lblBanner.AutoSize = false;
            _lblBanner.TextAlign = ContentAlignment.MiddleLeft;
            _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
            _btnRetry.Click += async (_, _) => await LoadActiveTabAsync();
            _banner.Controls.AddRange([_lblBanner, _btnRetry]);

            _lblTierSummaryBanner.Visible = false;
            _lblTierSummaryBanner.AutoSize = false;
            _lblTierSummaryBanner.BackColor = Theme.SurfaceSubtle;
            _lblTierSummaryBanner.ForeColor = Theme.TextPrimary;
            _lblTierSummaryBanner.Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8));
            _lblTierSummaryBanner.TextAlign = ContentAlignment.MiddleLeft;
            _tierBreakdownPanel.Paint += OnPaintTierBreakdownPanel;

            GridStyler.Apply(_grid, this);
            GridStyler.EnableScrollForwarding(_grid);
            _grid.SelectionChanged += (_, _) => { if (!_isBindingGrid) UpdateActionState(); };
            _grid.CellPainting += OnGridCellPainting;
            _grid.CellDoubleClick += async (_, args) =>
            {
                if (args.RowIndex >= 0) await HandleDoubleClickAsync();
            };

            _lblEmptyState.Visible = false;
            _lblEmptyState.AutoSize = false;
            _lblEmptyState.BackColor = Theme.White;
            _lblEmptyState.ForeColor = Theme.TextSecondary;
            _lblEmptyState.TextAlign = ContentAlignment.MiddleCenter;

            _paginationPanel.BackColor = Theme.White;
            _paginationPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _paginationPanel);

            _lblPageSummary.AutoSize = false;
            _lblPageSummary.AutoEllipsis = true;
            _lblPageSummary.BackColor = Theme.White;
            _lblPageSummary.ForeColor = Theme.TextSecondary;
            _lblPageSummary.TextAlign = ContentAlignment.MiddleLeft;

            _btnPrevPage = new SecondaryButton { Text = "Previous", Glyph = Glyphs.ChevronLeft, Enabled = false };
            _btnPrevPage.Click += async (_, _) => await ChangePageAsync(-1);

            _btnNextPage = new SecondaryButton { Text = "Next", Glyph = Glyphs.ChevronRight, Enabled = false };
            _btnNextPage.Click += async (_, _) => await ChangePageAsync(1);

            _paginationPanel.Controls.AddRange([_lblPageSummary, _btnPrevPage, _btnNextPage]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbFilter1,
                _cmbFilter2,
                _cmbFilter3,
                _chkToggleFilter,
                _btnResetFilters,
                _btnRefresh,
                _actionPanel,
                _banner,
                _lblTierSummaryBanner,
                _tierBreakdownPanel,
                _grid,
                _lblEmptyState,
                _paginationPanel,
            ]);

            _canvas.Controls.AddRange([_pageTitle, _tabStrip, _card]);
            _viewport.Controls.Add(_canvas);
            Controls.AddRange([_viewport, _scrollBar]);

            _isInitialized = true;
            ConfigureTabUi(0);
            SyncCanvasToViewport();
            LayoutCanvas();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private static ComboBox CreateDropdown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Standard,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
        DropDownWidth = 240,
    };

    private static void StyleTabButton(SecondaryButton button, bool active)
    {
        button.Selected = active;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadActiveTabAsync();
        }
    }

    public async Task SwitchTabAsync(int tabIndex)
    {
        if (tabIndex == 3 && !_controller.CanManageTierConfig)
        {
            return;
        }

        if (_activeTab == tabIndex)
        {
            await LoadActiveTabAsync();
            return;
        }

        _activeTab = tabIndex;
        ConfigureTabUi(tabIndex);
        LayoutCanvas();
        await LoadActiveTabAsync();
    }

    private void ConfigureTabUi(int tabIndex)
    {
        _isSyncingFilters = true;
        try
        {
            StyleTabButton(_btnTabBenefits, tabIndex == 0);
            StyleTabButton(_btnTabPromotions, tabIndex == 1);
            StyleTabButton(_btnTabRedemptions, tabIndex == 2);
            StyleTabButton(_btnTabTiers, tabIndex == 3);

            _txtSearch.Text = string.Empty;
            _cmbFilter1.Items.Clear();
            _cmbFilter2.Items.Clear();
            _cmbFilter3.Items.Clear();
            _grid.Columns.Clear();

            if (tabIndex == 0)
            {
                _card.Title = "Loyalty Benefits Catalog";
                _card.Subtitle = _controller.CanManageCatalogs
                    ? "Create, update, and activate non-monetary tier benefits."
                    : "Active loyalty benefits available to qualifying Buyer tiers.";
                _txtSearch.Visible = true;
                _txtSearch.PlaceholderText = "Search benefits by code, title, or description...";
                _cmbFilter1.Visible = true;
                _cmbFilter1.Items.Add(new ComboFilterOption("All Tiers", null));
                foreach (string t in LoyaltyTierCodes.Configurable)
                {
                    _cmbFilter1.Items.Add(new ComboFilterOption(t, t));
                }
                _cmbFilter1.SelectedIndex = 0;

                _cmbFilter2.Visible = true;
                _cmbFilter2.Items.Add(new ComboFilterOption("All Categories", null));
                foreach (string c in LoyaltyBenefitCategories.All)
                {
                    _cmbFilter2.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(c), c));
                }
                _cmbFilter2.SelectedIndex = 0;

                _cmbFilter3.Visible = false;
                _chkToggleFilter.Visible = _controller.CanManageCatalogs;
                _chkToggleFilter.Text = "Include inactive";
                _chkToggleFilter.Checked = false;
                _btnResetFilters.Visible = true;
                _lblTierSummaryBanner.Visible = false;
                _tierBreakdownPanel.Visible = false;
                _paginationPanel.Visible = false;

                _grid.Columns.AddRange(
                    new DataGridViewTextBoxColumn { Name = "BenefitCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Tier", HeaderText = "Tier", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "HigherTiers", HeaderText = "Higher Tiers", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Benefit Title", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Limit", HeaderText = "Redemption Limit", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Window", HeaderText = "Validity Window", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Order", HeaderText = "Order", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", SortMode = DataGridViewColumnSortMode.NotSortable });
            }
            else if (tabIndex == 1)
            {
                _card.Title = "Promotional Campaigns";
                _card.Subtitle = _controller.CanManageCatalogs
                    ? "Create and manage return-buyer, referral, and tier-targeted promotions."
                    : "Browse active promotional campaigns available to eligible buyers.";
                _txtSearch.Visible = true;
                _txtSearch.PlaceholderText = "Search promotions by code, title, or terms...";

                _cmbFilter1.Visible = true;
                if (_controller.CanManageCatalogs)
                {
                    _cmbFilter1.Items.Add(new ComboFilterOption("All Statuses", null));
                    foreach (string s in PromotionStatuses.All)
                    {
                        _cmbFilter1.Items.Add(new ComboFilterOption(s, s));
                    }
                }
                else
                {
                    _cmbFilter1.Items.Add(new ComboFilterOption("Active Only", PromotionStatuses.Active));
                }
                _cmbFilter1.SelectedIndex = 0;

                _cmbFilter2.Visible = true;
                _cmbFilter2.Items.Add(new ComboFilterOption("All Categories", null));
                foreach (string c in PromotionCategories.All)
                {
                    _cmbFilter2.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(c), c));
                }
                _cmbFilter2.SelectedIndex = 0;

                _cmbFilter3.Visible = true;
                _cmbFilter3.Items.Add(new ComboFilterOption("All Audiences", null));
                foreach (string a in PromotionTargetAudiences.All)
                {
                    _cmbFilter3.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(a), a));
                }
                _cmbFilter3.SelectedIndex = 0;

                _chkToggleFilter.Visible = true;
                _chkToggleFilter.Text = "Active window only";
                _chkToggleFilter.Checked = false;
                _btnResetFilters.Visible = true;
                _lblTierSummaryBanner.Visible = false;
                _tierBreakdownPanel.Visible = false;
                _paginationPanel.Visible = true;

                _grid.Columns.AddRange(
                    new DataGridViewTextBoxColumn { Name = "PromotionCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Promotion Title", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Audience", HeaderText = "Target Audience", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Window", HeaderText = "Campaign Window", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Usage", HeaderText = "Global Usage", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "PerCust", HeaderText = "Per Customer", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", SortMode = DataGridViewColumnSortMode.NotSortable });
            }
            else if (tabIndex == 2)
            {
                _card.Title = _controller.IsAdmin ? "Company Redemption Ledger" : "Assigned Customer Redemptions";
                _card.Subtitle = _controller.IsAdmin
                    ? "Track, fulfill, or void recorded benefit and promotion redemptions."
                    : "Review and fulfill benefit or promotion redemptions for your assigned customers.";
                _txtSearch.Visible = true;
                _txtSearch.PlaceholderText = "Search redemption code, customer, offer, or notes...";

                _cmbFilter1.Visible = true;
                _cmbFilter1.Items.Add(new ComboFilterOption("All Sources", null));
                _cmbFilter1.Items.Add(new ComboFilterOption("Loyalty Benefit", RedemptionSourceTypes.LoyaltyBenefit));
                _cmbFilter1.Items.Add(new ComboFilterOption("Promotion", RedemptionSourceTypes.Promotion));
                _cmbFilter1.SelectedIndex = 0;

                _cmbFilter2.Visible = true;
                _cmbFilter2.Items.Add(new ComboFilterOption("All Statuses", null));
                foreach (string s in CustomerBenefitRedemptionStatuses.All)
                {
                    _cmbFilter2.Items.Add(new ComboFilterOption(s, s));
                }
                _cmbFilter2.SelectedIndex = 0;

                _cmbFilter3.Visible = false;
                _chkToggleFilter.Visible = false;
                _btnResetFilters.Visible = true;
                _lblTierSummaryBanner.Visible = false;
                _tierBreakdownPanel.Visible = false;
                _paginationPanel.Visible = true;

                _grid.Columns.AddRange(
                    new DataGridViewTextBoxColumn { Name = "RedemptionCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Customer", HeaderText = "Customer", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "SourceType", HeaderText = "Source Type", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "OfferTitle", HeaderText = "Benefit / Promotion", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "TierSnapshot", HeaderText = "Tier Snapshot", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Recorded", HeaderText = "Recorded", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Fulfilled", HeaderText = "Fulfilled / Voided", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes / Reason", SortMode = DataGridViewColumnSortMode.NotSortable });
            }
            else
            {
                _card.Title = "Loyalty Tier Rules & Summary";
                _card.Subtitle = "Configure Silver, Gold, and Platinum thresholds (AND rules) and monitor company-wide qualification totals.";
                _txtSearch.Visible = false;
                _cmbFilter1.Visible = false;
                _cmbFilter2.Visible = false;
                _cmbFilter3.Visible = false;
                _chkToggleFilter.Visible = false;
                _btnResetFilters.Visible = false;
                _lblTierSummaryBanner.Visible = true;
                _tierBreakdownPanel.Visible = _summary is { TierBreakdown.Count: > 0 };
                _paginationPanel.Visible = false;

                _grid.Columns.AddRange(
                    new DataGridViewTextBoxColumn { Name = "TierCode", HeaderText = "Tier Code", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "TierName", HeaderText = "Display Name", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = "Rank", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "MinPurchases", HeaderText = "Min Completed Purchases", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "MinValue", HeaderText = "Min Verified Transaction Value", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", SortMode = DataGridViewColumnSortMode.NotSortable },
                    new DataGridViewTextBoxColumn { Name = "Updated", HeaderText = "Last Updated", SortMode = DataGridViewColumnSortMode.NotSortable });
            }

            GridStyler.ConfigureAutoDropDownWidth(_cmbFilter1, this);
            GridStyler.ConfigureAutoDropDownWidth(_cmbFilter2, this);
            GridStyler.ConfigureAutoDropDownWidth(_cmbFilter3, this);
            UpdateActionState();
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private async Task ResetFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _txtSearch.Text = string.Empty;
            if (_cmbFilter1.Items.Count > 0) _cmbFilter1.SelectedIndex = 0;
            if (_cmbFilter2.Items.Count > 0) _cmbFilter2.SelectedIndex = 0;
            if (_cmbFilter3.Items.Count > 0) _cmbFilter3.SelectedIndex = 0;
            _chkToggleFilter.Checked = false;
            _promoPage = 1;
            _redemptionPage = 1;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadActiveTabAsync();
    }

    private Task ResetAndLoadAsync()
    {
        if (_activeTab == 1) _promoPage = 1;
        if (_activeTab == 2) _redemptionPage = 1;
        return LoadActiveTabAsync();
    }

    private async Task ChangePageAsync(int delta)
    {
        if (_isLoading) return;
        if (_activeTab == 1)
        {
            int next = _promoPage + delta;
            if (next < 1 || (_promotionsPage is not null && next > Math.Max(1, _promotionsPage.TotalPages))) return;
            _promoPage = next;
        }
        else if (_activeTab == 2)
        {
            int next = _redemptionPage + delta;
            if (next < 1 || (_redemptionsPage is not null && next > Math.Max(1, _redemptionsPage.TotalPages))) return;
            _redemptionPage = next;
        }

        await LoadActiveTabAsync();
    }

    public async Task LoadActiveTabAsync()
    {
        if (IsDisposed) return;

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        var ct = _loadCts.Token;

        _isLoading = true;
        _hasError = false;
        HideBanner();
        UpdateActionState();
        UpdateEmptyState();

        try
        {
            if (_activeTab == 0)
            {
                _benefits = await _controller.GetBenefitsAsync(
                    new LoyaltyBenefitQuery
                    {
                        TierCode = (_cmbFilter1.SelectedItem as ComboFilterOption)?.Value,
                        Category = (_cmbFilter2.SelectedItem as ComboFilterOption)?.Value,
                        IncludeInactive = _controller.CanManageCatalogs && _chkToggleFilter.Checked,
                        Search = _txtSearch.Text,
                    },
                    ct);
                if (!IsDisposed) BindBenefitsGrid();
            }
            else if (_activeTab == 1)
            {
                _promotionsPage = await _controller.GetPromotionsAsync(
                    new PromotionQuery
                    {
                        Status = (_cmbFilter1.SelectedItem as ComboFilterOption)?.Value,
                        Category = (_cmbFilter2.SelectedItem as ComboFilterOption)?.Value,
                        TargetAudience = (_cmbFilter3.SelectedItem as ComboFilterOption)?.Value,
                        ActiveWindowOnly = _chkToggleFilter.Checked ? true : null,
                        Search = _txtSearch.Text,
                        Page = _promoPage,
                        PageSize = PromotionQuery.DefaultPageSize,
                    },
                    ct);
                _promotions = _promotionsPage.Items.ToList();
                if (!IsDisposed) BindPromotionsGrid();
            }
            else if (_activeTab == 2)
            {
                _redemptionsPage = await _controller.GetRedemptionsAsync(
                    new RedemptionQuery
                    {
                        SourceType = (_cmbFilter1.SelectedItem as ComboFilterOption)?.Value,
                        Status = (_cmbFilter2.SelectedItem as ComboFilterOption)?.Value,
                        Search = _txtSearch.Text,
                        Page = _redemptionPage,
                        PageSize = RedemptionQuery.DefaultPageSize,
                    },
                    ct);
                _redemptions = _redemptionsPage.Items.ToList();
                if (!IsDisposed) BindRedemptionsGrid();
            }
            else if (_activeTab == 3 && _controller.CanManageTierConfig)
            {
                var tiersTask = _controller.GetTiersAsync(ct);
                var summaryTask = _controller.GetSummaryAsync(ct);
                await Task.WhenAll(tiersTask, summaryTask);
                _tiers = tiersTask.Result;
                _summary = summaryTask.Result;
                if (!IsDisposed) BindTiersGrid();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ApiClientException ex)
        {
            if (!IsDisposed)
            {
                _hasError = true;
                ShowBanner(LoyaltyPresentationHelper.FormatApiError(ex, "loading loyalty workspace"), BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _hasError = true;
                ShowBanner($"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
                UpdatePagination();
                UpdateEmptyState();
                LayoutCanvas();
            }
        }
    }

    private void BindBenefitsGrid()
    {
        _isBindingGrid = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var b in _benefits)
            {
                string limitText = string.Equals(b.RedemptionLimitType, LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer, StringComparison.OrdinalIgnoreCase) && b.MaxRedemptionsPerCustomer.HasValue
                    ? $"Max {b.MaxRedemptionsPerCustomer.Value} / customer"
                    : LoyaltyPresentationHelper.FormatLabel(b.RedemptionLimitType);
                int idx = _grid.Rows.Add(
                    b.BenefitCode,
                    b.TierCode,
                    b.IncludeHigherTiers ? "Includes Higher" : "Exact Tier",
                    b.Title,
                    LoyaltyPresentationHelper.FormatLabel(b.Category),
                    limitText,
                    LoyaltyPresentationHelper.FormatDateRange(b.ValidFromUtc, b.ValidUntilUtc),
                    b.DisplayOrder,
                    b.IsActive ? "Active" : "Inactive");
                _grid.Rows[idx].Tag = b;
            }

            GridStyler.ApplyResponsiveColumns(_grid, this, BenefitColumns);
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private void BindPromotionsGrid()
    {
        _isBindingGrid = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var p in _promotions)
            {
                string audienceText = string.Equals(p.TargetAudience, PromotionTargetAudiences.SpecificLoyaltyTiers, StringComparison.OrdinalIgnoreCase) && p.AllowedTierCodes.Count > 0
                    ? $"Tiers: {string.Join(", ", p.AllowedTierCodes)}"
                    : LoyaltyPresentationHelper.FormatLabel(p.TargetAudience);
                string usageText = p.GlobalRedemptionLimit.HasValue
                    ? $"{p.CurrentRedemptionCount} / {p.GlobalRedemptionLimit.Value}"
                    : $"{p.CurrentRedemptionCount} / Unlimited";
                string perCust = p.PerCustomerRedemptionLimit.HasValue
                    ? $"{p.PerCustomerRedemptionLimit.Value} / cust"
                    : "Unlimited";
                int idx = _grid.Rows.Add(
                    p.PromotionCode,
                    p.Title,
                    LoyaltyPresentationHelper.FormatLabel(p.Category),
                    audienceText,
                    $"{LoyaltyPresentationHelper.FormatTimestamp(p.StartAtUtc)} – {LoyaltyPresentationHelper.FormatTimestamp(p.EndAtUtc)}",
                    usageText,
                    perCust,
                    p.Status);
                _grid.Rows[idx].Tag = p;
            }

            GridStyler.ApplyResponsiveColumns(_grid, this, PromotionColumns);
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private void BindRedemptionsGrid()
    {
        _isBindingGrid = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var r in _redemptions)
            {
                string customerText = !string.IsNullOrWhiteSpace(r.CustomerFullName)
                    ? $"{r.CustomerFullName} ({r.CustomerCode})"
                    : r.CustomerCode ?? $"Customer #{r.CustomerId}";
                string outcomeTime = r.FulfilledAtUtc.HasValue
                    ? $"Fulfilled {LoyaltyPresentationHelper.FormatTimestamp(r.FulfilledAtUtc)}"
                    : r.VoidedAtUtc.HasValue
                        ? $"Voided {LoyaltyPresentationHelper.FormatTimestamp(r.VoidedAtUtc)}"
                        : "—";
                string notesOrReason = !string.IsNullOrWhiteSpace(r.VoidReason)
                    ? $"Void reason: {r.VoidReason}"
                    : string.IsNullOrWhiteSpace(r.Notes) ? "—" : r.Notes!;

                int idx = _grid.Rows.Add(
                    r.RedemptionCode,
                    customerText,
                    LoyaltyPresentationHelper.FormatLabel(r.SourceType),
                    r.BenefitOrPromotionTitleSnapshot,
                    r.TierCodeSnapshot,
                    r.Status,
                    $"{LoyaltyPresentationHelper.FormatTimestamp(r.RecordedAtUtc)} ({r.RecordedByFullName ?? r.RecordedByUserId})",
                    outcomeTime,
                    notesOrReason);
                _grid.Rows[idx].Tag = r;
            }

            GridStyler.ApplyResponsiveColumns(_grid, this, RedemptionColumns);
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private void BindTiersGrid()
    {
        _isBindingGrid = true;
        try
        {
            if (_summary is not null)
            {
                _lblTierSummaryBanner.Text =
                    $"Buyers Eligible: {_summary.EligibleCustomersCount} / {_summary.TotalCustomers}   •   " +
                    $"Evaluated Profiles: {_summary.EvaluatedProfilesCount}   •   " +
                    $"Pending Recalculations: {_summary.PendingRecalculationsCount}   •   " +
                    $"Completed Purchases: {_summary.TotalCompletedPurchases}   •   " +
                    $"Verified Volume: {LoyaltyPresentationHelper.FormatCurrency(_summary.TotalVerifiedTransactionValue)}";
            }

            _tierBreakdownPanel.Visible = _activeTab == 3 && _summary is { TierBreakdown.Count: > 0 };
            _tierBreakdownPanel.Invalidate();

            _grid.Rows.Clear();
            foreach (var t in _tiers)
            {
                int idx = _grid.Rows.Add(
                    t.TierCode,
                    t.TierName,
                    t.TierRank,
                    $"{t.MinimumCompletedPurchases} purchase(s)",
                    LoyaltyPresentationHelper.FormatCurrency(t.MinimumVerifiedTransactionValue),
                    t.IsActive ? "Active" : "Inactive",
                    LoyaltyPresentationHelper.FormatTimestamp(t.UpdatedAt ?? t.CreatedAt));
                _grid.Rows[idx].Tag = t;
            }

            GridStyler.ApplyResponsiveColumns(_grid, this, TierColumns);
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private object? GetSelectedTag() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag : null;

    private void UpdateActionState()
    {
        bool busy = _isLoading;
        bool isAdmin = _controller.CanManageCatalogs;
        object? selected = GetSelectedTag();

        _btnPrimaryAction.Visible = false;
        _btnSecondaryAction1.Visible = false;
        _btnSecondaryAction2.Visible = false;
        _btnSecondaryAction3.Visible = false;
        _btnDangerAction.Visible = false;

        if (_activeTab == 0)
        {
            if (isAdmin)
            {
                var benefit = selected as LoyaltyTierBenefitDto;
                _btnPrimaryAction.Text = "+ New Benefit";
                _btnPrimaryAction.Visible = true;
                _btnPrimaryAction.Enabled = !busy;

                _btnSecondaryAction1.Text = "Edit Benefit";
                _btnSecondaryAction1.Visible = true;
                _btnSecondaryAction1.Enabled = !busy && benefit is not null;

                _btnSecondaryAction2.Text = benefit?.IsActive == true ? "Deactivate" : "Activate";
                _btnSecondaryAction2.Visible = true;
                _btnSecondaryAction2.Enabled = !busy && benefit is not null;
                _lblActionHint.Text = benefit is null
                    ? "Admin: create a new loyalty benefit or select one to edit/toggle."
                    : $"Selected {benefit.BenefitCode} ({benefit.TierCode} — {(benefit.IsActive ? "Active" : "Inactive")}).";
            }
            else
            {
                _lblActionHint.Text = "Read-only Agent view: browse active tier benefits. Open a Buyer customer's Loyalty & Rewards tab to redeem.";
            }
        }
        else if (_activeTab == 1)
        {
            if (isAdmin)
            {
                var promo = selected as PromotionDto;
                var transitions = LoyaltyPresentationHelper.GetAllowedPromotionTransitions(promo?.Status);

                _btnPrimaryAction.Text = "+ New Promotion";
                _btnPrimaryAction.Visible = true;
                _btnPrimaryAction.Enabled = !busy;

                _btnSecondaryAction1.Text = "Edit Promotion";
                _btnSecondaryAction1.Visible = true;
                _btnSecondaryAction1.Enabled = !busy && promo is not null && !string.Equals(promo.Status, PromotionStatuses.Archived, StringComparison.OrdinalIgnoreCase);

                if (transitions.Count > 0)
                {
                    _btnSecondaryAction2.Text = FormatTransitionButton(transitions[0]);
                    _btnSecondaryAction2.Visible = true;
                    _btnSecondaryAction2.Enabled = !busy;
                }

                if (transitions.Count > 1)
                {
                    _btnSecondaryAction3.Text = FormatTransitionButton(transitions[1]);
                    _btnSecondaryAction3.Visible = true;
                    _btnSecondaryAction3.Enabled = !busy;
                }

                _lblActionHint.Text = promo is null
                    ? "Admin: create a promotion or select a row to edit or advance its status."
                    : $"Selected {promo.PromotionCode} ({promo.Status}).";
            }
            else
            {
                _lblActionHint.Text = "Read-only Agent view: browse active promotional campaigns. Redeem from an assigned Buyer customer's details.";
            }
        }
        else if (_activeTab == 2)
        {
            var redemption = selected as CustomerBenefitRedemptionDto;
            _btnPrimaryAction.Text = "Fulfill Redemption";
            _btnPrimaryAction.Visible = true;
            _btnPrimaryAction.Enabled = !busy && LoyaltyPresentationHelper.CanFulfillRedemption(redemption?.Status, _controller.CanAccessTenantLoyalty);

            if (_controller.CanVoidRedemptions)
            {
                _btnDangerAction.Text = "Void Redemption";
                _btnDangerAction.Visible = true;
                _btnDangerAction.Enabled = !busy && LoyaltyPresentationHelper.CanVoidRedemption(redemption?.Status, _controller.IsAdmin);
            }

            _lblActionHint.Text = redemption is null
                ? "Select a Recorded redemption to fulfill" + (_controller.CanVoidRedemptions ? " or void (Admin)." : ".")
                : $"Selected {redemption.RedemptionCode} ({redemption.Status}). Only Recorded redemptions can be fulfilled or voided.";
        }
        else if (_activeTab == 3 && _controller.CanManageTierConfig)
        {
            var tier = selected as LoyaltyTierConfigDto;
            _btnPrimaryAction.Text = "Recalculate All";
            _btnPrimaryAction.Visible = true;
            _btnPrimaryAction.Enabled = !busy;

            _btnSecondaryAction1.Text = "Edit Tier Thresholds";
            _btnSecondaryAction1.Visible = true;
            _btnSecondaryAction1.Enabled = !busy && tier is not null;

            _lblActionHint.Text = tier is null
                ? "Select Silver, Gold, or Platinum to edit qualification thresholds."
                : $"Selected {tier.TierName} ({tier.TierCode}): >= {tier.MinimumCompletedPurchases} purchase(s) AND {LoyaltyPresentationHelper.FormatCurrency(tier.MinimumVerifiedTransactionValue)}.";
        }
    }

    private static string FormatTransitionButton(string targetStatus) => targetStatus switch
    {
        PromotionStatuses.Active => "Activate",
        PromotionStatuses.Paused => "Pause",
        PromotionStatuses.Ended => "End",
        PromotionStatuses.Archived => "Archive",
        _ => targetStatus,
    };

    private async Task HandlePrimaryActionAsync()
    {
        if (_activeTab == 0 && _controller.CanManageCatalogs)
        {
            using var dialog = new LoyaltyBenefitEditorDialog(_controller);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.SavedBenefit is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Created benefit {dialog.SavedBenefit.BenefitCode}.", BannerKind.Success, showRetry: false);
            }
        }
        else if (_activeTab == 1 && _controller.CanManageCatalogs)
        {
            using var dialog = new PromotionEditorDialog(_controller);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.SavedPromotion is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Created promotion {dialog.SavedPromotion.PromotionCode}.", BannerKind.Success, showRetry: false);
            }
        }
        else if (_activeTab == 2 && GetSelectedTag() is CustomerBenefitRedemptionDto redemption)
        {
            if (!LoyaltyPresentationHelper.CanFulfillRedemption(redemption.Status, _controller.CanAccessTenantLoyalty)) return;
            using var dialog = new FulfillRedemptionDialog(_controller, redemption);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.UpdatedRedemption is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Marked redemption {dialog.UpdatedRedemption.RedemptionCode} as Fulfilled.", BannerKind.Success, showRetry: false);
            }
        }
        else if (_activeTab == 3 && _controller.CanRecalculate)
        {
            var confirm = MessageBox.Show(
                FindForm(),
                "Recalculate loyalty tiers for all Buyer customers using current completed purchase counts and verified transaction values?",
                "Confirm Company-Wide Loyalty Recalculation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            try
            {
                var res = await _controller.RecalculateAllAsync(_viewCts.Token);
                await LoadActiveTabAsync();
                ShowBanner($"Recalculated {res.EvaluatedCount} customer(s): {res.TierChangedCount} tier change(s).", BannerKind.Success, showRetry: false);
            }
            catch (ApiClientException ex)
            {
                ShowBanner(LoyaltyPresentationHelper.FormatApiError(ex, "recalculating customer loyalty"), BannerKind.Error, showRetry: false);
            }
        }
    }

    private async Task HandleSecondaryAction1Async()
    {
        if (_activeTab == 0 && _controller.CanManageCatalogs && GetSelectedTag() is LoyaltyTierBenefitDto benefit)
        {
            using var dialog = new LoyaltyBenefitEditorDialog(_controller, benefit);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.SavedBenefit is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Updated benefit {dialog.SavedBenefit.BenefitCode}.", BannerKind.Success, showRetry: false);
            }
        }
        else if (_activeTab == 1 && _controller.CanManageCatalogs && GetSelectedTag() is PromotionDto promo)
        {
            using var dialog = new PromotionEditorDialog(_controller, promo);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.SavedPromotion is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Updated promotion {dialog.SavedPromotion.PromotionCode}.", BannerKind.Success, showRetry: false);
            }
        }
        else if (_activeTab == 3 && _controller.CanManageTierConfig && GetSelectedTag() is LoyaltyTierConfigDto tier)
        {
            using var dialog = new LoyaltyTierConfigEditorDialog(_controller, tier);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.UpdateResult is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner(dialog.UpdateResult.Message ?? $"Updated {tier.TierCode} thresholds.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task HandleSecondaryAction2Async()
    {
        if (_activeTab == 0 && _controller.CanManageCatalogs && GetSelectedTag() is LoyaltyTierBenefitDto benefit)
        {
            bool targetActive = !benefit.IsActive;
            try
            {
                var updated = await _controller.SetBenefitStatusAsync(benefit.LoyaltyTierBenefitId, targetActive, benefit.RowVersion, _viewCts.Token);
                await LoadActiveTabAsync();
                ShowBanner($"Benefit {updated.BenefitCode} is now {(updated.IsActive ? "Active" : "Inactive")}.", BannerKind.Success, showRetry: false);
            }
            catch (ApiClientException ex)
            {
                ShowBanner(LoyaltyPresentationHelper.FormatApiError(ex, "updating benefit status"), BannerKind.Error, showRetry: false);
            }
        }
        else if (_activeTab == 1 && _controller.CanManageCatalogs && GetSelectedTag() is PromotionDto promo)
        {
            var transitions = LoyaltyPresentationHelper.GetAllowedPromotionTransitions(promo.Status);
            if (transitions.Count > 0)
            {
                await TransitionPromotionAsync(promo, transitions[0]);
            }
        }
    }

    private async Task HandleSecondaryAction3Async()
    {
        if (_activeTab == 1 && _controller.CanManageCatalogs && GetSelectedTag() is PromotionDto promo)
        {
            var transitions = LoyaltyPresentationHelper.GetAllowedPromotionTransitions(promo.Status);
            if (transitions.Count > 1)
            {
                await TransitionPromotionAsync(promo, transitions[1]);
            }
        }
    }

    private async Task TransitionPromotionAsync(PromotionDto promo, string targetStatus)
    {
        if (targetStatus is PromotionStatuses.Ended or PromotionStatuses.Archived)
        {
            var confirm = MessageBox.Show(
                FindForm(),
                $"Change promotion '{promo.Title}' ({promo.PromotionCode}) status from {promo.Status} to {targetStatus}? This transition cannot be reversed back to {promo.Status}.",
                $"Confirm Promotion {targetStatus}",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;
        }

        try
        {
            var updated = await _controller.SetPromotionStatusAsync(promo.PromotionId, promo.Status, targetStatus, promo.RowVersion, _viewCts.Token);
            await LoadActiveTabAsync();
            ShowBanner($"Promotion {updated.PromotionCode} moved to {updated.Status}.", BannerKind.Success, showRetry: false);
        }
        catch (ApiClientException ex)
        {
            ShowBanner(LoyaltyPresentationHelper.FormatApiError(ex, "changing promotion status"), BannerKind.Error, showRetry: false);
        }
    }

    private async Task HandleDangerActionAsync()
    {
        if (_activeTab == 2 && _controller.CanVoidRedemptions && GetSelectedTag() is CustomerBenefitRedemptionDto redemption)
        {
            if (!LoyaltyPresentationHelper.CanVoidRedemption(redemption.Status, _controller.IsAdmin)) return;
            using var dialog = new VoidRedemptionDialog(_controller, redemption);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.UpdatedRedemption is not null)
            {
                await LoadActiveTabAsync();
                ShowBanner($"Voided redemption {dialog.UpdatedRedemption.RedemptionCode}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task HandleDoubleClickAsync()
    {
        if ((_activeTab == 0 || _activeTab == 1 || _activeTab == 3) && _controller.CanManageCatalogs)
        {
            await HandleSecondaryAction1Async();
        }
        else if (_activeTab == 2 && GetSelectedTag() is CustomerBenefitRedemptionDto r &&
                 LoyaltyPresentationHelper.CanFulfillRedemption(r.Status, _controller.CanAccessTenantLoyalty))
        {
            await HandlePrimaryActionAsync();
        }
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName is "Tier" or "TierSnapshot" or "TierCode")
        {
            GridStyler.PaintLoyaltyTierCell(_grid, this, e, e.Value as string);
        }
        else if (colName == "Status")
        {
            GridStyler.PaintBadgeCell(_grid, this, e, e.Value as string);
        }
    }

    private void OnPaintTierBreakdownPanel(object? sender, PaintEventArgs e)
    {
        var breakdown = _summary?.TierBreakdown;
        if (breakdown is null || breakdown.Count == 0 || _tierBreakdownPanel.Width <= 0)
        {
            return;
        }

        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int count = breakdown.Count;
        int cols = _tierBreakdownPanel.Width >= this.Px(740) ? Math.Min(4, count) : Math.Min(2, count);
        int gap = this.Px(10);
        int tileH = this.Px(78);
        int tileW = Math.Max(this.Px(150), (_tierBreakdownPanel.Width - gap * (cols - 1)) / cols);
        var metricsFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        for (int i = 0; i < count; i++)
        {
            int col = i % cols;
            int row = i / cols;
            var tile = new Rectangle(col * (tileW + gap), row * (tileH + gap), tileW, tileH);
            float radius = this.PxF(Theme.Radius.Control);
            var tileBounds = new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1.5f, tile.Height - 1.5f);

            using (var path = Shapes.RoundedRect(tileBounds, radius))
            using (var fillBrush = new SolidBrush(Theme.SurfaceSubtle))
            using (var borderPen = new Pen(Theme.Border, 1f))
            {
                g.FillPath(fillBrush, path);
                g.DrawPath(borderPen, path);
            }

            var item = breakdown[i];
            int inset = this.Px(12);
            int emblemCenterY = tile.Top + this.Px(26);
            if (LoyaltyTierEmblem.TryParseTier(item.TierCode, out var tier))
            {
                LoyaltyTierEmblem.Draw(
                    g,
                    _tierBreakdownPanel,
                    tier,
                    tile.Left + inset,
                    emblemCenterY,
                    LoyaltyEmblemSize.Medium,
                    alignRight: false,
                    maxWidth: Math.Max(this.Px(40), tile.Width - inset * 2));
            }
            else
            {
                Badge.Draw(
                    g,
                    _tierBreakdownPanel,
                    item.TierName,
                    tile.Left + inset,
                    emblemCenterY,
                    alignRight: false,
                    maxWidth: Math.Max(this.Px(40), tile.Width - inset * 2));
            }

            string buyersText = $"{item.CustomerCount} {(item.CustomerCount == 1 ? "buyer" : "buyers")}";
            string volumeText = LoyaltyPresentationHelper.FormatCurrency(item.TotalVerifiedTransactionValue);
            TextDraw.Draw(
                g,
                $"{buyersText}  •  {volumeText}",
                metricsFont,
                new Rectangle(tile.Left + inset, tile.Top + this.Px(49), Math.Max(this.Px(40), tile.Width - inset * 2), this.Px(20)),
                item.IsActive ? Theme.TextPrimary : Theme.TextMuted);
        }
    }

    private void UpdatePagination()
    {
        if (!_paginationPanel.Visible) return;

        int page = _activeTab == 1 ? _promoPage : _redemptionPage;
        int totalPages = _activeTab == 1 ? (_promotionsPage?.TotalPages ?? 1) : (_redemptionsPage?.TotalPages ?? 1);
        int totalCount = _activeTab == 1 ? (_promotionsPage?.TotalCount ?? 0) : (_redemptionsPage?.TotalCount ?? 0);
        int shown = totalCount == 0 ? 1 : Math.Clamp(page, 1, Math.Max(1, totalPages));

        _lblPageSummary.Text = totalCount == 0
            ? "0 records found"
            : $"Page {shown} of {Math.Max(1, totalPages)} ({totalCount} record{(totalCount == 1 ? string.Empty : "s")})";
        _btnPrevPage.Enabled = !_isLoading && shown > 1 && totalCount > 0;
        _btnNextPage.Enabled = !_isLoading && shown < totalPages && totalCount > 0;
    }

    private void UpdateEmptyState()
    {
        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading loyalty workspace...";
            _lblEmptyState.Visible = true;
            _lblEmptyState.BringToFront();
            return;
        }

        if (_hasError)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        bool isEmpty = _grid.Rows.Count == 0;
        _lblEmptyState.Text = _activeTab switch
        {
            0 => "No loyalty benefits match the active filters.",
            1 => "No promotions match the active filters.",
            2 => "No benefit or promotion redemptions match the active filters.",
            _ => "No loyalty tier configurations found.",
        };
        _lblEmptyState.Visible = isEmpty;
        if (isEmpty) _lblEmptyState.BringToFront();
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        _lblBanner.Text = message;
        _btnRetry.Visible = showRetry && kind == BannerKind.Error;
        _banner.BackColor = kind switch
        {
            BannerKind.Success => Theme.Blend(Theme.PositiveDelta, Theme.White, 0.10f),
            BannerKind.Info => Theme.Blend(Theme.Beige, Theme.White, 0.35f),
            _ => Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        _lblBanner.ForeColor = kind switch
        {
            BannerKind.Success => Theme.PositiveDelta,
            BannerKind.Info => Theme.TextSecondary,
            _ => Theme.NegativeDelta,
        };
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

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        SyncCanvasToViewport();
        LayoutCanvas();
    }

    private void SyncCanvasToViewport()
    {
        int width = _viewport.ClientSize.Width;
        if (width > 0 && _canvas.Width != width) _canvas.Width = width;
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
            int width = Math.Max(this.Px(600), hostWidth - pad * 2);

            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));

            int tabY = _pageTitle.Bottom + this.Px(10);
            int tabH = this.Px(34);
            int tabGap = this.Px(8);
            _tabStrip.Bounds = new Rectangle(pad, tabY, width, tabH);
            int tx = 0;
            foreach (var tabBtn in new[] { _btnTabBenefits, _btnTabPromotions, _btnTabRedemptions, _btnTabTiers })
            {
                if (!tabBtn.Visible) continue;
                int tw = GridStyler.MeasureButtonWidth(this, tabBtn, 136);
                tabBtn.Bounds = new Rectangle(tx, 0, tw, tabH);
                tx += tw + tabGap;
            }

            int cardTop = _tabStrip.Bottom + this.Px(12);
            int provisionalCardH = Math.Max(this.Px(460), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _txtSearch.Font = bodyFont;
            _cmbFilter1.Font = bodyFont;
            _cmbFilter2.Font = bodyFont;
            _cmbFilter3.Font = bodyFont;
            _chkToggleFilter.Font = smallFont;
            _lblActionHint.Font = smallFont;
            _lblBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblTierSummaryBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblEmptyState.Font = bodyFont;
            _lblPageSummary.Font = smallFont;
            GridStyler.Apply(_grid, this);

            var area = _card.DisplayRectangle;
            int gap = this.Px(GridStyler.ToolbarGap);
            int rowGap = this.Px(GridStyler.ToolbarRowGap);
            int sectionGap = this.Px(GridStyler.SectionGap);
            int ctrlH = this.Px(GridStyler.ControlHeight);
            int btnH = this.Px(GridStyler.ToolbarButtonHeight);

            int nextY = area.Top;
            bool anyFilterVisible = _txtSearch.Visible || _cmbFilter1.Visible || _btnResetFilters.Visible;
            if (anyFilterVisible)
            {
                int fx = area.Left;
                int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 100);
                int resetW = _btnResetFilters.Visible ? GridStyler.MeasureButtonWidth(this, _btnResetFilters, 80) : 0;
                int rightUsed = refreshW + (_btnResetFilters.Visible ? resetW + gap : 0);

                if (_txtSearch.Visible)
                {
                    int searchW = Math.Clamp(area.Width - rightUsed - gap, this.Px(220), this.Px(340));
                    _txtSearch.Bounds = new Rectangle(fx, nextY, searchW, ctrlH);
                    fx = _txtSearch.Right + gap;
                }

                if (_cmbFilter1.Visible)
                {
                    int f1W = this.Px(150);
                    if (fx + f1W + gap + rightUsed > area.Right)
                    {
                        fx = area.Left;
                        nextY += ctrlH + rowGap;
                    }
                    _cmbFilter1.Bounds = new Rectangle(fx, nextY, f1W, ctrlH);
                    fx = _cmbFilter1.Right + gap;
                }

                if (_cmbFilter2.Visible)
                {
                    int f2W = this.Px(165);
                    if (fx + f2W + gap + rightUsed > area.Right)
                    {
                        fx = area.Left;
                        nextY += ctrlH + rowGap;
                    }
                    _cmbFilter2.Bounds = new Rectangle(fx, nextY, f2W, ctrlH);
                    fx = _cmbFilter2.Right + gap;
                }

                if (_cmbFilter3.Visible)
                {
                    int f3W = this.Px(170);
                    if (fx + f3W + gap + rightUsed > area.Right)
                    {
                        fx = area.Left;
                        nextY += ctrlH + rowGap;
                    }
                    _cmbFilter3.Bounds = new Rectangle(fx, nextY, f3W, ctrlH);
                    fx = _cmbFilter3.Right + gap;
                }

                if (_chkToggleFilter.Visible)
                {
                    int chkW = this.Px(148);
                    if (fx + chkW + gap + rightUsed > area.Right)
                    {
                        fx = area.Left;
                        nextY += ctrlH + rowGap;
                    }
                    _chkToggleFilter.Bounds = new Rectangle(fx, nextY + this.Px(4), chkW, ctrlH - this.Px(6));
                }

                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, area.Top, refreshW, btnH);
                if (_btnResetFilters.Visible)
                {
                    _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, area.Top, resetW, btnH);
                }

                nextY += ctrlH + sectionGap;
            }
            else
            {
                int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 100);
                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, nextY, refreshW, btnH);
                nextY += btnH + sectionGap;
            }

            GridStyler.LayoutActionStrip(
                this,
                _actionPanel,
                _lblActionHint,
                _actionButtons,
                area.Left,
                nextY,
                area.Width,
                minInlineHintLogicalWidth: 200,
                detailsLogicalMinWidth: 118,
                defaultButtonLogicalMinWidth: 118,
                primaryAddButton: _btnPrimaryAction);
            nextY = _actionPanel.Bottom + sectionGap;

            if (_banner.Visible)
            {
                int retryW = _btnRetry.Visible ? this.Px(84) : 0;
                int bannerH = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, _lblBanner.Font, area.Width - retryW - this.Px(36), this.Px(42));
                _banner.Bounds = new Rectangle(area.Left, nextY, area.Width, bannerH);
                if (_btnRetry.Visible)
                {
                    int rh = this.Px(28);
                    _btnRetry.Bounds = new Rectangle(_banner.Width - this.Px(10) - retryW, (_banner.Height - rh) / 2, retryW, rh);
                    _lblBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), _banner.Width - retryW - this.Px(30), _banner.Height - this.Px(8));
                }
                else
                {
                    _lblBanner.Bounds = new Rectangle(this.Px(12), this.Px(4), _banner.Width - this.Px(24), _banner.Height - this.Px(8));
                }
                nextY = _banner.Bottom + sectionGap;
            }

            if (_lblTierSummaryBanner.Visible)
            {
                int sumH = LeadDialogHelper.MeasureHeight(this, _lblTierSummaryBanner.Text, _lblTierSummaryBanner.Font, area.Width - this.Px(24), this.Px(40));
                _lblTierSummaryBanner.Bounds = new Rectangle(area.Left, nextY, area.Width, sumH);
                nextY = _lblTierSummaryBanner.Bottom + sectionGap;
            }

            if (_tierBreakdownPanel.Visible && _summary is { TierBreakdown.Count: > 0 } tierSummary)
            {
                int count = tierSummary.TierBreakdown.Count;
                int cols = area.Width >= this.Px(740) ? Math.Min(4, count) : Math.Min(2, count);
                int rows = (int)Math.Ceiling(count / (double)cols);
                int tileH = this.Px(78);
                int tileGap = this.Px(10);
                int breakdownH = rows * tileH + Math.Max(0, rows - 1) * tileGap;
                _tierBreakdownPanel.Bounds = new Rectangle(area.Left, nextY, area.Width, breakdownH);
                _tierBreakdownPanel.Invalidate();
                nextY = _tierBreakdownPanel.Bottom + sectionGap;
            }

            int paginationH = _paginationPanel.Visible ? this.Px(GridStyler.PaginationHeight) : 0;
            int paginationGap = _paginationPanel.Visible ? this.Px(8) : 0;
            int cardBottomInset = this.Px(Theme.Metrics.CardBottomInset);
            int availableGridH = provisionalCardH - cardBottomInset - paginationH - paginationGap - nextY;
            int gridHeight = Math.Max(this.Px(260), availableGridH);
            _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridHeight);

            var activeSpecs = _activeTab switch
            {
                0 => BenefitColumns,
                1 => PromotionColumns,
                2 => RedemptionColumns,
                _ => TierColumns,
            };
            GridStyler.ApplyResponsiveColumns(_grid, this, activeSpecs);

            int cardContentBottom = _grid.Bottom;
            if (_paginationPanel.Visible)
            {
                _paginationPanel.Bounds = new Rectangle(area.Left, _grid.Bottom + paginationGap, area.Width, paginationH);
                int navBtnH = this.Px(30);
                int prevW = GridStyler.MeasureButtonWidth(this, _btnPrevPage, 92);
                int nextW = GridStyler.MeasureButtonWidth(this, _btnNextPage, 84);
                _btnNextPage.Bounds = new Rectangle(_paginationPanel.Width - nextW, (paginationH - navBtnH) / 2, nextW, navBtnH);
                _btnPrevPage.Bounds = new Rectangle(_btnNextPage.Left - gap - prevW, (paginationH - navBtnH) / 2, prevW, navBtnH);
                _lblPageSummary.Bounds = new Rectangle(0, 0, Math.Max(this.Px(120), _btnPrevPage.Left - gap), paginationH);
                cardContentBottom = _paginationPanel.Bottom;
            }

            int finalCardH = cardContentBottom + cardBottomInset;
            if (_card.Height != finalCardH) _card.Height = finalCardH;

            int emptyTop = _grid.Top + _grid.ColumnHeadersHeight + this.Px(8);
            _lblEmptyState.Bounds = new Rectangle(_grid.Left + this.Px(16), emptyTop, Math.Max(this.Px(120), _grid.Width - this.Px(32)), Math.Max(this.Px(60), _grid.Height - _grid.ColumnHeadersHeight - this.Px(16)));

            _canvas.Height = Math.Max(hostHeight, _card.Bottom + pad);
            UpdateScrollRange();
        }
        finally
        {
            _layingOutCanvas = false;
        }
    }

    private void UpdateScrollRange()
    {
        _scrollBar.Configure(_canvas.Height, _viewport.ClientSize.Height);
        SetScrollOffset(_scrollOffset);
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

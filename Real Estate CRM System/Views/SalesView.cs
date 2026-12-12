using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dedicated role-aware Sales & Offers master-detail workspace backed by RealEstate.api
/// (/sales-opportunities and /sales-opportunities/{opportunityId}/offers).
/// </summary>
public sealed class SalesView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record StageFilterOption(string Label, string? StageValue, bool OpenOnly = false)
    {
        public override string ToString() => Label;
    }

    private sealed record OfferStatusFilterOption(string Label, string? ApiStatus)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly SalesController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _oppLoadCts;
    private CancellationTokenSource? _offersLoadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnNewOpportunity;

    private static readonly GridColumnSpec[] OppColumnSpecs =
    [
        new("Code", 122, 90f),
        new("Title", 162, 154f),
        new("Lead", 142, 118f),
        new("Property", 162, 152f),
        new("Stage", 138, 112f),
        new("Value", 144, 126f),
        new("Agent", 132, 102f),
        new("CloseDate", 118, 92f),
    ];

    private static readonly GridColumnSpec[] OfferColumnSpecs =
    [
        new("Code", 124, 106f),
        new("Amount", 134, 108f),
        new("Status", 120, 90f),
        new("Financing", 128, 96f),
        new("Expiration", 118, 88f),
        new("Closing", 118, 88f),
        new("Submitted", 164, 148f),
        new("Notes", 172, 168f),
    ];

    // -----------------------------------------------------------------------
    // Upper Card: Sales Opportunities
    // -----------------------------------------------------------------------
    private readonly CardPanel _oppCard;
    private readonly ComboBox _cmbStageFilter;
    private readonly ComboBox _cmbOppActiveFilter;
    private readonly ComboBox _cmbLeadFilter;
    private readonly ComboBox _cmbPropertyFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly TextBox _txtOppSearch;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnOppRefresh;

    private readonly BufferedPanel _oppActionPanel;
    private readonly Label _lblOppActionHint;
    private readonly SecondaryButton _btnOppDetails;
    private readonly SecondaryButton _btnOppPayments;
    private readonly SecondaryButton? _btnOppEdit;
    private readonly SecondaryButton? _btnOppStage;
    private readonly SecondaryButton? _btnOppLose;
    private readonly SecondaryButton? _btnOppCancel;
    private readonly SecondaryButton? _btnOppArchive;

    private readonly Panel _oppBanner;
    private readonly Label _lblOppBanner;
    private readonly SecondaryButton _btnOppRetry;

    private readonly DataGridView _oppGrid;
    private readonly Label _lblOppEmpty;
    private readonly BufferedPanel _oppFooterPanel;
    private readonly Label _lblOppFooter;

    // -----------------------------------------------------------------------
    // Lower Card: Offers (scoped to selected Sales Opportunity)
    // -----------------------------------------------------------------------
    private readonly CardPanel _offersCard;
    private readonly ComboBox _cmbOfferStatusFilter;
    private readonly ComboBox _cmbOfferActiveFilter;
    private readonly SecondaryButton _btnOfferRefresh;
    private readonly PrimaryButton? _btnNewOffer;

    private readonly BufferedPanel _offerActionPanel;
    private readonly Label _lblOfferActionHint;
    private readonly SecondaryButton _btnOfferDetails;
    private readonly SecondaryButton? _btnOfferEdit;
    private readonly SecondaryButton? _btnOfferSubmit;
    private readonly SecondaryButton? _btnOfferAccept;
    private readonly SecondaryButton? _btnOfferReject;
    private readonly SecondaryButton? _btnOfferWithdraw;
    private readonly SecondaryButton? _btnOfferExpire;
    private readonly SecondaryButton? _btnOfferArchive;

    private readonly Panel _offerBanner;
    private readonly Label _lblOfferBanner;
    private readonly SecondaryButton _btnOfferRetry;

    private readonly DataGridView _offerGrid;
    private readonly Label _lblOfferEmpty;
    private readonly BufferedPanel _offerFooterPanel;
    private readonly Label _lblOfferFooter;

    // State
    private bool _isLoadingOpps;
    private bool _isMutatingOpp;
    private bool _isBindingOppGrid;

    private bool _isLoadingOffers;
    private bool _isMutatingOffer;
    private bool _isBindingOfferGrid;

    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;
    private bool IsAgent => _controller.IsAgent;

    public SalesView(CrmApiClient api)
        : this(api, new SalesController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public SalesView(CrmApiClient api, SalesController controller)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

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

            _pageTitle = new PageTitle { Title = "Sales & Offers" };
            UpdateSubtitle();

        if (IsAgent)
        {
            _btnNewOpportunity = new PrimaryButton
            {
                Text = "New Opportunity",
                Glyph = Glyphs.Add,
            };
            _btnNewOpportunity.Click += async (_, _) => await AddOpportunityAsync();
        }

        // ===================================================================
        // Upper Card: Sales Opportunities
        // ===================================================================
        _oppCard = new CardPanel
        {
            Title = IsAdmin ? "Company Sales Opportunities" : "My Sales Opportunities",
            Subtitle = IsAdmin
                ? "Read-only company pipeline oversight. Select any opportunity to inspect its offers; double-click for details."
                : "Manage your Buyer sales pipeline. Select an opportunity to manage offers or transition stages.",
        };

        _cmbStageFilter = CreateDropdown();
        _cmbStageFilter.Items.AddRange(
        [
            new StageFilterOption("All Stages", null),
            new StageFilterOption("Open Stages Only", null, OpenOnly: true),
            new StageFilterOption("Prospecting", SalesOpportunityStages.Prospecting),
            new StageFilterOption("Qualified", SalesOpportunityStages.Qualified),
            new StageFilterOption("Viewing", SalesOpportunityStages.Viewing),
            new StageFilterOption("Negotiation", SalesOpportunityStages.Negotiation),
            new StageFilterOption("On Hold", SalesOpportunityStages.OnHold),
            new StageFilterOption("Won", SalesOpportunityStages.Won),
            new StageFilterOption("Lost", SalesOpportunityStages.Lost),
            new StageFilterOption("Cancelled", SalesOpportunityStages.Cancelled),
        ]);
        _cmbStageFilter.SelectedIndex = 0;
        _cmbStageFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbOppActiveFilter = CreateDropdown();
        _cmbOppActiveFilter.Items.AddRange(["Active Only", "Archived Only"]);
        _cmbOppActiveFilter.SelectedIndex = 0;
        _cmbOppActiveFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbLeadFilter = CreateDropdown();
        PopulateLeadFilterOptions();
        _cmbLeadFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbPropertyFilter = CreateDropdown();
        PopulatePropertyFilterOptions();
        _cmbPropertyFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        if (IsAdmin)
        {
            _cmbAgentFilter = CreateDropdown();
            PopulateAgentFilterOptions();
            _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await LoadOpportunitiesAsync();
            };
        }

        _txtOppSearch = new TextBox
        {
            PlaceholderText = "Filter loaded opportunities by code, title, lead, property, or notes...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtOppSearch.TextChanged += (_, _) => BindOpportunitiesGrid();

        _btnResetFilters = new SecondaryButton { Text = "Reset" };
        _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

        _btnOppRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnOppRefresh.Click += async (_, _) => await RefreshAllAsync();

        _oppActionPanel = CreateBorderedStrip();
        _lblOppActionHint = CreateHintLabel();
        _btnOppDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnOppDetails.Click += (_, _) => ViewSelectedOpportunityDetails();

        _btnOppPayments = new SecondaryButton { Text = "Payments", Glyph = Glyphs.Payments, Enabled = false };
        _btnOppPayments.Click += async (_, _) => await ViewSelectedOpportunityPaymentsAsync();

        _oppActionPanel.Controls.Add(_lblOppActionHint);
        _oppActionPanel.Controls.Add(_btnOppPayments);
        _oppActionPanel.Controls.Add(_btnOppDetails);

        if (IsAgent)
        {
            _btnOppEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnOppEdit.Click += async (_, _) => await EditSelectedOpportunityAsync();

            _btnOppStage = new SecondaryButton { Text = "Move Stage", Enabled = false };
            _btnOppStage.Click += async (_, _) => await ChangeSelectedOpportunityStageAsync();

            _btnOppLose = new SecondaryButton { Text = "Mark Lost", Danger = true, Enabled = false };
            _btnOppLose.Click += async (_, _) => await TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind.Lose);

            _btnOppCancel = new SecondaryButton { Text = "Cancel", Danger = true, Enabled = false };
            _btnOppCancel.Click += async (_, _) => await TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind.Cancel);

            _btnOppArchive = new SecondaryButton { Text = "Archive", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnOppArchive.Click += async (_, _) => await ArchiveSelectedOpportunityAsync();

            _oppActionPanel.Controls.AddRange(
            [
                _btnOppEdit,
                _btnOppStage,
                _btnOppLose,
                _btnOppCancel,
                _btnOppArchive,
            ]);
        }

        (_oppBanner, _lblOppBanner, _btnOppRetry) = CreateBannerControls(async (_, _) => await RefreshAllAsync());

        _oppGrid = new DataGridView();
        GridStyler.Apply(_oppGrid, this);
        GridStyler.EnableScrollForwarding(_oppGrid);
        BuildOpportunityColumns();
        _oppGrid.SelectionChanged += async (_, _) =>
        {
            if (!_isBindingOppGrid)
            {
                await OnSelectedOpportunityChangedAsync();
            }
        };
        _oppGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0) ViewSelectedOpportunityDetails();
        };
        _oppGrid.CellPainting += OnOpportunityGridCellPainting;

        _lblOppEmpty = CreateEmptyLabel();
        _oppFooterPanel = new BufferedPanel { BackColor = Theme.White };
        _oppFooterPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _oppFooterPanel);
        _lblOppFooter = CreateFooterLabel();
        _oppFooterPanel.Controls.Add(_lblOppFooter);

        _oppCard.Controls.AddRange(
        [
            _cmbStageFilter,
            _cmbOppActiveFilter,
            _cmbLeadFilter,
            _cmbPropertyFilter,
        ]);
        if (_cmbAgentFilter is not null) _oppCard.Controls.Add(_cmbAgentFilter);

        _oppCard.Controls.AddRange(
        [
            _txtOppSearch,
            _btnResetFilters,
            _btnOppRefresh,
            _oppActionPanel,
            _oppBanner,
            _oppGrid,
            _lblOppEmpty,
            _oppFooterPanel,
        ]);

        // ===================================================================
        // Lower Card: Offers
        // ===================================================================
        _offersCard = new CardPanel
        {
            Title = "Offers",
            Subtitle = "Select a Sales Opportunity above to inspect and manage its offers.",
        };

        _cmbOfferStatusFilter = CreateDropdown();
        _cmbOfferStatusFilter.Items.AddRange(
        [
            new OfferStatusFilterOption("All Statuses", null),
            new OfferStatusFilterOption("Draft", OfferStatuses.Draft),
            new OfferStatusFilterOption("Submitted", OfferStatuses.Submitted),
            new OfferStatusFilterOption("Accepted", OfferStatuses.Accepted),
            new OfferStatusFilterOption("Rejected", OfferStatuses.Rejected),
            new OfferStatusFilterOption("Withdrawn", OfferStatuses.Withdrawn),
            new OfferStatusFilterOption("Expired", OfferStatuses.Expired),
        ]);
        _cmbOfferStatusFilter.SelectedIndex = 0;
        _cmbOfferStatusFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOffersForSelectedAsync();
        };

        _cmbOfferActiveFilter = CreateDropdown();
        _cmbOfferActiveFilter.Items.AddRange(["Active Only", "Archived Only"]);
        _cmbOfferActiveFilter.SelectedIndex = 0;
        _cmbOfferActiveFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOffersForSelectedAsync();
        };

        _btnOfferRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh, Enabled = false };
        _btnOfferRefresh.Click += async (_, _) => await LoadOffersForSelectedAsync();

        if (IsAgent)
        {
            _btnNewOffer = new PrimaryButton { Text = "New Offer", Glyph = Glyphs.Add, Enabled = false };
            _btnNewOffer.Click += async (_, _) => await AddOfferAsync();
        }

        _offerActionPanel = CreateBorderedStrip();
        _lblOfferActionHint = CreateHintLabel();
        _btnOfferDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnOfferDetails.Click += (_, _) => ViewSelectedOfferDetails();

        _offerActionPanel.Controls.Add(_lblOfferActionHint);
        _offerActionPanel.Controls.Add(_btnOfferDetails);

        if (IsAgent)
        {
            _btnOfferEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnOfferEdit.Click += async (_, _) => await EditSelectedOfferAsync();

            _btnOfferSubmit = new SecondaryButton { Text = "Submit", Enabled = false };
            _btnOfferSubmit.Click += async (_, _) => await SubmitSelectedOfferAsync();

            _btnOfferAccept = new SecondaryButton { Text = "Accept", Enabled = false };
            _btnOfferAccept.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Accept);

            _btnOfferReject = new SecondaryButton { Text = "Reject", Danger = true, Enabled = false };
            _btnOfferReject.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Reject);

            _btnOfferWithdraw = new SecondaryButton { Text = "Withdraw", Danger = true, Enabled = false };
            _btnOfferWithdraw.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Withdraw);

            _btnOfferExpire = new SecondaryButton { Text = "Expire", Enabled = false };
            _btnOfferExpire.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Expire);

            _btnOfferArchive = new SecondaryButton { Text = "Archive", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnOfferArchive.Click += async (_, _) => await ArchiveSelectedOfferAsync();

            _offerActionPanel.Controls.AddRange(
            [
                _btnOfferEdit,
                _btnOfferSubmit,
                _btnOfferAccept,
                _btnOfferReject,
                _btnOfferWithdraw,
                _btnOfferExpire,
                _btnOfferArchive,
            ]);
        }

        (_offerBanner, _lblOfferBanner, _btnOfferRetry) = CreateBannerControls(async (_, _) => await LoadOffersForSelectedAsync());

        _offerGrid = new DataGridView();
        GridStyler.Apply(_offerGrid, this);
        GridStyler.EnableScrollForwarding(_offerGrid);
        BuildOfferColumns();
        _offerGrid.SelectionChanged += (_, _) =>
        {
            if (!_isBindingOfferGrid)
            {
                UpdateOfferActionState();
                SyncOfferActionPanelHeightIfNeeded();
            }
        };
        _offerGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0) ViewSelectedOfferDetails();
        };
        _offerGrid.CellPainting += OnOfferGridCellPainting;

        _lblOfferEmpty = CreateEmptyLabel();
        _offerFooterPanel = new BufferedPanel { BackColor = Theme.White };
        _offerFooterPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _offerFooterPanel);
        _lblOfferFooter = CreateFooterLabel();
        _offerFooterPanel.Controls.Add(_lblOfferFooter);

        _offersCard.Controls.AddRange(
        [
            _cmbOfferStatusFilter,
            _cmbOfferActiveFilter,
            _btnOfferRefresh,
        ]);
        if (_btnNewOffer is not null) _offersCard.Controls.Add(_btnNewOffer);

        _offersCard.Controls.AddRange(
        [
            _offerActionPanel,
            _offerBanner,
            _offerGrid,
            _lblOfferEmpty,
            _offerFooterPanel,
        ]);

        _canvas.Controls.Add(_pageTitle);
        if (_btnNewOpportunity is not null) _canvas.Controls.Add(_btnNewOpportunity);
        _canvas.Controls.Add(_oppCard);
        _canvas.Controls.Add(_offersCard);

        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport);
        Controls.Add(_scrollBar);

        UpdateOpportunityActionState();
        UpdateOfferActionState();
        UpdateOfferEmptyAndFooter(0);
        _isInitialized = true;
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    // =======================================================================
    // Control Factories & Grid Columns
    // =======================================================================
    private ComboBox CreateDropdown()
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(combo, this);
        return combo;
    }

    private BufferedPanel CreateBorderedStrip()
    {
        var panel = new BufferedPanel
        {
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
        };
        panel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, panel);
        return panel;
    }

    private static Label CreateHintLabel() => new()
    {
        AutoSize = false,
        BackColor = Theme.SurfaceSubtle,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Label CreateEmptyLabel() => new()
    {
        Visible = false,
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleCenter,
    };

    private static Label CreateFooterLabel() => new()
    {
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static (Panel Banner, Label Label, SecondaryButton Retry) CreateBannerControls(EventHandler onRetry)
    {
        var banner = new Panel
        {
            Visible = false,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        var label = new Label
        {
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        var retry = new SecondaryButton { Text = "Retry", Visible = false };
        retry.Click += onRetry;
        banner.Controls.Add(label);
        banner.Controls.Add(retry);
        return (banner, label, retry);
    }

    private void BuildOpportunityColumns()
    {
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code" });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Opportunity" });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lead", HeaderText = "Buyer Lead" });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Property" });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Stage", HeaderText = "Stage" });
        var valueCol = new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "Est. / Won Value (₱)" };
        GridStyler.AlignRight(valueCol);
        _oppGrid.Columns.Add(valueCol);
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Agent", HeaderText = "Assigned Agent" });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "CloseDate", HeaderText = "Target / Closed" });
        GridStyler.ApplyResponsiveColumns(_oppGrid, this, OppColumnSpecs);
    }

    private void BuildOfferColumns()
    {
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code" });
        var amountCol = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Offer Amount (₱)" };
        GridStyler.AlignRight(amountCol);
        _offerGrid.Columns.Add(amountCol);
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Financing", HeaderText = "Financing" });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expiration", HeaderText = "Expires (UTC Date)" });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Closing", HeaderText = "Proposed Close" });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Submitted", HeaderText = "Submitted / Responded" });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Terms / Decision Notes" });
        GridStyler.ApplyResponsiveColumns(_offerGrid, this, OfferColumnSpecs);
    }

    private void OnOpportunityGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        => PaintBadgeColumn(_oppGrid, "Stage", e);

    private void OnOfferGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        => PaintBadgeColumn(_offerGrid, "Status", e);

    private void PaintBadgeColumn(DataGridView grid, string columnName, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0 || grid.Columns[e.ColumnIndex].Name != columnName)
        {
            return;
        }

        string label = e.Value as string ?? string.Empty;
        if (string.IsNullOrWhiteSpace(label))
        {
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);
            e.Handled = true;
            return;
        }

        GridStyler.PaintBadgeCell(grid, this, e, label);
    }

    // =======================================================================
    // Lifecycle, Scrolling & Responsive Layout
    // =======================================================================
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
        if (IsDisposed)
        {
            return;
        }

        _scrollBar.Width = this.Px(12);
        SyncCanvasToViewport();
        LayoutCanvas();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            var oppsTask = LoadOpportunitiesAsync();
            var lookupsTask = LoadSupportingLookupsAsync();
            await Task.WhenAll(oppsTask, lookupsTask);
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
            if (_canvas.Width != hostWidth)
            {
                _canvas.Width = hostWidth;
            }

            int pad = this.Px(Theme.Spacing.Page);
            int gapCards = this.Px(Theme.Spacing.Large);
            int width = Math.Max(this.Px(540), hostWidth - pad * 2);

            if (_btnNewOpportunity is not null)
            {
                int addW = GridStyler.MeasureButtonWidth(this, _btnNewOpportunity, 160);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addW - this.Px(16)), this.Px(60));
                _btnNewOpportunity.Bounds = new Rectangle(pad + width - addW, pad + this.Px(6), addW, this.Px(40));
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
            }

            int topStart = _pageTitle.Bottom + this.Px(12);
            int availableForCards = Math.Max(0, hostHeight - topStart - gapCards - pad);
            int minOppHeight = this.Px(450);
            int minOffersHeight = this.Px(400);

            int oppH;
            int offersH;
            if (availableForCards >= minOppHeight + minOffersHeight)
            {
                oppH = Math.Max(minOppHeight, (int)(availableForCards * 0.53));
                offersH = Math.Max(minOffersHeight, availableForCards - oppH);
            }
            else
            {
                oppH = minOppHeight;
                offersH = minOffersHeight;
            }

            _oppCard.Bounds = new Rectangle(pad, topStart, width, oppH);
            _offersCard.Bounds = new Rectangle(pad, _oppCard.Bottom + gapCards, width, offersH);

            LayoutOpportunitiesCard();
            LayoutOffersCard();

            int totalCanvasHeight = _offersCard.Bottom + pad;
            if (_canvas.Height != totalCanvasHeight)
            {
                _canvas.Height = totalCanvasHeight;
            }

            UpdateScrollRange();
        }
        finally
        {
            _layingOutCanvas = false;
        }
    }

    private void LayoutOpportunitiesCard()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbStageFilter.Font = bodyFont;
        _cmbOppActiveFilter.Font = bodyFont;
        _cmbLeadFilter.Font = bodyFont;
        _cmbPropertyFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;
        _txtOppSearch.Font = bodyFont;
        _lblOppActionHint.Font = smallFont;
        _lblOppBanner.Font = bannerFont;
        _lblOppEmpty.Font = bodyFont;
        _lblOppFooter.Font = smallFont;

        GridStyler.Apply(_oppGrid, this);

        var area = _oppCard.DisplayRectangle;
        int gap = this.Px(GridStyler.ToolbarGap);
        int sectionGap = this.Px(GridStyler.SectionGap);
        int nextY = LayoutOpportunityFilters(area.Left, area.Top, area.Width, gap);

        var buttons = new List<Control> { _btnOppPayments, _btnOppDetails };
        if (_btnOppArchive is not null) buttons.Insert(0, _btnOppArchive);
        if (_btnOppCancel is not null) buttons.Insert(0, _btnOppCancel);
        if (_btnOppLose is not null) buttons.Insert(0, _btnOppLose);
        if (_btnOppStage is not null) buttons.Insert(0, _btnOppStage);
        if (_btnOppEdit is not null) buttons.Insert(0, _btnOppEdit);

        int actionH = LayoutActionBar(_oppActionPanel, _lblOppActionHint, buttons, area.Left, nextY, area.Width);
        nextY += actionH + sectionGap;

        if (_oppBanner.Visible)
        {
            nextY = LayoutBanner(_oppBanner, _lblOppBanner, _btnOppRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(GridStyler.FooterHeight);
        int footerGap = this.Px(8);
        int gridH = Math.Max(this.Px(140), area.Bottom - nextY - footerH - footerGap);
        _oppGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_oppGrid, this, OppColumnSpecs);

        _oppFooterPanel.Bounds = new Rectangle(area.Left, _oppGrid.Bottom + footerGap, area.Width, footerH);
        _lblOppFooter.Bounds = new Rectangle(0, this.Px(4), area.Width, footerH - this.Px(4));

        PositionEmptyOverlay(_oppGrid, _lblOppEmpty);
    }

    private int LayoutOpportunityFilters(int left, int top, int width, int gap)
    {
        int rowH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);

        int stageW = this.Px(152);
        int activeW = this.Px(126);
        int leadW = this.Px(174);
        int propW = this.Px(178);
        int agentW = _cmbAgentFilter is not null ? this.Px(168) : 0;
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 78);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnOppRefresh, 96);

        Control[] dropdowns = _cmbAgentFilter is not null
            ? [_cmbStageFilter, _cmbOppActiveFilter, _cmbLeadFilter, _cmbPropertyFilter, _cmbAgentFilter]
            : [_cmbStageFilter, _cmbOppActiveFilter, _cmbLeadFilter, _cmbPropertyFilter];

        int[] widths = _cmbAgentFilter is not null
            ? [stageW, activeW, leadW, propW, agentW]
            : [stageW, activeW, leadW, propW];

        int curX = left;
        int curY = top;
        for (int i = 0; i < dropdowns.Length; i++)
        {
            int w = widths[i];
            if (curX > left && curX + w > left + width)
            {
                curX = left;
                curY += btnH + rowGap;
            }

            dropdowns[i].Bounds = new Rectangle(curX, curY + (btnH - rowH) / 2, Math.Min(w, width), rowH);
            curX += w + gap;
        }

        int buttonsW = resetW + gap + refreshW;
        int minSearchW = this.Px(210);
        int searchY;

        if (curX > left && left + width - curX - buttonsW - gap >= minSearchW)
        {
            searchY = curY;
            _btnOppRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnOppRefresh.Left - gap - resetW, searchY, resetW, btnH);
            _txtOppSearch.Bounds = new Rectangle(curX, searchY + (btnH - rowH) / 2, Math.Max(minSearchW, _btnResetFilters.Left - gap - curX), rowH);
        }
        else
        {
            searchY = curY + btnH + rowGap;
            _btnOppRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnOppRefresh.Left - gap - resetW, searchY, resetW, btnH);
            _txtOppSearch.Bounds = new Rectangle(left, searchY + (btnH - rowH) / 2, Math.Max(this.Px(140), _btnResetFilters.Left - gap - left), rowH);
        }

        return searchY + btnH + this.Px(GridStyler.SectionGap);
    }

    private void LayoutOffersCard()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbOfferStatusFilter.Font = bodyFont;
        _cmbOfferActiveFilter.Font = bodyFont;
        _lblOfferActionHint.Font = smallFont;
        _lblOfferBanner.Font = bannerFont;
        _lblOfferEmpty.Font = bodyFont;
        _lblOfferFooter.Font = smallFont;

        GridStyler.Apply(_offerGrid, this);

        var area = _offersCard.DisplayRectangle;
        int gap = this.Px(GridStyler.ToolbarGap);
        int sectionGap = this.Px(GridStyler.SectionGap);
        int rowH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);

        int statusW = this.Px(148);
        int activeW = this.Px(130);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnOfferRefresh, 96);
        int addW = _btnNewOffer is not null ? GridStyler.MeasureButtonWidth(this, _btnNewOffer, 128) : 0;

        _cmbOfferStatusFilter.Bounds = new Rectangle(area.Left, area.Top + (btnH - rowH) / 2, statusW, rowH);
        _cmbOfferActiveFilter.Bounds = new Rectangle(_cmbOfferStatusFilter.Right + gap, area.Top + (btnH - rowH) / 2, activeW, rowH);

        if (_btnNewOffer is not null)
        {
            _btnNewOffer.Bounds = new Rectangle(area.Right - addW, area.Top, addW, btnH);
            _btnOfferRefresh.Bounds = new Rectangle(_btnNewOffer.Left - gap - refreshW, area.Top, refreshW, btnH);
        }
        else
        {
            _btnOfferRefresh.Bounds = new Rectangle(area.Right - refreshW, area.Top, refreshW, btnH);
        }

        int nextY = area.Top + btnH + sectionGap;

        var buttons = new List<Control> { _btnOfferDetails };
        if (_btnOfferArchive is not null) buttons.Insert(0, _btnOfferArchive);
        if (_btnOfferExpire is not null) buttons.Insert(0, _btnOfferExpire);
        if (_btnOfferWithdraw is not null) buttons.Insert(0, _btnOfferWithdraw);
        if (_btnOfferReject is not null) buttons.Insert(0, _btnOfferReject);
        if (_btnOfferAccept is not null) buttons.Insert(0, _btnOfferAccept);
        if (_btnOfferSubmit is not null) buttons.Insert(0, _btnOfferSubmit);
        if (_btnOfferEdit is not null) buttons.Insert(0, _btnOfferEdit);

        int actionH = LayoutActionBar(_offerActionPanel, _lblOfferActionHint, buttons, area.Left, nextY, area.Width);
        nextY += actionH + sectionGap;

        if (_offerBanner.Visible)
        {
            nextY = LayoutBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(GridStyler.FooterHeight);
        int footerGap = this.Px(8);
        int gridH = Math.Max(this.Px(130), area.Bottom - nextY - footerH - footerGap);
        _offerGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_offerGrid, this, OfferColumnSpecs);

        _offerFooterPanel.Bounds = new Rectangle(area.Left, _offerGrid.Bottom + footerGap, area.Width, footerH);
        _lblOfferFooter.Bounds = new Rectangle(0, this.Px(4), area.Width, footerH - this.Px(4));

        PositionEmptyOverlay(_offerGrid, _lblOfferEmpty);
    }

    private int LayoutActionBar(BufferedPanel panel, Label hintLabel, List<Control> buttons, int left, int top, int width) =>
        GridStyler.LayoutActionStrip(
            this,
            panel,
            hintLabel,
            buttons,
            left,
            top,
            width,
            minInlineHintLogicalWidth: 180,
            detailsLogicalMinWidth: 106,
            defaultButtonLogicalMinWidth: 76);

    private void SyncOppActionPanelHeightIfNeeded()
    {
        var area = _oppCard.DisplayRectangle;
        if (area.Width <= 0) return;

        var buttons = new List<Control> { _btnOppPayments, _btnOppDetails };
        if (_btnOppArchive is not null) buttons.Insert(0, _btnOppArchive);
        if (_btnOppCancel is not null) buttons.Insert(0, _btnOppCancel);
        if (_btnOppLose is not null) buttons.Insert(0, _btnOppLose);
        if (_btnOppStage is not null) buttons.Insert(0, _btnOppStage);
        if (_btnOppEdit is not null) buttons.Insert(0, _btnOppEdit);

        if (LayoutActionBar(_oppActionPanel, _lblOppActionHint, buttons, area.Left, _oppActionPanel.Top, area.Width) != _oppActionPanel.Height)
        {
            LayoutOpportunitiesCard();
        }
    }

    private void SyncOfferActionPanelHeightIfNeeded()
    {
        var area = _offersCard.DisplayRectangle;
        if (area.Width <= 0) return;

        var buttons = new List<Control> { _btnOfferDetails };
        if (_btnOfferArchive is not null) buttons.Insert(0, _btnOfferArchive);
        if (_btnOfferExpire is not null) buttons.Insert(0, _btnOfferExpire);
        if (_btnOfferWithdraw is not null) buttons.Insert(0, _btnOfferWithdraw);
        if (_btnOfferReject is not null) buttons.Insert(0, _btnOfferReject);
        if (_btnOfferAccept is not null) buttons.Insert(0, _btnOfferAccept);
        if (_btnOfferSubmit is not null) buttons.Insert(0, _btnOfferSubmit);
        if (_btnOfferEdit is not null) buttons.Insert(0, _btnOfferEdit);

        if (LayoutActionBar(_offerActionPanel, _lblOfferActionHint, buttons, area.Left, _offerActionPanel.Top, area.Width) != _offerActionPanel.Height)
        {
            LayoutOffersCard();
        }
    }

    private int LayoutBanner(Panel banner, Label label, SecondaryButton retryBtn, int left, int top, int width, int gap)
    {
        int retryW = retryBtn.Visible ? this.Px(82) : 0;
        int textW = Math.Max(this.Px(140), width - this.Px(20) - (retryW > 0 ? retryW + gap : 0));
        int h = LeadDialogHelper.MeasureHeight(this, label.Text, label.Font, textW, this.Px(34), verticalPadding: 12);

        banner.Bounds = new Rectangle(left, top, width, h);
        if (retryBtn.Visible)
        {
            int retryH = this.Px(26);
            retryBtn.Bounds = new Rectangle(banner.Width - this.Px(10) - retryW, (banner.Height - retryH) / 2, retryW, retryH);
            label.Bounds = new Rectangle(this.Px(10), this.Px(2), textW, banner.Height - this.Px(4));
        }
        else
        {
            label.Bounds = new Rectangle(this.Px(10), this.Px(2), banner.Width - this.Px(20), banner.Height - this.Px(4));
        }

        return banner.Bottom + this.Px(6);
    }

    private void PositionEmptyOverlay(DataGridView grid, Label emptyLabel)
    {
        int emptyTop = grid.Top + grid.ColumnHeadersHeight + this.Px(6);
        int emptyH = Math.Max(this.Px(34), grid.Bottom - emptyTop - this.Px(6));
        emptyLabel.Bounds = new Rectangle(grid.Left + this.Px(12), emptyTop, Math.Max(this.Px(100), grid.Width - this.Px(24)), emptyH);
        if (emptyLabel.Visible)
        {
            emptyLabel.BringToFront();
        }
    }

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    // =======================================================================
    // Filters & Supporting Lookups
    // =======================================================================
    private async Task ResetAllFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbStageFilter.SelectedIndex = 0;
            _cmbOppActiveFilter.SelectedIndex = 0;
            if (_cmbLeadFilter.Items.Count > 0) _cmbLeadFilter.SelectedIndex = 0;
            if (_cmbPropertyFilter.Items.Count > 0) _cmbPropertyFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _txtOppSearch.Text = string.Empty;

            _cmbOfferStatusFilter.SelectedIndex = 0;
            _cmbOfferActiveFilter.SelectedIndex = 0;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadOpportunitiesAsync();
    }

    private async Task RefreshAllAsync()
    {
        var oppsTask = LoadOpportunitiesAsync();
        var lookupsTask = LoadSupportingLookupsAsync();
        await Task.WhenAll(oppsTask, lookupsTask);
    }

    private async Task LoadSupportingLookupsAsync()
    {
        var result = await _controller.LoadSupportingLookupsAsync(_viewCts.Token);
        if (IsDisposed || result.WasCanceled || result.SessionExpired) return;

        if (_controller.LeadsLoaded) PopulateLeadFilterOptions();
        if (_controller.PropertiesLoaded) PopulatePropertyFilterOptions();
        if (_controller.AgentsLoaded) PopulateAgentFilterOptions();

        if (result.AgentsUpdated && _controller.Opportunities.Count > 0)
        {
            BindOpportunitiesGrid();
        }
    }

    private void PopulateLeadFilterOptions()
    {
        var prev = _cmbLeadFilter.SelectedItem as SalesLeadFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbLeadFilter.Items.Clear();
            foreach (var option in _controller.BuildLeadFilterOptions())
            {
                _cmbLeadFilter.Items.Add(option);
            }

            int idx = 0;
            if (prev?.LeadId is int prevId)
            {
                for (int i = 0; i < _cmbLeadFilter.Items.Count; i++)
                {
                    if (_cmbLeadFilter.Items[i] is SalesLeadFilterOption opt && opt.LeadId == prevId)
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbLeadFilter.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void PopulatePropertyFilterOptions()
    {
        var prev = _cmbPropertyFilter.SelectedItem as SalesPropertyFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbPropertyFilter.Items.Clear();
            foreach (var option in _controller.BuildPropertyFilterOptions())
            {
                _cmbPropertyFilter.Items.Add(option);
            }

            int idx = 0;
            if (prev?.PropertyId is int prevId)
            {
                for (int i = 0; i < _cmbPropertyFilter.Items.Count; i++)
                {
                    if (_cmbPropertyFilter.Items[i] is SalesPropertyFilterOption opt && opt.PropertyId == prevId)
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbPropertyFilter.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null) return;

        var prev = _cmbAgentFilter.SelectedItem as SalesAgentFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            foreach (var option in _controller.BuildAgentFilterOptions())
            {
                _cmbAgentFilter.Items.Add(option);
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.AgentUserId))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is SalesAgentFilterOption opt &&
                        string.Equals(opt.AgentUserId, prev.AgentUserId, StringComparison.Ordinal))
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

    // =======================================================================
    // Loading & Binding — Sales Opportunities
    // =======================================================================
    private SalesOpportunityQuery BuildOpportunityQuery()
    {
        var stageOpt = _cmbStageFilter.SelectedItem as StageFilterOption;
        return new SalesOpportunityQuery
        {
            Stage = stageOpt?.StageValue,
            OpenOnly = stageOpt?.OpenOnly ?? false,
            IsActive = _cmbOppActiveFilter.SelectedIndex == 0,
            LeadId = (_cmbLeadFilter.SelectedItem as SalesLeadFilterOption)?.LeadId,
            PropertyId = (_cmbPropertyFilter.SelectedItem as SalesPropertyFilterOption)?.PropertyId,
            AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as SalesAgentFilterOption)?.AgentUserId : null,
        };
    }

    public async Task LoadOpportunitiesAsync(
        int? selectOppIdAfterLoad = null,
        int? selectOfferIdAfterLoad = null,
        bool clearSelection = false)
    {
        if (IsDisposed) return;

        _oppLoadCts?.Cancel();
        _oppLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _oppLoadCts = cts;

        _isLoadingOpps = true;
        UpdateOpportunityActionState();
        UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);

        try
        {
            var result = await _controller.LoadOpportunitiesAsync(BuildOpportunityQuery(), cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded)
            {
                HideBanner(_oppBanner, _btnOppRetry, LayoutOpportunitiesCard);
                BindOpportunitiesGrid(selectOppIdAfterLoad, clearSelection);
                await SyncOffersPanelToSelectedOpportunityAsync(selectOfferIdAfterLoad, forceReload: true);
            }
            else
            {
                BindOpportunitiesGrid(clearSelection: true);
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, result.ErrorMessage ?? "Unable to load sales opportunities.", BannerKind.Error, showRetry: true);
                await SyncOffersPanelToSelectedOpportunityAsync(forceReload: false);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingOpps = false;
                if (!IsDisposed)
                {
                    UpdateOpportunityActionState();
                    UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);
                }
            }
        }
    }

    private void BindOpportunitiesGrid(int? selectOppIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectOppIdAfterLoad ?? GetSelectedOpportunity()?.SalesOpportunityId);
        var list = _controller.FilterOpportunities(_txtOppSearch.Text);

        _isBindingOppGrid = true;
        try
        {
            _oppGrid.SuspendLayout();
            _oppGrid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                string titleText = item.IsActive ? item.Title : $"{item.Title} [Archived]";
                string leadText = string.IsNullOrWhiteSpace(item.LeadName) ? $"Lead #{item.LeadId}" : item.LeadName;
                string propText = string.IsNullOrWhiteSpace(item.PropertyCode)
                    ? $"Property #{item.PropertyId}"
                    : $"{item.PropertyCode} — {item.PropertyName}";
                string stageLabel = SalesOpportunityStages.ToDisplayLabel(item.Stage);
                string valueText = item.ClosedAmount.HasValue
                    ? $"{SalesOpportunityDetailsDialog.FormatCurrencyExact(item.ClosedAmount)} (Closed)"
                    : SalesOpportunityDetailsDialog.FormatCurrencyExact(item.EstimatedValue);
                string agentText = _controller.ResolveAgentDisplay(item.AssignedAgentUserId);
                string dateText = item.ClosedAt.HasValue
                    ? AppointmentDetailsDialog.NormalizeUtc(item.ClosedAt.Value).ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture)
                    : SalesOpportunityDetailsDialog.FormatDateOnly(item.ExpectedCloseDate);

                int idx = _oppGrid.Rows.Add(
                    item.OpportunityCode,
                    titleText,
                    leadText,
                    propText,
                    stageLabel,
                    valueText,
                    agentText,
                    dateText);

                _oppGrid.Rows[idx].Tag = item;
                if (targetId.HasValue && item.SalesOpportunityId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _oppGrid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
            {
                _oppGrid.Rows[rowToSelect].Selected = true;
                _oppGrid.CurrentCell = _oppGrid.Rows[rowToSelect].Cells[0];
            }
            else if (!clearSelection && list.Count > 0 && !targetId.HasValue)
            {
                _oppGrid.Rows[0].Selected = true;
                _oppGrid.CurrentCell = _oppGrid.Rows[0].Cells[0];
            }

            _oppGrid.ResumeLayout();
        }
        finally
        {
            _isBindingOppGrid = false;
        }

        UpdateOpportunityActionState();
        SyncOppActionPanelHeightIfNeeded();
        GridStyler.ApplyResponsiveColumns(_oppGrid, this, OppColumnSpecs);
        UpdateOppEmptyAndFooter(list.Count);
    }

    // =======================================================================
    // Loading & Binding — Offers for Selected Opportunity
    // =======================================================================
    private async Task OnSelectedOpportunityChangedAsync()
    {
        UpdateOpportunityActionState();
        SyncOppActionPanelHeightIfNeeded();

        var selected = GetSelectedOpportunity();
        if (selected?.SalesOpportunityId != _controller.LoadedOffersForOppId)
        {
            await SyncOffersPanelToSelectedOpportunityAsync(forceReload: false);
        }
    }

    private async Task SyncOffersPanelToSelectedOpportunityAsync(int? selectOfferIdAfterLoad = null, bool forceReload = false)
    {
        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null)
        {
            _offersLoadCts?.Cancel();
            _controller.ClearOffers();
            _offersCard.Title = "Offers";
            _offersCard.Subtitle = "Select a Sales Opportunity above to inspect and manage its offers.";
            HideBanner(_offerBanner, _btnOfferRetry, LayoutOffersCard);
            BindOffersGrid(clearSelection: true);
            UpdateOpportunityActionState();
            return;
        }

        string propText = string.IsNullOrWhiteSpace(selectedOpp.PropertyCode)
            ? $"Property #{selectedOpp.PropertyId}"
            : $"{selectedOpp.PropertyCode} — {selectedOpp.PropertyName}";
        string archivedSuffix = selectedOpp.IsActive ? string.Empty : " • Archived";

        _offersCard.Title = $"Offers — {selectedOpp.OpportunityCode}";
        _offersCard.Subtitle = $"{selectedOpp.Title} • Buyer: {selectedOpp.LeadName} • Property: {propText} ({SalesOpportunityStages.ToDisplayLabel(selectedOpp.Stage)}{archivedSuffix})";

        if (forceReload || _controller.LoadedOffersForOppId != selectedOpp.SalesOpportunityId)
        {
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad);
        }
    }

    public async Task LoadOffersForSelectedAsync(int? selectOfferIdAfterLoad = null, bool clearSelection = false)
    {
        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null || IsDisposed)
        {
            return;
        }

        int opportunityId = selectedOpp.SalesOpportunityId;

        _offersLoadCts?.Cancel();
        _offersLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _offersLoadCts = cts;

        _isLoadingOffers = true;
        UpdateOfferActionState();
        UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);

        var query = new OfferQuery
        {
            Status = (_cmbOfferStatusFilter.SelectedItem as OfferStatusFilterOption)?.ApiStatus,
            IsActive = _cmbOfferActiveFilter.SelectedIndex == 0,
        };

        try
        {
            var result = await _controller.LoadOffersAsync(opportunityId, query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded)
            {
                HideBanner(_offerBanner, _btnOfferRetry, LayoutOffersCard);
                BindOffersGrid(selectOfferIdAfterLoad, clearSelection);
                UpdateOpportunityActionState();
            }
            else
            {
                BindOffersGrid(clearSelection: true);
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, result.ErrorMessage ?? "Unable to load offers.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingOffers = false;
                if (!IsDisposed)
                {
                    UpdateOfferActionState();
                    UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);
                }
            }
        }
    }

    private void BindOffersGrid(int? selectOfferIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectOfferIdAfterLoad ?? GetSelectedOffer()?.OfferId);

        _isBindingOfferGrid = true;
        try
        {
            _offerGrid.SuspendLayout();
            _offerGrid.Rows.Clear();

            int rowToSelect = -1;
            var offers = _controller.Offers;
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                string amountText = SalesOpportunityDetailsDialog.FormatCurrencyExact(offer.OfferAmount);
                if (!offer.IsActive) amountText = $"{amountText} [Archived]";

                string submittedOrResponded = offer.RespondedAt.HasValue
                    ? $"Responded {LeadDialogHelper.FormatTimestamp(offer.RespondedAt)}"
                    : offer.SubmittedAt.HasValue
                        ? $"Submitted {LeadDialogHelper.FormatTimestamp(offer.SubmittedAt)}"
                        : offer.WithdrawnAt.HasValue
                            ? $"Withdrawn {LeadDialogHelper.FormatTimestamp(offer.WithdrawnAt)}"
                            : "Not yet submitted";

                string notes = FormatOfferNotesSummary(offer);

                int idx = _offerGrid.Rows.Add(
                    string.IsNullOrWhiteSpace(offer.OfferCode) ? $"#{offer.OfferId}" : offer.OfferCode,
                    amountText,
                    offer.Status,
                    string.IsNullOrWhiteSpace(offer.FinancingType) ? "—" : offer.FinancingType,
                    SalesOpportunityDetailsDialog.FormatDateOnly(offer.ExpirationDate),
                    SalesOpportunityDetailsDialog.FormatDateOnly(offer.ProposedClosingDate),
                    submittedOrResponded,
                    notes);

                _offerGrid.Rows[idx].Tag = offer;
                if (targetId.HasValue && offer.OfferId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _offerGrid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
            {
                _offerGrid.Rows[rowToSelect].Selected = true;
                _offerGrid.CurrentCell = _offerGrid.Rows[rowToSelect].Cells[0];
            }

            _offerGrid.ResumeLayout();
        }
        finally
        {
            _isBindingOfferGrid = false;
        }

        UpdateOfferActionState();
        SyncOfferActionPanelHeightIfNeeded();
        GridStyler.ApplyResponsiveColumns(_offerGrid, this, OfferColumnSpecs);
        UpdateOfferEmptyAndFooter(_controller.Offers.Count);
    }

    private static string FormatOfferNotesSummary(OfferDto offer)
    {
        if (!string.IsNullOrWhiteSpace(offer.WithdrawalReason))
        {
            return $"Withdrawn: {offer.WithdrawalReason}";
        }

        if (!string.IsNullOrWhiteSpace(offer.DecisionNotes))
        {
            return $"Decision: {offer.DecisionNotes}";
        }

        return string.IsNullOrWhiteSpace(offer.TermsAndConditions) ? "—" : offer.TermsAndConditions!;
    }

    // =======================================================================
    // Empty, Footer & Action State Updates
    // =======================================================================
    private void UpdateOppEmptyAndFooter(int visibleCount)
    {
        _lblOppFooter.Text = _controller.BuildOppFooterMessage(visibleCount, _isLoadingOpps);

        if (_oppGrid.Rows.Count > 0)
        {
            _lblOppEmpty.Visible = false;
            return;
        }

        bool hasFilters = _cmbStageFilter.SelectedIndex > 0 ||
                          _cmbOppActiveFilter.SelectedIndex > 0 ||
                          _cmbLeadFilter.SelectedIndex > 0 ||
                          _cmbPropertyFilter.SelectedIndex > 0 ||
                          (_cmbAgentFilter?.SelectedIndex > 0);

        _lblOppEmpty.Text = _controller.BuildOppEmptyMessage(_isLoadingOpps, hasFilters);
        _lblOppEmpty.Visible = true;
        _lblOppEmpty.BringToFront();
    }

    private void UpdateOfferEmptyAndFooter(int visibleCount)
    {
        var selectedOpp = GetSelectedOpportunity();
        _lblOfferFooter.Text = _controller.BuildOfferFooterMessage(selectedOpp, visibleCount, _isLoadingOffers);

        if (selectedOpp is not null && _offerGrid.Rows.Count > 0)
        {
            _lblOfferEmpty.Visible = false;
            return;
        }

        bool hasFilters = _cmbOfferStatusFilter.SelectedIndex > 0 || _cmbOfferActiveFilter.SelectedIndex > 0;
        _lblOfferEmpty.Text = _controller.BuildOfferEmptyMessage(selectedOpp, _isLoadingOffers, hasFilters);
        _lblOfferEmpty.Visible = true;
        _lblOfferEmpty.BringToFront();
    }

    private SalesOpportunityDto? GetSelectedOpportunity() =>
        _oppGrid.SelectedRows.Count > 0 ? _oppGrid.SelectedRows[0].Tag as SalesOpportunityDto : null;

    private OfferDto? GetSelectedOffer() =>
        _offerGrid.SelectedRows.Count > 0 ? _offerGrid.SelectedRows[0].Tag as OfferDto : null;

    private void UpdateOpportunityActionState()
    {
        var selected = GetSelectedOpportunity();
        bool busy = _isLoadingOpps || _isMutatingOpp || _isMutatingOffer;
        var state = _controller.EvaluateOpportunityActionState(selected, busy);

        _cmbStageFilter.Enabled = state.CanFilter;
        _cmbOppActiveFilter.Enabled = state.CanFilter;
        _cmbLeadFilter.Enabled = state.CanFilter;
        _cmbPropertyFilter.Enabled = state.CanFilter;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Enabled = state.CanFilter;
        _btnResetFilters.Enabled = state.CanResetFilters;
        _btnOppRefresh.Enabled = state.CanRefresh;
        _btnOppRetry.Enabled = state.CanRetry;
        _btnOppDetails.Enabled = state.CanViewDetails;
        _btnOppPayments.Enabled = state.CanViewPayments;

        if (_btnNewOpportunity is not null)
        {
            _btnNewOpportunity.Enabled = state.CanAdd;
        }

        if (IsAgent)
        {
            if (_btnOppEdit is not null) _btnOppEdit.Enabled = state.CanEdit;
            if (_btnOppStage is not null) _btnOppStage.Enabled = state.CanChangeStage;
            if (_btnOppLose is not null) _btnOppLose.Enabled = state.CanLose;
            if (_btnOppCancel is not null) _btnOppCancel.Enabled = state.CanCancel;
            if (_btnOppArchive is not null) _btnOppArchive.Enabled = state.CanArchive;
        }

        _lblOppActionHint.Text = state.ActionHint;
    }

    private void UpdateOfferActionState()
    {
        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        bool busy = _isLoadingOffers || _isMutatingOffer || _isMutatingOpp;
        var state = _controller.EvaluateOfferActionState(selectedOpp, selectedOffer, busy);

        _cmbOfferStatusFilter.Enabled = state.CanFilter;
        _cmbOfferActiveFilter.Enabled = state.CanFilter;
        _btnOfferRefresh.Enabled = state.CanRefresh;
        _btnOfferRetry.Enabled = state.CanRetry;
        _btnOfferDetails.Enabled = state.CanViewDetails;

        if (_btnNewOffer is not null)
        {
            _btnNewOffer.Enabled = state.CanAdd;
        }

        if (IsAgent)
        {
            if (_btnOfferEdit is not null) _btnOfferEdit.Enabled = state.CanEdit;
            if (_btnOfferSubmit is not null) _btnOfferSubmit.Enabled = state.CanSubmit;
            if (_btnOfferAccept is not null) _btnOfferAccept.Enabled = state.CanAccept;
            if (_btnOfferReject is not null) _btnOfferReject.Enabled = state.CanReject;
            if (_btnOfferWithdraw is not null) _btnOfferWithdraw.Enabled = state.CanWithdraw;
            if (_btnOfferExpire is not null) _btnOfferExpire.Enabled = state.CanExpire;
            if (_btnOfferArchive is not null) _btnOfferArchive.Enabled = state.CanArchive;
        }

        _lblOfferActionHint.Text = state.ActionHint;
    }

    // =======================================================================
    // Sales Opportunity Actions
    // =======================================================================
    private void ViewSelectedOpportunityDetails()
    {
        var selected = GetSelectedOpportunity();
        if (selected is null || IsDisposed) return;

        using var dialog = new SalesOpportunityDetailsDialog(_controller, selected);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _controller.IsAuthenticated && dialog.CurrentItem.SalesOpportunityId == selected.SalesOpportunityId)
        {
            if (_controller.ReplaceCachedOpportunity(dialog.CurrentItem))
            {
                BindOpportunitiesGrid(selectOppIdAfterLoad: selected.SalesOpportunityId);
            }
        }
    }

    private async Task ViewSelectedOpportunityPaymentsAsync()
    {
        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsWon(selected.Stage) || IsDisposed)
        {
            return;
        }

        using var dialog = new OpportunityPaymentSummaryDialog(_api, selected, _controller.AgentsLoaded ? _controller.AgentLookup : null);
        dialog.ShowDialog(this);
        if (dialog.HasChanges && !IsDisposed)
        {
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: selected.SalesOpportunityId);
        }
    }

    private async Task AddOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        IReadOnlyList<LeadDto>? leadsArg = _controller.LeadsLoaded ? _controller.Leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _controller.PropertiesLoaded ? _controller.Properties : null;
        int? preLeadId = (_cmbLeadFilter.SelectedItem as SalesLeadFilterOption)?.LeadId;
        int? prePropId = (_cmbPropertyFilter.SelectedItem as SalesPropertyFilterOption)?.PropertyId;

        using var dialog = new SalesOpportunityEditorDialog(_controller, leadsArg, propsArg, preLeadId, prePropId);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: saved?.SalesOpportunityId);
            if (!_controller.HasOppLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Created sales opportunity '{saved.OpportunityCode}' in {saved.Stage} stage.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new SalesOpportunityEditorDialog(_controller, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: saved?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_controller.HasOppLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Updated sales opportunity '{saved.OpportunityCode}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ChangeSelectedOpportunityStageAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new OpportunityStageDialog(_controller, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: updated?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_controller.HasOppLoadError && updated is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Moved '{updated.OpportunityCode}' to {SalesOpportunityStages.ToDisplayLabel(updated.Stage)} stage.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind kind)
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new OpportunityOutcomeDialog(_controller, selected, kind);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: updated?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_controller.HasOppLoadError && updated is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Opportunity '{updated.OpportunityCode}' marked as {SalesOpportunityStages.ToDisplayLabel(updated.Stage)} (any active Draft offers withdrawn).",
                    BannerKind.Success,
                    showRetry: false);
            }
        }
    }

    private async Task ArchiveSelectedOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || SalesOpportunityStages.IsWon(selected.Stage)) return;

        string leadText = string.IsNullOrWhiteSpace(selected.LeadName) ? $"Lead #{selected.LeadId}" : selected.LeadName;
        string propText = string.IsNullOrWhiteSpace(selected.PropertyCode)
            ? $"Property #{selected.PropertyId}"
            : $"{selected.PropertyCode} — {selected.PropertyName}";
        string valueText = selected.EstimatedValue.HasValue
            ? Formatters.CurrencyExact(selected.EstimatedValue.Value)
            : "—";

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm Archive Sales Opportunity — {selected.OpportunityCode}",
            HeaderTitle = "Archive Sales Opportunity",
            HeaderSubtitle = $"{selected.OpportunityCode} — {selected.Title}",
            BadgeText = SalesOpportunityStages.ToDisplayLabel(selected.Stage),
            SummaryTitle = "Sales Opportunity to Archive",
            SummarySubtitle = "Review opportunity details and Draft offer side effects before archiving.",
            Rows =
            [
                ("Opportunity", $"{selected.OpportunityCode} — {selected.Title}", UiValueKind.Text),
                ("Current Stage", SalesOpportunityStages.ToDisplayLabel(selected.Stage), UiValueKind.Text),
                ("Buyer Lead", leadText, UiValueKind.Text),
                ("Property", propText, UiValueKind.Text),
                ("Estimated Value", valueText, UiValueKind.Numeric),
            ],
            ImpactMessage = "Archiving hides this Sales Opportunity from active pipeline views (it can later be restored from Archived Records), EXCEPT any associated active Draft offers will be permanently withdrawn and will remain Withdrawn even if this opportunity is restored. Archiving is blocked if an Accepted or Submitted offer exists.",
            ConfirmButtonText = "Yes, Archive",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Warning,
            DangerConfirmButton = true,
        });

        if (!confirmed || IsDisposed) return;

        await ExecuteDirectOppMutationAsync(
            $"Archiving opportunity '{selected.OpportunityCode}'...",
            () => _controller.ArchiveOpportunityAsync(selected, _viewCts.Token),
            keepSelectedId: _cmbOppActiveFilter.SelectedIndex == 1);
    }

    private async Task ExecuteDirectOppMutationAsync(
        string progressMessage,
        Func<Task<SalesOperationResult<SalesOpportunityDto>>> operation,
        bool keepSelectedId)
    {
        _isMutatingOpp = true;
        UpdateOpportunityActionState();
        UpdateOfferActionState();
        ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await operation();
            if (IsDisposed || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded && result.Data is not null)
            {
                _isMutatingOpp = false;
                await LoadOpportunitiesAsync(
                    selectOppIdAfterLoad: keepSelectedId ? result.Data.SalesOpportunityId : null,
                    clearSelection: !keepSelectedId && _controller.Opportunities.Count <= 1);
                if (!_controller.HasOppLoadError && !IsDisposed)
                {
                    ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                        result.SuccessMessage ?? $"Updated sales opportunity '{result.Data.OpportunityCode}'.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    result.ErrorMessage ?? "Unable to update sales opportunity.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingOpp = false;
            if (!IsDisposed)
            {
                UpdateOpportunityActionState();
                UpdateOfferActionState();
                UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);
            }
        }
    }

    // =======================================================================
    // Offer Actions
    // =======================================================================
    private void ViewSelectedOfferDetails()
    {
        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || IsDisposed) return;

        using var dialog = new OfferDetailsDialog(_controller, selectedOpp, selectedOffer);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _controller.IsAuthenticated && dialog.CurrentOffer.OfferId == selectedOffer.OfferId)
        {
            if (_controller.ReplaceCachedOffer(dialog.CurrentOffer))
            {
                BindOffersGrid(selectOfferIdAfterLoad: selectedOffer.OfferId);
            }
        }
    }

    private async Task AddOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null || !selectedOpp.IsActive || !SalesOpportunityStages.IsOpen(selectedOpp.Stage)) return;

        using var dialog = new OfferEditorDialog(_controller, selectedOpp);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOffer;
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: saved?.OfferId);
            if (!_controller.HasOfferLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                    $"Created Draft offer '{(string.IsNullOrWhiteSpace(saved.OfferCode) ? $"#{saved.OfferId}" : saved.OfferCode)}' for {SalesOpportunityDetailsDialog.FormatCurrencyExact(saved.OfferAmount)}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.IsDraft(selectedOffer.Status))
        {
            return;
        }

        using var dialog = new OfferEditorDialog(_controller, selectedOpp, selectedOffer);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOffer;
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: saved?.OfferId ?? selectedOffer.OfferId);
            if (!_controller.HasOfferLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                    $"Updated Draft offer #{saved.OfferId}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task SubmitSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.IsDraft(selectedOffer.Status))
        {
            return;
        }

        string offerLabel = string.IsNullOrWhiteSpace(selectedOffer.OfferCode)
            ? $"Offer #{selectedOffer.OfferId}"
            : $"{selectedOffer.OfferCode} (#{selectedOffer.OfferId})";
        string leadText = string.IsNullOrWhiteSpace(selectedOpp.LeadName) ? $"Lead #{selectedOpp.LeadId}" : selectedOpp.LeadName;
        string propText = string.IsNullOrWhiteSpace(selectedOpp.PropertyCode)
            ? $"Property #{selectedOpp.PropertyId}"
            : $"{selectedOpp.PropertyCode} — {selectedOpp.PropertyName}";

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm Submit Offer — #{selectedOffer.OfferId}",
            HeaderTitle = "Submit Offer for Decision",
            HeaderSubtitle = $"{offerLabel}  •  {SalesOpportunityDetailsDialog.FormatCurrencyExact(selectedOffer.OfferAmount)}",
            BadgeText = selectedOffer.Status,
            SummaryTitle = "Offer Submission Summary",
            SummarySubtitle = "Review offer terms before moving from Draft to Submitted.",
            Rows =
            [
                ("Offer", offerLabel, UiValueKind.Text),
                ("Opportunity", $"{selectedOpp.OpportunityCode} — {selectedOpp.Title}", UiValueKind.Text),
                ("Buyer Lead", leadText, UiValueKind.Text),
                ("Property", propText, UiValueKind.Text),
                ("Offer Amount", SalesOpportunityDetailsDialog.FormatCurrencyExact(selectedOffer.OfferAmount), UiValueKind.Numeric),
                ("Expiration Date", SalesOpportunityDetailsDialog.FormatDateOnly(selectedOffer.ExpirationDate), UiValueKind.Text),
            ],
            ImpactMessage = "Submitting moves this offer from Draft to Submitted, locks direct edits (cannot revert to Draft), enforces one active Submitted offer per opportunity, and automatically advances non-Negotiation opportunities to Negotiation.",
            ConfirmButtonText = "Yes, Submit Offer",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = false,
        });

        if (!confirmed || IsDisposed) return;

        await ExecuteDirectOfferMutationAsync(
            $"Submitting offer #{selectedOffer.OfferId}...",
            () => _controller.SubmitOfferAsync(selectedOpp, selectedOffer, _viewCts.Token),
            reloadParentOpportunity: true,
            oppId: selectedOpp.SalesOpportunityId,
            selectOfferAfter: true);
    }

    private async Task TransitionSelectedOfferAsync(OfferTransitionKind kind)
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive)
        {
            return;
        }

        using var dialog = new OfferTransitionDialog(_controller, selectedOpp, selectedOffer, kind);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOffer;
            int oppId = selectedOpp.SalesOpportunityId;
            int? targetOfferId = updated?.OfferId ?? selectedOffer.OfferId;

            if (kind == OfferTransitionKind.Accept)
            {
                await LoadOpportunitiesAsync(selectOppIdAfterLoad: oppId, selectOfferIdAfterLoad: targetOfferId);
                if (!_controller.HasOppLoadError && updated is not null && !IsDisposed)
                {
                    ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                        $"Offer #{updated.OfferId} accepted — opportunity '{selectedOpp.OpportunityCode}' is now Won.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: targetOfferId);
                if (!_controller.HasOfferLoadError && updated is not null && !IsDisposed)
                {
                    ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                        $"Offer #{updated.OfferId} marked as {updated.Status}.",
                        BannerKind.Success, showRetry: false);
                }
            }
        }
    }

    private async Task ArchiveSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            SalesOpportunityStages.IsWon(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.CanArchive(selectedOffer.Status))
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Archive Offer #{selectedOffer.OfferId} ({SalesOpportunityDetailsDialog.FormatCurrencyExact(selectedOffer.OfferAmount)}, {selectedOffer.Status})?",
            "Confirm Archive Offer",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectOfferMutationAsync(
            $"Archiving offer #{selectedOffer.OfferId}...",
            () => _controller.ArchiveOfferAsync(selectedOpp, selectedOffer, _viewCts.Token),
            reloadParentOpportunity: false,
            oppId: selectedOpp.SalesOpportunityId,
            selectOfferAfter: _cmbOfferActiveFilter.SelectedIndex == 1);
    }

    private async Task ExecuteDirectOfferMutationAsync(
        string progressMessage,
        Func<Task<SalesOperationResult<OfferDto>>> operation,
        bool reloadParentOpportunity,
        int oppId,
        bool selectOfferAfter)
    {
        _isMutatingOffer = true;
        UpdateOpportunityActionState();
        UpdateOfferActionState();
        ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await operation();
            if (IsDisposed || result.WasCanceled || result.SessionExpired) return;

            if (result.Succeeded && result.Data is not null)
            {
                _isMutatingOffer = false;
                int? targetOfferId = selectOfferAfter ? result.Data.OfferId : null;

                if (reloadParentOpportunity)
                {
                    await LoadOpportunitiesAsync(selectOppIdAfterLoad: oppId, selectOfferIdAfterLoad: targetOfferId);
                    if (!_controller.HasOppLoadError && !_controller.HasOfferLoadError && !IsDisposed)
                    {
                        ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                            result.SuccessMessage ?? $"Updated offer #{result.Data.OfferId}.",
                            BannerKind.Success, showRetry: false);
                    }
                }
                else
                {
                    await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: targetOfferId, clearSelection: !selectOfferAfter);
                    if (!_controller.HasOfferLoadError && !IsDisposed)
                    {
                        ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                            result.SuccessMessage ?? $"Updated offer #{result.Data.OfferId}.",
                            BannerKind.Success, showRetry: false);
                    }
                }
            }
            else
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                    result.ErrorMessage ?? "Unable to update offer.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingOffer = false;
            if (!IsDisposed)
            {
                UpdateOpportunityActionState();
                UpdateOfferActionState();
                UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);
            }
        }
    }

    // =======================================================================
    // Banner Helpers & Disposal
    // =======================================================================
    private static void ShowBanner(
        Panel banner,
        Label label,
        SecondaryButton retryBtn,
        Action relayoutCard,
        string message,
        BannerKind kind,
        bool showRetry)
    {
        label.Text = message;
        retryBtn.Visible = showRetry && kind == BannerKind.Error;

        switch (kind)
        {
            case BannerKind.Success:
                banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                banner.BackColor = Theme.Blend(Theme.Beige, Theme.White, 0.35f);
                label.ForeColor = Theme.TextSecondary;
                break;
            default:
                banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.NegativeDelta;
                break;
        }

        banner.Visible = true;
        relayoutCard();
    }

    private static void HideBanner(Panel banner, SecondaryButton retryBtn, Action relayoutCard)
    {
        if (banner.Visible)
        {
            banner.Visible = false;
            retryBtn.Visible = false;
            relayoutCard();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _oppLoadCts?.Cancel();
            _oppLoadCts?.Dispose();
            _offersLoadCts?.Cancel();
            _offersLoadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

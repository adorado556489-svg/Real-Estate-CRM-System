using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Admin-only Customer Document Review Queue workspace backed by RealEstate.api
/// (<c>GET /documents/review-queue</c>) and coordinated through <see cref="CustomerDocumentsController"/>.
/// </summary>
public sealed class DocumentReviewView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record FilterOption(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    private static readonly GridColumnSpec[] QueueColumnSpecs =
    [
        new("CustomerOrLead", 215, 175f),
        new("LeadType", 104, 84f),
        new("DocumentType", 265, 220f),
        new("Property", 195, 158f),
        new("AssignedAgent", 150, 128f),
        new("SubmittedAt", 172, 138f),
        new("Status", 184, 152f),
    ];

    private readonly CustomerDocumentsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox _cmbLeadTypeFilter;
    private readonly ComboBox _cmbDocTypeFilter;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly PrimaryButton _btnOpenReview;
    private readonly SecondaryButton _btnViewHistory;
    private readonly Control[] _actionButtons;

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;

    private readonly BufferedPanel _paginationPanel;
    private readonly Label _lblPageSummary;
    private readonly Label _lblPageSizeCaption;
    private readonly ComboBox _cmbPageSize;
    private readonly SecondaryButton _btnPrevPage;
    private readonly SecondaryButton _btnNextPage;

    private DocumentReviewQueueResponseDto? _lastPage;
    private List<CustomerDocumentSummaryDto> _pageItems = [];

    private int _currentPage = DocumentReviewQueueQuery.DefaultPage;
    private int _pageSize = DocumentReviewQueueQuery.DefaultPageSize;
    private bool _isLoading;
    private bool _hasLoadError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    public DocumentReviewView(CrmApiClient api)
        : this(new CustomerDocumentsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public DocumentReviewView(CustomerDocumentsController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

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
            _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

            _canvas.Location = Point.Empty;
            _canvas.BackColor = Theme.Canvas;
            _canvas.Layout += (_, _) => LayoutCanvas();

            _pageTitle = new PageTitle
            {
                Title = "Document Review",
                Subtitle = _controller.BuildQueueHeaderSubtitle(),
            };

            _card = new CardPanel
            {
                Title = "Customer & Property Document Review Queue",
                Subtitle = "Inspect pending submissions, verify encrypted documents, and record version-pinned decisions. Double-click a row to open.",
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search customer, lead code, document code, property, or file...",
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
            _txtSearch.KeyDown += async (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    _searchDebounceTimer.Stop();
                    await ResetPageAndLoadAsync();
                }
            };

            _cmbStatusFilter = CreateFilterDropdown();
            _cmbStatusFilter.Items.Add(new FilterOption("Pending Review", CustomerDocumentStatuses.PendingReview));
            _cmbStatusFilter.Items.Add(new FilterOption("All Statuses", null));
            _cmbStatusFilter.Items.Add(new FilterOption("Approved", CustomerDocumentStatuses.Approved));
            _cmbStatusFilter.Items.Add(new FilterOption("Rejected", CustomerDocumentStatuses.Rejected));
            _cmbStatusFilter.Items.Add(new FilterOption("Replacement Required", CustomerDocumentStatuses.ReplacementRequired));
            _cmbStatusFilter.Items.Add(new FilterOption("Expired", CustomerDocumentStatuses.Expired));
            _cmbStatusFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);
            _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _cmbLeadTypeFilter = CreateFilterDropdown();
            _cmbLeadTypeFilter.Items.Add(new FilterOption("All Lead Types", null));
            _cmbLeadTypeFilter.Items.Add(new FilterOption("Buyer", LeadTypes.Buyer));
            _cmbLeadTypeFilter.Items.Add(new FilterOption("Seller", LeadTypes.Seller));
            _cmbLeadTypeFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbLeadTypeFilter, this);
            _cmbLeadTypeFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _cmbDocTypeFilter = CreateFilterDropdown();
            _cmbDocTypeFilter.Items.Add(new FilterOption("All Document Types", null));
            foreach (string docType in CustomerDocumentTypes.All)
            {
                _cmbDocTypeFilter.Items.Add(new FilterOption(CustomerDocumentTypes.ToDisplayLabel(docType), docType));
            }
            _cmbDocTypeFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbDocTypeFilter, this);
            _cmbDocTypeFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await LoadQueueAsync();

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

            _btnOpenReview = new PrimaryButton { Text = "Open & Review", Enabled = false };
            _btnOpenReview.Click += async (_, _) => await OpenSelectedReviewAsync();

            _btnViewHistory = new SecondaryButton { Text = "View History", Enabled = false };
            _btnViewHistory.Click += (_, _) => OpenSelectedHistory();

            _actionButtons = [_btnOpenReview, _btnViewHistory];
            _actionPanel.Controls.Add(_lblActionHint);
            _actionPanel.Controls.AddRange(_actionButtons);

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
            _btnRetry.Click += async (_, _) => await LoadQueueAsync();
            _banner.Controls.AddRange([_lblBanner, _btnRetry]);

            _grid = new DataGridView();
            GridStyler.Apply(_grid, this);
            GridStyler.EnableScrollForwarding(_grid);
            BuildColumns();
            _grid.SelectionChanged += (_, _) =>
            {
                if (!_isBindingGrid) UpdateActionState();
            };
            _grid.CellDoubleClick += async (_, args) =>
            {
                if (args.RowIndex >= 0) await OpenSelectedReviewAsync();
            };
            _grid.CellPainting += OnGridCellPainting;

            _lblEmptyState = new Label
            {
                Visible = false,
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "No customer verification documents match the selected filters.",
            };

            _paginationPanel = new BufferedPanel { BackColor = Theme.White };
            _paginationPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _paginationPanel);

            _lblPageSummary = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Page 1 of 1",
            };
            _lblPageSizeCaption = new Label
            {
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Text = "Page size:",
            };
            _cmbPageSize = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Standard,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _cmbPageSize.Items.AddRange([10, 25, 50]);
            _cmbPageSize.SelectedItem = _pageSize;
            _cmbPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingFilters || _cmbPageSize.SelectedItem is not int chosen) return;
                int clamped = Math.Clamp(chosen, 1, CustomerDocumentsController.MaxPageSize);
                if (clamped != _pageSize)
                {
                    _pageSize = clamped;
                    _currentPage = 1;
                    await LoadQueueAsync();
                }
            };

            _btnPrevPage = new SecondaryButton { Text = "Previous", Glyph = Glyphs.ChevronLeft, Enabled = false };
            _btnPrevPage.Click += async (_, _) =>
            {
                if (_currentPage > 1 && !_isLoading)
                {
                    _currentPage--;
                    await LoadQueueAsync();
                }
            };

            _btnNextPage = new SecondaryButton { Text = "Next", Glyph = Glyphs.ChevronRight, Enabled = false };
            _btnNextPage.Click += async (_, _) =>
            {
                if (_lastPage is not null && _currentPage < _lastPage.TotalPages && !_isLoading)
                {
                    _currentPage++;
                    await LoadQueueAsync();
                }
            };

            _paginationPanel.Controls.AddRange([_lblPageSummary, _lblPageSizeCaption, _cmbPageSize, _btnPrevPage, _btnNextPage]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbStatusFilter,
                _cmbLeadTypeFilter,
                _cmbDocTypeFilter,
                _btnResetFilters,
                _btnRefresh,
                _actionPanel,
                _banner,
                _grid,
                _lblEmptyState,
                _paginationPanel,
            ]);

            _canvas.Controls.AddRange([_pageTitle, _card]);
            _viewport.Controls.Add(_canvas);
            Controls.AddRange([_viewport, _scrollBar]);

            _isInitialized = true;
            UpdateActionState();
            UpdatePaginationControls();
            UpdateEmptyStateOverlay();
            SyncCanvasToViewport();
            LayoutCanvas();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private static ComboBox CreateFilterDropdown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Standard,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
        DropDownWidth = 240,
    };

    private void BuildColumns()
    {
        _grid.Columns.Clear();
        _grid.Columns.AddRange(
            new DataGridViewTextBoxColumn { Name = "CustomerOrLead", HeaderText = "Customer / Lead", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "LeadType", HeaderText = "Lead Type", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "DocumentType", HeaderText = "Document Type", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Property", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "SubmittedAt", HeaderText = "Submitted", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Review Status", SortMode = DataGridViewColumnSortMode.NotSortable });
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName != "LeadType" && colName != "Status")
        {
            return;
        }

        GridStyler.PaintBadgeCell(_grid, this, e, e.Value as string);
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

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadQueueAsync();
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

            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));

            int cardTop = _pageTitle.Bottom + this.Px(14);
            int provisionalCardH = Math.Max(this.Px(440), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _txtSearch.Font = bodyFont;
            _cmbStatusFilter.Font = bodyFont;
            _cmbLeadTypeFilter.Font = bodyFont;
            _cmbDocTypeFilter.Font = bodyFont;

            _lblBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblEmptyState.Font = bodyFont;
            _lblActionHint.Font = smallFont;
            _lblPageSummary.Font = smallFont;
            _lblPageSizeCaption.Font = smallFont;
            _cmbPageSize.Font = bodyFont;

            GridStyler.Apply(_grid, this);

            var area = _card.DisplayRectangle;
            int gap = this.Px(GridStyler.ToolbarGap);
            int rowGap = this.Px(GridStyler.ToolbarRowGap);
            int sectionGap = this.Px(GridStyler.SectionGap);
            int ctrlH = this.Px(GridStyler.ControlHeight);
            int btnH = this.Px(GridStyler.ToolbarButtonHeight);

            int nextY = LayoutFilters(area.Left, area.Top, area.Width, gap, rowGap, ctrlH, btnH) + sectionGap;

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
                defaultButtonLogicalMinWidth: 120,
                primaryAddButton: _btnOpenReview);
            nextY = _actionPanel.Bottom + sectionGap;

            if (_banner.Visible)
            {
                nextY = LayoutBanner(area.Left, nextY, area.Width, gap);
            }

            int paginationH = this.Px(GridStyler.PaginationHeight);
            int paginationGap = this.Px(8);
            int cardBottomInset = this.Px(Theme.Metrics.CardBottomInset);
            int availableGridH = provisionalCardH - cardBottomInset - paginationH - paginationGap - nextY;
            int gridHeight = Math.Max(this.Px(260), availableGridH);
            _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridHeight);
            GridStyler.ApplyResponsiveColumns(_grid, this, QueueColumnSpecs);

            LayoutPaginationPanel(area.Left, _grid.Bottom + paginationGap, area.Width, paginationH);

            int finalCardH = _paginationPanel.Bottom + cardBottomInset;
            if (_card.Height != finalCardH) _card.Height = finalCardH;

            int emptyTop = _grid.Top + _grid.ColumnHeadersHeight + this.Px(8);
            _lblEmptyState.Bounds = new Rectangle(
                _grid.Left + this.Px(16),
                emptyTop,
                Math.Max(this.Px(120), _grid.Width - this.Px(32)),
                Math.Max(this.Px(40), _grid.Bottom - emptyTop - this.Px(8)));
            if (_lblEmptyState.Visible) _lblEmptyState.BringToFront();

            int totalCanvasHeight = _card.Bottom + pad;
            if (_canvas.Height != totalCanvasHeight) _canvas.Height = totalCanvasHeight;

            UpdateScrollRange();
        }
        finally
        {
            _layingOutCanvas = false;
        }
    }

    private int LayoutFilters(int left, int top, int width, int gap, int rowGap, int ctrlH, int btnH)
    {
        int statusW = this.Px(176);
        int leadTypeW = this.Px(134);
        int docTypeW = this.Px(214);
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);

        int filterTotalW = statusW + gap + leadTypeW + gap + docTypeW;
        int btnsW = resetW + gap + refreshW;
        int minSearchW = this.Px(200);

        if (width >= minSearchW + filterTotalW + btnsW + gap * 2)
        {
            int searchW = width - filterTotalW - btnsW - gap * 2;
            _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, searchW, ctrlH);
            _cmbStatusFilter.Bounds = new Rectangle(_txtSearch.Right + gap, _txtSearch.Top, statusW, ctrlH);
            _cmbLeadTypeFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, _txtSearch.Top, leadTypeW, ctrlH);
            _cmbDocTypeFilter.Bounds = new Rectangle(_cmbLeadTypeFilter.Right + gap, _txtSearch.Top, docTypeW, ctrlH);
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, top, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, top, resetW, btnH);
            return top + btnH;
        }

        _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, width, ctrlH);
        int row2Y = top + btnH + rowGap;
        if (width >= filterTotalW + gap + btnsW)
        {
            _cmbStatusFilter.Bounds = new Rectangle(left, row2Y + (btnH - ctrlH) / 2, statusW, ctrlH);
            _cmbLeadTypeFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, _cmbStatusFilter.Top, leadTypeW, ctrlH);
            _cmbDocTypeFilter.Bounds = new Rectangle(_cmbLeadTypeFilter.Right + gap, _cmbStatusFilter.Top, docTypeW, ctrlH);
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, row2Y, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row2Y, resetW, btnH);
            return row2Y + btnH;
        }

        _cmbStatusFilter.Bounds = new Rectangle(left, row2Y + (btnH - ctrlH) / 2, statusW, ctrlH);
        _cmbLeadTypeFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, _cmbStatusFilter.Top, leadTypeW, ctrlH);
        int docAvail = Math.Max(this.Px(140), width - _cmbLeadTypeFilter.Right + left - gap);
        _cmbDocTypeFilter.Bounds = new Rectangle(_cmbLeadTypeFilter.Right + gap, _cmbStatusFilter.Top, Math.Min(docTypeW, docAvail), ctrlH);

        int row3Y = row2Y + btnH + rowGap;
        _btnRefresh.Bounds = new Rectangle(left + width - refreshW, row3Y, refreshW, btnH);
        _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row3Y, resetW, btnH);
        return row3Y + btnH;
    }

    private int LayoutBanner(int left, int top, int width, int gap)
    {
        int retryW = _btnRetry.Visible ? this.Px(84) : 0;
        int textW = Math.Max(this.Px(160), width - this.Px(24) - (retryW > 0 ? retryW + gap : 0));
        int bannerH = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, _lblBanner.Font, textW, this.Px(40), verticalPadding: 14);
        _banner.Bounds = new Rectangle(left, top, width, bannerH);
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

        return _banner.Bottom + this.Px(GridStyler.SectionGap);
    }

    private void LayoutPaginationPanel(int left, int top, int width, int height)
    {
        _paginationPanel.Bounds = new Rectangle(left, top, width, height);
        int topPad = this.Px(6);
        int gap = this.Px(10);
        int btnH = this.Px(GridStyler.ActionButtonHeight);
        int nextW = GridStyler.MeasureButtonWidth(this, _btnNextPage, 86);
        int prevW = GridStyler.MeasureButtonWidth(this, _btnPrevPage, 96);
        int sizeW = this.Px(68);
        int captionW = TextDraw.Measure(_lblPageSizeCaption.Text, _lblPageSizeCaption.Font).Width + this.Px(4);

        int innerH = Math.Max(btnH, height - topPad);
        int btnY = topPad + (innerH - btnH) / 2;
        _btnNextPage.Bounds = new Rectangle(width - nextW, btnY, nextW, btnH);
        _btnPrevPage.Bounds = new Rectangle(_btnNextPage.Left - gap - prevW, btnY, prevW, btnH);
        _cmbPageSize.Width = sizeW;
        _cmbPageSize.Location = new Point(_btnPrevPage.Left - gap - sizeW, topPad + Math.Max(0, (innerH - _cmbPageSize.Height) / 2));
        _lblPageSizeCaption.Bounds = new Rectangle(_cmbPageSize.Left - this.Px(6) - captionW, topPad, captionW, innerH);
        _lblPageSummary.Bounds = new Rectangle(0, topPad, Math.Max(this.Px(120), _lblPageSizeCaption.Left - gap), innerH);
    }

    private async Task ResetPageAndLoadAsync()
    {
        _currentPage = DocumentReviewQueueQuery.DefaultPage;
        await LoadQueueAsync();
    }

    private async Task ResetFiltersAsync()
    {
        _searchDebounceTimer.Stop();
        _isSyncingFilters = true;
        try
        {
            _txtSearch.Text = string.Empty;
            _cmbStatusFilter.SelectedIndex = 0;
            _cmbLeadTypeFilter.SelectedIndex = 0;
            _cmbDocTypeFilter.SelectedIndex = 0;
            _currentPage = DocumentReviewQueueQuery.DefaultPage;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadQueueAsync();
    }

    public async Task LoadQueueAsync(int? selectDocumentIdAfterLoad = null)
    {
        if (IsDisposed || DesignMode)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        _hasLoadError = false;
        HideBanner();
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyStateOverlay();

        var query = new DocumentReviewQueueQuery
        {
            Page = _currentPage,
            PageSize = _pageSize,
            Status = (_cmbStatusFilter.SelectedItem as FilterOption)?.Value,
            LeadType = (_cmbLeadTypeFilter.SelectedItem as FilterOption)?.Value,
            DocumentType = (_cmbDocTypeFilter.SelectedItem as FilterOption)?.Value,
            Search = string.IsNullOrWhiteSpace(_txtSearch.Text) ? null : _txtSearch.Text.Trim(),
        };

        try
        {
            var result = await _controller.LoadReviewQueueAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (!result.Succeeded || result.Page is null)
            {
                _hasLoadError = true;
                _pageItems = [];
                _lastPage = null;
                BindGrid(selectDocumentIdAfterLoad);
                ShowBanner(result.ErrorMessage ?? "Unable to load document review queue.", BannerKind.Error, showRetry: !result.Forbidden);
                return;
            }

            _lastPage = result.Page;
            _currentPage = Math.Max(1, result.Page.Page);
            _pageItems = result.Page.Items.ToList();
            BindGrid(selectDocumentIdAfterLoad);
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
                    UpdateEmptyStateOverlay();
                }
            }
        }
    }

    private void BindGrid(int? selectDocumentIdAfterLoad)
    {
        int? preferredDocId = selectDocumentIdAfterLoad ?? GetSelectedDocument()?.CustomerDocumentId;

        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            int rowToSelect = -1;

            foreach (var doc in _pageItems)
            {
                string customerOrLead = !string.IsNullOrWhiteSpace(doc.CustomerCode)
                    ? $"{doc.CustomerOrLeadName} ({doc.CustomerCode})"
                    : $"{doc.CustomerOrLeadName} ({doc.LeadCode})";
                string propertyText = CustomerDocumentDisplayFormatter.FormatPropertyScope(
                    doc.IsPropertyScoped,
                    doc.PropertyId,
                    doc.PropertyCode,
                    doc.PropertyName);
                string agentText = string.IsNullOrWhiteSpace(doc.AssignedAgentDisplayName)
                    ? "Unassigned"
                    : doc.AssignedAgentDisplayName!;
                string submittedText = doc.UploadedAtUtc.ToLocalTime().ToString("MMM d, yyyy h:mm tt");
                string statusText = CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc);

                int idx = _grid.Rows.Add(
                    customerOrLead,
                    doc.LeadType,
                    $"{doc.DocumentTypeLabel} (v{doc.CurrentVersionNumber})",
                    propertyText,
                    agentText,
                    submittedText,
                    statusText);
                _grid.Rows[idx].Tag = doc;

                if (preferredDocId.HasValue && doc.CustomerDocumentId == preferredDocId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _grid.ClearSelection();
            if (rowToSelect >= 0 && rowToSelect < _grid.Rows.Count)
            {
                _grid.Rows[rowToSelect].Selected = true;
                _grid.CurrentCell = _grid.Rows[rowToSelect].Cells[0];
            }

            _grid.ResumeLayout();
            GridStyler.ApplyResponsiveColumns(_grid, this, QueueColumnSpecs);
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private CustomerDocumentSummaryDto? GetSelectedDocument() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as CustomerDocumentSummaryDto : null;

    private async Task OpenSelectedReviewAsync()
    {
        var selected = GetSelectedDocument();
        if (selected is null || !_controller.IsAdmin || _isLoading || IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentReviewDialog(_controller, selected.CustomerDocumentId);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && dialog.HasDecisionChanges)
        {
            string? statusLabel = dialog.UpdatedDetail is not null
                ? CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(dialog.UpdatedDetail.Document)
                : null;
            await LoadQueueAsync(selectDocumentIdAfterLoad: selected.CustomerDocumentId);
            if (!IsDisposed && !_hasLoadError)
            {
                string msg = statusLabel is not null
                    ? $"Updated '{selected.DocumentCode}' status to {statusLabel}."
                    : $"Updated review decision for '{selected.DocumentCode}'.";
                ShowBanner(msg, BannerKind.Success, showRetry: false);
            }
        }
    }

    private void OpenSelectedHistory()
    {
        var selected = GetSelectedDocument();
        if (selected is null || _isLoading || IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentHistoryDialog(
            _controller,
            selected.CustomerDocumentId,
            $"{selected.DocumentCode} ({selected.DocumentTypeLabel})");
        dialog.ShowDialog(FindForm());
    }

    private void UpdateActionState()
    {
        var state = _controller.EvaluateQueueActionState(GetSelectedDocument(), _isLoading);

        _txtSearch.Enabled = state.CanFilter;
        _cmbStatusFilter.Enabled = state.CanFilter;
        _cmbLeadTypeFilter.Enabled = state.CanFilter;
        _cmbDocTypeFilter.Enabled = state.CanFilter;
        _btnResetFilters.Enabled = state.CanFilter;
        _btnRefresh.Enabled = state.CanRefresh;
        _btnOpenReview.Enabled = state.CanOpenReview;
        _btnViewHistory.Enabled = state.CanViewHistory;
        _lblActionHint.Text = state.ActionHint;
    }

    private void UpdatePaginationControls()
    {
        int totalPages = _lastPage?.TotalPages ?? 1;
        int totalCount = _lastPage?.TotalCount ?? 0;
        int shownPage = totalCount == 0 ? 1 : Math.Clamp(_currentPage, 1, Math.Max(1, totalPages));
        _lblPageSummary.Text = totalCount == 0
            ? "0 documents found"
            : $"Page {shownPage} of {Math.Max(1, totalPages)} ({totalCount} document{(totalCount == 1 ? string.Empty : "s")})";

        _cmbPageSize.Enabled = !_isLoading;
        _btnPrevPage.Enabled = !_isLoading && shownPage > 1 && totalCount > 0;
        _btnNextPage.Enabled = !_isLoading && shownPage < totalPages && totalCount > 0;
    }

    private void UpdateEmptyStateOverlay()
    {
        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading customer document review queue...";
            _lblEmptyState.Visible = true;
            _lblEmptyState.BringToFront();
            return;
        }

        if (_hasLoadError)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        bool isEmpty = _pageItems.Count == 0;
        _lblEmptyState.Text = "No customer or property documents match the active filters.";
        _lblEmptyState.Visible = isEmpty;
        if (isEmpty)
        {
            _lblEmptyState.BringToFront();
        }
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        _lblBanner.Text = message;
        _btnRetry.Visible = showRetry && kind == BannerKind.Error;

        switch (kind)
        {
            case BannerKind.Success:
                _banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.10f);
                _lblBanner.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                _banner.BackColor = Theme.Blend(Theme.Beige, Theme.White, 0.35f);
                _lblBanner.ForeColor = Theme.TextSecondary;
                break;
            default:
                _banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                _lblBanner.ForeColor = Theme.NegativeDelta;
                break;
        }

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

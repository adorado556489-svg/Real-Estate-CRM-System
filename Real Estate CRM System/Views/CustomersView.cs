using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware read-only Customers workspace backed by <see cref="CustomersController"/>
/// (/companies/{companyId}/databases/{companyDatabaseId}/customers).
/// Admin can view and filter all company Customers; Agents can view only Customers from their own assigned Leads.
/// </summary>
public sealed class CustomersView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private readonly CustomersController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbTypeFilter;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly SecondaryButton _btnViewLead;
    private readonly SecondaryButton _btnDetails;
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

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("CustomerCode", 124, 90f),
        new("CustomerType", 96, 72f),
        new("LoyaltyTier", 150, 110f),
        new("FullName", 168, 134f),
        new("Contact", 190, 158f),
        new("LeadCode", 122, 90f),
        new("Status", 112, 82f),
        new("AssignedAgent", 136, 104f),
        new("ConvertedAt", 132, 90f),
    ];

    private IReadOnlyDictionary<int, CustomerLoyaltyDirectoryItemDto> _loyaltyLookup =
        new Dictionary<int, CustomerLoyaltyDirectoryItemDto>();

    private bool _isLoading;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;

    public event EventHandler<int>? NavigateToLeadRequested;

    public CustomersView(CrmApiClient api)
        : this(new CustomersController(api))
    {
    }

    public CustomersView(CustomersController controller)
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
                Title = "Customers",
            };
            UpdateSubtitle();

            _card = new CardPanel
            {
                Title = IsAdmin ? "Company Customers" : "My Customers",
                Subtitle = IsAdmin
                    ? "Browse converted buyer and seller customers across the company and inspect originating leads. Double-click any row for details."
                    : "Browse customers converted from your assigned Qualified leads. Double-click any row to inspect details or view the originating lead.",
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search customer code, name, email, phone, or lead code...",
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _txtSearch.TextChanged += (_, _) =>
            {
                if (_isSyncingFilters)
                {
                    return;
                }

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

            _cmbTypeFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _cmbTypeFilter.Items.AddRange(["All Types", LeadTypes.Buyer, LeadTypes.Seller]);
            _cmbTypeFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbTypeFilter, this);
            _cmbTypeFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    await ResetPageAndLoadAsync();
                }
            };

            _cmbStatusFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _cmbStatusFilter.Items.Add("All Statuses");
            _cmbStatusFilter.Items.AddRange(CustomerStatuses.All);
            _cmbStatusFilter.SelectedIndex = 0;
            GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);
            _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    await ResetPageAndLoadAsync();
                }
            };

            if (IsAdmin)
            {
                _cmbAgentFilter = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = Theme.White,
                    ForeColor = Theme.TextPrimary,
                };
                PopulateAgentFilterOptions();
                GridStyler.ConfigureAutoDropDownWidth(_cmbAgentFilter, this);
                _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
                {
                    if (!_isSyncingFilters)
                    {
                        await ResetPageAndLoadAsync();
                    }
                };
            }

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

            _btnRefresh = new SecondaryButton
            {
                Text = "Refresh",
                Glyph = Glyphs.Refresh,
            };
            _btnRefresh.Click += async (_, _) => await RefreshCustomersAndAgentsAsync();

            _actionPanel = new BufferedPanel
            {
                BackColor = Theme.White,
                Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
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

            _btnViewLead = new SecondaryButton
            {
                Text = "View Originating Lead",
                Glyph = Glyphs.Leads,
                Enabled = false,
            };
            _btnViewLead.Click += (_, _) => NavigateToSelectedLead();

            _btnDetails = new SecondaryButton
            {
                Text = "View Details",
                Enabled = false,
            };
            _btnDetails.Click += (_, _) => ViewSelectedDetails();

            _actionButtons = [_btnViewLead, _btnDetails];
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
            _btnRetry = new SecondaryButton
            {
                Text = "Retry",
                Visible = false,
            };
            _btnRetry.Click += async (_, _) => await LoadCustomersAsync();
            _banner.Controls.Add(_lblBanner);
            _banner.Controls.Add(_btnRetry);

            _grid = new DataGridView();
            GridStyler.Apply(_grid, this);
            GridStyler.EnableScrollForwarding(_grid);
            BuildColumns();
            _grid.SelectionChanged += (_, _) =>
            {
                if (!_isBindingGrid)
                {
                    UpdateActionState();
                }
            };
            _grid.CellDoubleClick += (_, args) =>
            {
                if (args.RowIndex >= 0)
                {
                    ViewSelectedDetails();
                }
            };
            _grid.CellPainting += OnGridCellPainting;

            _lblEmptyState = new Label
            {
                Visible = false,
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
            };

            _paginationPanel = new BufferedPanel { BackColor = Theme.White };
            _paginationPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _paginationPanel);

            _lblPageSummary = new Label
            {
                AutoSize = false,
                ForeColor = Theme.TextSecondary,
                BackColor = Theme.White,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Showing 0 customer(s).",
            };

            _lblPageSizeCaption = new Label
            {
                AutoSize = false,
                ForeColor = Theme.TextSecondary,
                BackColor = Theme.White,
                Text = "Per page:",
            };
            UiAlignment.ApplyText(_lblPageSizeCaption, middleVertical: true);

            _cmbPageSize = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _cmbPageSize.Items.AddRange(["10", "25", "50", "100"]);
            _cmbPageSize.SelectedIndex = 1;
            _cmbPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters &&
                    int.TryParse(_cmbPageSize.SelectedItem?.ToString(), out int parsed) &&
                    parsed != _controller.PageSize)
                {
                    _controller.PageSize = parsed;
                    _controller.CurrentPage = 1;
                    await LoadCustomersAsync();
                }
            };

            _btnPrevPage = new SecondaryButton { Text = "Previous", Enabled = false };
            _btnPrevPage.Click += async (_, _) =>
            {
                if (_controller.CurrentPage > 1 && !_isLoading)
                {
                    _controller.CurrentPage--;
                    await LoadCustomersAsync();
                }
            };

            _btnNextPage = new SecondaryButton { Text = "Next", Enabled = false };
            _btnNextPage.Click += async (_, _) =>
            {
                if (_controller.LastPage is not null && _controller.CurrentPage < _controller.LastPage.TotalPages && !_isLoading)
                {
                    _controller.CurrentPage++;
                    await LoadCustomersAsync();
                }
            };

            _paginationPanel.Controls.AddRange(
            [
                _lblPageSummary,
                _lblPageSizeCaption,
                _cmbPageSize,
                _btnPrevPage,
                _btnNextPage,
            ]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbTypeFilter,
                _cmbStatusFilter,
            ]);

            if (_cmbAgentFilter is not null)
            {
                _card.Controls.Add(_cmbAgentFilter);
            }

            _card.Controls.AddRange(
            [
                _btnResetFilters,
                _btnRefresh,
                _actionPanel,
                _banner,
                _grid,
                _lblEmptyState,
                _paginationPanel,
            ]);

            _canvas.Controls.Add(_pageTitle);
            _canvas.Controls.Add(_card);

            _viewport.Controls.Add(_canvas);
            Controls.Add(_viewport);
            Controls.Add(_scrollBar);

            _isInitialized = true;
            UpdateActionState();
            SyncCanvasToViewport();
            LayoutCanvas();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "CustomerCode", HeaderText = "Customer Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "CustomerType", HeaderText = "Type" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LoyaltyTier", HeaderText = "Loyalty Tier" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FullName", HeaderText = "Customer Name" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Contact", HeaderText = "Email / Phone" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadCode", HeaderText = "Lead Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ConvertedAt", HeaderText = "Converted" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName == "LoyaltyTier")
        {
            GridStyler.PaintLoyaltyTierCell(_grid, this, e, e.Value as string);
            return;
        }

        if (colName != "CustomerType" && colName != "Status")
        {
            return;
        }

        GridStyler.PaintBadgeCell(_grid, this, e, e.Value as string);
    }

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
            await RefreshCustomersAndAgentsAsync();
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
            int width = Math.Max(this.Px(540), hostWidth - pad * 2);

            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));

            int cardTop = _pageTitle.Bottom + this.Px(14);
            int provisionalCardH = Math.Max(this.Px(380), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _txtSearch.Font = bodyFont;
            _cmbTypeFilter.Font = bodyFont;
            _cmbStatusFilter.Font = bodyFont;
            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Font = bodyFont;
            }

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

            int typeW = this.Px(104);
            int statusW = this.Px(118);
            int agentFilterW = _cmbAgentFilter is not null ? this.Px(168) : 0;
            int filterTotalW = typeW + gap + statusW + (agentFilterW > 0 ? gap + agentFilterW : 0);

            int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);
            int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);
            int actionButtonsW = resetW + gap + refreshW;

            int minSearchW = this.Px(170);
            int nextY = area.Top;

            if (area.Width - filterTotalW - actionButtonsW - gap * 2 >= minSearchW)
            {
                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, nextY, refreshW, btnH);
                _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, nextY, resetW, btnH);
                int searchW = Math.Max(minSearchW, _btnResetFilters.Left - gap - filterTotalW - area.Left);
                LayoutFilterRow(area.Left, nextY + (btnH - ctrlH) / 2, searchW, typeW, statusW, agentFilterW, gap, ctrlH);
                nextY += btnH + sectionGap;
            }
            else if (area.Width - filterTotalW - gap >= minSearchW)
            {
                int searchW = Math.Max(minSearchW, area.Width - filterTotalW - gap);
                LayoutFilterRow(area.Left, nextY + (btnH - ctrlH) / 2, searchW, typeW, statusW, agentFilterW, gap, ctrlH);

                int row2Y = nextY + btnH + rowGap;
                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, row2Y, refreshW, btnH);
                _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row2Y, resetW, btnH);
                nextY = row2Y + btnH + sectionGap;
            }
            else
            {
                _txtSearch.Bounds = new Rectangle(area.Left, nextY + (btnH - ctrlH) / 2, area.Width, ctrlH);
                int row2Y = nextY + ctrlH + rowGap;
                int filterY = row2Y + (btnH - ctrlH) / 2;
                _cmbTypeFilter.Bounds = new Rectangle(area.Left, filterY, typeW, ctrlH);
                _cmbStatusFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, filterY, statusW, ctrlH);
                if (_cmbAgentFilter is not null)
                {
                    _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, filterY, agentFilterW, ctrlH);
                }

                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, row2Y, refreshW, btnH);
                _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row2Y, resetW, btnH);
                nextY = row2Y + btnH + sectionGap;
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
                detailsLogicalMinWidth: 112,
                defaultButtonLogicalMinWidth: 164);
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
            GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

            LayoutPaginationPanel(area.Left, _grid.Bottom + paginationGap, area.Width, paginationH);

            int finalCardH = _paginationPanel.Bottom + cardBottomInset;
            if (_card.Height != finalCardH)
            {
                _card.Height = finalCardH;
            }

            int emptyTop = _grid.Top + _grid.ColumnHeadersHeight + this.Px(8);
            int emptyH = Math.Max(this.Px(40), _grid.Bottom - emptyTop - this.Px(8));
            _lblEmptyState.Bounds = new Rectangle(
                _grid.Left + this.Px(16),
                emptyTop,
                Math.Max(this.Px(120), _grid.Width - this.Px(32)),
                emptyH);
            if (_lblEmptyState.Visible)
            {
                _lblEmptyState.BringToFront();
            }

            int totalCanvasHeight = _card.Bottom + pad;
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

    private void LayoutFilterRow(int left, int y, int searchW, int typeW, int statusW, int agentFilterW, int gap, int ctrlH)
    {
        _txtSearch.Bounds = new Rectangle(left, y, searchW, ctrlH);
        _cmbTypeFilter.Bounds = new Rectangle(_txtSearch.Right + gap, y, typeW, ctrlH);
        _cmbStatusFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, y, statusW, ctrlH);
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, y, agentFilterW, ctrlH);
        }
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
        _cmbPageSize.Location = new Point(
            _btnPrevPage.Left - gap - sizeW,
            topPad + Math.Max(0, (innerH - _cmbPageSize.Height) / 2));
        _lblPageSizeCaption.Bounds = new Rectangle(_cmbPageSize.Left - this.Px(6) - captionW, topPad, captionW, innerH);

        int summaryW = Math.Max(this.Px(120), _lblPageSizeCaption.Left - gap);
        _lblPageSummary.Bounds = new Rectangle(0, topPad, summaryW, innerH);
    }

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    private async Task ResetAllFiltersAsync()
    {
        _searchDebounceTimer.Stop();
        _isSyncingFilters = true;
        try
        {
            _txtSearch.Text = string.Empty;
            _cmbTypeFilter.SelectedIndex = 0;
            _cmbStatusFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0)
            {
                _cmbAgentFilter.SelectedIndex = 0;
            }

            _controller.CurrentPage = CustomerQuery.DefaultPage;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadCustomersAsync();
    }

    private Task ResetPageAndLoadAsync()
    {
        _controller.CurrentPage = 1;
        return LoadCustomersAsync();
    }

    private async Task RefreshCustomersAndAgentsAsync()
    {
        var loadTask = LoadCustomersAsync();
        if (_controller.AgentLookup.Count == 0)
        {
            var agentsTask = LoadAgentDirectorySafeAsync();
            await Task.WhenAll(loadTask, agentsTask);
            return;
        }

        await loadTask;
    }

    private async Task LoadAgentDirectorySafeAsync()
    {
        var result = await _controller.LoadAgentDirectoryAsync(_viewCts.Token);
        if (IsDisposed || result.WasCanceled || result.SessionExpired || !result.Succeeded)
        {
            return;
        }

        PopulateAgentFilterOptions();
        if (_controller.PageItems.Count > 0)
        {
            BindGrid(selectCustomerId: GetSelectedCustomer()?.CustomerId);
        }
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null)
        {
            return;
        }

        var prev = _cmbAgentFilter.SelectedItem as CustomerAgentFilterOption;
        var options = _controller.GetAgentFilterOptions();
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            foreach (var option in options)
            {
                _cmbAgentFilter.Items.Add(option);
            }

            int idxToSelect = 0;
            if (prev?.AgentUserId is not null)
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is CustomerAgentFilterOption opt &&
                        string.Equals(opt.AgentUserId, prev.AgentUserId, StringComparison.Ordinal))
                    {
                        idxToSelect = i;
                        break;
                    }
                }
            }

            _cmbAgentFilter.SelectedIndex = idxToSelect;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    public async Task LoadCustomersAsync(int? selectCustomerIdAfterLoad = null)
    {
        if (IsDisposed || !_controller.IsAuthenticated || !_controller.ActiveCompanyDatabaseId.HasValue)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        int? preferredId = selectCustomerIdAfterLoad ?? GetSelectedCustomer()?.CustomerId;

        _isLoading = true;
        HideBanner();
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyStateOverlay();

        try
        {
            UpdateSubtitle();

            string? typeFilter = _cmbTypeFilter.SelectedIndex > 0 ? _cmbTypeFilter.SelectedItem?.ToString() : null;
            string? statusFilter = _cmbStatusFilter.SelectedIndex > 0 ? _cmbStatusFilter.SelectedItem?.ToString() : null;
            string? agentFilter = IsAdmin ? (_cmbAgentFilter?.SelectedItem as CustomerAgentFilterOption)?.AgentUserId : null;
            string? search = string.IsNullOrWhiteSpace(_txtSearch.Text) ? null : _txtSearch.Text.Trim();

            var loyaltyTask = LoadLoyaltyLookupSafeAsync(cts.Token);
            var result = await _controller.LoadCustomersAsync(
                new CustomerQuery
                {
                    Search = search,
                    CustomerType = typeFilter,
                    Status = statusFilter,
                    AssignedAgentUserId = agentFilter,
                    Page = _controller.CurrentPage,
                    PageSize = _controller.PageSize,
                },
                cts.Token);
            await loyaltyTask;

            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired || result.MissingActiveDatabase)
            {
                return;
            }

            if (!result.Succeeded)
            {
                BindGrid(selectCustomerId: null);
                ShowBanner(result.ErrorMessage ?? "Unable to load customers.", BannerKind.Error, showRetry: true);
                return;
            }

            HideBanner();
            BindGrid(preferredId);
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

    private void BindGrid(int? selectCustomerId)
    {
        var pageItems = _controller.PageItems;
        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int rowToSelect = pageItems.Count > 0 ? 0 : -1;
            for (int i = 0; i < pageItems.Count; i++)
            {
                var customer = pageItems[i];
                string contact = string.Join(" • ", new[] { customer.Email, customer.PhoneNumber }.Where(s => !string.IsNullOrWhiteSpace(s)));
                string agentDisplay = _controller.ResolveAgentDisplay(customer.AssignedAgentUserId);
                string tierLabel = ResolveCustomerTierBadgeLabel(customer);

                int idx = _grid.Rows.Add(
                    customer.CustomerCode,
                    customer.CustomerType,
                    tierLabel,
                    customer.FullName,
                    string.IsNullOrWhiteSpace(contact) ? "—" : contact,
                    string.IsNullOrWhiteSpace(customer.LeadCode) ? $"#{customer.LeadId}" : customer.LeadCode,
                    customer.Status,
                    agentDisplay,
                    FormatLocalShortDate(customer.ConvertedAt));

                _grid.Rows[idx].Tag = customer;
                if (selectCustomerId.HasValue && customer.CustomerId == selectCustomerId.Value)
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

        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyStateOverlay();
    }

    private void UpdatePaginationControls()
    {
        var lastPage = _controller.LastPage;
        var pageItems = _controller.PageItems;

        if (_controller.HasLoadError)
        {
            _lblPageSummary.Text = "Unable to load customers.";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            return;
        }

        if (lastPage is null)
        {
            _lblPageSummary.Text = _isLoading ? "Loading customers from API..." : "Showing 0 customer(s).";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            return;
        }

        int total = lastPage.TotalCount;
        int totalPages = Math.Max(1, lastPage.TotalPages);
        if (total == 0)
        {
            _lblPageSummary.Text = "Showing 0 customers.";
        }
        else
        {
            int firstItem = ((lastPage.Page - 1) * lastPage.PageSize) + 1;
            int lastItem = firstItem + pageItems.Count - 1;
            _lblPageSummary.Text = $"Showing {firstItem}–{lastItem} of {total} customer(s)  (Page {lastPage.Page} of {totalPages})";
        }

        _btnPrevPage.Enabled = !_isLoading && lastPage.Page > 1;
        _btnNextPage.Enabled = !_isLoading && lastPage.Page < lastPage.TotalPages;
    }

    private void UpdateEmptyStateOverlay()
    {
        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading customers...";
        }
        else if (_controller.HasLoadError)
        {
            _lblEmptyState.Text = "Unable to load customers. Use Retry above to try again.";
        }
        else if (HasActiveFilters())
        {
            _lblEmptyState.Text = "No customers match your current search or filter criteria.";
        }
        else
        {
            _lblEmptyState.Text = IsAdmin
                ? "No converted customers exist yet in this tenant database."
                : "You do not have any converted customers yet. Convert an assigned Qualified lead in the Leads module.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private bool HasActiveFilters() =>
        !string.IsNullOrWhiteSpace(_txtSearch.Text) ||
        _cmbTypeFilter.SelectedIndex > 0 ||
        _cmbStatusFilter.SelectedIndex > 0 ||
        (_cmbAgentFilter is not null && _cmbAgentFilter.SelectedIndex > 0);

    private CustomerDto? GetSelectedCustomer() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as CustomerDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedCustomer();
        var state = _controller.EvaluateActionState(selected, _isLoading);

        _txtSearch.Enabled = state.CanEditFilters;
        _cmbTypeFilter.Enabled = state.CanEditFilters;
        _cmbStatusFilter.Enabled = state.CanEditFilters;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = state.CanEditFilters;
        }

        _btnResetFilters.Enabled = state.CanEditFilters;
        _btnRefresh.Enabled = state.CanRefresh;
        _btnRetry.Enabled = state.CanRetry;
        _cmbPageSize.Enabled = state.CanEditFilters;

        _btnDetails.Enabled = state.CanViewDetails;
        _btnViewLead.Enabled = state.CanViewLead;

        _lblActionHint.Text = state.ActionHint;
    }

    private async void ViewSelectedDetails()
    {
        var selected = GetSelectedCustomer();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new CustomerDetailsDialog(_controller, selected, _controller.AgentLookup, allowNavigateToLead: true);
        dialog.ShowDialog(FindForm());

        if (IsDisposed)
        {
            return;
        }

        if (dialog.NavigateToLeadId.HasValue)
        {
            NavigateToLeadRequested?.Invoke(this, dialog.NavigateToLeadId.Value);
            return;
        }

        if (_controller.IsAuthenticated &&
            dialog.CurrentCustomer.CustomerId == selected.CustomerId &&
            _controller.TryUpdateCachedCustomer(dialog.CurrentCustomer))
        {
            await LoadLoyaltyLookupSafeAsync(_viewCts.Token);
            BindGrid(selectCustomerId: selected.CustomerId);
        }
    }

    private async Task LoadLoyaltyLookupSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var loyalty = _controller.CreateLoyaltyController();
            if (!loyalty.CanAccessTenantLoyalty)
            {
                return;
            }

            _loyaltyLookup = await loyalty.GetCustomerLoyaltyLookupAsync(cancellationToken);
        }
        catch
        {
            // Keep previously loaded lookup or safe fallback when loyalty directory is unavailable.
        }
    }

    private string ResolveCustomerTierBadgeLabel(CustomerDto customer)
    {
        if (LeadTypes.IsSeller(customer.CustomerType))
        {
            return "N/A (Seller)";
        }

        if (_loyaltyLookup.TryGetValue(customer.CustomerId, out var entry))
        {
            if (string.Equals(entry.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.OrdinalIgnoreCase))
            {
                return "N/A (Seller)";
            }

            return !string.IsNullOrWhiteSpace(entry.CurrentTierCode)
                ? entry.CurrentTierCode
                : LoyaltyTierCodes.Standard;
        }

        return "—";
    }

    private void NavigateToSelectedLead()
    {
        var selected = GetSelectedCustomer();
        if (selected is not { LeadIsActive: true } || IsDisposed)
        {
            return;
        }

        NavigateToLeadRequested?.Invoke(this, selected.LeadId);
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

    private static string FormatLocalShortDate(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return utc.ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture);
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

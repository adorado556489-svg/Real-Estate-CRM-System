using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Customer Payments workspace backed by RealEstate.api (/payments).
/// Both Admin and Agent can view authorized payments and record payments on eligible deals;
/// only Admin can filter by any Agent or execute Void / Refund actions.
/// </summary>
public sealed class PaymentsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record DropdownOption(string Label, string? ApiValue)
    {
        public override string ToString() => Label;
    }

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("PaymentCode", 122, 92f),
        new("PaymentDate", 118, 90f),
        new("Customer", 168, 150f),
        new("Opportunity", 158, 138f),
        new("Amount", 132, 112f),
        new("PaymentType", 124, 98f),
        new("PaymentMethod", 128, 100f),
        new("Status", 112, 88f),
        new("AssignedAgent", 136, 104f),
        new("RecordedBy", 142, 118f),
    ];

    private readonly PaymentsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton _btnRecordPayment;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox _cmbTypeFilter;
    private readonly ComboBox _cmbMethodFilter;
    private readonly CheckBox _chkDateFilter;
    private readonly DateTimePicker _dtpFrom;
    private readonly DateTimePicker _dtpTo;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnVoid;
    private readonly SecondaryButton? _btnRefund;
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

    private int _currentPage = CustomerPaymentsQuery.DefaultPage;
    private int _pageSize = CustomerPaymentsQuery.DefaultPageSize;
    private bool _isLoading;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;

    public event EventHandler? PaymentChanged;

    public PaymentsView(CrmApiClient api)
        : this(new PaymentsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public PaymentsView(PaymentsController controller)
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

            _pageTitle = new PageTitle { Title = "Payments" };
            UpdateSubtitle();

            _btnRecordPayment = new PrimaryButton
            {
                Text = "Record Payment",
                Glyph = Glyphs.Payments,
            };
            _btnRecordPayment.Click += async (_, _) => await RecordPaymentAsync();

            _card = new CardPanel
            {
                Title = IsAdmin ? "Company Customer Payments" : "My Customer Payments",
                Subtitle = IsAdmin
                    ? "Review payment ledger across all company deals, record payments, and audit or reverse posted entries. Double-click any row for receipt details."
                    : "Record and inspect payments for your assigned Buyer Customers. Double-click any row for receipt and deal balance details.",
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search payment code, customer, reference, opportunity, or property...",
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
            _cmbStatusFilter.Items.Add(new DropdownOption("All Statuses", null));
            foreach (var status in CustomerPaymentStatuses.All)
            {
                _cmbStatusFilter.Items.Add(new DropdownOption(status, status));
            }
            _cmbStatusFilter.SelectedIndex = 0;
            _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _cmbTypeFilter = CreateFilterDropdown();
            _cmbTypeFilter.Items.Add(new DropdownOption("All Types", null));
            foreach (var type in CustomerPaymentTypes.All)
            {
                _cmbTypeFilter.Items.Add(new DropdownOption(CustomerPaymentTypes.ToDisplayLabel(type), type));
            }
            _cmbTypeFilter.SelectedIndex = 0;
            _cmbTypeFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _cmbMethodFilter = CreateFilterDropdown();
            _cmbMethodFilter.Items.Add(new DropdownOption("All Methods", null));
            foreach (var method in CustomerPaymentMethods.All)
            {
                _cmbMethodFilter.Items.Add(new DropdownOption(CustomerPaymentMethods.ToDisplayLabel(method), method));
            }
            _cmbMethodFilter.SelectedIndex = 0;
            _cmbMethodFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _chkDateFilter = new CheckBox
            {
                Text = "Date range:",
                AutoSize = false,
                BackColor = Theme.White,
                ForeColor = Theme.TextSecondary,
                Checked = false,
            };
            _chkDateFilter.CheckedChanged += async (_, _) =>
            {
                if (_dtpFrom is not null)
                    _dtpFrom.Enabled = _chkDateFilter.Checked && !_isLoading;
                if (_dtpTo is not null)
                    _dtpTo.Enabled = _chkDateFilter.Checked && !_isLoading;
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            var utcToday = DateTime.UtcNow.Date;
            _dtpFrom = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = utcToday.AddDays(-30),
                Enabled = false,
            };
            _dtpFrom.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };

            _dtpTo = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = utcToday,
                Enabled = false,
            };
            _dtpTo.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };

            if (IsAdmin)
            {
                _cmbAgentFilter = CreateFilterDropdown();
                PopulateAgentFilterOptions();
                _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
                {
                    if (!_isSyncingFilters) await ResetPageAndLoadAsync();
                };
            }

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await RefreshAllAsync();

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

            _btnDetails = new SecondaryButton { Text = "View Details", Enabled = false };
            _btnDetails.Click += async (_, _) => await ViewSelectedDetailsAsync();

            var btns = new List<Control> { _btnDetails };
            if (IsAdmin)
            {
                _btnVoid = new SecondaryButton { Text = "Void", Glyph = Glyphs.Reverse, Danger = true, Enabled = false };
                _btnVoid.Click += async (_, _) => await ReverseSelectedAsync(PaymentReversalKind.Void);

                _btnRefund = new SecondaryButton { Text = "Refund", Glyph = Glyphs.Reverse, Danger = true, Enabled = false };
                _btnRefund.Click += async (_, _) => await ReverseSelectedAsync(PaymentReversalKind.Refund);

                btns.Insert(0, _btnRefund);
                btns.Insert(0, _btnVoid);
            }

            _actionButtons = [.. btns];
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
            _btnRetry.Click += async (_, _) => await LoadPaymentsAsync();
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
            _grid.CellDoubleClick += async (_, args) =>
            {
                if (args.RowIndex >= 0)
                {
                    await ViewSelectedDetailsAsync();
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
                Text = "Showing 0 payment(s).",
            };

            _lblPageSizeCaption = new Label
            {
                AutoSize = false,
                ForeColor = Theme.TextSecondary,
                BackColor = Theme.White,
                Text = "Per page:",
            };
            UiAlignment.ApplyText(_lblPageSizeCaption, middleVertical: true);

            _cmbPageSize = CreateFilterDropdown();
            _cmbPageSize.Items.AddRange(["10", "25", "50", "100"]);
            _cmbPageSize.SelectedIndex = 1;
            _cmbPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters &&
                    int.TryParse(_cmbPageSize.SelectedItem?.ToString(), out int parsed) &&
                    parsed != _pageSize)
                {
                    _pageSize = parsed;
                    _currentPage = 1;
                    await LoadPaymentsAsync();
                }
            };

            _btnPrevPage = new SecondaryButton { Text = "Previous", Enabled = false };
            _btnPrevPage.Click += async (_, _) =>
            {
                if (_currentPage > 1 && !_isLoading)
                {
                    _currentPage--;
                    await LoadPaymentsAsync();
                }
            };

            _btnNextPage = new SecondaryButton { Text = "Next", Enabled = false };
            _btnNextPage.Click += async (_, _) =>
            {
                if (_controller.LastPage is not null && _currentPage < _controller.LastPage.TotalPages && !_isLoading)
                {
                    _currentPage++;
                    await LoadPaymentsAsync();
                }
            };

            _paginationPanel.Controls.AddRange([_lblPageSummary, _lblPageSizeCaption, _cmbPageSize, _btnPrevPage, _btnNextPage]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbStatusFilter,
                _cmbTypeFilter,
                _cmbMethodFilter,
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
            if (_cmbAgentFilter is not null) _card.Controls.Add(_cmbAgentFilter);

            _canvas.Controls.Add(_pageTitle);
            _canvas.Controls.Add(_btnRecordPayment);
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

    private ComboBox CreateFilterDropdown()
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

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentCode", HeaderText = "Payment Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentDate", HeaderText = "Date" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Customer", HeaderText = "Customer" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Opportunity", HeaderText = "Opportunity" });
        var amountCol = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Amount (₱)" };
        GridStyler.AlignRight(amountCol);
        _grid.Columns.Add(amountCol);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentType", HeaderText = "Type" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentMethod", HeaderText = "Method" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordedBy", HeaderText = "Recorded By" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        if (_grid.Columns[e.ColumnIndex].Name == "Status")
        {
            GridStyler.PaintBadgeCell(_grid, this, e, e.Value as string);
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

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await RefreshAllAsync();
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

            int recBtnH = this.Px(38);
            int recBtnW = GridStyler.MeasureButtonWidth(this, _btnRecordPayment, 168);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(260), width - recBtnW - this.Px(14)), this.Px(64));
            _btnRecordPayment.Bounds = new Rectangle(pad + width - recBtnW, pad + (this.Px(64) - recBtnH) / 2, recBtnW, recBtnH);

            int cardTop = _pageTitle.Bottom + this.Px(14);
            int provisionalCardH = Math.Max(this.Px(420), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _txtSearch.Font = bodyFont;
            _cmbStatusFilter.Font = bodyFont;
            _cmbTypeFilter.Font = bodyFont;
            _cmbMethodFilter.Font = bodyFont;
            _chkDateFilter.Font = smallFont;
            _dtpFrom.Font = bodyFont;
            _dtpTo.Font = bodyFont;
            if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;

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
                minInlineHintLogicalWidth: 220,
                detailsLogicalMinWidth: 112,
                defaultButtonLogicalMinWidth: 112);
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
        int statusW = this.Px(118);
        int typeW = this.Px(148);
        int methodW = this.Px(166);
        int agentW = _cmbAgentFilter is not null ? this.Px(168) : 0;

        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);

        int filterTotalW = statusW + gap + typeW + gap + methodW + (agentW > 0 ? gap + agentW : 0);
        int searchW = Math.Max(this.Px(180), width - filterTotalW - gap);

        if (searchW + gap + filterTotalW <= width)
        {
            _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, searchW, ctrlH);
            int fx = _txtSearch.Right + gap;
            _cmbStatusFilter.Bounds = new Rectangle(fx, _txtSearch.Top, statusW, ctrlH);
            _cmbTypeFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, _txtSearch.Top, typeW, ctrlH);
            _cmbMethodFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, _txtSearch.Top, methodW, ctrlH);
            if (_cmbAgentFilter is not null) _cmbAgentFilter.Bounds = new Rectangle(_cmbMethodFilter.Right + gap, _txtSearch.Top, agentW, ctrlH);
        }
        else
        {
            _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, width, ctrlH);
            top += btnH + rowGap;
            _cmbStatusFilter.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, statusW, ctrlH);
            _cmbTypeFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, _cmbStatusFilter.Top, typeW, ctrlH);
            _cmbMethodFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, _cmbStatusFilter.Top, methodW, ctrlH);
            if (_cmbAgentFilter is not null) _cmbAgentFilter.Bounds = new Rectangle(_cmbMethodFilter.Right + gap, _cmbStatusFilter.Top, agentW, ctrlH);
        }

        int row2Y = top + btnH + rowGap;
        int chkW = this.Px(96);
        int dateW = this.Px(118);
        _chkDateFilter.Bounds = new Rectangle(left, row2Y + (btnH - ctrlH) / 2, chkW, ctrlH);
        _dtpFrom.Bounds = new Rectangle(_chkDateFilter.Right + gap, row2Y + (btnH - ctrlH) / 2, dateW, ctrlH);
        _dtpTo.Bounds = new Rectangle(_dtpFrom.Right + gap, _dtpFrom.Top, dateW, ctrlH);

        _btnRefresh.Bounds = new Rectangle(left + width - refreshW, row2Y, refreshW, btnH);
        _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row2Y, resetW, btnH);

        return row2Y + btnH;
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

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null) return;

        var prev = _cmbAgentFilter.SelectedItem as PaymentDropdownOption;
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
                    if (_cmbAgentFilter.Items[i] is PaymentDropdownOption opt &&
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

    private async Task ResetAllFiltersAsync()
    {
        _searchDebounceTimer.Stop();
        _isSyncingFilters = true;
        try
        {
            _txtSearch.Text = string.Empty;
            _cmbStatusFilter.SelectedIndex = 0;
            _cmbTypeFilter.SelectedIndex = 0;
            _cmbMethodFilter.SelectedIndex = 0;
            _chkDateFilter.Checked = false;
            _dtpFrom.Enabled = false;
            _dtpTo.Enabled = false;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _currentPage = CustomerPaymentsQuery.DefaultPage;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadPaymentsAsync();
    }

    private Task ResetPageAndLoadAsync()
    {
        _currentPage = CustomerPaymentsQuery.DefaultPage;
        return LoadPaymentsAsync();
    }

    public async Task RefreshAllAsync()
    {
        var agentsTask = LoadAgentDirectorySafeAsync();
        var paymentsTask = LoadPaymentsAsync();
        await Task.WhenAll(agentsTask, paymentsTask);
    }

    private async Task LoadAgentDirectorySafeAsync()
    {
        bool updated = await _controller.LoadAgentDirectorySafeAsync(_viewCts.Token);
        if (!updated || IsDisposed) return;

        PopulateAgentFilterOptions();
        if (_controller.PageItems.Count > 0)
        {
            BindGrid(GetSelectedPayment()?.CustomerPaymentId);
        }
    }

    public async Task LoadPaymentsAsync(int? selectPaymentIdAfterLoad = null)
    {
        if (IsDisposed || !_controller.IsAuthenticated || !_controller.HasActiveDatabase)
        {
            return;
        }

        DateOnly? fromDate = _chkDateFilter.Checked ? DateOnly.FromDateTime(_dtpFrom.Value.Date) : null;
        DateOnly? toDate = _chkDateFilter.Checked ? DateOnly.FromDateTime(_dtpTo.Value.Date) : null;
        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
        {
            ShowBanner("The 'From' date cannot be after the 'To' date.", BannerKind.Error, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        int? preferredId = selectPaymentIdAfterLoad ?? GetSelectedPayment()?.CustomerPaymentId;

        _isLoading = true;
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyStateOverlay();

        try
        {
            UpdateSubtitle();

            var query = new CustomerPaymentsQuery
            {
                Search = string.IsNullOrWhiteSpace(_txtSearch.Text) ? null : _txtSearch.Text.Trim(),
                Status = (_cmbStatusFilter.SelectedItem as DropdownOption)?.ApiValue,
                PaymentType = (_cmbTypeFilter.SelectedItem as DropdownOption)?.ApiValue,
                PaymentMethod = (_cmbMethodFilter.SelectedItem as DropdownOption)?.ApiValue,
                PaymentDateFrom = fromDate,
                PaymentDateTo = toDate,
                AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as PaymentDropdownOption)?.ApiValue : null,
                Page = _currentPage,
                PageSize = _pageSize,
            };

            var result = await _controller.LoadPaymentsAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired) return;

            _currentPage = result.EffectivePage;

            if (result.Succeeded)
            {
                HideBanner();
                BindGrid(preferredId);
            }
            else
            {
                BindGrid(null);
                ShowBanner(result.ErrorMessage ?? "Unable to load payments.", BannerKind.Error, showRetry: true);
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
                    UpdateEmptyStateOverlay();
                }
            }
        }
    }

    private void BindGrid(int? selectPaymentId)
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
                var p = pageItems[i];
                string agentDisplay = CustomerPaymentActorFormatter.FormatAssignedAgent(p.AssignedAgentFullName);
                string recordedByDisplay = CustomerPaymentActorFormatter.FormatActorWithRole(
                    p.RecordedByFullName,
                    p.RecordedByRole,
                    fallback: "CRM Staff");
                string dateText = DateOnly.TryParse(p.PaymentDate, out var d) ? d.ToString("MMM d, yyyy", Formatters.Culture) : p.PaymentDate;

                int idx = _grid.Rows.Add(
                    p.PaymentCode,
                    dateText,
                    $"{p.CustomerCode} — {p.CustomerFullName}",
                    $"{p.OpportunityCode} ({p.PropertyCode})",
                    Formatters.CurrencyExact(p.Amount),
                    CustomerPaymentTypes.ToDisplayLabel(p.PaymentType),
                    CustomerPaymentMethods.ToDisplayLabel(p.PaymentMethod),
                    p.Status,
                    agentDisplay,
                    recordedByDisplay);

                _grid.Rows[idx].Tag = p;
                if (selectPaymentId.HasValue && p.CustomerPaymentId == selectPaymentId.Value)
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
        var (summary, canPrev, canNext) = _controller.BuildPaginationState(_isLoading);
        _lblPageSummary.Text = summary;
        _btnPrevPage.Enabled = canPrev;
        _btnNextPage.Enabled = canNext;
    }

    private void UpdateEmptyStateOverlay()
    {
        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        _lblEmptyState.Text = _controller.BuildEmptyStateMessage(_isLoading, HasActiveFilters());
        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private bool HasActiveFilters() =>
        !string.IsNullOrWhiteSpace(_txtSearch.Text) ||
        _cmbStatusFilter.SelectedIndex > 0 ||
        _cmbTypeFilter.SelectedIndex > 0 ||
        _cmbMethodFilter.SelectedIndex > 0 ||
        _chkDateFilter.Checked ||
        (_cmbAgentFilter is not null && _cmbAgentFilter.SelectedIndex > 0);

    private CustomerPaymentDto? GetSelectedPayment() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as CustomerPaymentDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedPayment();
        var state = _controller.EvaluateActionState(selected, _isLoading, _chkDateFilter.Checked);

        _btnRecordPayment.Enabled = state.CanRecordPayment;
        _txtSearch.Enabled = state.CanFilter;
        _cmbStatusFilter.Enabled = state.CanFilter;
        _cmbTypeFilter.Enabled = state.CanFilter;
        _cmbMethodFilter.Enabled = state.CanFilter;
        _chkDateFilter.Enabled = state.CanFilter;
        _dtpFrom.Enabled = state.CanDatePickers;
        _dtpTo.Enabled = state.CanDatePickers;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Enabled = state.CanFilter;
        _btnResetFilters.Enabled = state.CanResetFilters;
        _btnRefresh.Enabled = state.CanRefresh;
        _btnRetry.Enabled = state.CanRetry;
        _cmbPageSize.Enabled = state.CanChangePageSize;

        _btnDetails.Enabled = state.CanViewDetails;
        if (_btnVoid is not null) _btnVoid.Enabled = state.CanVoid;
        if (_btnRefund is not null) _btnRefund.Enabled = state.CanRefund;

        _lblActionHint.Text = state.ActionHint;
    }

    private async Task RecordPaymentAsync()
    {
        if (_isLoading || IsDisposed) return;

        using var dialog = new RecordPaymentDialog(_controller);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.RecordedPayment is not null && !IsDisposed)
        {
            var created = dialog.RecordedPayment;
            await LoadPaymentsAsync(selectPaymentIdAfterLoad: created.CustomerPaymentId);
            if (!_controller.HasLoadError && !IsDisposed)
            {
                ShowBanner(
                    $"Recorded payment '{created.PaymentCode}' ({Formatters.CurrencyExact(created.Amount)}) for {created.CustomerCode}.",
                    BannerKind.Success,
                    showRetry: false);
            }

            PaymentChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ViewSelectedDetailsAsync()
    {
        var selected = GetSelectedPayment();
        if (selected is null || IsDisposed) return;

        using var dialog = new PaymentDetailsDialog(_controller, selected, _controller.AgentLookup);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && dialog.HasChanges)
        {
            await LoadPaymentsAsync(selectPaymentIdAfterLoad: selected.CustomerPaymentId);
            PaymentChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ReverseSelectedAsync(PaymentReversalKind kind)
    {
        var selected = GetSelectedPayment();
        if (!IsAdmin || selected is null || IsDisposed) return;

        using var dialog = new ReversePaymentDialog(_controller, selected, kind);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.UpdatedPayment is not null && !IsDisposed)
        {
            var updated = dialog.UpdatedPayment;
            await LoadPaymentsAsync(selectPaymentIdAfterLoad: updated.CustomerPaymentId);
            if (!_controller.HasLoadError && !IsDisposed)
            {
                ShowBanner(
                    $"Marked payment '{updated.PaymentCode}' as {updated.Status}. Remaining deal balance updated to {Formatters.CurrencyExact(updated.DealRemainingBalance)}.",
                    BannerKind.Success,
                    showRetry: false);
            }

            PaymentChanged?.Invoke(this, EventArgs.Empty);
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

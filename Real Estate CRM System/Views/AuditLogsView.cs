using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Admin-only Audit Logs workspace backed by RealEstate.api (/audit-logs) and
/// coordinated through <see cref="AuditLogsController"/>.
/// </summary>
public sealed class AuditLogsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Error,
    }

    private sealed record ActorDropdownItem(string Label, string? UserId)
    {
        public override string ToString() => Label;
    }

    private sealed record ModuleDropdownItem(string Label, string? EntityType)
    {
        public override string ToString() => Label;
    }

    private sealed record ActionDropdownItem(string Label, string? ActionCode)
    {
        public override string ToString() => Label;
    }

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("Timestamp", 150, 118f),
        new("Actor", 168, 138f),
        new("Action", 148, 118f),
        new("Module", 136, 108f),
        new("Target", 172, 146f),
        new("Description", 240, 272f),
    ];

    private readonly CrmApiClient _api;
    private readonly AuditLogsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbModuleFilter;
    private readonly ComboBox _cmbActionFilter;
    private readonly ComboBox _cmbActorFilter;
    private readonly CheckBox _chkDateFilter;
    private readonly DateTimePicker _dtpFrom;
    private readonly DateTimePicker _dtpTo;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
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

    private AuditLogPageModel? _lastPage;
    private List<AuditLogSummaryModel> _pageItems = [];
    private List<AuditLogActorOptionModel> _actorOptions = [];

    private int _currentPage = AuditLogFilterModel.DefaultPage;
    private int _pageSize = AuditLogFilterModel.DefaultPageSize;
    private bool _isLoading;
    private bool _hasLoadError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    public AuditLogsView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _controller = new AuditLogsController(api);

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

            _pageTitle = new PageTitle { Title = "Audit Logs" };
            UpdateSubtitle();

            _card = new CardPanel
            {
                Title = "Company Activity & Security Trail",
                Subtitle = "Append-only record of user actions, workflow transitions, and field changes across the active company database. Double-click any row for details.",
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search user, record label, entity ID, or summary...",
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

            _cmbModuleFilter = CreateFilterDropdown();
            foreach (var opt in _controller.GetModuleOptions())
            {
                _cmbModuleFilter.Items.Add(new ModuleDropdownItem(opt.Label, opt.Code));
            }
            _cmbModuleFilter.SelectedIndex = 0;
            _cmbModuleFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingFilters) return;
                string? entityType = (_cmbModuleFilter.SelectedItem as ModuleDropdownItem)?.EntityType;
                PopulateActionOptions(entityType);
                await ResetPageAndLoadAsync();
            };

            _cmbActionFilter = CreateFilterDropdown();
            PopulateActionOptions(null);
            _cmbActionFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await ResetPageAndLoadAsync();
            };

            _cmbActorFilter = CreateFilterDropdown();
            PopulateActorOptions(Array.Empty<AuditLogActorOptionModel>());
            _cmbActorFilter.SelectedIndexChanged += async (_, _) =>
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

            var localToday = DateTime.Today;
            _dtpFrom = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = localToday.AddDays(-30),
                Enabled = false,
            };
            _dtpFrom.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };

            _dtpTo = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = localToday,
                Enabled = false,
            };
            _dtpTo.ValueChanged += async (_, _) =>
            {
                if (!_isSyncingFilters && _chkDateFilter.Checked) await ResetPageAndLoadAsync();
            };

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

            _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
            _btnRefresh.Click += async (_, _) => await LoadAuditLogsAsync();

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

            _btnDetails = new SecondaryButton { Text = "View Details", Enabled = false };
            _btnDetails.Click += (_, _) => OpenSelectedDetails();

            _actionButtons = [_btnDetails];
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
            _btnRetry.Click += async (_, _) => await LoadAuditLogsAsync();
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
                    OpenSelectedDetails();
                }
            };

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
                Text = "Showing 0 audit log entries.",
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
            _cmbPageSize.Items.AddRange([25, 50, 100]);
            _cmbPageSize.SelectedItem = AuditLogFilterModel.DefaultPageSize;
            _cmbPageSize.SelectedIndexChanged += async (_, _) =>
            {
                if (_isSyncingFilters) return;
                if (_cmbPageSize.SelectedItem is int size && size != _pageSize)
                {
                    _pageSize = size;
                    await ResetPageAndLoadAsync();
                }
            };

            _btnPrevPage = new SecondaryButton { Text = "Previous", Enabled = false };
            _btnPrevPage.Click += async (_, _) =>
            {
                if (_currentPage > 1 && !_isLoading)
                {
                    _currentPage--;
                    await LoadAuditLogsAsync();
                }
            };

            _btnNextPage = new SecondaryButton { Text = "Next", Enabled = false };
            _btnNextPage.Click += async (_, _) =>
            {
                if (_lastPage is not null && _currentPage < _lastPage.TotalPages && !_isLoading)
                {
                    _currentPage++;
                    await LoadAuditLogsAsync();
                }
            };

            _paginationPanel.Controls.AddRange([_lblPageSummary, _lblPageSizeCaption, _cmbPageSize, _btnPrevPage, _btnNextPage]);

            _card.Controls.AddRange(
            [
                _txtSearch,
                _cmbModuleFilter,
                _cmbActionFilter,
                _cmbActorFilter,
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
            new DataGridViewTextBoxColumn { Name = "Timestamp", HeaderText = "Timestamp", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Actor", HeaderText = "User", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Module", HeaderText = "Module", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Target", HeaderText = "Record / Target", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Summary", SortMode = DataGridViewColumnSortMode.NotSortable });

        foreach (DataGridViewColumn col in _grid.Columns)
        {
            GridStyler.ApplyColumnAlignment(col, UiValueKind.Text);
        }
    }

    private void PopulateActionOptions(string? entityType)
    {
        var prev = _cmbActionFilter.SelectedItem as ActionDropdownItem;
        bool wasSyncing = _isSyncingFilters;
        _isSyncingFilters = true;
        try
        {
            _cmbActionFilter.Items.Clear();
            foreach (var opt in _controller.GetActionOptions(entityType))
            {
                _cmbActionFilter.Items.Add(new ActionDropdownItem(opt.Label, opt.Code));
            }

            int selected = 0;
            if (!string.IsNullOrWhiteSpace(prev?.ActionCode))
            {
                for (int i = 0; i < _cmbActionFilter.Items.Count; i++)
                {
                    if (_cmbActionFilter.Items[i] is ActionDropdownItem item &&
                        string.Equals(item.ActionCode, prev.ActionCode, StringComparison.Ordinal))
                    {
                        selected = i;
                        break;
                    }
                }
            }

            _cmbActionFilter.SelectedIndex = selected;
        }
        finally
        {
            _isSyncingFilters = wasSyncing;
        }
    }

    private void PopulateActorOptions(IReadOnlyList<AuditLogActorOptionModel> actors)
    {
        var prev = _cmbActorFilter.SelectedItem as ActorDropdownItem;
        bool wasSyncing = _isSyncingFilters;
        _isSyncingFilters = true;
        try
        {
            _actorOptions = actors.ToList();
            _cmbActorFilter.Items.Clear();
            _cmbActorFilter.Items.Add(new ActorDropdownItem("All Users", null));
            foreach (var actor in actors)
            {
                _cmbActorFilter.Items.Add(new ActorDropdownItem(actor.DisplayLabel, actor.UserId));
            }

            int selected = 0;
            if (!string.IsNullOrWhiteSpace(prev?.UserId))
            {
                for (int i = 0; i < _cmbActorFilter.Items.Count; i++)
                {
                    if (_cmbActorFilter.Items[i] is ActorDropdownItem item &&
                        string.Equals(item.UserId, prev.UserId, StringComparison.Ordinal))
                    {
                        selected = i;
                        break;
                    }
                }
            }

            _cmbActorFilter.SelectedIndex = selected;
        }
        finally
        {
            _isSyncingFilters = wasSyncing;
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
            await LoadAuditLogsAsync();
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
            int provisionalCardH = Math.Max(this.Px(420), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _txtSearch.Font = bodyFont;
            _cmbModuleFilter.Font = bodyFont;
            _cmbActionFilter.Font = bodyFont;
            _cmbActorFilter.Font = bodyFont;
            _chkDateFilter.Font = smallFont;
            _dtpFrom.Font = bodyFont;
            _dtpTo.Font = bodyFont;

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
                detailsLogicalMinWidth: 118,
                defaultButtonLogicalMinWidth: 118);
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
        int moduleW = this.Px(156);
        int actionW = this.Px(168);
        int actorW = this.Px(188);

        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);

        int filterTotalW = moduleW + gap + actionW + gap + actorW;
        int searchW = Math.Max(this.Px(180), width - filterTotalW - gap);

        if (searchW + gap + filterTotalW <= width)
        {
            _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, searchW, ctrlH);
            int fx = _txtSearch.Right + gap;
            _cmbModuleFilter.Bounds = new Rectangle(fx, _txtSearch.Top, moduleW, ctrlH);
            _cmbActionFilter.Bounds = new Rectangle(_cmbModuleFilter.Right + gap, _txtSearch.Top, actionW, ctrlH);
            _cmbActorFilter.Bounds = new Rectangle(_cmbActionFilter.Right + gap, _txtSearch.Top, actorW, ctrlH);
        }
        else
        {
            _txtSearch.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, width, ctrlH);
            top += btnH + rowGap;
            _cmbModuleFilter.Bounds = new Rectangle(left, top + (btnH - ctrlH) / 2, moduleW, ctrlH);
            _cmbActionFilter.Bounds = new Rectangle(_cmbModuleFilter.Right + gap, _cmbModuleFilter.Top, actionW, ctrlH);
            _cmbActorFilter.Bounds = new Rectangle(_cmbActionFilter.Right + gap, _cmbModuleFilter.Top, actorW, ctrlH);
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

        _pageTitle.Subtitle = $"{companyText} • {dbText} — Admin-only audit log explorer";
    }

    private async Task ResetAllFiltersAsync()
    {
        _searchDebounceTimer.Stop();
        _isSyncingFilters = true;
        try
        {
            _txtSearch.Text = string.Empty;
            _cmbModuleFilter.SelectedIndex = 0;
            PopulateActionOptions(null);
            if (_cmbActorFilter.Items.Count > 0) _cmbActorFilter.SelectedIndex = 0;
            _chkDateFilter.Checked = false;
            _dtpFrom.Enabled = false;
            _dtpTo.Enabled = false;
            _currentPage = AuditLogFilterModel.DefaultPage;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadAuditLogsAsync();
    }

    private Task ResetPageAndLoadAsync()
    {
        _currentPage = AuditLogFilterModel.DefaultPage;
        return LoadAuditLogsAsync();
    }

    private AuditLogFilterModel BuildFilterModel() => new()
    {
        Page = _currentPage,
        PageSize = _pageSize,
        UseDateRange = _chkDateFilter.Checked,
        DateFrom = _chkDateFilter.Checked ? DateOnly.FromDateTime(_dtpFrom.Value.Date) : null,
        DateTo = _chkDateFilter.Checked ? DateOnly.FromDateTime(_dtpTo.Value.Date) : null,
        ActorUserId = (_cmbActorFilter.SelectedItem as ActorDropdownItem)?.UserId,
        EntityType = (_cmbModuleFilter.SelectedItem as ModuleDropdownItem)?.EntityType,
        Action = (_cmbActionFilter.SelectedItem as ActionDropdownItem)?.ActionCode,
        Search = string.IsNullOrWhiteSpace(_txtSearch.Text) ? null : _txtSearch.Text.Trim(),
    };

    public async Task LoadAuditLogsAsync()
    {
        if (IsDisposed || !_api.Session.IsAuthenticated || !_api.Session.ActiveCompanyDatabaseId.HasValue)
        {
            return;
        }

        if (!_api.Session.IsAdmin)
        {
            ShowBanner("Audit Logs are restricted to company Administrators.", BannerKind.Error, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        long? preferredId = GetSelectedEntry()?.AuditLogId;

        _isLoading = true;
        _hasLoadError = false;
        SetFilterControlsEnabled(false);
        UpdateActionState();
        UpdatePaginationControls();
        UpdateEmptyStateOverlay();

        try
        {
            UpdateSubtitle();

            AuditLogFilterModel filter = BuildFilterModel();
            string? validationError = AuditLogsController.ValidateFilter(filter);
            if (validationError is not null)
            {
                ShowBanner(validationError, BannerKind.Error, showRetry: false);
                return;
            }

            AuditLogPageModel pageModel = await _controller.LoadPageAsync(filter, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested)
            {
                return;
            }

            if (pageModel.TotalPages > 0 && _currentPage > pageModel.TotalPages)
            {
                _currentPage = pageModel.TotalPages;
                _isLoading = false;
                await LoadAuditLogsAsync();
                return;
            }

            _lastPage = pageModel;
            _pageItems = pageModel.Items.ToList();
            PopulateActorOptions(pageModel.AvailableActors);
            _hasLoadError = false;
            HideBanner();
            BindGrid(preferredId);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Cancelled by newer request or disposal.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _hasLoadError = true;
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _hasLoadError = true;
                ShowBanner($"Unexpected error while loading audit logs: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                SetFilterControlsEnabled(true);
                UpdateActionState();
                UpdatePaginationControls();
                UpdateEmptyStateOverlay();
            }
        }
    }

    private void BindGrid(long? selectAuditLogId)
    {
        _isBindingGrid = true;
        try
        {
            _grid.Rows.Clear();
            int targetRow = -1;

            foreach (var item in _pageItems)
            {
                int rowIndex = _grid.Rows.Add(
                    item.TimestampDisplay,
                    item.ActorDisplay,
                    item.ActionLabel,
                    item.ModuleLabel,
                    item.TargetDisplay,
                    item.Description);

                if (rowIndex >= 0)
                {
                    var row = _grid.Rows[rowIndex];
                    row.Tag = item;
                    row.Cells[0].ToolTipText = item.TimestampDisplay;
                    row.Cells[1].ToolTipText = string.IsNullOrWhiteSpace(item.ActorEmail)
                        ? item.ActorDisplay
                        : $"{item.ActorDisplay} — {item.ActorEmail}";
                    row.Cells[4].ToolTipText = item.TargetDisplay;
                    row.Cells[5].ToolTipText = item.Description;

                    if (selectAuditLogId.HasValue && item.AuditLogId == selectAuditLogId.Value)
                    {
                        targetRow = rowIndex;
                    }
                }
            }

            if (targetRow >= 0 && targetRow < _grid.Rows.Count)
            {
                _grid.CurrentCell = _grid.Rows[targetRow].Cells[0];
                _grid.Rows[targetRow].Selected = true;
            }
            else if (_grid.Rows.Count > 0)
            {
                _grid.CurrentCell = _grid.Rows[0].Cells[0];
                _grid.Rows[0].Selected = true;
            }
            else
            {
                _grid.ClearSelection();
            }
        }
        finally
        {
            _isBindingGrid = false;
        }
    }

    private AuditLogSummaryModel? GetSelectedEntry() =>
        _grid.SelectedRows.Count > 0
            ? _grid.SelectedRows[0].Tag as AuditLogSummaryModel
            : _grid.CurrentRow?.Tag as AuditLogSummaryModel;

    private void OpenSelectedDetails()
    {
        var selected = GetSelectedEntry();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new AuditLogDetailsDialog(_controller, selected);
        dialog.ShowDialog(this);
    }

    private void SetFilterControlsEnabled(bool enabled)
    {
        _txtSearch.Enabled = enabled;
        _cmbModuleFilter.Enabled = enabled;
        _cmbActionFilter.Enabled = enabled;
        _cmbActorFilter.Enabled = enabled;
        _chkDateFilter.Enabled = enabled;
        _dtpFrom.Enabled = enabled && _chkDateFilter.Checked;
        _dtpTo.Enabled = enabled && _chkDateFilter.Checked;
        _btnResetFilters.Enabled = enabled;
        _btnRefresh.Enabled = enabled;
    }

    private void UpdateActionState()
    {
        var selected = GetSelectedEntry();
        _btnDetails.Enabled = selected is not null && !_isLoading;
        _lblActionHint.Text = selected is null
            ? "Select an audit log entry to inspect before/after field changes."
            : $"{selected.ActionLabel}  ·  {selected.ModuleLabel}  ·  {selected.TargetDisplay}";
    }

    private void UpdatePaginationControls()
    {
        int totalCount = _lastPage?.TotalCount ?? 0;
        int totalPages = _lastPage?.TotalPages ?? 0;

        if (totalCount == 0 || _pageItems.Count == 0)
        {
            _lblPageSummary.Text = _isLoading ? "Loading audit logs..." : "Showing 0 audit log entries.";
        }
        else
        {
            int start = ((_currentPage - 1) * _pageSize) + 1;
            int end = start + _pageItems.Count - 1;
            _lblPageSummary.Text = $"Showing {start}–{end} of {totalCount} entries  ·  Page {_currentPage} of {Math.Max(1, totalPages)}";
        }

        _btnPrevPage.Enabled = !_isLoading && _currentPage > 1;
        _btnNextPage.Enabled = !_isLoading && totalPages > 0 && _currentPage < totalPages;
        _cmbPageSize.Enabled = !_isLoading;
    }

    private void UpdateEmptyStateOverlay()
    {
        if (_isLoading && _pageItems.Count == 0)
        {
            _lblEmptyState.Text = "Loading audit log entries...";
            _lblEmptyState.Visible = true;
            _lblEmptyState.BringToFront();
            return;
        }

        if (_pageItems.Count == 0)
        {
            _lblEmptyState.Text = _hasLoadError
                ? "Unable to load audit logs right now. Use Retry above to try again."
                : "No audit log entries matched your current filters.";
            _lblEmptyState.Visible = true;
            _lblEmptyState.BringToFront();
            return;
        }

        _lblEmptyState.Visible = false;
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        _banner.BackColor = kind == BannerKind.Error
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Accent, Theme.White, 0.08f);
        _lblBanner.ForeColor = kind == BannerKind.Error ? Theme.NegativeDelta : Theme.TextPrimary;
        _lblBanner.Text = message;
        _btnRetry.Visible = showRetry;
        _banner.Visible = true;
        LayoutCanvas();
    }

    private void HideBanner()
    {
        if (_banner.Visible)
        {
            _banner.Visible = false;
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

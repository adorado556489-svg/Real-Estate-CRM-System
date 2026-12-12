using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dedicated role-aware Follow-Ups screen powered by <see cref="FollowUpsController"/>
/// (GET /companies/{companyId}/databases/{companyDatabaseId}/follow-ups).
/// </summary>
public sealed class FollowUpsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private readonly FollowUpsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _agendaLoadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAdd;
    private readonly CardPanel _card;

    // Server-backed agenda filters & page search
    private readonly ComboBox _cmbScheduleFilter;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox _cmbLeadFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly TextBox _txtSearch;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    // Custom UTC-normalized due date range bar
    private readonly BufferedPanel _dateRangePanel;
    private readonly CheckBox _chkDueFrom;
    private readonly DateTimePicker _dtpDueFrom;
    private readonly CheckBox _chkDueTo;
    private readonly DateTimePicker _dtpDueTo;
    private readonly SecondaryButton _btnApplyRange;

    // Contextual action strip
    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnEdit;
    private readonly SecondaryButton? _btnMarkCompleted;
    private readonly SecondaryButton? _btnMarkPending;
    private readonly SecondaryButton? _btnMarkCancelled;
    private readonly SecondaryButton? _btnDelete;

    // Status / Error banner
    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    // Agenda grid + empty overlay
    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("Title", 162, 158f),
        new("Lead", 156, 152f),
        new("LeadStatus", 120, 94f),
        new("DueDate", 144, 122f),
        new("Urgency", 126, 96f),
        new("Status", 126, 96f),
        new("AssignedAgent", 134, 104f),
        new("Description", 168, 150f),
    ];

    // Pagination footer
    private readonly BufferedPanel _paginationPanel;
    private readonly Label _lblPageSummary;
    private readonly Label _lblPageSizeCaption;
    private readonly ComboBox _cmbPageSize;
    private readonly SecondaryButton _btnPrevPage;
    private readonly SecondaryButton _btnNextPage;

    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;
    private bool IsAgent => _controller.IsAgent;

    public FollowUpsView(CrmApiClient api)
        : this(new FollowUpsController(api))
    {
    }

    public FollowUpsView(FollowUpsController controller)
    {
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

            _pageTitle = new PageTitle { Title = "Follow-Ups" };
            UpdateSubtitle();

        if (IsAgent)
        {
            _btnAdd = new PrimaryButton
            {
                Text = "Add Follow-Up",
                Glyph = Glyphs.Add,
            };
            _btnAdd.Click += async (_, _) => await AddFollowUpAsync();
        }

        _card = new CardPanel
        {
            Title = IsAdmin ? "Company Follow-Up Agenda" : "My Follow-Up Agenda",
            Subtitle = IsAdmin
                ? "Monitor follow-up activities across all active company leads. Double-click any row to inspect details."
                : "Schedule, complete, reopen, cancel, or edit follow-ups on your assigned active leads. Double-click for details.",
        };

        // Filters
        _cmbScheduleFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbScheduleFilter.Items.AddRange(
        [
            "All Dates",
            "Overdue Only",
            "Due Today (UTC)",
            "Custom Due Range",
        ]);
        _cmbScheduleFilter.SelectedIndex = 0;
        GridStyler.ConfigureAutoDropDownWidth(_cmbScheduleFilter, this);
        _cmbScheduleFilter.SelectedIndexChanged += async (_, _) => await OnScheduleFilterChangedAsync();

        _cmbStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbStatusFilter.Items.Add("All Statuses");
        _cmbStatusFilter.Items.AddRange(FollowUpStatuses.All);
        _cmbStatusFilter.SelectedIndex = 0;
        GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);
        _cmbStatusFilter.SelectedIndexChanged += async (_, _) => await OnStatusFilterChangedAsync();

        _cmbLeadFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        PopulateLeadFilterOptions();
        GridStyler.ConfigureAutoDropDownWidth(_cmbLeadFilter, this);
        _cmbLeadFilter.SelectedIndexChanged += async (_, _) =>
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

        _txtSearch = new TextBox
        {
            PlaceholderText = "Filter loaded page by title, description, or lead...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtSearch.TextChanged += (_, _) => ApplyPageSearch();

        _btnResetFilters = new SecondaryButton { Text = "Reset" };
        _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await RefreshAgendaAndLookupsAsync();

        // Custom Due Date Range Bar
        _dateRangePanel = new BufferedPanel
        {
            Visible = false,
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
        };
        _dateRangePanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _dateRangePanel);

        _chkDueFrom = new CheckBox
        {
            Text = "From (Local)",
            AutoSize = true,
            Checked = true,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
        };
        _dtpDueFrom = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Value = DateTime.Today,
        };
        _chkDueFrom.CheckedChanged += (_, _) => _dtpDueFrom.Enabled = _chkDueFrom.Checked;

        _chkDueTo = new CheckBox
        {
            Text = "To (Local)",
            AutoSize = true,
            Checked = true,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
        };
        _dtpDueTo = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Value = DateTime.Today.AddDays(7).AddHours(23).AddMinutes(59),
        };
        _chkDueTo.CheckedChanged += (_, _) => _dtpDueTo.Enabled = _chkDueTo.Checked;

        _btnApplyRange = new SecondaryButton { Text = "Apply Range" };
        _btnApplyRange.Click += async (_, _) => await ApplyCustomDateRangeAsync();

        _dateRangePanel.Controls.AddRange(
        [
            _chkDueFrom,
            _dtpDueFrom,
            _chkDueTo,
            _dtpDueTo,
            _btnApplyRange,
        ]);

        // Contextual Action Strip
        _actionPanel = new BufferedPanel
        {
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
        };
        _actionPanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _actionPanel);

        _lblActionHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _btnDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnDetails.Click += (_, _) => ViewSelectedDetails();

        _actionPanel.Controls.Add(_lblActionHint);
        _actionPanel.Controls.Add(_btnDetails);

        if (IsAgent)
        {
            _btnEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnEdit.Click += async (_, _) => await EditSelectedFollowUpAsync();

            _btnMarkCompleted = new SecondaryButton { Text = "Complete", Enabled = false };
            _btnMarkCompleted.Click += async (_, _) => await UpdateSelectedStatusAsync(FollowUpStatuses.Completed);

            _btnMarkPending = new SecondaryButton { Text = "Reopen", Enabled = false };
            _btnMarkPending.Click += async (_, _) => await UpdateSelectedStatusAsync(FollowUpStatuses.Pending);

            _btnMarkCancelled = new SecondaryButton { Text = "Cancel", Danger = true, Enabled = false };
            _btnMarkCancelled.Click += async (_, _) => await UpdateSelectedStatusAsync(FollowUpStatuses.Cancelled);

            _btnDelete = new SecondaryButton { Text = "Delete", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnDelete.Click += async (_, _) => await DeleteSelectedFollowUpAsync();

            _actionPanel.Controls.AddRange(
            [
                _btnEdit,
                _btnMarkCompleted,
                _btnMarkPending,
                _btnMarkCancelled,
                _btnDelete,
            ]);
        }

        // Status / Error Banner
        _banner = new Panel
        {
            Visible = false,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        _lblBanner = new Label
        {
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
        _btnRetry.Click += async (_, _) => await RefreshAgendaAndLookupsAsync();
        _banner.Controls.Add(_lblBanner);
        _banner.Controls.Add(_btnRetry);

        // Agenda Grid
        _grid = new DataGridView();
        GridStyler.Apply(_grid, this);
        GridStyler.EnableScrollForwarding(_grid);
        BuildColumns();
        _grid.SelectionChanged += (_, _) =>
        {
            if (!_isBindingGrid)
            {
                UpdateActionState();
                SyncActionPanelHeightIfNeeded();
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

        // Pagination Footer
        _paginationPanel = new BufferedPanel { BackColor = Theme.White };
        _paginationPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _paginationPanel);
        _lblPageSummary = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _lblPageSizeCaption = new Label
        {
            AutoSize = false,
            Text = "Per page:",
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
        };
        UiAlignment.ApplyText(_lblPageSizeCaption, middleVertical: true);
        _cmbPageSize = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbPageSize.Items.AddRange(["10", "25", "50", "100"]);
        _cmbPageSize.SelectedIndex = 1; // 25
        _cmbPageSize.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters &&
                int.TryParse(_cmbPageSize.SelectedItem?.ToString(), out int newSize) &&
                newSize is >= 1 and <= FollowUpAgendaQuery.MaxPageSize)
            {
                _controller.PageSize = newSize;
                _controller.CurrentPage = 1;
                await LoadAgendaAsync();
            }
        };

        _btnPrevPage = new SecondaryButton { Text = "Previous", Enabled = false };
        _btnPrevPage.Click += async (_, _) =>
        {
            if (_controller.CurrentPage > 1)
            {
                _controller.CurrentPage--;
                await LoadAgendaAsync();
            }
        };

        _btnNextPage = new SecondaryButton { Text = "Next", Enabled = false };
        _btnNextPage.Click += async (_, _) =>
        {
            if (_controller.LastAgenda is not null && _controller.CurrentPage < _controller.LastAgenda.TotalPages)
            {
                _controller.CurrentPage++;
                await LoadAgendaAsync();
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
            _cmbScheduleFilter,
            _cmbStatusFilter,
            _cmbLeadFilter,
        ]);

        if (_cmbAgentFilter is not null)
        {
            _card.Controls.Add(_cmbAgentFilter);
        }

        _card.Controls.AddRange(
        [
            _txtSearch,
            _btnResetFilters,
            _btnRefresh,
            _dateRangePanel,
            _actionPanel,
            _banner,
            _grid,
            _lblEmptyState,
            _paginationPanel,
        ]);

        _canvas.Controls.Add(_pageTitle);
        if (_btnAdd is not null)
        {
            _canvas.Controls.Add(_btnAdd);
        }

        _canvas.Controls.Add(_card);
        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport);
        Controls.Add(_scrollBar);

        UpdateActionState();
        _isInitialized = true;
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Follow-Up" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lead", HeaderText = "Related Lead" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadStatus", HeaderText = "Lead Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DueDate", HeaderText = "Due Date (Local)" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Urgency", HeaderText = "Schedule" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Activity Agent" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Details" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName != "LeadStatus" && colName != "Status" && colName != "Urgency")
        {
            return;
        }

        string label = e.Value as string ?? string.Empty;
        if (colName == "Urgency" && (string.IsNullOrWhiteSpace(label) || label == "—"))
        {
            return;
        }

        GridStyler.PaintBadgeCell(_grid, this, e, label);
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
            var agendaTask = LoadAgendaAsync();
            var lookupsTask = LoadSupportingLookupsAsync();
            await Task.WhenAll(agendaTask, lookupsTask);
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

            if (_btnAdd is not null)
            {
                int addBtnW = GridStyler.MeasureButtonWidth(this, _btnAdd, 150);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(60));
                _btnAdd.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(6), addBtnW, this.Px(40));
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
            }

            int cardTop = _pageTitle.Bottom + this.Px(12);
            int provisionalCardH = Math.Max(this.Px(340), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            LayoutCardContents(provisionalCardH);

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

    private void LayoutCardContents(int provisionalCardHeight)
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbScheduleFilter.Font = bodyFont;
        _cmbStatusFilter.Font = bodyFont;
        _cmbLeadFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Font = bodyFont;
        }

        _txtSearch.Font = bodyFont;
        _chkDueFrom.Font = smallFont;
        _dtpDueFrom.Font = smallFont;
        _chkDueTo.Font = smallFont;
        _dtpDueTo.Font = smallFont;
        _lblActionHint.Font = smallFont;
        _lblBanner.Font = bannerFont;
        _lblEmptyState.Font = bodyFont;
        _lblPageSummary.Font = smallFont;
        _lblPageSizeCaption.Font = smallFont;
        _cmbPageSize.Font = smallFont;

        GridStyler.Apply(_grid, this);

        var area = _card.DisplayRectangle;
        int gap = this.Px(GridStyler.ToolbarGap);
        int sectionGap = this.Px(GridStyler.SectionGap);
        int nextY = LayoutFilterArea(area.Left, area.Top, area.Width, gap);

        if (_dateRangePanel.Visible)
        {
            int rangeH = LayoutDateRangePanel(area.Left, nextY, area.Width);
            nextY += rangeH + sectionGap;
        }

        int actionH = LayoutActionPanel(area.Left, nextY, area.Width);
        nextY += actionH + sectionGap;

        if (_banner.Visible)
        {
            nextY = LayoutBanner(area.Left, nextY, area.Width, gap);
        }

        int paginationH = this.Px(GridStyler.PaginationHeight);
        int footerGap = this.Px(8);
        int cardBottomInset = this.Px(Theme.Metrics.CardBottomInset);
        int availableGridH = provisionalCardHeight - cardBottomInset - paginationH - footerGap - nextY;
        int gridH = Math.Max(this.Px(250), availableGridH);
        _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

        LayoutPaginationPanel(area.Left, _grid.Bottom + footerGap, area.Width, paginationH);

        int finalCardH = _paginationPanel.Bottom + cardBottomInset;
        if (_card.Height != finalCardH)
        {
            _card.Height = finalCardH;
        }

        int emptyTop = _grid.Top + _grid.ColumnHeadersHeight + this.Px(8);
        int emptyH = Math.Max(this.Px(40), _grid.Bottom - emptyTop - this.Px(8));
        _lblEmptyState.Bounds = new Rectangle(_grid.Left + this.Px(14), emptyTop, Math.Max(this.Px(100), _grid.Width - this.Px(28)), emptyH);
        if (_lblEmptyState.Visible)
        {
            _lblEmptyState.BringToFront();
        }
    }

    private int LayoutFilterArea(int left, int top, int width, int gap)
    {
        int rowH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);

        int schedW = this.Px(146);
        int statusW = this.Px(118);
        int leadW = this.Px(188);
        int agentW = _cmbAgentFilter is not null ? this.Px(172) : 0;
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 78);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);

        int dropdownsW = schedW + gap + statusW + gap + leadW + (agentW > 0 ? gap + agentW : 0);
        int buttonsW = resetW + gap + refreshW;
        int minSearchW = this.Px(180);

        if (width - dropdownsW - buttonsW - gap * 2 >= minSearchW)
        {
            int x = left;
            int ctrlY = top + (btnH - rowH) / 2;
            _cmbScheduleFilter.Bounds = new Rectangle(x, ctrlY, schedW, rowH);
            x = _cmbScheduleFilter.Right + gap;
            _cmbStatusFilter.Bounds = new Rectangle(x, ctrlY, statusW, rowH);
            x = _cmbStatusFilter.Right + gap;
            _cmbLeadFilter.Bounds = new Rectangle(x, ctrlY, leadW, rowH);
            x = _cmbLeadFilter.Right + gap;
            if (_cmbAgentFilter is not null)
            {
                _cmbAgentFilter.Bounds = new Rectangle(x, ctrlY, agentW, rowH);
                x = _cmbAgentFilter.Right + gap;
            }

            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, top, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, top, resetW, btnH);

            int searchW = Math.Max(minSearchW, _btnResetFilters.Left - gap - x);
            _txtSearch.Bounds = new Rectangle(x, ctrlY, searchW, rowH);
            return top + btnH + this.Px(GridStyler.SectionGap);
        }

        // 2-row wrapped filter layout for narrower viewports
        int curX = left;
        int curY = top;
        Control[] row1 = _cmbAgentFilter is not null
            ? [_cmbScheduleFilter, _cmbStatusFilter, _cmbLeadFilter, _cmbAgentFilter]
            : [_cmbScheduleFilter, _cmbStatusFilter, _cmbLeadFilter];

        int[] row1Widths = _cmbAgentFilter is not null
            ? [schedW, statusW, leadW, agentW]
            : [schedW, statusW, leadW];

        for (int i = 0; i < row1.Length; i++)
        {
            int w = row1Widths[i];
            if (curX > left && curX + w > left + width)
            {
                curX = left;
                curY += btnH + rowGap;
            }

            row1[i].Bounds = new Rectangle(curX, curY + (btnH - rowH) / 2, Math.Min(w, width), rowH);
            curX += w + gap;
        }

        int searchRowY = curY + btnH + rowGap;
        _btnRefresh.Bounds = new Rectangle(left + width - refreshW, searchRowY, refreshW, btnH);
        _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, searchRowY, resetW, btnH);
        int searchRowW = Math.Max(this.Px(140), _btnResetFilters.Left - gap - left);
        _txtSearch.Bounds = new Rectangle(left, searchRowY + (btnH - rowH) / 2, searchRowW, rowH);

        return searchRowY + btnH + this.Px(GridStyler.SectionGap);
    }

    private int LayoutDateRangePanel(int left, int top, int width)
    {
        int padX = this.Px(GridStyler.ActionStripPadX);
        int padY = this.Px(GridStyler.ActionStripPadY);
        int gap = this.Px(GridStyler.ToolbarGap);
        int dtpW = this.Px(194);
        int btnW = GridStyler.MeasureButtonWidth(this, _btnApplyRange, 114);
        int rowH = this.Px(GridStyler.ControlHeight);

        int curX = padX;
        int curY = padY;

        _chkDueFrom.Location = new Point(curX, curY + Math.Max(0, (rowH - _chkDueFrom.PreferredSize.Height) / 2));
        curX = _chkDueFrom.Right + this.Px(6);
        _dtpDueFrom.Bounds = new Rectangle(curX, curY, dtpW, rowH);
        curX = _dtpDueFrom.Right + this.Px(14);

        int neededToW = _chkDueTo.PreferredSize.Width + this.Px(6) + dtpW;
        if (curX + neededToW + gap + btnW > width - padX)
        {
            curX = padX;
            curY += rowH + this.Px(GridStyler.ToolbarRowGap);
        }

        _chkDueTo.Location = new Point(curX, curY + Math.Max(0, (rowH - _chkDueTo.PreferredSize.Height) / 2));
        curX = _chkDueTo.Right + this.Px(6);
        _dtpDueTo.Bounds = new Rectangle(curX, curY, dtpW, rowH);

        int applyX = Math.Max(_dtpDueTo.Right + gap, width - padX - btnW);
        if (applyX + btnW > width - padX)
        {
            curY += rowH + this.Px(GridStyler.ToolbarRowGap);
            applyX = width - padX - btnW;
        }

        _btnApplyRange.Bounds = new Rectangle(applyX, curY, btnW, rowH);

        int totalH = curY + rowH + padY;
        _dateRangePanel.Bounds = new Rectangle(left, top, width, totalH);
        return totalH;
    }

    private int LayoutActionPanel(int left, int top, int width)
    {
        var buttons = new List<Control> { _btnDetails };
        if (_btnDelete is not null) buttons.Insert(0, _btnDelete);
        if (_btnMarkCancelled is not null) buttons.Insert(0, _btnMarkCancelled);
        if (_btnMarkPending is not null) buttons.Insert(0, _btnMarkPending);
        if (_btnMarkCompleted is not null) buttons.Insert(0, _btnMarkCompleted);
        if (_btnEdit is not null) buttons.Insert(0, _btnEdit);

        return GridStyler.LayoutActionStrip(
            this,
            _actionPanel,
            _lblActionHint,
            buttons,
            left,
            top,
            width,
            minInlineHintLogicalWidth: 180,
            detailsLogicalMinWidth: 106,
            defaultButtonLogicalMinWidth: 78);
    }

    private void SyncActionPanelHeightIfNeeded()
    {
        var area = _card.DisplayRectangle;
        if (area.Width <= 0)
        {
            return;
        }

        int prevH = _actionPanel.Height;
        if (LayoutActionPanel(area.Left, _actionPanel.Top, area.Width) != prevH)
        {
            LayoutCanvas();
        }
    }

    private int LayoutBanner(int left, int top, int width, int gap)
    {
        int retryW = _btnRetry.Visible ? this.Px(82) : 0;
        int textW = Math.Max(this.Px(140), width - this.Px(20) - (retryW > 0 ? retryW + gap : 0));
        int h = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, _lblBanner.Font, textW, this.Px(36), verticalPadding: 14);

        _banner.Bounds = new Rectangle(left, top, width, h);
        if (_btnRetry.Visible)
        {
            int retryH = this.Px(26);
            _btnRetry.Bounds = new Rectangle(_banner.Width - this.Px(10) - retryW, (_banner.Height - retryH) / 2, retryW, retryH);
            _lblBanner.Bounds = new Rectangle(this.Px(10), this.Px(3), textW, _banner.Height - this.Px(6));
        }
        else
        {
            _lblBanner.Bounds = new Rectangle(this.Px(10), this.Px(3), _banner.Width - this.Px(20), _banner.Height - this.Px(6));
        }

        return _banner.Bottom + this.Px(8);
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

    // =======================================================================
    // Filters & Supporting Lookups
    // =======================================================================
    private async Task OnScheduleFilterChangedAsync()
    {
        if (_isSyncingFilters)
        {
            return;
        }

        int mode = _cmbScheduleFilter.SelectedIndex;
        _isSyncingFilters = true;
        try
        {
            // Backend rejects overdueOnly=true combined with Completed/Cancelled status (HTTP 400).
            if (mode == 1 && _cmbStatusFilter.SelectedIndex > 1)
            {
                _cmbStatusFilter.SelectedIndex = 1; // Pending
            }

            bool customRange = mode == 3;
            if (_dateRangePanel.Visible != customRange)
            {
                _dateRangePanel.Visible = customRange;
                LayoutCanvas();
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }

        if (mode == 3)
        {
            await ApplyCustomDateRangeAsync();
        }
        else
        {
            await ResetPageAndLoadAsync();
        }
    }

    private async Task OnStatusFilterChangedAsync()
    {
        if (_isSyncingFilters)
        {
            return;
        }

        _isSyncingFilters = true;
        try
        {
            // Switching status to Completed or Cancelled is incompatible with Overdue Only.
            if (_cmbStatusFilter.SelectedIndex > 1 && _cmbScheduleFilter.SelectedIndex == 1)
            {
                _cmbScheduleFilter.SelectedIndex = 0; // All Dates
            }
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await ResetPageAndLoadAsync();
    }

    private async Task ApplyCustomDateRangeAsync()
    {
        if (_chkDueFrom.Checked && _chkDueTo.Checked)
        {
            DateTime fromUtc = UtcDateHelper.ToUtc(_dtpDueFrom.Value);
            DateTime toUtc = UtcDateHelper.ToUtc(_dtpDueTo.Value);
            if (fromUtc > toUtc)
            {
                ShowBanner("Due 'From' date cannot be later than 'To' date.", BannerKind.Error, showRetry: false);
                return;
            }
        }

        await ResetPageAndLoadAsync();
    }

    private async Task ResetAllFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbScheduleFilter.SelectedIndex = 0;
            _cmbStatusFilter.SelectedIndex = 0;
            if (_cmbLeadFilter.Items.Count > 0) _cmbLeadFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _txtSearch.Text = string.Empty;
            _dateRangePanel.Visible = false;
            _controller.CurrentPage = FollowUpAgendaQuery.DefaultPage;
            LayoutCanvas();
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadAgendaAsync();
    }

    private Task ResetPageAndLoadAsync()
    {
        _controller.CurrentPage = 1;
        return LoadAgendaAsync();
    }

    private async Task RefreshAgendaAndLookupsAsync()
    {
        var agendaTask = LoadAgendaAsync();
        if (!_controller.LeadsLoaded || _controller.AgentLookup.Count == 0)
        {
            var lookupsTask = LoadSupportingLookupsAsync();
            await Task.WhenAll(agendaTask, lookupsTask);
            return;
        }

        await agendaTask;
    }

    private async Task LoadSupportingLookupsAsync()
    {
        var result = await _controller.LoadSupportingLookupsAsync(_viewCts.Token);
        if (IsDisposed || result.WasCanceled || result.SessionExpired)
        {
            return;
        }

        if (result.AgentsUpdated)
        {
            PopulateAgentFilterOptions();
        }

        if (result.LeadsLoaded)
        {
            PopulateLeadFilterOptions();
        }

        if (result.AgentsUpdated && _controller.PageItems.Count > 0)
        {
            ApplyPageSearch();
        }
    }

    private void PopulateLeadFilterOptions()
    {
        var prev = _cmbLeadFilter.SelectedItem as FollowUpLeadFilterOption;
        var options = _controller.GetLeadFilterOptions();
        _isSyncingFilters = true;
        try
        {
            _cmbLeadFilter.Items.Clear();
            foreach (var option in options)
            {
                _cmbLeadFilter.Items.Add(option);
            }

            int idx = 0;
            if (prev?.LeadId is int prevId)
            {
                for (int i = 0; i < _cmbLeadFilter.Items.Count; i++)
                {
                    if (_cmbLeadFilter.Items[i] is FollowUpLeadFilterOption opt && opt.LeadId == prevId)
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

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null)
        {
            return;
        }

        var prev = _cmbAgentFilter.SelectedItem as FollowUpAgentFilterOption;
        var options = _controller.GetAgentFilterOptions();
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            foreach (var option in options)
            {
                _cmbAgentFilter.Items.Add(option);
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.AgentUserId))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is FollowUpAgentFilterOption opt &&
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
    // Cross-Lead Agenda Loading & Grid Binding
    // =======================================================================
    private FollowUpAgendaQuery BuildAgendaQuery()
    {
        int schedMode = _cmbScheduleFilter.SelectedIndex;
        string? status = _cmbStatusFilter.SelectedIndex > 0
            ? _cmbStatusFilter.SelectedItem?.ToString()
            : null;

        DateTime? dueFromUtc = null;
        DateTime? dueToUtc = null;
        if (schedMode == 3)
        {
            if (_chkDueFrom.Checked)
            {
                dueFromUtc = UtcDateHelper.ToUtc(_dtpDueFrom.Value);
            }

            if (_chkDueTo.Checked)
            {
                dueToUtc = UtcDateHelper.ToUtc(_dtpDueTo.Value);
            }
        }

        return new FollowUpAgendaQuery
        {
            Status = status,
            OverdueOnly = schedMode == 1,
            TodayOnly = schedMode == 2,
            DueFromUtc = dueFromUtc,
            DueToUtc = dueToUtc,
            LeadId = (_cmbLeadFilter.SelectedItem as FollowUpLeadFilterOption)?.LeadId,
            AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as FollowUpAgentFilterOption)?.AgentUserId : null,
            Page = _controller.CurrentPage,
            PageSize = _controller.PageSize,
        };
    }

    public async Task LoadAgendaAsync(int? selectFollowUpIdAfterLoad = null, bool clearSelection = false)
    {
        if (IsDisposed)
        {
            return;
        }

        var query = BuildAgendaQuery();
        if (query.DueFromUtc.HasValue && query.DueToUtc.HasValue && query.DueFromUtc.Value > query.DueToUtc.Value)
        {
            ShowBanner("Due 'From' date cannot be later than 'To' date.", BannerKind.Error, showRetry: false);
            return;
        }

        _agendaLoadCts?.Cancel();
        _agendaLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _agendaLoadCts = cts;

        _isLoading = true;
        UpdateActionState();
        UpdatePaginationAndEmptyState(visibleCount: _grid.Rows.Count);

        try
        {
            var result = await _controller.LoadAgendaAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.IsValidationError)
            {
                ShowBanner(result.ErrorMessage ?? "Due 'From' date cannot be later than 'To' date.", BannerKind.Error, showRetry: false);
                return;
            }

            if (!result.Succeeded)
            {
                ApplyPageSearch(clearSelection: true);
                ShowBanner(result.ErrorMessage ?? "Unable to load follow-up agenda.", BannerKind.Error, showRetry: true);
                return;
            }

            HideBanner();
            ApplyPageSearch(selectFollowUpIdAfterLoad, clearSelection);
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoading = false;
                if (!IsDisposed)
                {
                    UpdateActionState();
                    UpdatePaginationAndEmptyState(visibleCount: _grid.Rows.Count);
                }
            }
        }
    }

    private void ApplyPageSearch(int? selectFollowUpIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectFollowUpIdAfterLoad ?? GetSelectedItem()?.FollowUpActivityId);
        var list = _controller.FilterPageItems(_txtSearch.Text);

        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                DateTime dueUtc = FollowUpsController.NormalizeUtc(item.DueDate);
                string localDueText = dueUtc.ToLocalTime().ToString("MMM d, yyyy h:mm tt", Formatters.Culture);
                string urgency = FollowUpsController.GetScheduleIndicator(item.Status, dueUtc);
                string agentText = _controller.ResolveAgentDisplay(item.AssignedAgentUserId);

                int idx = _grid.Rows.Add(
                    item.Title,
                    $"{item.LeadCode} — {item.LeadFullName} ({item.LeadType})",
                    item.LeadStatus,
                    localDueText,
                    urgency,
                    item.Status,
                    agentText,
                    string.IsNullOrWhiteSpace(item.Description) ? "—" : item.Description);

                _grid.Rows[idx].Tag = item;
                if (targetId.HasValue && item.FollowUpActivityId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _grid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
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

        UpdateActionState();
        SyncActionPanelHeightIfNeeded();
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
        UpdatePaginationAndEmptyState(list.Count);
    }

    private void UpdatePaginationAndEmptyState(int visibleCount)
    {
        bool busy = _isLoading || _isMutating;
        bool todayUtcActive = _cmbScheduleFilter.SelectedIndex == 2;
        string utcSuffix = todayUtcActive ? " • UTC day filter" : string.Empty;
        var lastAgenda = _controller.LastAgenda;
        var pageItems = _controller.PageItems;

        if (_isLoading)
        {
            _lblPageSummary.Text = "Loading follow-up agenda from API...";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            _cmbPageSize.Enabled = false;
        }
        else if (_controller.HasLoadError || lastAgenda is null)
        {
            _lblPageSummary.Text = "Unable to load follow-up agenda.";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            _cmbPageSize.Enabled = !busy;
        }
        else if (lastAgenda.TotalCount == 0)
        {
            _lblPageSummary.Text = $"Showing 0 follow-up(s) • Page 1 of 0{utcSuffix}";
            _btnPrevPage.Enabled = false;
            _btnNextPage.Enabled = false;
            _cmbPageSize.Enabled = !busy;
        }
        else
        {
            int startIndex = ((lastAgenda.Page - 1) * lastAgenda.PageSize) + 1;
            int endIndex = startIndex + pageItems.Count - 1;
            string searchNote = visibleCount != pageItems.Count
                ? $" ({visibleCount} matching page search)"
                : string.Empty;

            _lblPageSummary.Text = pageItems.Count > 0
                ? $"Showing {startIndex}–{endIndex} of {lastAgenda.TotalCount} follow-up(s){searchNote} • Page {lastAgenda.Page} of {Math.Max(1, lastAgenda.TotalPages)}{utcSuffix}"
                : $"No items on page {lastAgenda.Page} of {Math.Max(1, lastAgenda.TotalPages)} ({lastAgenda.TotalCount} total){utcSuffix}";

            _btnPrevPage.Enabled = !busy && lastAgenda.Page > 1;
            _btnNextPage.Enabled = !busy && lastAgenda.Page < lastAgenda.TotalPages;
            _cmbPageSize.Enabled = !busy;
        }

        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading follow-up agenda...";
        }
        else if (_controller.HasLoadError)
        {
            _lblEmptyState.Text = "Unable to load follow-up agenda. Use Retry above to try again.";
        }
        else if (pageItems.Count == 0)
        {
            bool hasFilters = _cmbScheduleFilter.SelectedIndex > 0 ||
                              _cmbStatusFilter.SelectedIndex > 0 ||
                              _cmbLeadFilter.SelectedIndex > 0 ||
                              (_cmbAgentFilter?.SelectedIndex > 0);

            if (hasFilters)
            {
                _lblEmptyState.Text = "No follow-up activities match the selected filters.";
            }
            else
            {
                _lblEmptyState.Text = IsAgent
                    ? "No follow-up activities scheduled yet for your assigned active leads. Click 'Add Follow-Up' to create one."
                    : "No follow-up activities found across active leads in this tenant database.";
            }
        }
        else
        {
            _lblEmptyState.Text = "No follow-up activities on this page match your search text.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private FollowUpAgendaItemDto? GetSelectedItem() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as FollowUpAgendaItemDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedItem();
        bool busy = _isLoading || _isMutating;
        var state = _controller.EvaluateActionState(selected, busy);

        _cmbScheduleFilter.Enabled = state.CanEditFilters;
        _cmbStatusFilter.Enabled = state.CanEditFilters;
        _cmbLeadFilter.Enabled = state.CanEditFilters;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = state.CanEditFilters;
        }

        _btnResetFilters.Enabled = state.CanEditFilters;
        _btnRefresh.Enabled = state.CanRefresh;
        _btnRetry.Enabled = state.CanRetry;
        _btnApplyRange.Enabled = state.CanEditFilters;
        _btnDetails.Enabled = state.CanViewDetails;

        if (_btnAdd is not null)
        {
            _btnAdd.Enabled = state.CanAdd;
        }

        if (IsAgent)
        {
            if (_btnEdit is not null) _btnEdit.Enabled = state.CanEdit;
            if (_btnDelete is not null) _btnDelete.Enabled = state.CanDelete;
            if (_btnMarkCompleted is not null) _btnMarkCompleted.Enabled = state.CanMarkCompleted;
            if (_btnMarkPending is not null) _btnMarkPending.Enabled = state.CanMarkPending;
            if (_btnMarkCancelled is not null) _btnMarkCancelled.Enabled = state.CanMarkCancelled;
        }

        _lblActionHint.Text = state.ActionHint;
    }

    // =======================================================================
    // Actions & CRUD Handlers
    // =======================================================================
    private void ViewSelectedDetails()
    {
        var selected = GetSelectedItem();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new FollowUpDetailsDialog(_controller, selected, _controller.AgentLookup);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed &&
            _controller.IsAuthenticated &&
            dialog.CurrentItem.FollowUpActivityId == selected.FollowUpActivityId &&
            _controller.TryUpdateCachedItem(dialog.CurrentItem))
        {
            ApplyPageSearch(selectFollowUpIdAfterLoad: selected.FollowUpActivityId);
        }
    }

    private async Task AddFollowUpAsync()
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        IReadOnlyList<LeadDto>? leadsToPass = _controller.LeadsLoaded ? _controller.Leads : null;
        int? preselectedLeadId = (_cmbLeadFilter.SelectedItem as FollowUpLeadFilterOption)?.LeadId;

        using var dialog = new FollowUpEditorDialog(_controller, leadsToPass, preselectedLeadId);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedFollowUp;
            await LoadAgendaAsync(selectFollowUpIdAfterLoad: saved?.FollowUpActivityId);
            if (!_controller.HasLoadError && saved is not null)
            {
                ShowBanner($"Scheduled follow-up '{saved.Title}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedFollowUpAsync()
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedItem();
        if (selected is null || LeadStatuses.IsClosedOrLost(selected.LeadStatus))
        {
            return;
        }

        using var dialog = new FollowUpEditorDialog(_controller, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedFollowUp;
            await LoadAgendaAsync(selectFollowUpIdAfterLoad: saved?.FollowUpActivityId ?? selected.FollowUpActivityId);
            if (!_controller.HasLoadError && saved is not null)
            {
                ShowBanner($"Updated follow-up '{saved.Title}' ({saved.Status}).", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task UpdateSelectedStatusAsync(string targetStatus)
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedItem();
        if (selected is null ||
            LeadStatuses.IsClosedOrLost(selected.LeadStatus) ||
            string.Equals(selected.Status, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (FollowUpStatuses.IsCancelled(targetStatus))
        {
            var confirm = MessageBox.Show(
                FindForm(),
                $"Mark follow-up '{selected.Title}' for Lead {selected.LeadCode} as Cancelled?",
                "Confirm Cancel Follow-Up",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes || IsDisposed)
            {
                return;
            }
        }

        await ExecuteMutationAsync(
            $"Updating status to {targetStatus}...",
            () => _controller.UpdateFollowUpStatusAsync(selected, targetStatus, _viewCts.Token),
            clearSelectionOnReload: false);
    }

    private async Task DeleteSelectedFollowUpAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedItem();
        if (selected is null ||
            !ActionConfirmationPolicy.CanExecutePermanentDelete(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(selected.LeadStatus),
                requiresPendingStatus: false,
                recordStatus: selected.Status,
                out _))
        {
            return;
        }

        using var confirmDialog = PermanentDeleteConfirmationDialog.ForFollowUp(selected);
        if (confirmDialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await ExecuteMutationAsync(
            "Deleting follow-up activity...",
            () => _controller.DeleteFollowUpAsync(selected, _viewCts.Token),
            clearSelectionOnReload: true);
    }

    private async Task ExecuteMutationAsync(
        string progressMessage,
        Func<Task<FollowUpMutationResult>> controllerOperation,
        bool clearSelectionOnReload)
    {
        _isMutating = true;
        UpdateActionState();
        ShowBanner(progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await controllerOperation();
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (!result.Succeeded)
            {
                ShowBanner(result.ErrorMessage ?? "Follow-up action failed.", BannerKind.Error, showRetry: true);
                return;
            }

            _isMutating = false;
            await LoadAgendaAsync(
                selectFollowUpIdAfterLoad: clearSelectionOnReload ? null : result.FollowUp?.FollowUpActivityId,
                clearSelection: clearSelectionOnReload);
            if (!_controller.HasLoadError && !IsDisposed && !string.IsNullOrWhiteSpace(result.SuccessMessage))
            {
                ShowBanner(result.SuccessMessage, BannerKind.Success, showRetry: false);
            }
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateActionState();
                UpdatePaginationAndEmptyState(visibleCount: _grid.Rows.Count);
            }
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
            _agendaLoadCts?.Cancel();
            _agendaLoadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

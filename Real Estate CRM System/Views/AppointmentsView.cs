using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dedicated role-aware Viewing Appointments screen powered by RealEstate.api
/// (/companies/{companyId}/databases/{companyDatabaseId}/viewing-appointments).
/// </summary>
public sealed class AppointmentsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record StatusFilterOption(string Label, string? ApiStatus)
    {
        public override string ToString() => Label;
    }

    private readonly AppointmentsController _controller;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAdd;
    private readonly CardPanel _card;

    // Server-backed filters + page search
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox _cmbDatePreset;
    private readonly ComboBox _cmbLeadFilter;
    private readonly ComboBox _cmbPropertyFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly TextBox _txtSearch;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    // Custom local -> UTC date range bar
    private readonly BufferedPanel _dateRangePanel;
    private readonly CheckBox _chkFromDate;
    private readonly DateTimePicker _dtpFromDate;
    private readonly CheckBox _chkToDate;
    private readonly DateTimePicker _dtpToDate;
    private readonly SecondaryButton _btnApplyRange;

    // Contextual action strip
    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnEdit;
    private readonly SecondaryButton? _btnConfirm;
    private readonly SecondaryButton? _btnComplete;
    private readonly SecondaryButton? _btnNoShow;
    private readonly SecondaryButton? _btnCancel;

    // Status / Error banner
    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    // Appointments grid + empty state
    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("Code", 126, 108f),
        new("Schedule", 184, 158f),
        new("Lead", 160, 145f),
        new("Property", 168, 154f),
        new("Status", 122, 96f),
        new("AssignedAgent", 136, 104f),
        new("Notes", 168, 150f),
    ];

    // Footer count summary
    private readonly BufferedPanel _footerPanel;
    private readonly Label _lblFooterSummary;

    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;
    private bool IsAgent => _controller.IsAgent;

    public AppointmentsView(CrmApiClient api)
        : this(new AppointmentsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public AppointmentsView(AppointmentsController controller)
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

            _pageTitle = new PageTitle { Title = "Viewing Appointments" };
            UpdateSubtitle();

        if (IsAgent)
        {
            _btnAdd = new PrimaryButton
            {
                Text = "Schedule Appointment",
                Glyph = Glyphs.Add,
            };
            _btnAdd.Click += async (_, _) => await AddAppointmentAsync();
        }

        _card = new CardPanel
        {
            Title = IsAdmin ? "Company Viewing Schedule" : "My Viewing Schedule",
            Subtitle = IsAdmin
                ? "Monitor viewing appointments across your company. Double-click any row to inspect details."
                : "Schedule, confirm, update, or record outcomes for your property viewing appointments. Double-click for details.",
        };

        // Filters
        _cmbStatusFilter = CreateDropdown();
        _cmbStatusFilter.Items.AddRange(
        [
            new StatusFilterOption("All Statuses", null),
            new StatusFilterOption("Scheduled", ViewingAppointmentStatuses.Scheduled),
            new StatusFilterOption("Confirmed", ViewingAppointmentStatuses.Confirmed),
            new StatusFilterOption("Completed", ViewingAppointmentStatuses.Completed),
            new StatusFilterOption("Cancelled", ViewingAppointmentStatuses.Cancelled),
            new StatusFilterOption("No-Show", ViewingAppointmentStatuses.NoShow),
        ]);
        _cmbStatusFilter.SelectedIndex = 0;
        _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters)
            {
                await LoadAppointmentsAsync();
            }
        };

        _cmbDatePreset = CreateDropdown();
        _cmbDatePreset.Items.AddRange(
        [
            "All Dates",
            "Upcoming (From Now)",
            "Today (Local)",
            "Next 7 Days",
            "Custom Date Range",
        ]);
        _cmbDatePreset.SelectedIndex = 0;
        _cmbDatePreset.SelectedIndexChanged += async (_, _) => await OnDatePresetChangedAsync();

        _cmbLeadFilter = CreateDropdown();
        PopulateLeadFilterOptions();
        _cmbLeadFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters)
            {
                await LoadAppointmentsAsync();
            }
        };

        _cmbPropertyFilter = CreateDropdown();
        PopulatePropertyFilterOptions();
        _cmbPropertyFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters)
            {
                await LoadAppointmentsAsync();
            }
        };

        if (IsAdmin)
        {
            _cmbAgentFilter = CreateDropdown();
            PopulateAgentFilterOptions();
            _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    await LoadAppointmentsAsync();
                }
            };
        }

        _txtSearch = new TextBox
        {
            PlaceholderText = "Filter loaded appointments by code, lead, property, agent, or notes...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtSearch.TextChanged += (_, _) => BindFilteredGrid();

        _btnResetFilters = new SecondaryButton { Text = "Reset" };
        _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await RefreshAllAsync();

        // Custom date range bar
        _dateRangePanel = new BufferedPanel
        {
            Visible = false,
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
        };
        _dateRangePanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _dateRangePanel);

        _chkFromDate = new CheckBox
        {
            Text = "From (Local)",
            AutoSize = true,
            Checked = true,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
        };
        _dtpFromDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Value = DateTime.Today,
        };
        _chkFromDate.CheckedChanged += (_, _) => _dtpFromDate.Enabled = _chkFromDate.Checked;

        _chkToDate = new CheckBox
        {
            Text = "To (Local)",
            AutoSize = true,
            Checked = true,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
        };
        _dtpToDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Value = DateTime.Today.AddDays(7).AddHours(23).AddMinutes(59),
        };
        _chkToDate.CheckedChanged += (_, _) => _dtpToDate.Enabled = _chkToDate.Checked;

        _btnApplyRange = new SecondaryButton { Text = "Apply Range" };
        _btnApplyRange.Click += async (_, _) => await ApplyCustomDateRangeAsync();

        _dateRangePanel.Controls.AddRange(
        [
            _chkFromDate,
            _dtpFromDate,
            _chkToDate,
            _dtpToDate,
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
            _btnEdit.Click += async (_, _) => await EditSelectedAppointmentAsync();

            _btnConfirm = new SecondaryButton { Text = "Confirm", Enabled = false };
            _btnConfirm.Click += async (_, _) => await ConfirmSelectedAppointmentAsync();

            _btnComplete = new SecondaryButton { Text = "Complete", Enabled = false };
            _btnComplete.Click += async (_, _) => await TransitionSelectedAppointmentAsync(AppointmentTransitionKind.Complete);

            _btnNoShow = new SecondaryButton { Text = "No-Show", Enabled = false };
            _btnNoShow.Click += async (_, _) => await TransitionSelectedAppointmentAsync(AppointmentTransitionKind.NoShow);

            _btnCancel = new SecondaryButton { Text = "Cancel", Danger = true, Enabled = false };
            _btnCancel.Click += async (_, _) => await TransitionSelectedAppointmentAsync(AppointmentTransitionKind.Cancel);

            _actionPanel.Controls.AddRange(
            [
                _btnEdit,
                _btnConfirm,
                _btnComplete,
                _btnNoShow,
                _btnCancel,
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
        _btnRetry.Click += async (_, _) => await RefreshAllAsync();
        _banner.Controls.Add(_lblBanner);
        _banner.Controls.Add(_btnRetry);

        // Grid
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

        // Footer summary bar
        _footerPanel = new BufferedPanel { BackColor = Theme.White };
        _footerPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _footerPanel);
        _lblFooterSummary = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _footerPanel.Controls.Add(_lblFooterSummary);

        _card.Controls.AddRange(
        [
            _cmbStatusFilter,
            _cmbDatePreset,
            _cmbLeadFilter,
            _cmbPropertyFilter,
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
            _footerPanel,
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

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Schedule", HeaderText = "Date & Time (Local)" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lead", HeaderText = "Related Lead" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Related Property" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes / Outcome" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        if (_grid.Columns[e.ColumnIndex].Name != "Status")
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
            var appointmentsTask = LoadAppointmentsAsync();
            var lookupsTask = LoadSupportingLookupsAsync();
            await Task.WhenAll(appointmentsTask, lookupsTask);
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
                int addBtnW = GridStyler.MeasureButtonWidth(this, _btnAdd, 186);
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

        _cmbStatusFilter.Font = bodyFont;
        _cmbDatePreset.Font = bodyFont;
        _cmbLeadFilter.Font = bodyFont;
        _cmbPropertyFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Font = bodyFont;
        }

        _txtSearch.Font = bodyFont;
        _chkFromDate.Font = smallFont;
        _dtpFromDate.Font = smallFont;
        _chkToDate.Font = smallFont;
        _dtpToDate.Font = smallFont;
        _lblActionHint.Font = smallFont;
        _lblBanner.Font = bannerFont;
        _lblEmptyState.Font = bodyFont;
        _lblFooterSummary.Font = smallFont;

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

        int footerH = this.Px(GridStyler.FooterHeight);
        int footerGap = this.Px(8);
        int cardBottomInset = this.Px(Theme.Metrics.CardBottomInset);
        int availableGridH = provisionalCardHeight - cardBottomInset - footerH - footerGap - nextY;
        int gridH = Math.Max(this.Px(250), availableGridH);
        _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

        _footerPanel.Bounds = new Rectangle(area.Left, _grid.Bottom + footerGap, area.Width, footerH);
        _lblFooterSummary.Bounds = new Rectangle(0, this.Px(4), area.Width, footerH - this.Px(4));

        int finalCardH = _footerPanel.Bottom + cardBottomInset;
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

        int statusW = this.Px(122);
        int presetW = this.Px(162);
        int leadW = this.Px(176);
        int propW = this.Px(182);
        int agentW = _cmbAgentFilter is not null ? this.Px(168) : 0;
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 78);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);

        int curX = left;
        int curY = top;

        Control[] dropdowns = _cmbAgentFilter is not null
            ? [_cmbStatusFilter, _cmbDatePreset, _cmbLeadFilter, _cmbPropertyFilter, _cmbAgentFilter]
            : [_cmbStatusFilter, _cmbDatePreset, _cmbLeadFilter, _cmbPropertyFilter];

        int[] widths = _cmbAgentFilter is not null
            ? [statusW, presetW, leadW, propW, agentW]
            : [statusW, presetW, leadW, propW];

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
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, searchY, resetW, btnH);
            int searchW = Math.Max(minSearchW, _btnResetFilters.Left - gap - curX);
            _txtSearch.Bounds = new Rectangle(curX, searchY + (btnH - rowH) / 2, searchW, rowH);
        }
        else
        {
            searchY = curY + btnH + rowGap;
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, searchY, resetW, btnH);
            int searchW = Math.Max(this.Px(140), _btnResetFilters.Left - gap - left);
            _txtSearch.Bounds = new Rectangle(left, searchY + (btnH - rowH) / 2, searchW, rowH);
        }

        return searchY + btnH + this.Px(GridStyler.SectionGap);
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

        _chkFromDate.Location = new Point(curX, curY + Math.Max(0, (rowH - _chkFromDate.PreferredSize.Height) / 2));
        curX = _chkFromDate.Right + this.Px(6);
        _dtpFromDate.Bounds = new Rectangle(curX, curY, dtpW, rowH);
        curX = _dtpFromDate.Right + this.Px(14);

        int neededToW = _chkToDate.PreferredSize.Width + this.Px(6) + dtpW;
        if (curX + neededToW + gap + btnW > width - padX)
        {
            curX = padX;
            curY += rowH + this.Px(GridStyler.ToolbarRowGap);
        }

        _chkToDate.Location = new Point(curX, curY + Math.Max(0, (rowH - _chkToDate.PreferredSize.Height) / 2));
        curX = _chkToDate.Right + this.Px(6);
        _dtpToDate.Bounds = new Rectangle(curX, curY, dtpW, rowH);

        int applyX = Math.Max(_dtpToDate.Right + gap, width - padX - btnW);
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
        if (_btnCancel is not null) buttons.Insert(0, _btnCancel);
        if (_btnNoShow is not null) buttons.Insert(0, _btnNoShow);
        if (_btnComplete is not null) buttons.Insert(0, _btnComplete);
        if (_btnConfirm is not null) buttons.Insert(0, _btnConfirm);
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
            defaultButtonLogicalMinWidth: 82);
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

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    // =======================================================================
    // Filters & Supporting Lookups
    // =======================================================================
    private async Task OnDatePresetChangedAsync()
    {
        if (_isSyncingFilters)
        {
            return;
        }

        bool customRange = _cmbDatePreset.SelectedIndex == 4;
        if (_dateRangePanel.Visible != customRange)
        {
            _dateRangePanel.Visible = customRange;
            LayoutCanvas();
        }

        if (customRange)
        {
            await ApplyCustomDateRangeAsync();
        }
        else
        {
            await LoadAppointmentsAsync();
        }
    }

    private async Task ApplyCustomDateRangeAsync()
    {
        if (_chkFromDate.Checked && _chkToDate.Checked)
        {
            DateTime fromUtc = UtcDateHelper.ToUtc(UtcDateHelper.StripSeconds(_dtpFromDate.Value));
            DateTime toUtc = UtcDateHelper.ToUtc(UtcDateHelper.StripSeconds(_dtpToDate.Value));
            if (toUtc < fromUtc)
            {
                ShowBanner("Custom range 'To' date cannot be earlier than 'From' date.", BannerKind.Error, showRetry: false);
                return;
            }
        }

        await LoadAppointmentsAsync();
    }

    private async Task ResetAllFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbStatusFilter.SelectedIndex = 0;
            _cmbDatePreset.SelectedIndex = 0;
            if (_cmbLeadFilter.Items.Count > 0) _cmbLeadFilter.SelectedIndex = 0;
            if (_cmbPropertyFilter.Items.Count > 0) _cmbPropertyFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _txtSearch.Text = string.Empty;
            _dateRangePanel.Visible = false;
            LayoutCanvas();
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadAppointmentsAsync();
    }

    private async Task RefreshAllAsync()
    {
        var loadTask = LoadAppointmentsAsync();
        var lookupTask = LoadSupportingLookupsAsync();
        await Task.WhenAll(loadTask, lookupTask);
    }

    private async Task LoadSupportingLookupsAsync()
    {
        var result = await _controller.LoadSupportingLookupsAsync(_viewCts.Token);
        if (IsDisposed || result.WasCanceled || result.SessionExpired)
        {
            return;
        }

        if (_controller.LeadsLoaded) PopulateLeadFilterOptions();
        if (_controller.PropertiesLoaded) PopulatePropertyFilterOptions();
        if (_controller.AgentsLoaded) PopulateAgentFilterOptions();

        if (result.AnyUpdated && _controller.Appointments.Count > 0)
        {
            BindFilteredGrid();
        }
    }

    private void PopulateLeadFilterOptions()
    {
        var prev = _cmbLeadFilter.SelectedItem as AppointmentLeadFilterOption;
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
                    if (_cmbLeadFilter.Items[i] is AppointmentLeadFilterOption opt && opt.LeadId == prevId)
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
        var prev = _cmbPropertyFilter.SelectedItem as AppointmentPropertyFilterOption;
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
                    if (_cmbPropertyFilter.Items[i] is AppointmentPropertyFilterOption opt && opt.PropertyId == prevId)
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
        if (_cmbAgentFilter is null)
        {
            return;
        }

        var prev = _cmbAgentFilter.SelectedItem as AppointmentAgentFilterOption;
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
                    if (_cmbAgentFilter.Items[i] is AppointmentAgentFilterOption opt &&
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
    // Loading & Grid Binding
    // =======================================================================
    private ViewingAppointmentQuery BuildQuery()
    {
        string? status = (_cmbStatusFilter.SelectedItem as StatusFilterOption)?.ApiStatus;

        DateTime? fromDateUtc = null;
        DateTime? toDateUtc = null;

        switch (_cmbDatePreset.SelectedIndex)
        {
            case 1: // Upcoming (From Now)
                fromDateUtc = DateTime.UtcNow;
                break;
            case 2: // Today (Local)
                fromDateUtc = UtcDateHelper.ToUtc(DateTime.Today);
                toDateUtc = UtcDateHelper.ToUtc(DateTime.Today.AddDays(1).AddSeconds(-1));
                break;
            case 3: // Next 7 Days
                fromDateUtc = DateTime.UtcNow;
                toDateUtc = UtcDateHelper.ToUtc(DateTime.Today.AddDays(7).AddHours(23).AddMinutes(59).AddSeconds(59));
                break;
            case 4: // Custom Date Range
                if (_chkFromDate.Checked)
                {
                    fromDateUtc = UtcDateHelper.ToUtc(UtcDateHelper.StripSeconds(_dtpFromDate.Value));
                }

                if (_chkToDate.Checked)
                {
                    toDateUtc = UtcDateHelper.ToUtc(UtcDateHelper.StripSeconds(_dtpToDate.Value));
                }
                break;
        }

        return new ViewingAppointmentQuery
        {
            Status = status,
            LeadId = (_cmbLeadFilter.SelectedItem as AppointmentLeadFilterOption)?.LeadId,
            PropertyId = (_cmbPropertyFilter.SelectedItem as AppointmentPropertyFilterOption)?.PropertyId,
            AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as AppointmentAgentFilterOption)?.AgentUserId : null,
            FromDateUtc = fromDateUtc,
            ToDateUtc = toDateUtc,
        };
    }

    public async Task LoadAppointmentsAsync(int? selectAppointmentIdAfterLoad = null, bool clearSelection = false)
    {
        if (IsDisposed)
        {
            return;
        }

        var query = BuildQuery();
        if (query.FromDateUtc.HasValue && query.ToDateUtc.HasValue && query.ToDateUtc.Value < query.FromDateUtc.Value)
        {
            ShowBanner("Custom range 'To' date cannot be earlier than 'From' date.", BannerKind.Error, showRetry: false);
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        UpdateActionState();
        UpdateFooterAndEmptyState(visibleCount: _grid.Rows.Count);

        try
        {
            var result = await _controller.LoadAppointmentsAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded)
            {
                HideBanner();
                BindFilteredGrid(selectAppointmentIdAfterLoad, clearSelection);
            }
            else
            {
                BindFilteredGrid(clearSelection: true);
                ShowBanner(result.ErrorMessage ?? "Unable to load viewing appointments.", BannerKind.Error, showRetry: true);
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
                    UpdateFooterAndEmptyState(visibleCount: _grid.Rows.Count);
                }
            }
        }
    }

    private void BindFilteredGrid(int? selectAppointmentIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectAppointmentIdAfterLoad ?? GetSelectedAppointment()?.ViewingAppointmentId);
        var list = _controller.FilterAppointments(_txtSearch.Text);

        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                string scheduleText = AppointmentDetailsDialog.FormatLocalScheduleRange(item.ScheduledStartAt, item.ScheduledEndAt);
                string leadText = _controller.FormatCompactLeadDisplay(item.LeadId);
                string propText = _controller.FormatCompactPropertyDisplay(item.PropertyId);
                string statusText = ViewingAppointmentStatuses.ToDisplayLabel(item.Status);
                string agentText = _controller.ResolveAgentDisplay(item.AssignedAgentUserId);
                string notesText = FormatNotesSummary(item);

                int idx = _grid.Rows.Add(
                    string.IsNullOrWhiteSpace(item.AppointmentCode) ? $"#{item.ViewingAppointmentId}" : item.AppointmentCode,
                    scheduleText,
                    leadText,
                    propText,
                    statusText,
                    agentText,
                    notesText);

                _grid.Rows[idx].Tag = item;
                if (targetId.HasValue && item.ViewingAppointmentId == targetId.Value)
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
        UpdateFooterAndEmptyState(list.Count);
    }

    private static string FormatNotesSummary(ViewingAppointmentDto item)
    {
        if (ViewingAppointmentStatuses.IsCancelled(item.Status) && !string.IsNullOrWhiteSpace(item.CancellationReason))
        {
            return $"Reason: {item.CancellationReason}";
        }

        bool hasNotes = !string.IsNullOrWhiteSpace(item.Notes);
        bool hasOutcome = !string.IsNullOrWhiteSpace(item.OutcomeNotes);
        if (hasOutcome && hasNotes)
        {
            return $"{item.OutcomeNotes} | {item.Notes}";
        }

        if (hasOutcome) return item.OutcomeNotes!;
        if (hasNotes) return item.Notes!;
        return "—";
    }

    private void UpdateFooterAndEmptyState(int visibleCount)
    {
        _lblFooterSummary.Text = _controller.BuildFooterMessage(visibleCount, _isLoading);

        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        bool hasFilters = _cmbStatusFilter.SelectedIndex > 0 ||
                          _cmbDatePreset.SelectedIndex > 0 ||
                          _cmbLeadFilter.SelectedIndex > 0 ||
                          _cmbPropertyFilter.SelectedIndex > 0 ||
                          (_cmbAgentFilter?.SelectedIndex > 0);

        _lblEmptyState.Text = _controller.BuildEmptyStateMessage(_isLoading, hasFilters);
        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private ViewingAppointmentDto? GetSelectedAppointment() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as ViewingAppointmentDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedAppointment();
        bool busy = _isLoading || _isMutating;
        var state = _controller.EvaluateActionState(selected, busy);

        _cmbStatusFilter.Enabled = state.CanFilter;
        _cmbDatePreset.Enabled = state.CanFilter;
        _cmbLeadFilter.Enabled = state.CanFilter;
        _cmbPropertyFilter.Enabled = state.CanFilter;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = state.CanFilter;
        }

        _btnResetFilters.Enabled = state.CanResetFilters;
        _btnRefresh.Enabled = state.CanRefresh;
        _btnRetry.Enabled = state.CanRetry;
        _btnApplyRange.Enabled = state.CanApplyRange;
        _btnDetails.Enabled = state.CanViewDetails;

        if (_btnAdd is not null)
        {
            _btnAdd.Enabled = state.CanAdd;
        }

        if (IsAgent)
        {
            if (_btnEdit is not null) _btnEdit.Enabled = state.CanEdit;
            if (_btnConfirm is not null) _btnConfirm.Enabled = state.CanConfirm;
            if (_btnComplete is not null) _btnComplete.Enabled = state.CanComplete;
            if (_btnNoShow is not null) _btnNoShow.Enabled = state.CanNoShow;
            if (_btnCancel is not null) _btnCancel.Enabled = state.CanCancel;
        }

        _lblActionHint.Text = state.ActionHint;
    }

    // =======================================================================
    // Dialogs & Transitions
    // =======================================================================
    private void ViewSelectedDetails()
    {
        var selected = GetSelectedAppointment();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new AppointmentDetailsDialog(_controller, selected);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _controller.IsAuthenticated && dialog.CurrentItem.ViewingAppointmentId == selected.ViewingAppointmentId)
        {
            if (_controller.ReplaceCachedAppointment(dialog.CurrentItem))
            {
                BindFilteredGrid(selectAppointmentIdAfterLoad: selected.ViewingAppointmentId);
            }
        }
    }

    private async Task AddAppointmentAsync()
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        IReadOnlyList<LeadDto>? leadsArg = _controller.LeadsLoaded ? _controller.Leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _controller.PropertiesLoaded ? _controller.Properties : null;
        int? preLeadId = (_cmbLeadFilter.SelectedItem as AppointmentLeadFilterOption)?.LeadId;
        int? prePropId = (_cmbPropertyFilter.SelectedItem as AppointmentPropertyFilterOption)?.PropertyId;

        using var dialog = new AppointmentEditorDialog(_controller, leadsArg, propsArg, preLeadId, prePropId);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: saved?.ViewingAppointmentId);
            if (!_controller.HasLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner($"Scheduled viewing appointment '{(string.IsNullOrWhiteSpace(saved.AppointmentCode) ? $"#{saved.ViewingAppointmentId}" : saved.AppointmentCode)}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedAppointmentAsync()
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedAppointment();
        if (selected is null || !ViewingAppointmentStatuses.IsActiveSchedulingStatus(selected.Status))
        {
            return;
        }

        IReadOnlyList<LeadDto>? leadsArg = _controller.LeadsLoaded ? _controller.Leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _controller.PropertiesLoaded ? _controller.Properties : null;

        using var dialog = new AppointmentEditorDialog(_controller, selected, leadsArg, propsArg);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: saved?.ViewingAppointmentId ?? selected.ViewingAppointmentId);
            if (!_controller.HasLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner($"Updated viewing appointment #{saved.ViewingAppointmentId}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ConfirmSelectedAppointmentAsync()
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedAppointment();
        if (selected is null || !ViewingAppointmentStatuses.IsScheduled(selected.Status))
        {
            return;
        }

        string leadText = _controller.FormatCompactLeadDisplay(selected.LeadId);
        string propText = _controller.FormatCompactPropertyDisplay(selected.PropertyId);
        string scheduleText = AppointmentDetailsDialog.FormatLocalScheduleRange(selected.ScheduledStartAt, selected.ScheduledEndAt);

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm Viewing Appointment — #{selected.ViewingAppointmentId}",
            HeaderTitle = "Confirm Viewing Appointment",
            HeaderSubtitle = $"Appointment #{selected.ViewingAppointmentId}  •  {scheduleText}",
            BadgeText = selected.Status,
            SummaryTitle = "Viewing Appointment Details",
            SummarySubtitle = "Review appointment schedule and participants before confirming.",
            Rows =
            [
                ("Appointment", $"#{selected.ViewingAppointmentId}", UiValueKind.Text),
                ("Schedule", scheduleText, UiValueKind.Text),
                ("Buyer Lead", leadText, UiValueKind.Text),
                ("Property", propText, UiValueKind.Text),
                ("Status Transition", $"{selected.Status} -> Confirmed", UiValueKind.Text),
            ],
            ImpactMessage = "Confirming transitions this appointment from Scheduled to Confirmed (one-way from Scheduled). It remains editable and can later be Completed, Cancelled, or marked No-Show.",
            ConfirmButtonText = "Yes, Confirm",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = false,
        });

        if (!confirmed || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateActionState();
        ShowBanner($"Confirming viewing appointment #{selected.ViewingAppointmentId}...", BannerKind.Info, showRetry: false);

        try
        {
            var result = await _controller.ConfirmAppointmentAsync(selected, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded && result.UpdatedAppointment is not null)
            {
                _isMutating = false;
                await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: result.UpdatedAppointment.ViewingAppointmentId);
                if (!_controller.HasLoadError && !IsDisposed)
                {
                    ShowBanner(
                        result.SuccessMessage ?? $"Confirmed viewing appointment #{result.UpdatedAppointment.ViewingAppointmentId}.",
                        BannerKind.Success,
                        showRetry: false);
                }
            }
            else
            {
                ShowBanner(result.ErrorMessage ?? "Unable to confirm viewing appointment.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateActionState();
                UpdateFooterAndEmptyState(visibleCount: _grid.Rows.Count);
            }
        }
    }

    private async Task TransitionSelectedAppointmentAsync(AppointmentTransitionKind kind)
    {
        if (!IsAgent || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedAppointment();
        if (selected is null || !ViewingAppointmentStatuses.IsActiveSchedulingStatus(selected.Status))
        {
            return;
        }

        string leadText = _controller.FormatCompactLeadDisplay(selected.LeadId);
        string propText = _controller.FormatCompactPropertyDisplay(selected.PropertyId);
        string scheduleText = AppointmentDetailsDialog.FormatLocalScheduleRange(selected.ScheduledStartAt, selected.ScheduledEndAt);

        using var dialog = new AppointmentTransitionDialog(_controller, selected, kind, leadText, propText, scheduleText);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: updated?.ViewingAppointmentId ?? selected.ViewingAppointmentId);
            if (!_controller.HasLoadError && updated is not null && !IsDisposed)
            {
                string statusText = ViewingAppointmentStatuses.ToDisplayLabel(updated.Status);
                ShowBanner($"Appointment #{updated.ViewingAppointmentId} marked as {statusText}.", BannerKind.Success, showRetry: false);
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
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

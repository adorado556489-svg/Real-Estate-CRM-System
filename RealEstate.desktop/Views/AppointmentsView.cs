using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dedicated role-aware Viewing Appointments screen powered by RealEstate.api
/// (/companies/{companyId}/databases/{companyDatabaseId}/viewing-appointments).
/// </summary>
public sealed class AppointmentsView : UserControl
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

    private sealed record LeadFilterOption(string Label, int? LeadId)
    {
        public override string ToString() => Label;
    }

    private sealed record PropertyFilterOption(string Label, int? PropertyId)
    {
        public override string ToString() => Label;
    }

    private sealed record AgentFilterOption(string Label, string? AgentUserId)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;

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

    // Footer count summary
    private readonly BufferedPanel _footerPanel;
    private readonly Label _lblFooterSummary;

    private List<ViewingAppointmentDto> _appointments = [];
    private List<LeadDto> _leads = [];
    private List<PropertyDto> _properties = [];
    private List<AgentDirectoryItemDto> _agents = [];

    private Dictionary<int, LeadDto> _leadLookup = [];
    private Dictionary<int, PropertyDto> _propertyLookup = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    private bool _leadsLoaded;
    private bool _propertiesLoaded;
    private bool _agentsLoaded;
    private bool _isLoading;
    private bool _isMutating;
    private bool _hasLoadError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;

    private bool IsAdmin => _api.Session.IsAdmin;
    private bool IsAgent => _api.Session.IsAgent;

    public AppointmentsView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;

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
            PlaceholderText = "Filter loaded appointments by lead, property, agent, or notes...",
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
            BackColor = Theme.Ivory,
            Padding = new Padding(this.Px(10), this.Px(6), this.Px(10), this.Px(6)),
        };
        _dateRangePanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, _dateRangePanel.Width - 1), Math.Max(0, _dateRangePanel.Height - 1));
        };

        _chkFromDate = new CheckBox
        {
            Text = "From (Local)",
            AutoSize = true,
            Checked = true,
            BackColor = Theme.Ivory,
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
            BackColor = Theme.Ivory,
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
            BackColor = Theme.Ivory,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _actionPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, _actionPanel.Width - 1), Math.Max(0, _actionPanel.Height - 1));
        };

        _lblActionHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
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

        Controls.Add(_pageTitle);
        if (_btnAdd is not null)
        {
            Controls.Add(_btnAdd);
        }

        Controls.Add(_card);
        UpdateActionState();
    }

    private static ComboBox CreateDropdown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Schedule", HeaderText = "Date & Time (Local)", MinimumWidth = 175, FillWeight = 135, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lead", HeaderText = "Related Lead", MinimumWidth = 145, FillWeight = 128, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Related Property", MinimumWidth = 145, FillWeight = 128, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", MinimumWidth = 104, FillWeight = 82, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent", MinimumWidth = 125, FillWeight = 104, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes / Outcome", MinimumWidth = 145, FillWeight = 135, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0)
        {
            return;
        }

        if (_grid.Columns[e.ColumnIndex].Name != "Status")
        {
            return;
        }

        e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);

        string label = e.Value as string ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(label))
        {
            int centerY = e.CellBounds.Top + e.CellBounds.Height / 2;
            Badge.Draw(e.Graphics, this, label, e.CellBounds.Left + this.Px(8), centerY, alignRight: false);
        }

        e.Handled = true;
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
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(Theme.Spacing.Page);
        int width = Math.Max(this.Px(540), ClientSize.Width - pad * 2);

        if (_btnAdd is not null)
        {
            int addBtnW = this.Px(196);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(60));
            _btnAdd.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(6), addBtnW, this.Px(40));
        }
        else
        {
            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
        }

        int cardTop = _pageTitle.Bottom + this.Px(12);
        int cardH = Math.Max(this.Px(300), ClientSize.Height - cardTop - pad);
        _card.Bounds = new Rectangle(pad, cardTop, width, cardH);

        LayoutCardContents();
    }

    private void LayoutCardContents()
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
        int gap = this.Px(6);
        int nextY = LayoutFilterArea(area.Left, area.Top, area.Width, gap);

        if (_dateRangePanel.Visible)
        {
            int rangeH = LayoutDateRangePanel(area.Left, nextY, area.Width);
            nextY += rangeH + this.Px(8);
        }

        int actionH = LayoutActionPanel(area.Left, nextY, area.Width);
        nextY += actionH + this.Px(8);

        if (_banner.Visible)
        {
            nextY = LayoutBanner(area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(28);
        int gridH = Math.Max(this.Px(80), area.Bottom - nextY - footerH - this.Px(8));
        _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);

        _footerPanel.Bounds = new Rectangle(area.Left, _grid.Bottom + this.Px(8), area.Width, footerH);
        _lblFooterSummary.Bounds = new Rectangle(0, 0, area.Width, footerH);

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
        int rowH = this.Px(30);
        int btnH = this.Px(32);

        int statusW = this.Px(118);
        int presetW = this.Px(156);
        int leadW = this.Px(170);
        int propW = this.Px(176);
        int agentW = _cmbAgentFilter is not null ? this.Px(162) : 0;
        int resetW = this.Px(78);
        int refreshW = this.Px(92);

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
                curY += rowH + gap;
            }

            dropdowns[i].Bounds = new Rectangle(curX, curY + this.Px(1), Math.Min(w, width), rowH);
            curX += w + gap;
        }

        int buttonsW = resetW + gap + refreshW;
        int minSearchW = this.Px(200);
        int searchY;

        if (curX > left && left + width - curX - buttonsW - gap >= minSearchW)
        {
            searchY = curY;
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, searchY, resetW, btnH);
            int searchW = Math.Max(minSearchW, _btnResetFilters.Left - gap - curX);
            _txtSearch.Bounds = new Rectangle(curX, searchY + this.Px(1), searchW, rowH);
        }
        else
        {
            searchY = curY + rowH + gap;
            _btnRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, searchY, resetW, btnH);
            int searchW = Math.Max(this.Px(140), _btnResetFilters.Left - gap - left);
            _txtSearch.Bounds = new Rectangle(left, searchY + this.Px(1), searchW, rowH);
        }

        return searchY + btnH + this.Px(8);
    }

    private int LayoutDateRangePanel(int left, int top, int width)
    {
        int padX = this.Px(10);
        int padY = this.Px(6);
        int gap = this.Px(8);
        int dtpW = this.Px(188);
        int btnW = this.Px(112);
        int rowH = this.Px(30);

        int curX = padX;
        int curY = padY;

        _chkFromDate.Location = new Point(curX, curY + this.Px(5));
        curX = _chkFromDate.Right + this.Px(4);
        _dtpFromDate.Bounds = new Rectangle(curX, curY + this.Px(1), dtpW, rowH);
        curX = _dtpFromDate.Right + this.Px(14);

        int neededToW = _chkToDate.PreferredSize.Width + this.Px(4) + dtpW;
        if (curX + neededToW + gap + btnW > width - padX)
        {
            curX = padX;
            curY += rowH + gap;
        }

        _chkToDate.Location = new Point(curX, curY + this.Px(5));
        curX = _chkToDate.Right + this.Px(4);
        _dtpToDate.Bounds = new Rectangle(curX, curY + this.Px(1), dtpW, rowH);

        int applyX = Math.Max(_dtpToDate.Right + gap, width - padX - btnW);
        if (applyX + btnW > width - padX)
        {
            curY += rowH + gap;
            applyX = width - padX - btnW;
        }

        _btnApplyRange.Bounds = new Rectangle(applyX, curY, btnW, this.Px(30));

        int totalH = curY + rowH + padY;
        _dateRangePanel.Bounds = new Rectangle(left, top, width, totalH);
        return totalH;
    }

    private int LayoutActionPanel(int left, int top, int width)
    {
        int padX = this.Px(10);
        int padY = this.Px(7);
        int btnH = this.Px(30);
        int gap = this.Px(6);

        var buttons = new List<Control> { _btnDetails };
        if (_btnCancel is not null) buttons.Insert(0, _btnCancel);
        if (_btnNoShow is not null) buttons.Insert(0, _btnNoShow);
        if (_btnComplete is not null) buttons.Insert(0, _btnComplete);
        if (_btnConfirm is not null) buttons.Insert(0, _btnConfirm);
        if (_btnEdit is not null) buttons.Insert(0, _btnEdit);

        var btnFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var widths = new List<int>(buttons.Count);
        int totalBtnW = 0;

        for (int i = 0; i < buttons.Count; i++)
        {
            var btn = buttons[i];
            int w = btn == _btnDetails
                ? this.Px(112)
                : Math.Max(this.Px(74), TextDraw.Measure(btn.Text, btnFont).Width + this.Px(26));
            widths.Add(w);
            totalBtnW += w + (i > 0 ? gap : 0);
        }

        int minHintW = this.Px(180);
        int innerW = Math.Max(this.Px(240), width - padX * 2);
        int panelH;

        if (innerW - totalBtnW - gap >= minHintW)
        {
            panelH = btnH + padY * 2;
            int cursorX = width - padX;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                int w = widths[i];
                buttons[i].Bounds = new Rectangle(cursorX - w, padY, w, btnH);
                cursorX -= w + gap;
            }

            _lblActionHint.Bounds = new Rectangle(padX, padY, Math.Max(minHintW, cursorX - padX), btnH);
        }
        else
        {
            int hintH = LeadDialogHelper.MeasureHeight(this, _lblActionHint.Text, _lblActionHint.Font, innerW, this.Px(22), verticalPadding: 2);
            _lblActionHint.Bounds = new Rectangle(padX, padY, innerW, hintH);

            int curX = padX;
            int curY = padY + hintH + this.Px(6);
            for (int i = 0; i < buttons.Count; i++)
            {
                int w = widths[i];
                if (curX > padX && curX + w > width - padX)
                {
                    curX = padX;
                    curY += btnH + gap;
                }

                buttons[i].Bounds = new Rectangle(curX, curY, w, btnH);
                curX += w + gap;
            }

            panelH = curY + btnH + padY;
        }

        _actionPanel.Bounds = new Rectangle(left, top, width, panelH);
        return panelH;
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
            LayoutCardContents();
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
            : dbId.HasValue
                ? $"Database {dbId.Value}"
                : "Tenant Database";

        string scope = IsAdmin
            ? "Company-wide viewing appointments (read-only)"
            : "Viewing appointments assigned to you";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scope}";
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
            PerformLayout();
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
            PerformLayout();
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
        try
        {
            var leadsTask = TryLoadLeadsSafeAsync(_viewCts.Token);
            var propsTask = TryLoadPropertiesSafeAsync(_viewCts.Token);
            var agentsTask = TryLoadAgentsSafeAsync(_viewCts.Token);
            await Task.WhenAll(leadsTask, propsTask, agentsTask);

            if (IsDisposed)
            {
                return;
            }

            bool anyUpdated = false;

            if (leadsTask.Result is not null)
            {
                _leads = leadsTask.Result;
                _leadLookup = _leads.ToDictionary(l => l.LeadId);
                _leadsLoaded = true;
                PopulateLeadFilterOptions();
                anyUpdated = true;
            }

            if (propsTask.Result is not null)
            {
                _properties = propsTask.Result;
                _propertyLookup = _properties.ToDictionary(p => p.PropertyId);
                _propertiesLoaded = true;
                PopulatePropertyFilterOptions();
                anyUpdated = true;
            }

            if (agentsTask.Result is not null)
            {
                _agents = agentsTask.Result;
                _agentLookup = _agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                _agentsLoaded = true;
                PopulateAgentFilterOptions();
                anyUpdated = true;
            }

            if (anyUpdated && _appointments.Count > 0)
            {
                BindFilteredGrid();
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while loading lookups.
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            // Handled via UserSession.NotifyUnauthorized.
        }
    }

    private async Task<List<LeadDto>?> TryLoadLeadsSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _api.GetLeadsAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<PropertyDto>?> TryLoadPropertiesSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _api.GetPropertiesAsync(cancellationToken: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentsSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _api.GetAgentsAsync(includeInactive: IsAdmin, search: null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private void PopulateLeadFilterOptions()
    {
        var prev = _cmbLeadFilter.SelectedItem as LeadFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbLeadFilter.Items.Clear();
            _cmbLeadFilter.Items.Add(new LeadFilterOption("All Buyer Leads", null));

            foreach (var lead in _leads.Where(l => LeadTypes.IsBuyer(l.LeadType)))
            {
                _cmbLeadFilter.Items.Add(new LeadFilterOption(
                    $"{lead.LeadCode} — {lead.FullName} ({lead.Status})",
                    lead.LeadId));
            }

            int idx = 0;
            if (prev?.LeadId is int prevId)
            {
                for (int i = 0; i < _cmbLeadFilter.Items.Count; i++)
                {
                    if (_cmbLeadFilter.Items[i] is LeadFilterOption opt && opt.LeadId == prevId)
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
        var prev = _cmbPropertyFilter.SelectedItem as PropertyFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbPropertyFilter.Items.Clear();
            _cmbPropertyFilter.Items.Add(new PropertyFilterOption("All Properties", null));

            foreach (var prop in _properties)
            {
                _cmbPropertyFilter.Items.Add(new PropertyFilterOption(
                    $"{prop.PropertyCode} — {prop.PropertyName}",
                    prop.PropertyId));
            }

            int idx = 0;
            if (prev?.PropertyId is int prevId)
            {
                for (int i = 0; i < _cmbPropertyFilter.Items.Count; i++)
                {
                    if (_cmbPropertyFilter.Items[i] is PropertyFilterOption opt && opt.PropertyId == prevId)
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

        var prev = _cmbAgentFilter.SelectedItem as AgentFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            _cmbAgentFilter.Items.Add(new AgentFilterOption("All Agents", null));

            foreach (var agent in _agents)
            {
                string label = LeadDialogHelper.FormatAgentNameAndEmail(agent);
                if (!agent.IsActive)
                {
                    label = $"{label} (Inactive)";
                }

                _cmbAgentFilter.Items.Add(new AgentFilterOption(label, agent.Id));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.AgentUserId))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is AgentFilterOption opt &&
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
            LeadId = (_cmbLeadFilter.SelectedItem as LeadFilterOption)?.LeadId,
            PropertyId = (_cmbPropertyFilter.SelectedItem as PropertyFilterOption)?.PropertyId,
            AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as AgentFilterOption)?.AgentUserId : null,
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
        _hasLoadError = false;
        UpdateActionState();
        UpdateFooterAndEmptyState(visibleCount: _grid.Rows.Count);

        try
        {
            var items = await _api.GetViewingAppointmentsAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested)
            {
                return;
            }

            _appointments = items;
            _hasLoadError = false;
            HideBanner();
            BindFilteredGrid(selectAppointmentIdAfterLoad, clearSelection);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer filter request or view disposal.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _appointments = [];
                _hasLoadError = true;
                BindFilteredGrid(clearSelection: true);
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _appointments = [];
                _hasLoadError = true;
                BindFilteredGrid(clearSelection: true);
                ShowBanner($"Unexpected error while loading viewing appointments: {ex.Message}", BannerKind.Error, showRetry: true);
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
        string query = _txtSearch.Text.Trim();

        IEnumerable<ViewingAppointmentDto> filtered = _appointments;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(item =>
                MatchesSearch(item, query));
        }

        var list = filtered.ToList();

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
                string leadText = FormatCompactLeadDisplay(item.LeadId);
                string propText = FormatCompactPropertyDisplay(item.PropertyId);
                string statusText = ViewingAppointmentStatuses.ToDisplayLabel(item.Status);
                string agentText = LeadDialogHelper.ResolveAgentDisplay(
                    item.AssignedAgentUserId,
                    _agentLookup,
                    _api.Session.User,
                    unassignedText: "Unassigned",
                    fallbackText: "Company Agent");
                string notesText = FormatNotesSummary(item);

                int idx = _grid.Rows.Add(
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
        UpdateFooterAndEmptyState(list.Count);
    }

    private bool MatchesSearch(ViewingAppointmentDto item, string query)
    {
        string leadText = FormatCompactLeadDisplay(item.LeadId);
        string propText = FormatCompactPropertyDisplay(item.PropertyId);
        string agentText = LeadDialogHelper.ResolveAgentDisplay(
            item.AssignedAgentUserId,
            _agentLookup,
            _api.Session.User,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");

        return leadText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               propText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               agentText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               ViewingAppointmentStatuses.ToDisplayLabel(item.Status).Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(item.Notes) && item.Notes.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(item.OutcomeNotes) && item.OutcomeNotes.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(item.CancellationReason) && item.CancellationReason.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private string FormatCompactLeadDisplay(int leadId)
    {
        if (_leadLookup.TryGetValue(leadId, out var lead))
        {
            return $"{lead.LeadCode} — {lead.FullName} ({lead.Status})";
        }

        return _leadsLoaded
            ? $"Lead #{leadId} (Reassigned / Archived)"
            : $"Lead #{leadId}";
    }

    private string FormatCompactPropertyDisplay(int propertyId)
    {
        if (_propertyLookup.TryGetValue(propertyId, out var prop))
        {
            return $"{prop.PropertyCode} — {prop.PropertyName}";
        }

        return _propertiesLoaded
            ? $"Property #{propertyId} (Unavailable)"
            : $"Property #{propertyId}";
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
        if (_isLoading)
        {
            _lblFooterSummary.Text = "Loading viewing appointments from API...";
        }
        else if (_hasLoadError)
        {
            _lblFooterSummary.Text = "Unable to load viewing appointments.";
        }
        else if (_appointments.Count == 0)
        {
            _lblFooterSummary.Text = "0 viewing appointments";
        }
        else
        {
            string searchNote = visibleCount != _appointments.Count
                ? $" ({visibleCount} matching page search)"
                : string.Empty;
            string lookupNote = (!_leadsLoaded || !_propertiesLoaded)
                ? " • Waiting for Lead/Property lookups..."
                : string.Empty;

            _lblFooterSummary.Text = $"Showing {_appointments.Count} viewing appointment(s){searchNote}{lookupNote}";
        }

        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading viewing appointments...";
        }
        else if (_hasLoadError)
        {
            _lblEmptyState.Text = "Unable to load viewing appointments. Use Retry above to try again.";
        }
        else if (_appointments.Count == 0)
        {
            bool hasFilters = _cmbStatusFilter.SelectedIndex > 0 ||
                              _cmbDatePreset.SelectedIndex > 0 ||
                              _cmbLeadFilter.SelectedIndex > 0 ||
                              _cmbPropertyFilter.SelectedIndex > 0 ||
                              (_cmbAgentFilter?.SelectedIndex > 0);

            if (hasFilters)
            {
                _lblEmptyState.Text = "No viewing appointments match the selected filters.";
            }
            else
            {
                _lblEmptyState.Text = IsAgent
                    ? "No viewing appointments assigned to you yet. Click 'Schedule Appointment' to book one."
                    : "No viewing appointments found in this tenant database.";
            }
        }
        else
        {
            _lblEmptyState.Text = "No loaded viewing appointments match your search text.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private ViewingAppointmentDto? GetSelectedAppointment() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as ViewingAppointmentDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedAppointment();
        bool hasSelection = selected is not null;
        bool busy = _isLoading || _isMutating;

        _cmbStatusFilter.Enabled = !busy;
        _cmbDatePreset.Enabled = !busy;
        _cmbLeadFilter.Enabled = !busy;
        _cmbPropertyFilter.Enabled = !busy;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = !busy;
        }

        _btnResetFilters.Enabled = !busy;
        _btnRefresh.Enabled = !busy;
        _btnRetry.Enabled = !busy;
        _btnApplyRange.Enabled = !busy;
        _btnDetails.Enabled = !busy && hasSelection;

        if (_btnAdd is not null)
        {
            _btnAdd.Enabled = !busy && IsAgent;
        }

        if (IsAgent)
        {
            bool isActive = selected is not null && ViewingAppointmentStatuses.IsActiveSchedulingStatus(selected.Status);
            bool isScheduled = selected is not null && ViewingAppointmentStatuses.IsScheduled(selected.Status);
            bool leadKnownClosedOrLost = selected is not null &&
                                         _leadLookup.TryGetValue(selected.LeadId, out var lead) &&
                                         LeadStatuses.IsClosedOrLost(lead.Status);

            if (_btnEdit is not null) _btnEdit.Enabled = !busy && isActive;
            if (_btnConfirm is not null) _btnConfirm.Enabled = !busy && isScheduled && !leadKnownClosedOrLost;
            if (_btnComplete is not null) _btnComplete.Enabled = !busy && isActive;
            if (_btnNoShow is not null) _btnNoShow.Enabled = !busy && isActive;
            if (_btnCancel is not null) _btnCancel.Enabled = !busy && isActive;
        }

        _lblActionHint.Text = BuildActionHint(selected);
    }

    private string BuildActionHint(ViewingAppointmentDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Administrator view is read-only. Select a viewing appointment to inspect details."
                : "Select a viewing appointment to inspect details, edit, confirm, or record an outcome.";
        }

        if (!IsAgent)
        {
            return "Administrator view is read-only for viewing appointments. Double-click any row or click View Details to inspect.";
        }

        string statusLabel = ViewingAppointmentStatuses.ToDisplayLabel(selected.Status);
        if (ViewingAppointmentStatuses.IsTerminal(selected.Status))
        {
            return $"Appointment #{selected.ViewingAppointmentId} is {statusLabel}. Completed, Cancelled, and No-Show appointments are read-only.";
        }

        if (_leadLookup.TryGetValue(selected.LeadId, out var lead) && LeadStatuses.IsClosedOrLost(lead.Status))
        {
            return $"Lead '{lead.LeadCode}' is '{lead.Status}'. Confirm is blocked while Closed/Lost; Edit requires choosing another open Buyer lead, or Complete/Cancel/No-Show.";
        }

        if (ViewingAppointmentStatuses.IsScheduled(selected.Status))
        {
            return $"Appointment #{selected.ViewingAppointmentId} is Scheduled — edit details, Confirm booking, or mark Complete / No-Show / Cancel.";
        }

        return $"Appointment #{selected.ViewingAppointmentId} is Confirmed — reschedule via Edit, or mark Complete / No-Show / Cancel.";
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

        using var dialog = new AppointmentDetailsDialog(
            _api,
            selected,
            _leadsLoaded ? _leadLookup : null,
            _propertiesLoaded ? _propertyLookup : null,
            _agentsLoaded ? _agentLookup : null);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated && dialog.CurrentItem.ViewingAppointmentId == selected.ViewingAppointmentId)
        {
            int idx = _appointments.FindIndex(x => x.ViewingAppointmentId == selected.ViewingAppointmentId);
            if (idx >= 0)
            {
                _appointments[idx] = dialog.CurrentItem;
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

        IReadOnlyList<LeadDto>? leadsArg = _leadsLoaded ? _leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _propertiesLoaded ? _properties : null;
        int? preLeadId = (_cmbLeadFilter.SelectedItem as LeadFilterOption)?.LeadId;
        int? prePropId = (_cmbPropertyFilter.SelectedItem as PropertyFilterOption)?.PropertyId;

        using var dialog = new AppointmentEditorDialog(_api, leadsArg, propsArg, preLeadId, prePropId);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: saved?.ViewingAppointmentId);
            if (!_hasLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner($"Scheduled viewing appointment #{saved.ViewingAppointmentId}.", BannerKind.Success, showRetry: false);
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

        IReadOnlyList<LeadDto>? leadsArg = _leadsLoaded ? _leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _propertiesLoaded ? _properties : null;

        using var dialog = new AppointmentEditorDialog(_api, selected, leadsArg, propsArg);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: saved?.ViewingAppointmentId ?? selected.ViewingAppointmentId);
            if (!_hasLoadError && saved is not null && !IsDisposed)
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

        string leadText = FormatCompactLeadDisplay(selected.LeadId);
        string propText = FormatCompactPropertyDisplay(selected.PropertyId);
        string scheduleText = AppointmentDetailsDialog.FormatLocalScheduleRange(selected.ScheduledStartAt, selected.ScheduledEndAt);

        var confirm = MessageBox.Show(
            FindForm(),
            $"Confirm viewing appointment #{selected.ViewingAppointmentId}?\n\nSchedule: {scheduleText}\nLead: {leadText}\nProperty: {propText}",
            "Confirm Viewing Appointment",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateActionState();
        ShowBanner($"Confirming viewing appointment #{selected.ViewingAppointmentId}...", BannerKind.Info, showRetry: false);

        try
        {
            var updated = await _api.ConfirmViewingAppointmentAsync(selected.ViewingAppointmentId, _viewCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _isMutating = false;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: updated.ViewingAppointmentId);
            if (!_hasLoadError && !IsDisposed)
            {
                ShowBanner($"Confirmed viewing appointment #{updated.ViewingAppointmentId}.", BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while confirming.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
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

        string leadText = FormatCompactLeadDisplay(selected.LeadId);
        string propText = FormatCompactPropertyDisplay(selected.PropertyId);
        string scheduleText = AppointmentDetailsDialog.FormatLocalScheduleRange(selected.ScheduledStartAt, selected.ScheduledEndAt);

        using var dialog = new AppointmentTransitionDialog(_api, selected, kind, leadText, propText, scheduleText);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedAppointment;
            await LoadAppointmentsAsync(selectAppointmentIdAfterLoad: updated?.ViewingAppointmentId ?? selected.ViewingAppointmentId);
            if (!_hasLoadError && updated is not null && !IsDisposed)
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
        PerformLayout();
    }

    private void HideBanner()
    {
        if (_banner.Visible)
        {
            _banner.Visible = false;
            _btnRetry.Visible = false;
            PerformLayout();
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

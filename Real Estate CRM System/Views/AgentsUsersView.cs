using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Admin-only Agents & Users screen backed by /companies/{companyId}/users.
/// Agents never see or access this page via sidebar/navigation and the UI enforces an internal Admin guard.
/// </summary>
public sealed class AgentsUsersView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record RoleFilterOption(string Label, string? ApiRole)
    {
        public override string ToString() => Label;
    }

    private sealed record StatusFilterOption(string Label, bool? IsActive)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _loadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAddUser;
    private readonly CardPanel _card;

    private readonly ComboBox? _cmbRoleFilter;
    private readonly ComboBox? _cmbStatusFilter;
    private readonly TextBox? _txtSearch;
    private readonly SecondaryButton? _btnResetFilters;
    private readonly SecondaryButton? _btnRefresh;

    private readonly BufferedPanel? _actionPanel;
    private readonly Label? _lblActionHint;
    private readonly SecondaryButton? _btnDetails;
    private readonly SecondaryButton? _btnEdit;
    private readonly SecondaryButton? _btnActivate;
    private readonly SecondaryButton? _btnDeactivate;
    private readonly SecondaryButton? _btnResetPassword;
    private readonly SecondaryButton? _btnUnlock;

    private readonly Panel? _banner;
    private readonly Label? _lblBanner;
    private readonly SecondaryButton? _btnRetry;

    private readonly DataGridView? _grid;
    private readonly Label? _lblEmptyState;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("User", 132, 138f),
        new("Email", 154, 175f),
        new("Phone", 142, 114f),
        new("Role", 86, 80f),
        new("Status", 90, 82f),
        new("Lockout", 104, 92f),
        new("Created", 120, 112f),
    ];

    private readonly BufferedPanel? _footerPanel;
    private readonly Label? _lblFooterSummary;

    private readonly Label? _lblAccessDenied;

    private List<CompanyUserDto> _users = [];
    private bool _isLoading;
    private bool _isMutating;
    private bool _hasLoadError;
    private bool _isBindingGrid;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private bool _disposed;
    private int _scrollOffset;

    private bool IsAdmin => _api.Session.IsAdmin;

    public AgentsUsersView(CrmApiClient api)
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

            string companyName = _api.Session.Company?.CompanyName ?? "Active Company";
            _pageTitle = new PageTitle
            {
                Title = "Agents & Users",
                Subtitle = $"{companyName} — Manage company user accounts, roles, access status, and lockouts",
            };

            if (!IsAdmin)
            {
                _card = new CardPanel
                {
                    Title = "Administrator Access Required",
                    Subtitle = "Only company Administrators can view or manage user accounts.",
                };
                _lblAccessDenied = new Label
                {
                    AutoSize = false,
                    BackColor = Theme.White,
                    ForeColor = Theme.NegativeDelta,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Text = "Access denied: User and role management is restricted to Administrators.",
                };
                _card.Controls.Add(_lblAccessDenied);
                _canvas.Controls.Add(_pageTitle);
                _canvas.Controls.Add(_card);
                _viewport.Controls.Add(_canvas);
                Controls.Add(_viewport);
                Controls.Add(_scrollBar);
                _isInitialized = true;
                return;
            }

        _btnAddUser = new PrimaryButton
        {
            Text = "Add User",
            Glyph = Glyphs.Add,
        };
        _btnAddUser.Click += async (_, _) => await AddUserAsync();

        _card = new CardPanel
        {
            Title = "Company Users & Role Directory",
            Subtitle = "Create users, update profiles/roles, activate or deactivate accounts, reset passwords, and unlock lockouts.",
        };

        // Filters
        _cmbRoleFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbRoleFilter.Items.AddRange(
        [
            new RoleFilterOption("All Roles", null),
            new RoleFilterOption(AppRoles.Admin, AppRoles.Admin),
            new RoleFilterOption(AppRoles.Agent, AppRoles.Agent),
        ]);
        _cmbRoleFilter.SelectedIndex = 0;
        _cmbRoleFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadUsersAsync();
        };

        _cmbStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbStatusFilter.Items.AddRange(
        [
            new StatusFilterOption("All Accounts", null),
            new StatusFilterOption("Active Only", true),
            new StatusFilterOption("Inactive Only", false),
        ]);
        _cmbStatusFilter.SelectedIndex = 0;
        _cmbStatusFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadUsersAsync();
        };

        _txtSearch = new TextBox
        {
            PlaceholderText = "Filter loaded users by name, email, phone, role, or status...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtSearch.TextChanged += (_, _) => BindFilteredGrid();

        _btnResetFilters = new SecondaryButton { Text = "Reset" };
        _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await LoadUsersAsync();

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
        _btnDetails.Click += (_, _) => ViewSelectedUserDetails();

        _btnEdit = new SecondaryButton { Text = "Edit / Role", Glyph = Glyphs.Edit, Enabled = false };
        _btnEdit.Click += async (_, _) => await EditSelectedUserAsync();

        _btnActivate = new SecondaryButton { Text = "Activate", Enabled = false };
        _btnActivate.Click += async (_, _) => await ChangeSelectedUserStatusAsync(activate: true);

        _btnDeactivate = new SecondaryButton { Text = "Deactivate", Danger = true, Enabled = false };
        _btnDeactivate.Click += async (_, _) => await ChangeSelectedUserStatusAsync(activate: false);

        _btnResetPassword = new SecondaryButton { Text = "Reset Password", Enabled = false };
        _btnResetPassword.Click += async (_, _) => await ResetSelectedUserPasswordAsync();

        _btnUnlock = new SecondaryButton { Text = "Unlock", Enabled = false };
        _btnUnlock.Click += async (_, _) => await UnlockSelectedUserAsync();

        _actionPanel.Controls.AddRange(
        [
            _lblActionHint,
            _btnEdit,
            _btnActivate,
            _btnDeactivate,
            _btnResetPassword,
            _btnUnlock,
            _btnDetails,
        ]);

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
        _btnRetry.Click += async (_, _) => await LoadUsersAsync();
        _banner.Controls.Add(_lblBanner);
        _banner.Controls.Add(_btnRetry);

        // Users Grid (never displays raw Identity Id or credential fields)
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
            if (args.RowIndex >= 0) ViewSelectedUserDetails();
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
            _cmbRoleFilter,
            _cmbStatusFilter,
            _txtSearch,
            _btnResetFilters,
            _btnRefresh,
            _actionPanel,
            _banner,
            _grid,
            _lblEmptyState,
            _footerPanel,
        ]);

        _canvas.Controls.Add(_pageTitle);
        _canvas.Controls.Add(_btnAddUser);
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
        if (_grid is null) return;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "User", HeaderText = "User" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Email", HeaderText = "Email" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Phone", HeaderText = "Phone" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Role", HeaderText = "Role" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lockout", HeaderText = "Lockout" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Created", HeaderText = "Created (Local)" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (_grid is null || e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        string label = e.Value as string ?? string.Empty;

        bool paintBadge = colName == "Role" ||
                          colName == "Status" ||
                          (colName == "Lockout" && string.Equals(label, "Locked Out", StringComparison.OrdinalIgnoreCase));

        if (!paintBadge)
        {
            return;
        }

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
        if (!DesignMode && IsAdmin)
        {
            await LoadUsersAsync();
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

            if (_btnAddUser is not null)
            {
                int addW = GridStyler.MeasureButtonWidth(this, _btnAddUser, 134);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addW - this.Px(16)), this.Px(60));
                _btnAddUser.Bounds = new Rectangle(pad + width - addW, pad + this.Px(6), addW, this.Px(40));
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
            }

            int cardTop = _pageTitle.Bottom + this.Px(12);
            int provisionalCardH = Math.Max(this.Px(340), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            if (!IsAdmin && _lblAccessDenied is not null)
            {
                _lblAccessDenied.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                _lblAccessDenied.Bounds = _card.DisplayRectangle;
            }
            else
            {
                LayoutAdminContents(provisionalCardH);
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

    private void LayoutAdminContents(int provisionalCardHeight)
    {
        if (_cmbRoleFilter is null || _cmbStatusFilter is null || _txtSearch is null ||
            _btnResetFilters is null || _btnRefresh is null || _actionPanel is null ||
            _lblActionHint is null || _banner is null || _lblBanner is null ||
            _btnRetry is null || _grid is null || _lblEmptyState is null ||
            _footerPanel is null || _lblFooterSummary is null)
        {
            return;
        }

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbRoleFilter.Font = bodyFont;
        _cmbStatusFilter.Font = bodyFont;
        _txtSearch.Font = bodyFont;
        _lblActionHint.Font = smallFont;
        _lblBanner.Font = bannerFont;
        _lblEmptyState.Font = bodyFont;
        _lblFooterSummary.Font = smallFont;

        GridStyler.Apply(_grid, this);

        var area = _card.DisplayRectangle;
        int gap = this.Px(GridStyler.ToolbarGap);
        int sectionGap = this.Px(GridStyler.SectionGap);
        int nextY = LayoutFilterBar(area.Left, area.Top, area.Width, gap);

        int actionH = LayoutActionBar(area.Left, nextY, area.Width);
        nextY += actionH + sectionGap;

        if (_banner.Visible)
        {
            int retryW = _btnRetry.Visible ? this.Px(82) : 0;
            int textW = Math.Max(this.Px(140), area.Width - this.Px(20) - (retryW > 0 ? retryW + gap : 0));
            int h = LeadDialogHelper.MeasureHeight(this, _lblBanner.Text, _lblBanner.Font, textW, this.Px(36), verticalPadding: 14);

            _banner.Bounds = new Rectangle(area.Left, nextY, area.Width, h);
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

            nextY = _banner.Bottom + sectionGap;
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

    private int LayoutFilterBar(int left, int top, int width, int gap)
    {
        int rowH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);

        int roleW = this.Px(138);
        int statusW = this.Px(148);
        int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters!, 78);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh!, 96);
        int minSearchW = this.Px(200);

        int fixedW = roleW + gap + statusW + gap * 2 + resetW + gap + refreshW;
        if (width - fixedW >= minSearchW)
        {
            int ctrlY = top + (btnH - rowH) / 2;
            _cmbRoleFilter!.Bounds = new Rectangle(left, ctrlY, roleW, rowH);
            _cmbStatusFilter!.Bounds = new Rectangle(_cmbRoleFilter.Right + gap, ctrlY, statusW, rowH);
            _btnRefresh!.Bounds = new Rectangle(left + width - refreshW, top, refreshW, btnH);
            _btnResetFilters!.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, top, resetW, btnH);
            int searchLeft = _cmbStatusFilter.Right + gap;
            _txtSearch!.Bounds = new Rectangle(searchLeft, ctrlY, Math.Max(minSearchW, _btnResetFilters.Left - gap - searchLeft), rowH);
            return top + btnH + this.Px(GridStyler.SectionGap);
        }

        _cmbRoleFilter!.Bounds = new Rectangle(left, top + (btnH - rowH) / 2, roleW, rowH);
        _cmbStatusFilter!.Bounds = new Rectangle(_cmbRoleFilter.Right + gap, top + (btnH - rowH) / 2, statusW, rowH);
        int row2Y = top + btnH + rowGap;
        _btnRefresh!.Bounds = new Rectangle(left + width - refreshW, row2Y, refreshW, btnH);
        _btnResetFilters!.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, row2Y, resetW, btnH);
        _txtSearch!.Bounds = new Rectangle(left, row2Y + (btnH - rowH) / 2, Math.Max(this.Px(140), _btnResetFilters.Left - gap - left), rowH);
        return row2Y + btnH + this.Px(GridStyler.SectionGap);
    }

    private int LayoutActionBar(int left, int top, int width)
    {
        var buttons = new Control[]
        {
            _btnEdit!,
            _btnActivate!,
            _btnDeactivate!,
            _btnResetPassword!,
            _btnUnlock!,
            _btnDetails!,
        };

        return GridStyler.LayoutActionStrip(
            this,
            _actionPanel!,
            _lblActionHint!,
            buttons,
            left,
            top,
            width,
            minInlineHintLogicalWidth: 180,
            detailsLogicalMinWidth: 106,
            defaultButtonLogicalMinWidth: 80);
    }

    private void SyncActionPanelHeightIfNeeded()
    {
        if (!IsAdmin || _actionPanel is null) return;
        var area = _card.DisplayRectangle;
        if (area.Width <= 0) return;

        if (LayoutActionBar(area.Left, _actionPanel.Top, area.Width) != _actionPanel.Height)
        {
            LayoutCanvas();
        }
    }

    // =======================================================================
    // Loading, Searching & Grid Binding
    // =======================================================================
    private async Task ResetFiltersAsync()
    {
        if (_cmbRoleFilter is null || _cmbStatusFilter is null || _txtSearch is null) return;

        _isSyncingFilters = true;
        try
        {
            _cmbRoleFilter.SelectedIndex = 0;
            _cmbStatusFilter.SelectedIndex = 0;
            _txtSearch.Text = string.Empty;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadUsersAsync();
    }

    public async Task LoadUsersAsync(string? selectUserIdAfterLoad = null, bool clearSelection = false)
    {
        if (!IsAdmin || IsDisposed)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _loadCts = cts;

        _isLoading = true;
        _hasLoadError = false;
        UpdateActionState();
        UpdateFooterAndEmptyState(_grid?.Rows.Count ?? 0);

        var query = new CompanyUsersQuery
        {
            Role = (_cmbRoleFilter?.SelectedItem as RoleFilterOption)?.ApiRole,
            IsActive = (_cmbStatusFilter?.SelectedItem as StatusFilterOption)?.IsActive,
        };

        try
        {
            var users = await _api.GetCompanyUsersAsync(query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested)
            {
                return;
            }

            _users = users;
            _hasLoadError = false;
            HideBanner();
            BindFilteredGrid(selectUserIdAfterLoad, clearSelection);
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
                _users = [];
                _hasLoadError = true;
                BindFilteredGrid(clearSelection: true);
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _users = [];
                _hasLoadError = true;
                BindFilteredGrid(clearSelection: true);
                ShowBanner($"Unexpected error while loading company users: {ex.Message}", BannerKind.Error, showRetry: true);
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
                    UpdateFooterAndEmptyState(_grid?.Rows.Count ?? 0);
                }
            }
        }
    }

    private void BindFilteredGrid(string? selectUserIdAfterLoad = null, bool clearSelection = false)
    {
        if (_grid is null || _txtSearch is null) return;

        string? targetId = clearSelection ? null : (selectUserIdAfterLoad ?? GetSelectedUser()?.Id);
        string query = _txtSearch.Text.Trim();

        IEnumerable<CompanyUserDto> filtered = _users;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(u => MatchesSearch(u, query));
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
                var u = list[i];
                bool isSelf = string.Equals(u.Id, _api.Session.User?.Id, StringComparison.Ordinal);
                string userLabel = isSelf ? $"{u.DisplayName} (You)" : u.DisplayName;
                string lockoutText = u.IsLockedOut
                    ? "Locked Out"
                    : u.AccessFailedCount > 0
                        ? $"{u.AccessFailedCount} failed"
                        : "OK";
                string createdText = LeadDialogHelper.FormatTimestamp(u.CreatedAt);

                int idx = _grid.Rows.Add(
                    userLabel,
                    u.Email,
                    string.IsNullOrWhiteSpace(u.PhoneNumber) ? "—" : u.PhoneNumber,
                    u.RoleLabel,
                    u.StatusLabel,
                    lockoutText,
                    createdText);

                _grid.Rows[idx].Tag = u;
                if (!string.IsNullOrWhiteSpace(targetId) &&
                    string.Equals(u.Id, targetId, StringComparison.Ordinal))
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

    private static bool MatchesSearch(CompanyUserDto user, string query) =>
        user.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        RealEstate.desktop.Common.InputValidation.FormatFullName(user.FirstName, null, user.LastName)
            .Contains(query, StringComparison.OrdinalIgnoreCase) ||
        user.Email.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(user.PhoneNumber) && user.PhoneNumber.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        user.RoleLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        user.StatusLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (user.IsLockedOut && "Locked Out".Contains(query, StringComparison.OrdinalIgnoreCase));

    private void UpdateFooterAndEmptyState(int visibleCount)
    {
        if (_lblFooterSummary is null || _lblEmptyState is null || _grid is null ||
            _cmbRoleFilter is null || _cmbStatusFilter is null)
        {
            return;
        }

        if (_isLoading)
        {
            _lblFooterSummary.Text = "Loading company users from API...";
        }
        else if (_hasLoadError)
        {
            _lblFooterSummary.Text = "Unable to load company users.";
        }
        else
        {
            int activeAdmins = _users.Count(u => u.IsActive && AppRoles.IsAdmin(u.Role));
            int activeAgents = _users.Count(u => u.IsActive && AppRoles.IsAgent(u.Role));
            int lockedCount = _users.Count(u => u.IsLockedOut);

            string searchNote = visibleCount != _users.Count ? $" ({visibleCount} matching search)" : string.Empty;
            string lockNote = lockedCount > 0 ? $" • {lockedCount} locked out" : string.Empty;
            _lblFooterSummary.Text =
                $"Showing {_users.Count} user(s){searchNote} • Active Admins: {activeAdmins} • Active Agents: {activeAgents}{lockNote}";
        }

        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading company users...";
        }
        else if (_hasLoadError)
        {
            _lblEmptyState.Text = "Unable to load company users. Use Retry above to try again.";
        }
        else if (_users.Count == 0)
        {
            bool hasFilters = _cmbRoleFilter.SelectedIndex > 0 || _cmbStatusFilter.SelectedIndex > 0;
            _lblEmptyState.Text = hasFilters
                ? "No company users match the selected role or status filters."
                : "No users found in this company.";
        }
        else
        {
            _lblEmptyState.Text = "No loaded company users match your search text.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private CompanyUserDto? GetSelectedUser() =>
        _grid is not null && _grid.SelectedRows.Count > 0
            ? _grid.SelectedRows[0].Tag as CompanyUserDto
            : null;

    private void UpdateActionState()
    {
        if (!IsAdmin || _cmbRoleFilter is null || _cmbStatusFilter is null ||
            _btnResetFilters is null || _btnRefresh is null || _btnRetry is null ||
            _btnDetails is null || _btnEdit is null || _btnActivate is null ||
            _btnDeactivate is null || _btnResetPassword is null || _btnUnlock is null ||
            _lblActionHint is null)
        {
            return;
        }

        var selected = GetSelectedUser();
        bool hasSelection = selected is not null;
        bool busy = _isLoading || _isMutating;

        _cmbRoleFilter.Enabled = !busy;
        _cmbStatusFilter.Enabled = !busy;
        _btnResetFilters.Enabled = !busy;
        _btnRefresh.Enabled = !busy;
        _btnRetry.Enabled = !busy;
        if (_btnAddUser is not null) _btnAddUser.Enabled = !busy;

        bool isSelf = selected is not null && string.Equals(selected.Id, _api.Session.User?.Id, StringComparison.Ordinal);

        _btnDetails.Enabled = !busy && hasSelection;
        _btnEdit.Enabled = !busy && hasSelection;
        _btnActivate.Enabled = !busy && selected is not null && !selected.IsActive;
        _btnDeactivate.Enabled = !busy && selected is not null && selected.IsActive && !isSelf;
        _btnResetPassword.Enabled = !busy && hasSelection;
        _btnUnlock.Enabled = !busy && selected is not null && (selected.IsLockedOut || selected.AccessFailedCount > 0);

        _lblActionHint.Text = BuildActionHint(selected, isSelf);
    }

    private string BuildActionHint(CompanyUserDto? selected, bool isSelf)
    {
        if (selected is null)
        {
            return "Select a company user to inspect details, edit profile/role, activate/deactivate, reset password, or unlock.";
        }

        if (isSelf)
        {
            return $"{selected.DisplayName} (You) — self-demotion and self-deactivation are blocked by server policy.";
        }

        if (selected.IsLockedOut)
        {
            string until = selected.LockoutEnd.HasValue
                ? $" until {LeadDialogHelper.FormatTimestamp(selected.LockoutEnd.Value.UtcDateTime)}"
                : string.Empty;
            return $"{selected.DisplayName} is Locked Out{until}. Click Unlock to clear lockout and reset failed attempts.";
        }

        int activeAdmins = _users.Count(u => u.IsActive && AppRoles.IsAdmin(u.Role));
        if (selected.IsActive && AppRoles.IsAdmin(selected.Role) && activeAdmins <= 1 && _cmbStatusFilter?.SelectedIndex == 0 && _cmbRoleFilter?.SelectedIndex == 0)
        {
            return $"{selected.DisplayName} is the last active Administrator — deactivating or demoting will be rejected to preserve Admin access.";
        }

        return $"{selected.DisplayName} ({selected.RoleLabel}) — Status: {selected.StatusLabel}.";
    }

    // =======================================================================
    // CRUD & Account Management Actions
    // =======================================================================
    private void ViewSelectedUserDetails()
    {
        if (!IsAdmin) return;
        var selected = GetSelectedUser();
        if (selected is null || IsDisposed) return;

        using var dialog = new UserDetailsDialog(_api, selected);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated &&
            string.Equals(dialog.CurrentUser.Id, selected.Id, StringComparison.Ordinal))
        {
            int idx = _users.FindIndex(u => string.Equals(u.Id, selected.Id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                _users[idx] = dialog.CurrentUser;
                BindFilteredGrid(selectUserIdAfterLoad: selected.Id);
            }
        }
    }

    private async Task AddUserAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed) return;

        using var dialog = new UserEditorDialog(_api);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedUser;
            await LoadUsersAsync(selectUserIdAfterLoad: saved?.Id);
            if (!_hasLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner($"Created user '{saved.DisplayName}' ({saved.RoleLabel}).", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedUserAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed) return;

        var selected = GetSelectedUser();
        if (selected is null) return;

        using var dialog = new UserEditorDialog(_api, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedUser;
            if (saved is not null && string.Equals(saved.Id, _api.Session.User?.Id, StringComparison.Ordinal))
            {
                try
                {
                    var refreshed = await _api.GetCurrentUserAsync(_viewCts.Token);
                    _api.Session.UpdateFromCurrentUser(refreshed);
                }
                catch
                {
                    // Non-fatal; user grid refresh below still shows saved profile.
                }
            }

            await LoadUsersAsync(selectUserIdAfterLoad: saved?.Id ?? selected.Id);
            if (!_hasLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner($"Updated user '{saved.DisplayName}' ({saved.RoleLabel}).", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ResetSelectedUserPasswordAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed) return;

        var selected = GetSelectedUser();
        if (selected is null) return;

        using var dialog = new ResetUserPasswordDialog(_api, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            string msg = string.IsNullOrWhiteSpace(dialog.ResultMessage)
                ? $"Password reset for '{selected.DisplayName}'."
                : dialog.ResultMessage;

            await LoadUsersAsync(selectUserIdAfterLoad: selected.Id);
            if (!_hasLoadError && _api.Session.IsAuthenticated && !IsDisposed)
            {
                ShowBanner(msg, BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ChangeSelectedUserStatusAsync(bool activate)
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed) return;

        var selected = GetSelectedUser();
        if (selected is null || selected.IsActive == activate) return;

        bool isSelf = string.Equals(selected.Id, _api.Session.User?.Id, StringComparison.Ordinal);
        if (!activate && isSelf)
        {
            ShowBanner("Administrators cannot deactivate their own account.", BannerKind.Error, showRetry: false);
            return;
        }

        string title = activate ? "Confirm Activate User" : "Confirm Deactivate User";
        string body = activate
            ? $"Reactivate account for '{selected.DisplayName}' ({selected.Email}) as {selected.RoleLabel}?"
            : $"Deactivate account for '{selected.DisplayName}' ({selected.Email})?\n\nDeactivating rotates SecurityStamp and immediately invalidates all active sessions for this user. The company must keep at least one active Administrator.";

        var confirm = MessageBox.Show(
            FindForm(),
            body,
            title,
            MessageBoxButtons.YesNo,
            activate ? MessageBoxIcon.Question : MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectMutationAsync(
            activate ? $"Activating '{selected.DisplayName}'..." : $"Deactivating '{selected.DisplayName}'...",
            () => _api.UpdateCompanyUserStatusAsync(selected.Id, activate, _viewCts.Token),
            updated => $"{(updated.IsActive ? "Activated" : "Deactivated")} '{updated.DisplayName}'.");
    }

    private async Task UnlockSelectedUserAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed) return;

        var selected = GetSelectedUser();
        if (selected is null || (!selected.IsLockedOut && selected.AccessFailedCount <= 0)) return;

        var confirm = MessageBox.Show(
            FindForm(),
            $"Unlock account and reset failed sign-in attempts for '{selected.DisplayName}' ({selected.Email})?",
            "Confirm Unlock User Account",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectMutationAsync(
            $"Unlocking '{selected.DisplayName}'...",
            () => _api.UnlockCompanyUserAsync(selected.Id, _viewCts.Token),
            updated => $"Unlocked account for '{updated.DisplayName}' and reset failed attempt counter.");
    }

    private async Task ExecuteDirectMutationAsync(
        string progressMessage,
        Func<Task<CompanyUserDto>> apiOperation,
        Func<CompanyUserDto, string> successMessage)
    {
        _isMutating = true;
        UpdateActionState();
        ShowBanner(progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var updated = await apiOperation();
            if (IsDisposed) return;

            _isMutating = false;
            await LoadUsersAsync(selectUserIdAfterLoad: updated.Id);
            if (!_hasLoadError && !IsDisposed)
            {
                ShowBanner(successMessage(updated), BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while mutating user.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;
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
                UpdateFooterAndEmptyState(_grid?.Rows.Count ?? 0);
            }
        }
    }

    private void ShowBanner(string message, BannerKind kind, bool showRetry)
    {
        if (_banner is null || _lblBanner is null || _btnRetry is null) return;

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
        if (_banner is not null && _btnRetry is not null && _banner.Visible)
        {
            _banner.Visible = false;
            _btnRetry.Visible = false;
            LayoutCanvas();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

using System.Text;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

public sealed class ArchivedRecordRestoredEventArgs : EventArgs
{
    public ArchivedRecordRestoredEventArgs(string module, int recordId, int? parentRecordId = null)
    {
        Module = module;
        RecordId = recordId;
        ParentRecordId = parentRecordId;
    }

    public string Module { get; }
    public int RecordId { get; }
    public int? ParentRecordId { get; }
}

/// <summary>
/// Role-aware Archived Records workspace backed by RealEstate.api
/// (/companies/{companyId}/databases/{companyDatabaseId}/archived-records).
/// Displays only genuinely archived records (IsActive = false) that the current role
/// is authorized to view and allows restoring eligible items through backend endpoints.
/// </summary>
public sealed class ArchivedRecordsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record ModuleFilterOption(string Label, string? ApiValue)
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
    private readonly CardPanel _card;

    private readonly ComboBox _cmbModuleFilter;
    private readonly TextBox _txtSearch;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnRefresh;

    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly PrimaryButton _btnRestore;
    private readonly SecondaryButton _btnDetails;
    private readonly Control[] _actionButtons;

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;
    private readonly BufferedPanel _footerPanel;
    private readonly Label _lblFooter;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("Module", 128, 94f),
        new("RecordCode", 108, 86f),
        new("Title", 126, 134f),
        new("SecondaryContext", 150, 150f),
        new("LifecycleStatus", 122, 92f),
        new("ArchiveState", 114, 92f),
        new("AssignedAgent", 108, 96f),
        new("UpdatedAt", 102, 84f),
    ];

    private List<ArchivedRecordItemDto> _allItems = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingGrid;
    private bool _hasLoadError;
    private bool _isSyncingFilters;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _api.Session.IsAdmin;

    public event EventHandler<ArchivedRecordRestoredEventArgs>? RecordRestored;

    public ArchivedRecordsView(CrmApiClient api)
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

            _pageTitle = new PageTitle
            {
                Title = "Archived Records",
            };
            UpdateSubtitle();

            _card = new CardPanel
            {
                Title = IsAdmin ? "Company Archived Records" : "My Archived Records",
                Subtitle = IsAdmin
                    ? "Inspect archived Properties, Leads, Sales Opportunities, and Offers. Eligible items can be restored safely with full lifecycle validation."
                    : "Inspect your archived Leads, Sales Opportunities, and Offers. Only your own eligible items may be restored.",
            };

            _cmbModuleFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            PopulateModuleFilterOptions();
            _cmbModuleFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters)
                {
                    await LoadArchivedRecordsAsync();
                }
            };

            _txtSearch = new TextBox
            {
                PlaceholderText = "Search code, title, context, status, or block reason...",
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            _txtSearch.TextChanged += (_, _) => ApplySearchFilter();

            _btnResetFilters = new SecondaryButton { Text = "Reset" };
            _btnResetFilters.Click += async (_, _) => await ResetFiltersAsync();

            _btnRefresh = new SecondaryButton
            {
                Text = "Refresh",
                Glyph = Glyphs.Refresh,
            };
            _btnRefresh.Click += async (_, _) => await LoadArchivedRecordsAsync();

            _actionPanel = new BufferedPanel
            {
                BackColor = Theme.White,
                Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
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

            _btnRestore = new PrimaryButton
            {
                Text = "Restore Record",
                Glyph = Glyphs.Restore,
                Enabled = false,
            };
            _btnRestore.Click += async (_, _) => await RestoreSelectedRecordAsync();

            _btnDetails = new SecondaryButton
            {
                Text = "View Details",
                Enabled = false,
            };
            _btnDetails.Click += (_, _) => ViewSelectedDetails();

            _actionButtons = [_btnDetails, _btnRestore];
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
            _btnRetry.Click += async (_, _) => await LoadArchivedRecordsAsync();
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

            _footerPanel = new BufferedPanel { BackColor = Theme.White };
            _footerPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _footerPanel);
            _lblFooter = new Label
            {
                AutoSize = false,
                ForeColor = Theme.TextSecondary,
                BackColor = Theme.White,
                TextAlign = ContentAlignment.MiddleLeft,
            };
            _footerPanel.Controls.Add(_lblFooter);

            _card.Controls.AddRange(
            [
                _cmbModuleFilter,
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

    private void PopulateModuleFilterOptions()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbModuleFilter.Items.Clear();
            _cmbModuleFilter.Items.Add(new ModuleFilterOption(
                IsAdmin ? "All Supported Modules" : "All Permitted Modules",
                null));

            if (IsAdmin)
            {
                _cmbModuleFilter.Items.Add(new ModuleFilterOption("Properties", ArchivedModules.Properties));
            }

            _cmbModuleFilter.Items.Add(new ModuleFilterOption("Leads", ArchivedModules.Leads));
            _cmbModuleFilter.Items.Add(new ModuleFilterOption("Sales Opportunities", ArchivedModules.SalesOpportunities));
            _cmbModuleFilter.Items.Add(new ModuleFilterOption("Offers", ArchivedModules.Offers));
            _cmbModuleFilter.SelectedIndex = 0;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Module",
            HeaderText = "Module",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "RecordCode",
            HeaderText = "Code",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Title",
            HeaderText = "Record",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "SecondaryContext",
            HeaderText = "Context / Value",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "LifecycleStatus",
            HeaderText = "Status / Stage",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "ArchiveState",
            HeaderText = "Archive State",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "AssignedAgent",
            HeaderText = "Assigned Agent",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "UpdatedAt",
            HeaderText = "Archived / Updated",
        });

        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName != "Module" && colName != "LifecycleStatus" && colName != "ArchiveState")
        {
            return;
        }

        string label = e.Value as string ?? string.Empty;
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
            await LoadArchivedRecordsAsync();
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
            int width = Math.Max(this.Px(520), hostWidth - pad * 2);

            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));

            int cardTop = _pageTitle.Bottom + this.Px(14);
            int provisionalCardH = Math.Max(this.Px(340), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            var smallFont = Theme.GetFont(ThemeFont.Small, this);
            _cmbModuleFilter.Font = bodyFont;
            _txtSearch.Font = bodyFont;
            _lblBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblEmptyState.Font = bodyFont;
            _lblFooter.Font = smallFont;
            _lblActionHint.Font = smallFont;

            GridStyler.Apply(_grid, this);

            var area = _card.DisplayRectangle;
            int gap = this.Px(GridStyler.ToolbarGap);
            int rowGap = this.Px(GridStyler.ToolbarRowGap);
            int sectionGap = this.Px(GridStyler.SectionGap);
            int ctrlH = this.Px(GridStyler.ControlHeight);
            int btnH = this.Px(GridStyler.ToolbarButtonHeight);

            int filterW = this.Px(196);
            int resetW = GridStyler.MeasureButtonWidth(this, _btnResetFilters, 76);
            int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);
            int toolbarY = area.Top;
            int minSearchW = this.Px(210);
            int fixedW = filterW + gap + resetW + gap + refreshW;

            int nextY;
            if (area.Width - fixedW - gap >= minSearchW)
            {
                _cmbModuleFilter.Bounds = new Rectangle(area.Left, toolbarY + (btnH - ctrlH) / 2, filterW, ctrlH);
                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, toolbarY, refreshW, btnH);
                _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, toolbarY, resetW, btnH);
                int searchLeft = _cmbModuleFilter.Right + gap;
                int searchW = Math.Max(minSearchW, _btnResetFilters.Left - gap - searchLeft);
                _txtSearch.Bounds = new Rectangle(searchLeft, toolbarY + (btnH - ctrlH) / 2, searchW, ctrlH);
                nextY = toolbarY + btnH + sectionGap;
            }
            else
            {
                _cmbModuleFilter.Bounds = new Rectangle(area.Left, toolbarY + (btnH - ctrlH) / 2, filterW, ctrlH);
                _btnRefresh.Bounds = new Rectangle(area.Right - refreshW, toolbarY, refreshW, btnH);
                _btnResetFilters.Bounds = new Rectangle(_btnRefresh.Left - gap - resetW, toolbarY, resetW, btnH);

                int row2Y = toolbarY + btnH + rowGap;
                _txtSearch.Bounds = new Rectangle(area.Left, row2Y, area.Width, ctrlH);
                nextY = row2Y + ctrlH + sectionGap;
            }

            int actionH = GridStyler.LayoutActionStrip(
                this,
                _actionPanel,
                _lblActionHint,
                _actionButtons,
                area.Left,
                nextY,
                area.Width,
                minInlineHintLogicalWidth: 200,
                detailsLogicalMinWidth: 108,
                defaultButtonLogicalMinWidth: 132,
                primaryAddButton: _btnRestore);
            nextY = _actionPanel.Bottom + sectionGap;
            _ = actionH;

            if (_banner.Visible)
            {
                int retryW = _btnRetry.Visible ? this.Px(84) : 0;
                int textW = Math.Max(this.Px(160), area.Width - this.Px(24) - (retryW > 0 ? retryW + gap : 0));
                var measured = TextRenderer.MeasureText(
                    _lblBanner.Text,
                    _lblBanner.Font,
                    new Size(textW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int bannerH = Math.Max(this.Px(40), measured.Height + this.Px(16));

                _banner.Bounds = new Rectangle(area.Left, nextY, area.Width, bannerH);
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

                nextY = _banner.Bottom + sectionGap;
            }

            int footerH = this.Px(GridStyler.FooterHeight);
            int footerGap = this.Px(8);
            int cardBottomInset = this.Px(Theme.Metrics.CardBottomInset);
            int availableGridH = provisionalCardH - cardBottomInset - footerH - footerGap - nextY;
            int gridHeight = Math.Max(this.Px(250), availableGridH);
            _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridHeight);
            GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

            _footerPanel.Bounds = new Rectangle(area.Left, _grid.Bottom + footerGap, area.Width, footerH);
            _lblFooter.Bounds = new Rectangle(0, this.Px(4), area.Width, footerH - this.Px(4));

            int finalCardH = _footerPanel.Bottom + cardBottomInset;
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

        string scopeText = IsAdmin
            ? "Administrator archive recovery across Properties, Leads, Sales Opportunities & Offers"
            : "Agent archive recovery for your Leads, Sales Opportunities & Offers";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scopeText}";
    }

    private string? GetSelectedModuleFilter() =>
        (_cmbModuleFilter.SelectedItem as ModuleFilterOption)?.ApiValue;

    private async Task ResetFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            if (_cmbModuleFilter.Items.Count > 0)
            {
                _cmbModuleFilter.SelectedIndex = 0;
            }

            _txtSearch.Text = string.Empty;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadArchivedRecordsAsync();
    }

    public async Task LoadArchivedRecordsAsync(string? selectModule = null, int? selectRecordId = null, bool clearSelection = false)
    {
        if (IsDisposed)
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
        _lblFooter.Text = "Loading archived records from API...";
        UpdateEmptyStateOverlay(0);

        try
        {
            var archivedTask = _api.GetArchivedRecordsAsync(
                new ArchivedRecordsQuery
                {
                    Module = GetSelectedModuleFilter(),
                },
                cts.Token);

            var agentsTask = TryLoadAgentDirectorySafeAsync(cts.Token);
            await Task.WhenAll(archivedTask, agentsTask);

            if (IsDisposed || cts.IsCancellationRequested)
            {
                return;
            }

            _allItems = archivedTask.Result.Items.ToList();
            var loadedAgents = agentsTask.Result;
            if (loadedAgents is not null)
            {
                _agentLookup = loadedAgents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            _hasLoadError = false;
            ApplySearchFilter(selectModule, selectRecordId, clearSelection);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer reload or disposal.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _allItems = [];
                _hasLoadError = true;
                ApplySearchFilter(clearSelection: true);
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _allItems = [];
                _hasLoadError = true;
                ApplySearchFilter(clearSelection: true);
                ShowBanner($"Unexpected error while loading archived records: {ex.Message}", BannerKind.Error, showRetry: true);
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
                    UpdateEmptyStateOverlay(_grid.Rows.Count);
                }
            }
        }
    }

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentDirectorySafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _api.GetAgentsAsync(includeInactive: IsAdmin, search: null, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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

    private void ApplySearchFilter(string? selectModule = null, int? selectRecordId = null, bool clearSelection = false)
    {
        var previous = clearSelection ? null : GetSelectedItem();
        string? targetModule = selectModule ?? previous?.Module;
        int? targetId = selectRecordId ?? previous?.RecordId;

        string query = _txtSearch.Text.Trim();
        IEnumerable<ArchivedRecordItemDto> filtered = _allItems;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(item =>
                item.RecordCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.SecondaryContext.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.ModuleLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Module.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LifecycleStatus.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.RestoreBlockReason) && item.RestoreBlockReason.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                ResolveAgentDisplay(item.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase));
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
                string contextText = item.Amount.HasValue
                    ? $"{Formatters.Currency(item.Amount.Value)} • {item.SecondaryContext}"
                    : item.SecondaryContext;

                DateTime timestamp = item.ArchivedOrUpdatedAt ?? item.CreatedAt;

                int idx = _grid.Rows.Add(
                    ArchivedModules.ToShortBadgeLabel(item.Module),
                    item.RecordCode,
                    item.Title,
                    contextText,
                    FormatLifecycleStatus(item),
                    item.CanRestore ? item.ArchiveState : "Blocked",
                    ResolveAgentDisplay(item.AssignedAgentUserId),
                    FormatLocalShortDate(timestamp));

                _grid.Rows[idx].Tag = item;

                if (!string.IsNullOrEmpty(targetModule) &&
                    targetId.HasValue &&
                    string.Equals(item.Module, targetModule, StringComparison.OrdinalIgnoreCase) &&
                    item.RecordId == targetId.Value)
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
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
        UpdateEmptyStateOverlay(list.Count);

        string? moduleLabel = GetSelectedModuleFilter() is not null
            ? (_cmbModuleFilter.SelectedItem as ModuleFilterOption)?.Label
            : null;

        if (_hasLoadError)
        {
            _lblFooter.Text = "Unable to load archived records.";
        }
        else if (_allItems.Count == list.Count)
        {
            int restorableCount = list.Count(i => i.CanRestore);
            _lblFooter.Text = moduleLabel is null
                ? $"Showing {list.Count} archived record(s) ({restorableCount} eligible for restore)."
                : $"Showing {list.Count} archived record(s) in '{moduleLabel}' ({restorableCount} eligible for restore).";
        }
        else
        {
            _lblFooter.Text = $"Showing {list.Count} of {_allItems.Count} archived record(s) matching search.";
        }
    }

    private void UpdateEmptyStateOverlay(int visibleCount)
    {
        if (visibleCount > 0 && _grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        if (_isLoading)
        {
            _lblEmptyState.Text = "Loading archived records...";
        }
        else if (_hasLoadError)
        {
            _lblEmptyState.Text = "Unable to load archived records. Use Retry above to try again.";
        }
        else if (_allItems.Count == 0)
        {
            string? selectedModule = GetSelectedModuleFilter();
            _lblEmptyState.Text = selectedModule is null
                ? (IsAdmin
                    ? "No archived Properties, Leads, Sales Opportunities, or Offers were found in this tenant database."
                    : "You have no archived Leads, Sales Opportunities, or Offers in this tenant database.")
                : $"No archived {ArchivedModules.ToDisplayLabel(selectedModule)} found.";
        }
        else
        {
            _lblEmptyState.Text = "No archived records match your search criteria.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private string ResolveAgentDisplay(string? assignedAgentUserId)
    {
        return LeadDialogHelper.ResolveAgentDisplay(
            assignedAgentUserId,
            _agentLookup,
            _api.Session.User,
            unassignedText: "Unassigned",
            fallbackText: "Assigned Agent");
    }

    private static string FormatLifecycleStatus(ArchivedRecordItemDto item) => item.Module switch
    {
        ArchivedModules.Properties => PropertyListingStatuses.ToDisplayLabel(item.LifecycleStatus),
        ArchivedModules.SalesOpportunities => SalesOpportunityStages.ToDisplayLabel(item.LifecycleStatus),
        _ => item.LifecycleStatus,
    };

    private static string FormatLocalShortDate(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return utc.ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture);
    }

    private ArchivedRecordItemDto? GetSelectedItem() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as ArchivedRecordItemDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedItem();
        bool hasSelection = selected is not null;
        bool busy = _isLoading || _isMutating;

        _cmbModuleFilter.Enabled = !busy;
        _btnResetFilters.Enabled = !busy;
        _btnRefresh.Enabled = !busy;
        _btnRetry.Enabled = !busy;
        _btnDetails.Enabled = !busy && hasSelection;
        _btnRestore.Enabled = !busy && selected is { CanRestore: true };

        _lblActionHint.Text = BuildActionHint(selected);
    }

    private string BuildActionHint(ArchivedRecordItemDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Select an archived Property, Lead, Sales Opportunity, or Offer to inspect details or restore."
                : "Select one of your archived Leads, Sales Opportunities, or Offers to inspect details or restore.";
        }

        if (!selected.CanRestore)
        {
            return string.IsNullOrWhiteSpace(selected.RestoreBlockReason)
                ? $"{selected.RecordCode} cannot currently be restored due to parent or lifecycle constraints."
                : $"Restore blocked: {selected.RestoreBlockReason}";
        }

        return $"Eligible to restore {selected.ModuleLabel} '{selected.RecordCode}' — preserves '{FormatLifecycleStatus(selected)}' status, dates, financial values, and ownership.";
    }

    private void ViewSelectedDetails()
    {
        var selected = GetSelectedItem();
        if (selected is null || IsDisposed)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Module: {selected.ModuleLabel}");
        sb.AppendLine($"Code: {selected.RecordCode}");
        sb.AppendLine($"Record: {selected.Title}");
        sb.AppendLine($"Context: {selected.SecondaryContext}");
        if (selected.Amount.HasValue)
        {
            sb.AppendLine($"Amount: {SalesOpportunityDetailsDialog.FormatCurrencyExact(selected.Amount.Value)}");
        }
        sb.AppendLine($"Preserved Status / Stage: {FormatLifecycleStatus(selected)}");
        sb.AppendLine($"Archive State: {selected.ArchiveState}");
        sb.AppendLine($"Assigned Agent: {ResolveAgentDisplay(selected.AssignedAgentUserId)}");
        sb.AppendLine($"Created (Local): {FormatLocalShortDate(selected.CreatedAt)}");
        if (selected.ArchivedOrUpdatedAt.HasValue)
        {
            sb.AppendLine($"Last Updated (Local): {FormatLocalShortDate(selected.ArchivedOrUpdatedAt.Value)}");
        }
        sb.AppendLine();
        sb.AppendLine(selected.CanRestore
            ? "Restore Eligibility: Eligible to restore back into active listings."
            : $"Restore Eligibility: Blocked — {selected.RestoreBlockReason}");

        MessageBox.Show(
            FindForm(),
            sb.ToString().TrimEnd(),
            $"Archived {selected.ModuleLabel} Details — {selected.RecordCode}",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private async Task RestoreSelectedRecordAsync()
    {
        var selected = GetSelectedItem();
        if (selected is null || !selected.CanRestore || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Restore archived {selected.ModuleLabel} '{selected.RecordCode} — {selected.Title}'?\n\n" +
            $"• Preserved Status / Stage: {FormatLifecycleStatus(selected)}\n" +
            $"• Historical dates, financial values, and ownership remain unchanged.\n" +
            $"• The record will return to the active {ArchivedModules.ToDisplayLabel(selected.Module)} listing.",
            "Confirm Restore Record",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateActionState();

        try
        {
            switch (selected.Module)
            {
                case ArchivedModules.Properties:
                    await _api.RestorePropertyAsync(selected.RecordId, _viewCts.Token);
                    break;

                case ArchivedModules.Leads:
                    await _api.RestoreLeadAsync(selected.RecordId, _viewCts.Token);
                    break;

                case ArchivedModules.SalesOpportunities:
                    await _api.RestoreSalesOpportunityAsync(selected.RecordId, _viewCts.Token);
                    break;

                case ArchivedModules.Offers:
                    if (!selected.ParentRecordId.HasValue || selected.ParentRecordId.Value <= 0)
                    {
                        throw new ApiClientException("Offer parent Sales Opportunity ID is missing.");
                    }

                    await _api.RestoreOfferAsync(selected.ParentRecordId.Value, selected.RecordId, _viewCts.Token);
                    break;

                default:
                    throw new ApiClientException($"Module '{selected.Module}' does not support restoration.");
            }

            if (IsDisposed)
            {
                return;
            }

            ShowBanner(
                $"Restored {selected.ModuleLabel} '{selected.RecordCode} — {selected.Title}' back to active {ArchivedModules.ToDisplayLabel(selected.Module)}.",
                BannerKind.Success,
                showRetry: false);

            await LoadArchivedRecordsAsync();

            RecordRestored?.Invoke(
                this,
                new ArchivedRecordRestoredEventArgs(selected.Module, selected.RecordId, selected.ParentRecordId));
        }
        catch (OperationCanceledException)
        {
            // View disposed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(ex.Message, BannerKind.Error, showRetry: false);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unexpected error while restoring record: {ex.Message}", BannerKind.Error, showRetry: false);
            }
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateActionState();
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

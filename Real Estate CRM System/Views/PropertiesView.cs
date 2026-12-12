using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Properties view backed by RealEstate.api
/// (/companies/{companyId}/databases/{companyDatabaseId}/properties) and coordinated
/// through <see cref="PropertiesController"/>.
/// </summary>
public sealed class PropertiesView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private readonly PropertiesController _controller;
    private readonly CancellationTokenSource _viewCts = new();

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAdd;
    private readonly CardPanel _card;

    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbFilterStatus;
    private readonly SecondaryButton _btnRefresh;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnEdit;

    private readonly BufferedPanel? _workflowPanel;
    private readonly Label? _lblWorkflowHint;
    private readonly SecondaryButton? _btnSubmitReview;
    private readonly SecondaryButton? _btnApprove;
    private readonly SecondaryButton? _btnReject;
    private readonly SecondaryButton? _btnPublish;
    private readonly SecondaryButton? _btnUnpublish;
    private readonly SecondaryButton? _btnArchive;
    private readonly Control[] _workflowButtons = [];

    private readonly Panel _banner;
    private readonly Label _lblBanner;
    private readonly SecondaryButton _btnRetry;

    private readonly DataGridView _grid;
    private readonly Label _lblEmptyState;
    private readonly BufferedPanel _footerPanel;
    private readonly Label _lblFooter;

    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("PropertyCode", 122, 90f),
        new("PropertyName", 168, 152f),
        new("PropertyType", 106, 86f),
        new("Address", 180, 168f),
        new("AssignedAgent", 136, 108f),
        new("Price", 122, 104f),
        new("ListingStatus", 154, 114f),
        new("UpdatedAt", 132, 92f),
    ];

    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingGrid;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;

    private bool IsAdmin => _controller.IsAdmin;

    public PropertiesView(CrmApiClient api)
        : this(new PropertiesController(api))
    {
    }

    public PropertiesView(PropertiesController controller)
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

            _pageTitle = new PageTitle
            {
                Title = "Properties",
            };
            UpdateSubtitle();

        if (IsAdmin)
        {
            _btnAdd = new PrimaryButton
            {
                Text = "Add Property",
                Glyph = Glyphs.Add,
            };
            _btnAdd.Click += async (_, _) => await AddPropertyAsync();
        }

        _card = new CardPanel
        {
            Title = IsAdmin ? "Property Portfolio" : "Available Listings",
            Subtitle = IsAdmin
                ? "Select a listing to manage review, approval, publication, or details. Double-click any row for details."
                : "Approved and published properties available for your company. Double-click any row for full details.",
        };

        _txtSearch = new TextBox
        {
            PlaceholderText = "Search code, name, type, address, or agent...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtSearch.TextChanged += (_, _) => ApplyFilter();

        _cmbFilterStatus = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        PopulateStatusFilterOptions();
        _cmbFilterStatus.SelectedIndex = 0;
        GridStyler.ConfigureAutoDropDownWidth(_cmbFilterStatus, this);
        _cmbFilterStatus.SelectedIndexChanged += async (_, _) => await LoadPropertiesAsync();

        _btnRefresh = new SecondaryButton
        {
            Text = "Refresh",
            Glyph = Glyphs.Refresh,
        };
        _btnRefresh.Click += async (_, _) => await LoadPropertiesAsync();

        _btnDetails = new SecondaryButton
        {
            Text = "View Details",
            Enabled = false,
        };
        _btnDetails.Click += (_, _) => ViewSelectedPropertyDetails();

        if (IsAdmin)
        {
            _btnEdit = new SecondaryButton
            {
                Text = "Edit",
                Glyph = Glyphs.Edit,
                Enabled = false,
            };
            _btnEdit.Click += async (_, _) => await EditSelectedPropertyAsync();

            _workflowPanel = new BufferedPanel
            {
                BackColor = Theme.White,
                Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
            };
            _workflowPanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _workflowPanel);

            _lblWorkflowHint = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                BackColor = Theme.SurfaceSubtle,
                ForeColor = Theme.TextSecondary,
                Text = "Select a listing to manage review, publication, or archival.",
                TextAlign = ContentAlignment.MiddleLeft,
            };

            _btnSubmitReview = new SecondaryButton { Text = "Submit for Review", Enabled = false };
            _btnSubmitReview.Click += async (_, _) => await SubmitSelectedForReviewAsync();

            _btnApprove = new SecondaryButton { Text = "Approve", Enabled = false };
            _btnApprove.Click += async (_, _) => await ApproveSelectedAsync();

            _btnReject = new SecondaryButton { Text = "Reject", Danger = true, Enabled = false };
            _btnReject.Click += async (_, _) => await RejectSelectedAsync();

            _btnPublish = new SecondaryButton { Text = "Publish", Enabled = false };
            _btnPublish.Click += async (_, _) => await PublishSelectedAsync();

            _btnUnpublish = new SecondaryButton { Text = "Unpublish", Enabled = false };
            _btnUnpublish.Click += async (_, _) => await UnpublishSelectedAsync();

            _btnArchive = new SecondaryButton { Text = "Archive", Danger = true, Enabled = false };
            _btnArchive.Click += async (_, _) => await ArchiveSelectedAsync();

            _workflowButtons =
            [
                _btnSubmitReview,
                _btnApprove,
                _btnReject,
                _btnPublish,
                _btnUnpublish,
                _btnArchive,
            ];

            _workflowPanel.Controls.Add(_lblWorkflowHint);
            _workflowPanel.Controls.AddRange(_workflowButtons);
        }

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
        _btnRetry.Click += async (_, _) => await LoadPropertiesAsync();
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
                ViewSelectedPropertyDetails();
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
            AutoEllipsis = true,
            UseMnemonic = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _footerPanel.Controls.Add(_lblFooter);

        _card.Controls.AddRange(
        [
            _txtSearch,
            _cmbFilterStatus,
            _btnRefresh,
            _btnDetails,
        ]);

        if (_btnEdit is not null)
        {
            _card.Controls.Add(_btnEdit);
        }

        if (_workflowPanel is not null)
        {
            _card.Controls.Add(_workflowPanel);
        }

        _card.Controls.AddRange(
        [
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
        _isInitialized = true;
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private void PopulateStatusFilterOptions()
    {
        _cmbFilterStatus.Items.Clear();

        foreach (var option in _controller.GetStatusFilterOptions())
        {
            _cmbFilterStatus.Items.Add(option);
        }
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyCode",
            HeaderText = "Code",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyName",
            HeaderText = "Property Name",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyType",
            HeaderText = "Type",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Address",
            HeaderText = "Address",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "AssignedAgent",
            HeaderText = "Assigned Agent",
        });
        var priceCol = new DataGridViewTextBoxColumn
        {
            Name = "Price",
            HeaderText = "Price (₱)",
        };
        GridStyler.AlignRight(priceCol);
        _grid.Columns.Add(priceCol);
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "ListingStatus",
            HeaderText = "Status",
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "UpdatedAt",
            HeaderText = "Updated",
        });

        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "ListingStatus")
        {
            return;
        }

        string displayLabel = e.Value as string ?? "Unknown";
        GridStyler.PaintBadgeCell(_grid, this, e, displayLabel);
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
            await LoadPropertiesAsync();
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

            if (_btnAdd is not null)
            {
                int addBtnW = GridStyler.MeasureButtonWidth(this, _btnAdd, 148);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(64));
                _btnAdd.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(8), addBtnW, this.Px(40));
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));
            }

            int cardTop = _pageTitle.Bottom + this.Px(14);
            int provisionalCardH = Math.Max(this.Px(340), hostHeight - cardTop - pad);
            _card.Bounds = new Rectangle(pad, cardTop, width, provisionalCardH);

            var bodyFont = Theme.GetFont(ThemeFont.Body, this);
            _txtSearch.Font = bodyFont;
            _cmbFilterStatus.Font = bodyFont;
            _lblBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblEmptyState.Font = bodyFont;
            _lblFooter.Font = Theme.GetFont(ThemeFont.Small, this);
            if (_lblWorkflowHint is not null)
            {
                _lblWorkflowHint.Font = Theme.GetFont(ThemeFont.Small, this);
            }

            GridStyler.Apply(_grid, this);

            var area = _card.DisplayRectangle;
            int gap = this.Px(GridStyler.ToolbarGap);
            int rowGap = this.Px(GridStyler.ToolbarRowGap);
            int sectionGap = this.Px(GridStyler.SectionGap);
            int ctrlH = this.Px(GridStyler.ControlHeight);
            int btnH = this.Px(GridStyler.ToolbarButtonHeight);

            int filterW = this.Px(168);
            int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);
            int detailsW = GridStyler.MeasureButtonWidth(this, _btnDetails, 112);
            int editW = _btnEdit is not null ? GridStyler.MeasureButtonWidth(this, _btnEdit, 84) : 0;
            int buttonsTotalW = filterW + gap + refreshW + gap + detailsW + (editW > 0 ? gap + editW : 0);

            int toolbarY = area.Top;
            int minSearchW = this.Px(210);
            int nextY;

            if (area.Width - buttonsTotalW - gap >= minSearchW)
            {
                int rightCursor = area.Right;
                if (_btnEdit is not null)
                {
                    _btnEdit.Bounds = new Rectangle(rightCursor - editW, toolbarY, editW, btnH);
                    rightCursor = _btnEdit.Left - gap;
                }

                _btnDetails.Bounds = new Rectangle(rightCursor - detailsW, toolbarY, detailsW, btnH);
                rightCursor = _btnDetails.Left - gap;

                _btnRefresh.Bounds = new Rectangle(rightCursor - refreshW, toolbarY, refreshW, btnH);
                rightCursor = _btnRefresh.Left - gap;

                _cmbFilterStatus.Bounds = new Rectangle(rightCursor - filterW, toolbarY + (btnH - ctrlH) / 2, filterW, ctrlH);
                int searchW = Math.Max(minSearchW, _cmbFilterStatus.Left - gap - area.Left);
                _txtSearch.Bounds = new Rectangle(area.Left, toolbarY + (btnH - ctrlH) / 2, searchW, ctrlH);

                nextY = toolbarY + btnH + sectionGap;
            }
            else
            {
                int searchW = Math.Max(this.Px(140), area.Width - filterW - gap);
                _txtSearch.Bounds = new Rectangle(area.Left, toolbarY + (btnH - ctrlH) / 2, searchW, ctrlH);
                _cmbFilterStatus.Bounds = new Rectangle(_txtSearch.Right + gap, toolbarY + (btnH - ctrlH) / 2, filterW, ctrlH);

                int row2Y = toolbarY + btnH + rowGap;
                int rightCursor = area.Right;
                if (_btnEdit is not null)
                {
                    _btnEdit.Bounds = new Rectangle(rightCursor - editW, row2Y, editW, btnH);
                    rightCursor = _btnEdit.Left - gap;
                }

                _btnDetails.Bounds = new Rectangle(rightCursor - detailsW, row2Y, detailsW, btnH);
                rightCursor = _btnDetails.Left - gap;

                _btnRefresh.Bounds = new Rectangle(rightCursor - refreshW, row2Y, refreshW, btnH);
                nextY = row2Y + btnH + sectionGap;
            }

            if (_workflowPanel is not null)
            {
                int workflowH = LayoutWorkflowPanel(area.Width);
                _workflowPanel.Bounds = new Rectangle(area.Left, nextY, area.Width, workflowH);
                nextY = _workflowPanel.Bottom + sectionGap;
            }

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
            _lblEmptyState.Bounds = new Rectangle(_grid.Left + this.Px(16), emptyTop, Math.Max(this.Px(120), _grid.Width - this.Px(32)), emptyH);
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

    private int LayoutWorkflowPanel(int panelWidth)
    {
        int padX = this.Px(GridStyler.ActionStripPadX);
        int padY = this.Px(GridStyler.ActionStripPadY);
        int btnH = this.Px(GridStyler.ActionButtonHeight);
        int btnGap = this.Px(GridStyler.ActionButtonGap);

        int innerWidth = Math.Max(this.Px(240), panelWidth - padX * 2);

        if (_lblWorkflowHint is not null)
        {
            _lblWorkflowHint.Bounds = new Rectangle(padX, padY, innerWidth, this.Px(20));
        }

        int curX = padX;
        int curY = padY + this.Px(26);

        for (int i = 0; i < _workflowButtons.Length; i++)
        {
            var button = _workflowButtons[i];
            int bw = GridStyler.MeasureButtonWidth(this, button, 86);

            if (curX > padX && curX + bw > panelWidth - padX)
            {
                curX = padX;
                curY += btnH + btnGap;
            }

            button.Bounds = new Rectangle(curX, curY, bw, btnH);
            curX += bw + btnGap;
        }

        return curY + btnH + padY;
    }

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    private string? GetSelectedApiStatusFilter() =>
        (_cmbFilterStatus.SelectedItem as PropertyStatusFilterOption)?.ApiValue;

    public async Task LoadPropertiesAsync(int? selectPropertyIdAfterLoad = null, bool clearSelection = false)
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateActionState();
        _lblFooter.Text = "Loading properties from API...";
        UpdateEmptyStateOverlay();

        try
        {
            var result = await _controller.LoadPropertiesAsync(GetSelectedApiStatusFilter(), _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded)
            {
                HideBanner();
                ApplyFilter(selectPropertyIdAfterLoad, clearSelection);
            }
            else
            {
                ApplyFilter(clearSelection: true);
                ShowBanner(result.ErrorMessage ?? "Unable to load properties.", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
                UpdateEmptyStateOverlay();
            }
        }
    }

    private void ApplyFilter(int? selectPropertyIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetSelectedId = clearSelection ? null : (selectPropertyIdAfterLoad ?? GetSelectedProperty()?.PropertyId);
        var list = _controller.FilterProperties(_txtSearch.Text);

        _isBindingGrid = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                DateTime displayTimestamp = item.UpdatedAt ?? item.CreatedAt;
                string formattedDate = FormatLocalShortDate(displayTimestamp);

                int idx = _grid.Rows.Add(
                    item.PropertyCode,
                    item.PropertyName,
                    item.PropertyType,
                    item.Address,
                    _controller.ResolveAgentGridDisplay(item.AssignedAgentUserId),
                    Formatters.Currency(item.Price),
                    PropertyListingStatuses.ToDisplayLabel(item.ListingStatus),
                    formattedDate);

                _grid.Rows[idx].Tag = item;
                if (targetSelectedId.HasValue && item.PropertyId == targetSelectedId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _grid.ResumeLayout();

            if (rowToSelect >= 0)
            {
                _grid.ClearSelection();
                _grid.Rows[rowToSelect].Selected = true;
                _grid.CurrentCell = _grid.Rows[rowToSelect].Cells[0];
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

        UpdateActionState();
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
        UpdateEmptyStateOverlay();

        string? filterLabel = GetSelectedApiStatusFilter() is not null
            ? (_cmbFilterStatus.SelectedItem as PropertyStatusFilterOption)?.Label
            : null;

        _lblFooter.Text = _controller.BuildFooterMessage(list.Count, filterLabel);
    }

    private void UpdateEmptyStateOverlay()
    {
        if (_grid.Rows.Count > 0)
        {
            _lblEmptyState.Visible = false;
            return;
        }

        _lblEmptyState.Text = _controller.BuildEmptyStateMessage(
            _isLoading,
            GetSelectedApiStatusFilter() is not null);
        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private static string FormatLocalShortDate(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return utc.ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture);
    }

    private PropertyDto? GetSelectedProperty() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as PropertyDto : null;

    private void UpdateActionState()
    {
        var state = _controller.EvaluateActionState(GetSelectedProperty(), _isLoading || _isMutating);

        _btnRefresh.Enabled = state.CanRefresh;
        _btnRetry.Enabled = state.CanRetry;
        _cmbFilterStatus.Enabled = state.CanChangeStatusFilter;
        _btnDetails.Enabled = state.CanViewDetails;

        if (!IsAdmin)
        {
            return;
        }

        if (_btnAdd is not null) _btnAdd.Enabled = state.CanAdd;
        if (_btnEdit is not null) _btnEdit.Enabled = state.CanEdit;
        if (_btnSubmitReview is not null) _btnSubmitReview.Enabled = state.CanSubmitForReview;
        if (_btnApprove is not null) _btnApprove.Enabled = state.CanApprove;
        if (_btnReject is not null) _btnReject.Enabled = state.CanReject;
        if (_btnPublish is not null) _btnPublish.Enabled = state.CanPublish;
        if (_btnUnpublish is not null) _btnUnpublish.Enabled = state.CanUnpublish;
        if (_btnArchive is not null) _btnArchive.Enabled = state.CanArchive;
        if (_lblWorkflowHint is not null) _lblWorkflowHint.Text = state.WorkflowHint;
    }

    private void ViewSelectedPropertyDetails()
    {
        var selected = GetSelectedProperty();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new PropertyDetailsDialog(_controller, selected);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed &&
            _controller.IsAuthenticated &&
            dialog.CurrentProperty.PropertyId == selected.PropertyId &&
            _controller.ReplaceCachedProperty(dialog.CurrentProperty))
        {
            // Keep cached row fresh if details dialog fetched newer metadata from the server.
            ApplyFilter(selectPropertyIdAfterLoad: selected.PropertyId);
        }
    }

    private async Task AddPropertyAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        using var dialog = new PropertyEditorDialog(_controller, existing: null, eligibleAgents: _controller.Agents);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var created = dialog.SavedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: created?.PropertyId);
            if (!_controller.HasLoadError && created is not null)
            {
                ShowBanner($"Property '{created.PropertyCode} — {created.PropertyName}' created as Draft.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedPropertyAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedProperty();
        if (selected is null || !PropertyListingStatuses.CanEdit(selected.ListingStatus))
        {
            return;
        }

        using var dialog = new PropertyEditorDialog(
            _controller,
            existing: selected,
            eligibleAgents: _controller.Agents,
            currentAssignedAgentLabel: _controller.ResolveAgentEditorLabel(selected.AssignedAgentUserId));

        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.SavedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_controller.HasLoadError && updated is not null)
            {
                ShowBanner($"Updated '{updated.PropertyCode}' (Status: {PropertyListingStatuses.ToDisplayLabel(updated.ListingStatus)}).", BannerKind.Success, showRetry: false);
            }
        }
    }

    private Task SubmitSelectedForReviewAsync() =>
        ExecuteWorkflowTransitionAsync(
            action: PropertyWorkflowAction.SubmitForReview,
            buildConfirmationRequest: p => new WorkflowConfirmationRequest
            {
                WindowTitle = "Submit Listing for Review",
                HeaderTitle = "Submit Property for Review",
                HeaderSubtitle = $"{p.PropertyCode} — {p.PropertyName}",
                BadgeText = p.ListingStatus,
                SummaryTitle = "Property Listing Summary",
                SummarySubtitle = "Verify listing details before submitting for administrative review.",
                Rows = BuildPropertyConfirmationRows(p),
                ImpactMessage = "Submitting moves this listing to PendingReview, locks edits while under review, and clears any prior rejection notes.",
                ConfirmButtonText = "Yes, Submit",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Standard,
                DangerConfirmButton = false,
            },
            progressMessage: "Submitting property for review...",
            clearSelectionOnSuccess: false);

    private async Task ApproveSelectedAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedProperty();
        if (selected is null || !PropertyListingStatuses.CanReview(selected.ListingStatus))
        {
            return;
        }

        using var dialog = new PropertyReviewDialog(_controller, selected, PropertyReviewMode.Approve);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_controller.HasLoadError && updated is not null)
            {
                ShowBanner($"Approved property '{updated.PropertyCode}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task RejectSelectedAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedProperty();
        if (selected is null || !PropertyListingStatuses.CanReview(selected.ListingStatus))
        {
            return;
        }

        using var dialog = new PropertyReviewDialog(_controller, selected, PropertyReviewMode.Reject);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_controller.HasLoadError && updated is not null)
            {
                ShowBanner($"Rejected property '{updated.PropertyCode}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private Task PublishSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            action: PropertyWorkflowAction.Publish,
            buildConfirmationRequest: p => new WorkflowConfirmationRequest
            {
                WindowTitle = "Publish Property Listing",
                HeaderTitle = "Publish Property Listing",
                HeaderSubtitle = $"{p.PropertyCode} — {p.PropertyName}",
                BadgeText = p.ListingStatus,
                SummaryTitle = "Property Listing Summary",
                SummarySubtitle = "Verify listing details before making this property live.",
                Rows = BuildPropertyConfirmationRows(p),
                ImpactMessage = "Publishing makes this listing live (Published) for company agents. While Published, direct edits are blocked until unpublished.",
                ConfirmButtonText = "Yes, Publish",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Standard,
                DangerConfirmButton = false,
            },
            progressMessage: "Publishing property listing...",
            clearSelectionOnSuccess: false);

    private Task UnpublishSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            action: PropertyWorkflowAction.Unpublish,
            buildConfirmationRequest: p => new WorkflowConfirmationRequest
            {
                WindowTitle = "Confirm Unpublish Property",
                HeaderTitle = "Unpublish Property Listing",
                HeaderSubtitle = $"{p.PropertyCode} — {p.PropertyName}",
                BadgeText = p.ListingStatus,
                SummaryTitle = "Property Listing Summary",
                SummarySubtitle = "Verify listing details before removing from Published listings.",
                Rows = BuildPropertyConfirmationRows(p),
                ImpactMessage = "Once unpublished, this property will no longer be visible as a Published listing. This action is blocked if active open/won sales opportunities, submitted offers, or scheduled/confirmed viewing appointments exist.",
                ConfirmButtonText = "Yes, Unpublish",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Warning,
                DangerConfirmButton = true,
            },
            progressMessage: "Unpublishing property listing...",
            clearSelectionOnSuccess: false);

    private Task ArchiveSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            action: PropertyWorkflowAction.Archive,
            buildConfirmationRequest: p => new WorkflowConfirmationRequest
            {
                WindowTitle = "Confirm Archive Property",
                HeaderTitle = "Archive Property Listing",
                HeaderSubtitle = $"{p.PropertyCode} — {p.PropertyName}",
                BadgeText = p.ListingStatus,
                SummaryTitle = "Property Listing Summary",
                SummarySubtitle = "Verify listing details before archiving this property.",
                Rows = BuildPropertyConfirmationRows(p),
                ImpactMessage = "Archiving deactivates this property and removes it from active portfolio listings (if Published, it becomes Unpublished). This action is blocked if active sales opportunities, submitted offers, or scheduled/confirmed viewing appointments reference it.",
                ConfirmButtonText = "Yes, Archive",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Warning,
                DangerConfirmButton = true,
            },
            progressMessage: "Archiving property listing...",
            clearSelectionOnSuccess: true);

    private static IReadOnlyList<(string Caption, string Value, UiValueKind Kind)> BuildPropertyConfirmationRows(PropertyDto property) =>
    [
        ("Property", $"{property.PropertyCode} — {property.PropertyName}", UiValueKind.Text),
        ("Type", string.IsNullOrWhiteSpace(property.PropertyType) ? "—" : property.PropertyType, UiValueKind.Text),
        ("Listing Price", Formatters.CurrencyExact(property.Price), UiValueKind.Numeric),
        ("Current Status", property.ListingStatus, UiValueKind.Text),
    ];

    private async Task ExecuteWorkflowTransitionAsync(
        PropertyWorkflowAction action,
        Func<PropertyDto, WorkflowConfirmationRequest> buildConfirmationRequest,
        string progressMessage,
        bool clearSelectionOnSuccess)
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedProperty();
        if (selected is null || !_controller.CanExecuteWorkflowAction(selected, action))
        {
            return;
        }

        if (!WorkflowConfirmationDialog.Confirm(FindForm(), buildConfirmationRequest(selected)) || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateActionState();
        ShowBanner(progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await _controller.ExecuteWorkflowActionAsync(selected, action, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded && result.UpdatedProperty is not null)
            {
                _isMutating = false;
                await LoadPropertiesAsync(
                    selectPropertyIdAfterLoad: clearSelectionOnSuccess ? null : result.UpdatedProperty.PropertyId,
                    clearSelection: clearSelectionOnSuccess);

                if (!IsDisposed && !_controller.HasLoadError && !string.IsNullOrWhiteSpace(result.SuccessMessage))
                {
                    ShowBanner(result.SuccessMessage, BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                ShowBanner(result.ErrorMessage ?? "Property workflow action failed.", BannerKind.Error, showRetry: true);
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
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Properties view backed by RealEstate.api
/// (/companies/{companyId}/databases/{companyDatabaseId}/properties).
/// </summary>
public sealed class PropertiesView : UserControl
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record StatusFilterOption(string Label, string? ApiValue)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();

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
    private readonly Label _lblFooter;

    private List<PropertyDto> _allProperties = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingGrid;
    private bool _hasLoadError;

    private bool IsAdmin => _api.Session.IsAdmin;

    public PropertiesView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;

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
                BackColor = Theme.Ivory,
                Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
            };
            _workflowPanel.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Border);
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, _workflowPanel.Width - 1), Math.Max(0, _workflowPanel.Height - 1));
            };

            _lblWorkflowHint = new Label
            {
                AutoSize = false,
                BackColor = Theme.Ivory,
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

        _lblFooter = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };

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
            _lblFooter,
        ]);

        Controls.Add(_pageTitle);
        if (_btnAdd is not null)
        {
            Controls.Add(_btnAdd);
        }

        Controls.Add(_card);
    }

    private void PopulateStatusFilterOptions()
    {
        _cmbFilterStatus.Items.Clear();

        if (IsAdmin)
        {
            _cmbFilterStatus.Items.AddRange(
            [
                new StatusFilterOption("All Statuses", null),
                new StatusFilterOption("Draft", PropertyListingStatuses.Draft),
                new StatusFilterOption("Pending Review", PropertyListingStatuses.PendingReview),
                new StatusFilterOption("Approved", PropertyListingStatuses.Approved),
                new StatusFilterOption("Rejected", PropertyListingStatuses.Rejected),
                new StatusFilterOption("Published", PropertyListingStatuses.Published),
                new StatusFilterOption("Unpublished", PropertyListingStatuses.Unpublished),
            ]);
        }
        else
        {
            _cmbFilterStatus.Items.AddRange(
            [
                new StatusFilterOption("All Available", null),
                new StatusFilterOption("Approved", PropertyListingStatuses.Approved),
                new StatusFilterOption("Published", PropertyListingStatuses.Published),
            ]);
        }
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyCode",
            HeaderText = "Code",
            MinimumWidth = 95,
            FillWeight = 78,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyName",
            HeaderText = "Property Name",
            MinimumWidth = 150,
            FillWeight = 140,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PropertyType",
            HeaderText = "Type",
            MinimumWidth = 100,
            FillWeight = 82,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Address",
            HeaderText = "Address",
            MinimumWidth = 150,
            FillWeight = 148,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "AssignedAgent",
            HeaderText = "Assigned Agent",
            MinimumWidth = 120,
            FillWeight = 100,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Price",
            HeaderText = "Price (₱)",
            MinimumWidth = 115,
            FillWeight = 90,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleRight,
            },
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "ListingStatus",
            HeaderText = "Status",
            MinimumWidth = 132,
            FillWeight = 95,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "UpdatedAt",
            HeaderText = "Updated",
            MinimumWidth = 110,
            FillWeight = 82,
        });

        foreach (DataGridViewColumn col in _grid.Columns)
        {
            col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        }
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "ListingStatus")
        {
            return;
        }

        e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);

        string displayLabel = e.Value as string ?? "Unknown";
        int centerY = e.CellBounds.Top + e.CellBounds.Height / 2;
        Badge.Draw(e.Graphics, this, displayLabel, e.CellBounds.Left + this.Px(8), centerY, alignRight: false);

        e.Handled = true;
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
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(Theme.Spacing.Page);
        int width = Math.Max(this.Px(520), ClientSize.Width - pad * 2);

        if (_btnAdd is not null)
        {
            int addBtnW = this.Px(156);
            int addBtnH = this.Px(40);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(64));
            _btnAdd.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(8), addBtnW, addBtnH);
        }
        else
        {
            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(64));
        }

        int cardTop = _pageTitle.Bottom + this.Px(14);
        int cardHeight = Math.Max(this.Px(280), ClientSize.Height - cardTop - pad);
        _card.Bounds = new Rectangle(pad, cardTop, width, cardHeight);

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        _txtSearch.Font = bodyFont;
        _cmbFilterStatus.Font = bodyFont;
        _lblBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblEmptyState.Font = Theme.GetFont(ThemeFont.Body, this);
        _lblFooter.Font = Theme.GetFont(ThemeFont.Small, this);
        if (_lblWorkflowHint is not null)
        {
            _lblWorkflowHint.Font = Theme.GetFont(ThemeFont.Small, this);
        }

        GridStyler.Apply(_grid, this);

        var area = _card.DisplayRectangle;
        int gap = this.Px(8);
        int btnH = this.Px(34);

        int filterW = this.Px(148);
        int refreshW = this.Px(98);
        int detailsW = this.Px(118);
        int editW = _btnEdit is not null ? this.Px(84) : 0;
        int buttonsTotalW = filterW + gap + refreshW + gap + detailsW + (editW > 0 ? gap + editW : 0);

        int toolbarY = area.Top;
        int minSearchW = this.Px(190);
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

            _cmbFilterStatus.Bounds = new Rectangle(rightCursor - filterW, toolbarY + this.Px(2), filterW, this.Px(30));
            int searchW = Math.Max(minSearchW, _cmbFilterStatus.Left - gap - area.Left);
            _txtSearch.Bounds = new Rectangle(area.Left, toolbarY + this.Px(2), searchW, this.Px(30));

            nextY = toolbarY + btnH + this.Px(10);
        }
        else
        {
            int searchW = Math.Max(this.Px(140), area.Width - filterW - gap);
            _txtSearch.Bounds = new Rectangle(area.Left, toolbarY + this.Px(2), searchW, this.Px(30));
            _cmbFilterStatus.Bounds = new Rectangle(_txtSearch.Right + gap, toolbarY + this.Px(2), filterW, this.Px(30));

            int row2Y = toolbarY + btnH + this.Px(8);
            int rightCursor = area.Right;
            if (_btnEdit is not null)
            {
                _btnEdit.Bounds = new Rectangle(rightCursor - editW, row2Y, editW, btnH);
                rightCursor = _btnEdit.Left - gap;
            }

            _btnDetails.Bounds = new Rectangle(rightCursor - detailsW, row2Y, detailsW, btnH);
            rightCursor = _btnDetails.Left - gap;

            _btnRefresh.Bounds = new Rectangle(rightCursor - refreshW, row2Y, refreshW, btnH);
            nextY = row2Y + btnH + this.Px(10);
        }

        if (_workflowPanel is not null)
        {
            int workflowH = LayoutWorkflowPanel(area.Width);
            _workflowPanel.Bounds = new Rectangle(area.Left, nextY, area.Width, workflowH);
            nextY = _workflowPanel.Bottom + this.Px(10);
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

            nextY = _banner.Bottom + this.Px(10);
        }

        int footerH = this.Px(24);
        int gridHeight = Math.Max(this.Px(90), area.Bottom - nextY - footerH - this.Px(4));
        _grid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridHeight);
        _lblFooter.Bounds = new Rectangle(area.Left, _grid.Bottom + this.Px(4), area.Width, footerH);

        int emptyTop = _grid.Top + _grid.ColumnHeadersHeight + this.Px(8);
        int emptyH = Math.Max(this.Px(40), _grid.Bottom - emptyTop - this.Px(8));
        _lblEmptyState.Bounds = new Rectangle(_grid.Left + this.Px(16), emptyTop, Math.Max(this.Px(120), _grid.Width - this.Px(32)), emptyH);
        if (_lblEmptyState.Visible)
        {
            _lblEmptyState.BringToFront();
        }
    }

    private int LayoutWorkflowPanel(int panelWidth)
    {
        int padX = this.Px(12);
        int padY = this.Px(10);
        int btnH = this.Px(32);
        int btnGap = this.Px(8);

        int innerWidth = Math.Max(this.Px(240), panelWidth - padX * 2);

        if (_lblWorkflowHint is not null)
        {
            _lblWorkflowHint.Bounds = new Rectangle(padX, padY, innerWidth, this.Px(20));
        }

        int curX = padX;
        int curY = padY + this.Px(26);

        ReadOnlySpan<int> buttonWidths =
        [
            this.Px(148), // Submit for Review
            this.Px(96),  // Approve
            this.Px(88),  // Reject
            this.Px(92),  // Publish
            this.Px(104), // Unpublish
            this.Px(92),  // Archive
        ];

        for (int i = 0; i < _workflowButtons.Length; i++)
        {
            var button = _workflowButtons[i];
            int bw = i < buttonWidths.Length ? buttonWidths[i] : this.Px(100);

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
            ? "Administrator portfolio & listing workflow"
            : "Approved & published property listings";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scopeText}";
    }

    private string? GetSelectedApiStatusFilter() =>
        (_cmbFilterStatus.SelectedItem as StatusFilterOption)?.ApiValue;

    public async Task LoadPropertiesAsync(int? selectPropertyIdAfterLoad = null, bool clearSelection = false)
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        _hasLoadError = false;
        UpdateActionState();
        _lblFooter.Text = "Loading properties from API...";
        UpdateEmptyStateOverlay();

        try
        {
            string? selectedStatus = GetSelectedApiStatusFilter();
            var propertiesTask = _api.GetPropertiesAsync(listingStatus: selectedStatus, propertyType: null, _viewCts.Token);
            var agentsTask = TryLoadAgentDirectorySafeAsync(_viewCts.Token);

            await Task.WhenAll(propertiesTask, agentsTask);

            if (IsDisposed)
            {
                return;
            }

            _allProperties = propertiesTask.Result;
            var loadedAgents = agentsTask.Result;
            if (loadedAgents is not null)
            {
                _agents = loadedAgents;
                _agentLookup = loadedAgents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            _hasLoadError = false;
            HideBanner();
            ApplyFilter(selectPropertyIdAfterLoad, clearSelection);
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while loading; ignore cancellation.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                _allProperties = [];
                _hasLoadError = true;
                ApplyFilter(clearSelection: true);
                ShowBanner(ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _allProperties = [];
                _hasLoadError = true;
                ApplyFilter(clearSelection: true);
                ShowBanner($"Unexpected error while loading properties: {ex.Message}", BannerKind.Error, showRetry: true);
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
            // Agent directory enrichment is best-effort and must not block viewing properties.
            return null;
        }
    }

    private void ApplyFilter(int? selectPropertyIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetSelectedId = clearSelection ? null : (selectPropertyIdAfterLoad ?? GetSelectedProperty()?.PropertyId);
        string query = _txtSearch.Text.Trim();

        IEnumerable<PropertyDto> filtered = _allProperties;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(p =>
                p.PropertyCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.PropertyName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.PropertyType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Address.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(p.Description) && p.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                ResolveAgentGridDisplay(p.AssignedAgentUserId).Contains(query, StringComparison.OrdinalIgnoreCase));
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
                DateTime displayTimestamp = item.UpdatedAt ?? item.CreatedAt;
                string formattedDate = FormatLocalShortDate(displayTimestamp);

                int idx = _grid.Rows.Add(
                    item.PropertyCode,
                    item.PropertyName,
                    item.PropertyType,
                    item.Address,
                    ResolveAgentGridDisplay(item.AssignedAgentUserId),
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
        UpdateEmptyStateOverlay();

        string? filterLabel = GetSelectedApiStatusFilter() is not null
            ? (_cmbFilterStatus.SelectedItem as StatusFilterOption)?.Label
            : null;

        if (_hasLoadError)
        {
            _lblFooter.Text = "Unable to load properties.";
        }
        else if (_allProperties.Count == list.Count)
        {
            _lblFooter.Text = filterLabel is null
                ? $"Showing {list.Count} active property record(s)."
                : $"Showing {list.Count} active property record(s) in '{filterLabel}'.";
        }
        else
        {
            _lblFooter.Text = $"Showing {list.Count} of {_allProperties.Count} loaded property record(s).";
        }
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
            _lblEmptyState.Text = "Loading properties...";
        }
        else if (_hasLoadError)
        {
            _lblEmptyState.Text = "Unable to load properties. Use Retry above to try again.";
        }
        else if (_allProperties.Count == 0)
        {
            if (GetSelectedApiStatusFilter() is not null)
            {
                _lblEmptyState.Text = "No active properties match the selected listing status filter.";
            }
            else
            {
                _lblEmptyState.Text = IsAdmin
                    ? "No active properties found in this tenant database. Click 'Add Property' to create your first listing."
                    : "No Approved or Published property listings are currently available.";
            }
        }
        else
        {
            _lblEmptyState.Text = "No properties match your search criteria.";
        }

        _lblEmptyState.Visible = true;
        _lblEmptyState.BringToFront();
    }

    private string ResolveAgentGridDisplay(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return "Unassigned";
        }

        if (_agentLookup.TryGetValue(assignedAgentUserId.Trim(), out var agent))
        {
            string name = string.IsNullOrWhiteSpace(agent.FullName) ? agent.Email : agent.FullName;
            return agent.IsActive ? name : $"{name} (Inactive)";
        }

        return "Assigned Agent";
    }

    private string? ResolveAgentEditorLabel(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return null;
        }

        if (_agentLookup.TryGetValue(assignedAgentUserId.Trim(), out var agent))
        {
            string baseLabel = string.IsNullOrWhiteSpace(agent.FullName)
                ? agent.Email
                : string.IsNullOrWhiteSpace(agent.Email)
                    ? agent.FullName
                    : $"{agent.FullName} ({agent.Email})";

            return agent.IsActive ? baseLabel : $"{baseLabel} (Inactive)";
        }

        return null;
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
        var selected = GetSelectedProperty();
        bool hasSelection = selected is not null;
        bool busy = _isLoading || _isMutating;

        _btnRefresh.Enabled = !busy;
        _btnRetry.Enabled = !busy;
        _cmbFilterStatus.Enabled = !busy;
        _btnDetails.Enabled = !busy && hasSelection;

        if (!IsAdmin)
        {
            return;
        }

        if (_btnAdd is not null)
        {
            _btnAdd.Enabled = !busy;
        }

        string? status = selected?.ListingStatus;

        if (_btnEdit is not null)
        {
            _btnEdit.Enabled = !busy && hasSelection && PropertyListingStatuses.CanEdit(status);
        }

        if (_btnSubmitReview is not null)
        {
            _btnSubmitReview.Enabled = !busy && hasSelection && PropertyListingStatuses.CanSubmitForReview(status);
        }

        if (_btnApprove is not null)
        {
            _btnApprove.Enabled = !busy && hasSelection && PropertyListingStatuses.CanReview(status);
        }

        if (_btnReject is not null)
        {
            _btnReject.Enabled = !busy && hasSelection && PropertyListingStatuses.CanReview(status);
        }

        if (_btnPublish is not null)
        {
            _btnPublish.Enabled = !busy && hasSelection && PropertyListingStatuses.CanPublish(status);
        }

        if (_btnUnpublish is not null)
        {
            _btnUnpublish.Enabled = !busy && hasSelection && PropertyListingStatuses.CanUnpublish(status);
        }

        if (_btnArchive is not null)
        {
            _btnArchive.Enabled = !busy && hasSelection;
        }

        if (_lblWorkflowHint is not null)
        {
            _lblWorkflowHint.Text = BuildWorkflowHint(selected);
        }
    }

    private static string BuildWorkflowHint(PropertyDto? selected)
    {
        if (selected is null)
        {
            return "Select a listing to manage review, approval, publication, or archival.";
        }

        if (PropertyListingStatuses.CanSubmitForReview(selected.ListingStatus))
        {
            return string.Equals(selected.ListingStatus, PropertyListingStatuses.Rejected, StringComparison.OrdinalIgnoreCase)
                ? $"{selected.PropertyCode} (Rejected) — update listing details, resubmit for review, or archive."
                : $"{selected.PropertyCode} (Draft) — edit details, submit for review, or archive.";
        }

        if (PropertyListingStatuses.CanReview(selected.ListingStatus))
        {
            return $"{selected.PropertyCode} (Pending Review) — approve or reject this listing. Editing is locked during review.";
        }

        if (PropertyListingStatuses.CanUnpublish(selected.ListingStatus))
        {
            return $"{selected.PropertyCode} (Published) — live to agents; unpublish before editing, or archive.";
        }

        if (string.Equals(selected.ListingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase))
        {
            return $"{selected.PropertyCode} (Approved) — publish to make visible to company agents, edit (resets to Draft), or archive.";
        }

        if (string.Equals(selected.ListingStatus, PropertyListingStatuses.Unpublished, StringComparison.OrdinalIgnoreCase))
        {
            return $"{selected.PropertyCode} (Unpublished) — re-publish directly, edit (resets to Draft), or archive.";
        }

        return $"{selected.PropertyCode} ({PropertyListingStatuses.ToDisplayLabel(selected.ListingStatus)}) — select a permitted action.";
    }

    private void ViewSelectedPropertyDetails()
    {
        var selected = GetSelectedProperty();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new PropertyDetailsDialog(_api, selected, _agentLookup);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated && dialog.CurrentProperty.PropertyId == selected.PropertyId)
        {
            // Keep cached row fresh if details dialog fetched newer metadata from the server.
            int idx = _allProperties.FindIndex(p => p.PropertyId == selected.PropertyId);
            if (idx >= 0)
            {
                _allProperties[idx] = dialog.CurrentProperty;
                ApplyFilter(selectPropertyIdAfterLoad: selected.PropertyId);
            }
        }
    }

    private async Task AddPropertyAsync()
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        using var dialog = new PropertyEditorDialog(_api, existing: null, eligibleAgents: _agents);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var created = dialog.SavedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: created?.PropertyId);
            if (!_hasLoadError && created is not null)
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
            _api,
            existing: selected,
            eligibleAgents: _agents,
            currentAssignedAgentLabel: ResolveAgentEditorLabel(selected.AssignedAgentUserId));

        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.SavedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_hasLoadError && updated is not null)
            {
                ShowBanner($"Updated '{updated.PropertyCode}' (Status: {PropertyListingStatuses.ToDisplayLabel(updated.ListingStatus)}).", BannerKind.Success, showRetry: false);
            }
        }
    }

    private Task SubmitSelectedForReviewAsync() =>
        ExecuteWorkflowTransitionAsync(
            isAllowed: PropertyListingStatuses.CanSubmitForReview,
            confirmTitle: "Submit Listing for Review",
            confirmPrompt: p => $"Submit '{p.PropertyCode} — {p.PropertyName}' for administrative review?",
            confirmIcon: MessageBoxIcon.Question,
            defaultButton: MessageBoxDefaultButton.Button1,
            progressMessage: "Submitting property for review...",
            action: p => _api.SubmitPropertyForReviewAsync(p.PropertyId, _viewCts.Token),
            successMessage: updated => $"Submitted '{updated.PropertyCode}' for review.",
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

        using var dialog = new PropertyReviewDialog(_api, selected, PropertyReviewMode.Approve);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_hasLoadError && updated is not null)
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

        using var dialog = new PropertyReviewDialog(_api, selected, PropertyReviewMode.Reject);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedProperty;
            await LoadPropertiesAsync(selectPropertyIdAfterLoad: updated?.PropertyId ?? selected.PropertyId);
            if (!_hasLoadError && updated is not null)
            {
                ShowBanner($"Rejected property '{updated.PropertyCode}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private Task PublishSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            isAllowed: PropertyListingStatuses.CanPublish,
            confirmTitle: "Publish Property Listing",
            confirmPrompt: p => $"Publish '{p.PropertyCode} — {p.PropertyName}' so it is live for company agents?",
            confirmIcon: MessageBoxIcon.Question,
            defaultButton: MessageBoxDefaultButton.Button1,
            progressMessage: "Publishing property listing...",
            action: p => _api.PublishPropertyAsync(p.PropertyId, _viewCts.Token),
            successMessage: updated => $"Published property '{updated.PropertyCode}'.",
            clearSelectionOnSuccess: false);

    private Task UnpublishSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            isAllowed: PropertyListingStatuses.CanUnpublish,
            confirmTitle: "Confirm Unpublish Property",
            confirmPrompt: p => $"Unpublish '{p.PropertyCode} — {p.PropertyName}'?\n\nOnce unpublished, it will no longer be visible as a Published listing. This is blocked if active open/won sales opportunities, submitted offers, or active viewing appointments exist.",
            confirmIcon: MessageBoxIcon.Warning,
            defaultButton: MessageBoxDefaultButton.Button2,
            progressMessage: "Unpublishing property listing...",
            action: p => _api.UnpublishPropertyAsync(p.PropertyId, _viewCts.Token),
            successMessage: updated => $"Unpublished property '{updated.PropertyCode}'.",
            clearSelectionOnSuccess: false);

    private Task ArchiveSelectedAsync() =>
        ExecuteWorkflowTransitionAsync(
            isAllowed: _ => true,
            confirmTitle: "Confirm Archive Property",
            confirmPrompt: p => $"Archive '{p.PropertyCode} — {p.PropertyName}'?\n\nArchiving deactivates this property and removes it from active portfolio listings. This is blocked if active sales opportunities, submitted offers, or scheduled/confirmed viewing appointments reference it.",
            confirmIcon: MessageBoxIcon.Warning,
            defaultButton: MessageBoxDefaultButton.Button2,
            progressMessage: "Archiving property listing...",
            action: p => _api.ArchivePropertyAsync(p.PropertyId, _viewCts.Token),
            successMessage: updated => $"Archived property '{updated.PropertyCode}'.",
            clearSelectionOnSuccess: true);

    private async Task ExecuteWorkflowTransitionAsync(
        Func<string?, bool> isAllowed,
        string confirmTitle,
        Func<PropertyDto, string> confirmPrompt,
        MessageBoxIcon confirmIcon,
        MessageBoxDefaultButton defaultButton,
        string progressMessage,
        Func<PropertyDto, Task<PropertyDto>> action,
        Func<PropertyDto, string> successMessage,
        bool clearSelectionOnSuccess)
    {
        if (!IsAdmin || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedProperty();
        if (selected is null || !isAllowed(selected.ListingStatus))
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            confirmPrompt(selected),
            confirmTitle,
            MessageBoxButtons.YesNo,
            confirmIcon,
            defaultButton);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateActionState();
        ShowBanner(progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var updated = await action(selected);
            if (IsDisposed)
            {
                return;
            }

            _isMutating = false;
            await LoadPropertiesAsync(
                selectPropertyIdAfterLoad: clearSelectionOnSuccess ? null : updated.PropertyId,
                clearSelection: clearSelectionOnSuccess);

            if (!IsDisposed && !_hasLoadError)
            {
                ShowBanner(successMessage(updated), BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while request was in flight.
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
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

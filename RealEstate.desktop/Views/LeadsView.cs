using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Master-Detail Leads workspace backed by RealEstate.api:
/// Active Leads + 3 child tabs (Buyer Inquiries, Property Submissions, Customer Interactions).
/// </summary>
public sealed class LeadsView : UserControl
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record AgentFilterOption(string DisplayLabel, string? FilterKey, bool UnassignedOnly = false)
    {
        public override string ToString() => DisplayLabel;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _childLoadCts;

    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAddLead;

    // Master Leads card
    private readonly CardPanel _masterCard;
    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbTypeFilter;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly SecondaryButton _btnRefreshLeads;
    private readonly SecondaryButton _btnLeadDetails;
    private readonly SecondaryButton? _btnAssignLead;
    private readonly SecondaryButton? _btnEditLead;
    private readonly SecondaryButton? _btnArchiveLead;

    private readonly Panel _masterBanner;
    private readonly Label _lblMasterBanner;
    private readonly SecondaryButton _btnMasterRetry;
    private readonly DataGridView _leadsGrid;
    private readonly Label _lblMasterEmpty;
    private readonly Label _lblMasterFooter;

    // Detail Child Workspace card (3 Tabs)
    private readonly CardPanel _detailCard;
    private readonly SecondaryButton[] _tabButtons;
    private readonly SecondaryButton _btnChildRefresh;

    private readonly BufferedPanel _childActionPanel;
    private readonly Label _lblChildActionHint;
    private readonly SecondaryButton _btnChildDetails;
    private readonly PrimaryButton? _btnChildAdd;
    private readonly SecondaryButton? _btnChildEdit;
    private readonly SecondaryButton? _btnSubmissionAccept;
    private readonly SecondaryButton? _btnSubmissionReject;
    private readonly SecondaryButton? _btnChildDelete;

    private readonly Panel _childBanner;
    private readonly Label _lblChildBanner;
    private readonly SecondaryButton _btnChildRetry;
    private readonly Label _lblChildNotice;
    private readonly DataGridView _inquiriesGrid;
    private readonly DataGridView _submissionsGrid;
    private readonly DataGridView _interactionsGrid;

    private List<LeadDto> _allLeads = [];
    private List<PropertyDto> _cachedProperties = [];
    private Dictionary<int, PropertyDto> _propertyLookup = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    private List<BuyerInquiryDto> _inquiries = [];
    private List<PropertySubmissionDto> _submissions = [];
    private List<CustomerInteractionDto> _interactions = [];

    private int _activeTab; // 0=Buyer Inquiries, 1=Property Submissions, 2=Customer Interactions
    private int? _loadedChildLeadId;
    private bool _isLoadingLeads;
    private bool _isLoadingChildren;
    private bool _isMutatingLead;
    private bool _isMutatingChild;
    private bool _hasMasterLoadError;
    private bool _hasChildLoadError;
    private bool _isBindingMasterGrid;
    private bool _isBindingChildGrid;
    private bool _isUpdatingAgentFilter;

    private bool IsAdmin => _api.Session.IsAdmin;
    private bool IsAgent => _api.Session.IsAgent;

    public LeadsView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;

        _pageTitle = new PageTitle { Title = "Leads" };
        UpdateSubtitle();

        if (IsAgent)
        {
            _btnAddLead = new PrimaryButton { Text = "Add Lead", Glyph = Glyphs.Add };
            _btnAddLead.Click += async (_, _) => await AddLeadAsync();
        }

        // ---------------- Master Leads Card ----------------
        _masterCard = new CardPanel
        {
            Title = IsAdmin ? "Company Leads Directory" : "My Assigned Leads",
            Subtitle = IsAdmin
                ? "Review active company leads, inspect child records, and assign or reassign eligible Agents. Double-click any row for details."
                : "Create, update, or archive your assigned leads and manage their inquiries, property submissions, and interactions. Double-click for details.",
        };

        _txtSearch = new TextBox
        {
            PlaceholderText = "Search code, client name, email, phone, source, or agent...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtSearch.TextChanged += (_, _) => ApplyLeadFilter();

        _cmbTypeFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbTypeFilter.Items.AddRange(["All Types", LeadTypes.Buyer, LeadTypes.Seller]);
        _cmbTypeFilter.SelectedIndex = 0;
        _cmbTypeFilter.SelectedIndexChanged += (_, _) => ApplyLeadFilter();

        _cmbStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbStatusFilter.Items.Add("All Statuses");
        _cmbStatusFilter.Items.AddRange(LeadStatuses.All);
        _cmbStatusFilter.SelectedIndex = 0;
        _cmbStatusFilter.SelectedIndexChanged += (_, _) => ApplyLeadFilter();

        if (IsAdmin)
        {
            _cmbAgentFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            PopulateAgentFilterOptions();
            _cmbAgentFilter.SelectedIndexChanged += (_, _) =>
            {
                if (!_isUpdatingAgentFilter)
                {
                    ApplyLeadFilter();
                }
            };
        }

        _btnRefreshLeads = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefreshLeads.Click += async (_, _) => await LoadLeadsAsync();

        _btnLeadDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnLeadDetails.Click += (_, _) => ViewSelectedLeadDetails();

        if (IsAdmin)
        {
            _btnAssignLead = new SecondaryButton { Text = "Assign Agent", Glyph = Glyphs.Agents, Enabled = false };
            _btnAssignLead.Click += async (_, _) => await AssignSelectedLeadAsync();
        }

        if (IsAgent)
        {
            _btnEditLead = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnEditLead.Click += async (_, _) => await EditSelectedLeadAsync();

            _btnArchiveLead = new SecondaryButton { Text = "Archive", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnArchiveLead.Click += async (_, _) => await ArchiveSelectedLeadAsync();
        }

        _masterBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        _lblMasterBanner = new Label
        {
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnMasterRetry = new SecondaryButton { Text = "Retry", Visible = false };
        _btnMasterRetry.Click += async (_, _) => await LoadLeadsAsync();
        _masterBanner.Controls.Add(_lblMasterBanner);
        _masterBanner.Controls.Add(_btnMasterRetry);

        _leadsGrid = new DataGridView();
        GridStyler.Apply(_leadsGrid, this);
        BuildLeadsColumns();
        _leadsGrid.SelectionChanged += async (_, _) =>
        {
            if (!_isBindingMasterGrid)
            {
                await OnSelectedLeadChangedAsync();
            }
        };
        _leadsGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0)
            {
                ViewSelectedLeadDetails();
            }
        };
        _leadsGrid.CellPainting += OnLeadsGridCellPainting;

        _lblMasterEmpty = new Label
        {
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
        };

        _lblMasterFooter = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _masterCard.Controls.AddRange(
        [
            _txtSearch,
            _cmbTypeFilter,
            _cmbStatusFilter,
        ]);

        if (_cmbAgentFilter is not null)
        {
            _masterCard.Controls.Add(_cmbAgentFilter);
        }

        _masterCard.Controls.AddRange(
        [
            _btnRefreshLeads,
            _btnLeadDetails,
        ]);

        if (_btnAssignLead is not null)
        {
            _masterCard.Controls.Add(_btnAssignLead);
        }

        if (_btnEditLead is not null)
        {
            _masterCard.Controls.Add(_btnEditLead);
        }

        if (_btnArchiveLead is not null)
        {
            _masterCard.Controls.Add(_btnArchiveLead);
        }

        _masterCard.Controls.AddRange(
        [
            _masterBanner,
            _leadsGrid,
            _lblMasterEmpty,
            _lblMasterFooter,
        ]);

        // ---------------- Detail Workspace Card (3 Child Tabs) ----------------
        _detailCard = new CardPanel
        {
            Title = "Lead Workspace",
            Subtitle = "Select an active lead above to inspect its child records.",
        };

        _tabButtons =
        [
            new SecondaryButton { Text = "Buyer Inquiries" },
            new SecondaryButton { Text = "Property Submissions" },
            new SecondaryButton { Text = "Customer Interactions" },
        ];
        for (int i = 0; i < _tabButtons.Length; i++)
        {
            int tabIndex = i;
            _tabButtons[i].Click += (_, _) => SelectTab(tabIndex);
        }

        _btnChildRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh, Enabled = false };
        _btnChildRefresh.Click += async (_, _) =>
        {
            var lead = GetSelectedLead();
            if (lead is not null)
            {
                await LoadChildrenForLeadAsync(lead, forceReload: true);
            }
        };

        _childActionPanel = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _childActionPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, _childActionPanel.Width - 1), Math.Max(0, _childActionPanel.Height - 1));
        };

        _lblChildActionHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _btnChildDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnChildDetails.Click += (_, _) => ViewSelectedChildDetails();

        _childActionPanel.Controls.Add(_lblChildActionHint);
        _childActionPanel.Controls.Add(_btnChildDetails);

        if (IsAgent)
        {
            _btnChildAdd = new PrimaryButton { Text = "Add Inquiry", Glyph = Glyphs.Add, Enabled = false };
            _btnChildAdd.Click += async (_, _) => await AddChildRecordAsync();

            _btnChildEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnChildEdit.Click += async (_, _) => await EditChildRecordAsync();

            _btnSubmissionAccept = new SecondaryButton { Text = "Accept", Visible = false, Enabled = false };
            _btnSubmissionAccept.Click += async (_, _) => await TransitionSubmissionStatusAsync(PropertySubmissionStatuses.Accepted);

            _btnSubmissionReject = new SecondaryButton { Text = "Reject", Danger = true, Visible = false, Enabled = false };
            _btnSubmissionReject.Click += async (_, _) => await TransitionSubmissionStatusAsync(PropertySubmissionStatuses.Rejected);

            _btnChildDelete = new SecondaryButton { Text = "Delete", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnChildDelete.Click += async (_, _) => await DeleteChildRecordAsync();

            _childActionPanel.Controls.AddRange(
            [
                _btnChildAdd,
                _btnChildEdit,
                _btnSubmissionAccept,
                _btnSubmissionReject,
                _btnChildDelete,
            ]);
        }

        _childBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        _lblChildBanner = new Label
        {
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnChildRetry = new SecondaryButton { Text = "Retry", Visible = false };
        _btnChildRetry.Click += async (_, _) =>
        {
            var lead = GetSelectedLead();
            if (lead is not null)
            {
                await LoadChildrenForLeadAsync(lead, forceReload: true);
            }
        };
        _childBanner.Controls.Add(_lblChildBanner);
        _childBanner.Controls.Add(_btnChildRetry);

        _lblChildNotice = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Select an active lead above to inspect its records.",
        };

        _inquiriesGrid = CreateChildGrid(BuildInquiryColumns);
        _submissionsGrid = CreateChildGrid(BuildSubmissionColumns);
        _submissionsGrid.CellPainting += OnSubmissionsGridCellPainting;
        _interactionsGrid = CreateChildGrid(BuildInteractionColumns);

        _detailCard.Controls.AddRange(_tabButtons);
        _detailCard.Controls.AddRange(
        [
            _btnChildRefresh,
            _childActionPanel,
            _childBanner,
            _inquiriesGrid,
            _submissionsGrid,
            _interactionsGrid,
            _lblChildNotice,
        ]);

        Controls.Add(_pageTitle);
        if (_btnAddLead is not null)
        {
            Controls.Add(_btnAddLead);
        }

        Controls.Add(_masterCard);
        Controls.Add(_detailCard);

        UpdateLeadActionButtons();
        UpdateChildViewState();
    }

    private DataGridView CreateChildGrid(Action<DataGridView> configureColumns)
    {
        var grid = new DataGridView { Visible = false };
        GridStyler.Apply(grid, this);
        configureColumns(grid);
        grid.SelectionChanged += (_, _) =>
        {
            if (!_isBindingChildGrid)
            {
                UpdateChildActionButtons();
                int prevH = _childActionPanel.Height;
                var area = _detailCard.DisplayRectangle;
                if (area.Width > 0 && LayoutChildActionPanel(area.Left, _childActionPanel.Top, area.Width) != prevH)
                {
                    LayoutDetailCard();
                }
            }
        };
        grid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0)
            {
                ViewSelectedChildDetails();
            }
        };
        return grid;
    }

    private void BuildLeadsColumns()
    {
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadCode", HeaderText = "Code", MinimumWidth = 88, FillWeight = 78, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadType", HeaderText = "Type", MinimumWidth = 88, FillWeight = 72, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FullName", HeaderText = "Client Name", MinimumWidth = 135, FillWeight = 122, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Contact", HeaderText = "Email / Phone", MinimumWidth = 145, FillWeight = 140, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", MinimumWidth = 108, FillWeight = 86, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Source", HeaderText = "Source", MinimumWidth = 90, FillWeight = 80, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent", MinimumWidth = 125, FillWeight = 112, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UpdatedAt", HeaderText = "Updated", MinimumWidth = 100, FillWeight = 84, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private static void BuildInquiryColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Linked Property", MinimumWidth = 130, FillWeight = 118, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PreferredType", HeaderText = "Preferred Type", MinimumWidth = 105, FillWeight = 92, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Location", HeaderText = "Preferred Location", MinimumWidth = 125, FillWeight = 118, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Budget", HeaderText = "Budget Range (₱)", MinimumWidth = 130, FillWeight = 120, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Message", HeaderText = "Message", MinimumWidth = 150, FillWeight = 155, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "InquiryDate", HeaderText = "Inquiry Date", MinimumWidth = 120, FillWeight = 102, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private static void BuildSubmissionColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PropertyName", HeaderText = "Property Name", MinimumWidth = 135, FillWeight = 135, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PropertyType", HeaderText = "Type", MinimumWidth = 95, FillWeight = 85, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Address", HeaderText = "Address", MinimumWidth = 145, FillWeight = 145, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "AskingPrice",
            HeaderText = "Asking Price (₱)",
            MinimumWidth = 120,
            FillWeight = 105,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight },
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", MinimumWidth = 110, FillWeight = 88, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "SubmittedAt", HeaderText = "Submitted", MinimumWidth = 120, FillWeight = 102, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private static void BuildInteractionColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "Channel", MinimumWidth = 90, FillWeight = 78, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Date", HeaderText = "Date & Time", MinimumWidth = 125, FillWeight = 105, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Subject", HeaderText = "Subject", MinimumWidth = 120, FillWeight = 115, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes", MinimumWidth = 160, FillWeight = 170, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Outcome", HeaderText = "Outcome", MinimumWidth = 110, FillWeight = 105, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordedBy", HeaderText = "Recorded By", MinimumWidth = 120, FillWeight = 102, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private void OnLeadsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0)
        {
            return;
        }

        string colName = _leadsGrid.Columns[e.ColumnIndex].Name;
        if (colName != "LeadType" && colName != "Status")
        {
            return;
        }

        PaintBadgeCell(e, fallbackLabel: null);
    }

    private void OnSubmissionsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || _submissionsGrid.Columns[e.ColumnIndex].Name != "Status")
        {
            return;
        }

        PaintBadgeCell(e, fallbackLabel: PropertySubmissionStatuses.Pending);
    }

    private void PaintBadgeCell(DataGridViewCellPaintingEventArgs e, string? fallbackLabel)
    {
        if (e.Graphics is null)
        {
            return;
        }

        e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);

        string label = e.Value as string ?? fallbackLabel ?? string.Empty;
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
            await LoadLeadsAsync();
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

        if (_btnAddLead is not null)
        {
            int addBtnW = this.Px(140);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(60));
            _btnAddLead.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(6), addBtnW, this.Px(40));
        }
        else
        {
            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
        }

        int availableVertical = Math.Max(this.Px(430), ClientSize.Height - _pageTitle.Bottom - pad - this.Px(20));
        int masterHeight = Math.Max(this.Px(215), (int)(availableVertical * 0.44));
        int detailHeight = Math.Max(this.Px(215), availableVertical - masterHeight - this.Px(12));

        _masterCard.Bounds = new Rectangle(pad, _pageTitle.Bottom + this.Px(10), width, masterHeight);
        _detailCard.Bounds = new Rectangle(pad, _masterCard.Bottom + this.Px(12), width, detailHeight);

        LayoutMasterCard();
        LayoutDetailCard();
    }

    private void LayoutMasterCard()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _txtSearch.Font = bodyFont;
        _cmbTypeFilter.Font = bodyFont;
        _cmbStatusFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Font = bodyFont;
        }

        _lblMasterBanner.Font = bannerFont;
        _lblMasterEmpty.Font = bodyFont;
        _lblMasterFooter.Font = Theme.GetFont(ThemeFont.Small, this);

        GridStyler.Apply(_leadsGrid, this);
        _leadsGrid.RowTemplate.Height = this.Px(38);
        _leadsGrid.ColumnHeadersHeight = this.Px(34);

        var area = _masterCard.DisplayRectangle;
        int y = area.Top;
        int btnH = this.Px(32);
        int gap = this.Px(6);

        int typeW = this.Px(96);
        int statusW = this.Px(112);
        int agentFilterW = _cmbAgentFilter is not null ? this.Px(162) : 0;
        int filterTotalW = typeW + gap + statusW + (agentFilterW > 0 ? gap + agentFilterW : 0);

        int refreshW = this.Px(92);
        int detailsW = this.Px(114);
        int actionButtonsW = refreshW + gap + detailsW;

        if (_btnAssignLead is not null) actionButtonsW += gap + this.Px(122);
        if (_btnEditLead is not null) actionButtonsW += gap + this.Px(74);
        if (_btnArchiveLead is not null) actionButtonsW += gap + this.Px(90);

        int minSearchW = this.Px(150);
        int nextY;

        if (area.Width - filterTotalW - actionButtonsW - gap * 2 >= minSearchW)
        {
            int right = LayoutMasterActionButtonsRight(area.Right, y, btnH, gap);
            int searchW = Math.Max(minSearchW, right - gap - filterTotalW - area.Left);
            LayoutMasterFilterRow(area.Left, y + this.Px(1), searchW, typeW, statusW, agentFilterW, gap);
            nextY = y + btnH + this.Px(8);
        }
        else
        {
            int searchW = Math.Max(this.Px(120), area.Width - filterTotalW - gap);
            LayoutMasterFilterRow(area.Left, y + this.Px(1), searchW, typeW, statusW, agentFilterW, gap);

            int row2Y = y + btnH + this.Px(6);
            LayoutMasterActionButtonsRight(area.Right, row2Y, btnH, gap);
            nextY = row2Y + btnH + this.Px(8);
        }

        if (_masterBanner.Visible)
        {
            nextY = LayoutBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(22);
        int gridH = Math.Max(this.Px(60), area.Bottom - nextY - footerH - this.Px(4));
        _leadsGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        _lblMasterFooter.Bounds = new Rectangle(area.Left, _leadsGrid.Bottom + this.Px(4), area.Width, footerH);

        int emptyTop = _leadsGrid.Top + _leadsGrid.ColumnHeadersHeight + this.Px(6);
        int emptyH = Math.Max(this.Px(34), _leadsGrid.Bottom - emptyTop - this.Px(6));
        _lblMasterEmpty.Bounds = new Rectangle(_leadsGrid.Left + this.Px(12), emptyTop, Math.Max(this.Px(100), _leadsGrid.Width - this.Px(24)), emptyH);
        if (_lblMasterEmpty.Visible)
        {
            _lblMasterEmpty.BringToFront();
        }
    }

    private void LayoutMasterFilterRow(int left, int y, int searchW, int typeW, int statusW, int agentFilterW, int gap)
    {
        _txtSearch.Bounds = new Rectangle(left, y, searchW, this.Px(29));
        _cmbTypeFilter.Bounds = new Rectangle(_txtSearch.Right + gap, y, typeW, this.Px(29));
        _cmbStatusFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, y, statusW, this.Px(29));
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, y, agentFilterW, this.Px(29));
        }
    }

    private int LayoutMasterActionButtonsRight(int right, int y, int btnH, int gap)
    {
        if (_btnArchiveLead is not null)
        {
            int w = this.Px(90);
            _btnArchiveLead.Bounds = new Rectangle(right - w, y, w, btnH);
            right = _btnArchiveLead.Left - gap;
        }

        if (_btnEditLead is not null)
        {
            int w = this.Px(74);
            _btnEditLead.Bounds = new Rectangle(right - w, y, w, btnH);
            right = _btnEditLead.Left - gap;
        }

        if (_btnAssignLead is not null)
        {
            int w = this.Px(122);
            _btnAssignLead.Bounds = new Rectangle(right - w, y, w, btnH);
            right = _btnAssignLead.Left - gap;
        }

        int detailsW = this.Px(114);
        _btnLeadDetails.Bounds = new Rectangle(right - detailsW, y, detailsW, btnH);
        right = _btnLeadDetails.Left - gap;

        int refreshW = this.Px(92);
        _btnRefreshLeads.Bounds = new Rectangle(right - refreshW, y, refreshW, btnH);
        return _btnRefreshLeads.Left;
    }

    private void LayoutDetailCard()
    {
        _lblChildBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblChildActionHint.Font = Theme.GetFont(ThemeFont.Small, this);
        _lblChildNotice.Font = Theme.GetFont(ThemeFont.Body, this);

        foreach (var grid in new[] { _inquiriesGrid, _submissionsGrid, _interactionsGrid })
        {
            GridStyler.Apply(grid, this);
            grid.RowTemplate.Height = this.Px(38);
            grid.ColumnHeadersHeight = this.Px(34);
        }

        var area = _detailCard.DisplayRectangle;
        int y = area.Top;
        int btnH = this.Px(32);
        int gap = this.Px(6);

        int tabX = area.Left;
        var tabFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        foreach (var tabBtn in _tabButtons)
        {
            int tabW = Math.Max(this.Px(134), TextDraw.Measure(tabBtn.Text, tabFont).Width + this.Px(22));
            tabBtn.Bounds = new Rectangle(tabX, y, tabW, btnH);
            tabX = tabBtn.Right + gap;
        }

        int refreshW = this.Px(92);
        _btnChildRefresh.Bounds = new Rectangle(area.Right - refreshW, y, refreshW, btnH);

        int actionY = y + btnH + this.Px(8);
        int actionH = LayoutChildActionPanel(area.Left, actionY, area.Width);

        int contentY = _childActionPanel.Bottom + this.Px(8);
        if (_childBanner.Visible)
        {
            contentY = LayoutBanner(_childBanner, _lblChildBanner, _btnChildRetry, area.Left, contentY, area.Width, gap);
        }

        var contentRect = new Rectangle(area.Left, contentY, area.Width, Math.Max(this.Px(60), area.Bottom - contentY));
        _inquiriesGrid.Bounds = contentRect;
        _submissionsGrid.Bounds = contentRect;
        _interactionsGrid.Bounds = contentRect;
        _lblChildNotice.Bounds = new Rectangle(contentRect.Left + this.Px(8), contentRect.Top + this.Px(8), Math.Max(this.Px(100), contentRect.Width - this.Px(16)), Math.Max(this.Px(40), contentRect.Height - this.Px(16)));
        if (_lblChildNotice.Visible)
        {
            _lblChildNotice.BringToFront();
        }
    }

    private int LayoutChildActionPanel(int left, int top, int width)
    {
        int padX = this.Px(10);
        int padY = this.Px(7);
        int btnH = this.Px(30);
        int gap = this.Px(6);

        var buttons = new List<Control> { _btnChildDetails };
        if (_btnChildDelete is not null) buttons.Insert(0, _btnChildDelete);
        if (_btnSubmissionReject is not null && _btnSubmissionReject.Visible) buttons.Insert(0, _btnSubmissionReject);
        if (_btnSubmissionAccept is not null && _btnSubmissionAccept.Visible) buttons.Insert(0, _btnSubmissionAccept);
        if (_btnChildEdit is not null) buttons.Insert(0, _btnChildEdit);
        if (_btnChildAdd is not null) buttons.Insert(0, _btnChildAdd);

        var buttonWidths = new List<int>(buttons.Count);
        var btnFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        int totalBtnW = 0;

        for (int i = 0; i < buttons.Count; i++)
        {
            var btn = buttons[i];
            int w = btn == _btnChildAdd
                ? Math.Max(this.Px(124), TextDraw.Measure(btn.Text, btnFont).Width + this.Px(34))
                : btn == _btnChildDetails
                    ? this.Px(112)
                    : Math.Max(this.Px(74), TextDraw.Measure(btn.Text, btnFont).Width + this.Px(26));
            buttonWidths.Add(w);
            totalBtnW += w + (i > 0 ? gap : 0);
        }

        int minHintW = this.Px(220);
        int innerW = Math.Max(this.Px(240), width - padX * 2);
        int panelH;

        if (innerW - totalBtnW - gap >= minHintW)
        {
            panelH = btnH + padY * 2;
            int cursorX = width - padX;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                int w = buttonWidths[i];
                buttons[i].Bounds = new Rectangle(cursorX - w, padY, w, btnH);
                cursorX -= w + gap;
            }

            _lblChildActionHint.Bounds = new Rectangle(padX, padY, Math.Max(minHintW, cursorX - padX), btnH);
        }
        else
        {
            int hintH = LeadDialogHelper.MeasureHeight(this, _lblChildActionHint.Text, _lblChildActionHint.Font, innerW, this.Px(22), verticalPadding: 2);
            _lblChildActionHint.Bounds = new Rectangle(padX, padY, innerW, hintH);

            int curX = padX;
            int curY = padY + hintH + this.Px(6);
            for (int i = 0; i < buttons.Count; i++)
            {
                int w = buttonWidths[i];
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

        _childActionPanel.Bounds = new Rectangle(left, top, width, panelH);
        return panelH;
    }

    private int LayoutBanner(Panel banner, Label label, SecondaryButton retryBtn, int left, int top, int width, int gap)
    {
        int retryW = retryBtn.Visible ? this.Px(82) : 0;
        int textW = Math.Max(this.Px(140), width - this.Px(20) - (retryW > 0 ? retryW + gap : 0));
        int h = LeadDialogHelper.MeasureHeight(this, label.Text, label.Font, textW, this.Px(36), verticalPadding: 14);

        banner.Bounds = new Rectangle(left, top, width, h);
        if (retryBtn.Visible)
        {
            int retryH = this.Px(26);
            retryBtn.Bounds = new Rectangle(banner.Width - this.Px(10) - retryW, (banner.Height - retryH) / 2, retryW, retryH);
            label.Bounds = new Rectangle(this.Px(10), this.Px(3), textW, banner.Height - this.Px(6));
        }
        else
        {
            label.Bounds = new Rectangle(this.Px(10), this.Px(3), banner.Width - this.Px(20), banner.Height - this.Px(6));
        }

        return banner.Bottom + this.Px(6);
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
            ? "Company leads overview & agent assignment"
            : "Your assigned leads & client records";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scope}";
    }

    // =======================================================================
    // Master Leads Operations
    // =======================================================================
    public async Task LoadLeadsAsync(int? selectLeadIdAfterLoad = null, bool clearSelection = false)
    {
        if (_isLoadingLeads || IsDisposed)
        {
            return;
        }

        _isLoadingLeads = true;
        _hasMasterLoadError = false;
        UpdateLeadActionButtons();
        UpdateMasterEmptyAndFooter(visibleCount: _leadsGrid.Rows.Count);

        try
        {
            var leadsTask = _api.GetLeadsAsync(_viewCts.Token);
            var agentsTask = TryLoadAgentsSafeAsync(_viewCts.Token);
            var propsTask = TryLoadPropertiesSafeAsync(_viewCts.Token);

            await Task.WhenAll(leadsTask, agentsTask, propsTask);

            if (IsDisposed)
            {
                return;
            }

            _allLeads = leadsTask.Result;

            if (agentsTask.Result is not null)
            {
                _agents = agentsTask.Result;
                _agentLookup = _agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                PopulateAgentFilterOptions();
            }

            if (propsTask.Result is not null)
            {
                _cachedProperties = propsTask.Result;
                _propertyLookup = _cachedProperties
                    .GroupBy(p => p.PropertyId)
                    .ToDictionary(g => g.Key, g => g.First());
            }

            _hasMasterLoadError = false;
            HideBanner(_masterBanner, _btnMasterRetry);
            ApplyLeadFilter(selectLeadIdAfterLoad, clearSelection);
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while loading leads.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                _allLeads = [];
                _hasMasterLoadError = true;
                ApplyLeadFilter(clearSelection: true);
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _allLeads = [];
                _hasMasterLoadError = true;
                ApplyLeadFilter(clearSelection: true);
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, $"Unexpected error while loading leads: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isLoadingLeads = false;
            if (!IsDisposed)
            {
                UpdateLeadActionButtons();
                UpdateMasterEmptyAndFooter(visibleCount: _leadsGrid.Rows.Count);
            }
        }
    }

    private async Task<List<AgentDirectoryItemDto>?> TryLoadAgentsSafeAsync(CancellationToken cancellationToken)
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

    private async Task<List<PropertyDto>?> TryLoadPropertiesSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _api.GetPropertiesAsync(listingStatus: null, propertyType: null, cancellationToken);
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

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null)
        {
            return;
        }

        var prev = _cmbAgentFilter.SelectedItem as AgentFilterOption;
        _isUpdatingAgentFilter = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            _cmbAgentFilter.Items.Add(new AgentFilterOption("All Agents", null, UnassignedOnly: false));
            _cmbAgentFilter.Items.Add(new AgentFilterOption("Unassigned", null, UnassignedOnly: true));

            foreach (var agent in _agents)
            {
                string label = LeadDialogHelper.FormatAgentNameAndEmail(agent);
                if (!agent.IsActive)
                {
                    label = $"{label} (Inactive)";
                }

                _cmbAgentFilter.Items.Add(new AgentFilterOption(label, agent.Id, UnassignedOnly: false));
            }

            int idxToSelect = 0;
            if (prev is not null)
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is AgentFilterOption opt &&
                        opt.UnassignedOnly == prev.UnassignedOnly &&
                        string.Equals(opt.FilterKey, prev.FilterKey, StringComparison.Ordinal))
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
            _isUpdatingAgentFilter = false;
        }
    }

    private void ApplyLeadFilter(int? preferredLeadId = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (preferredLeadId ?? GetSelectedLead()?.LeadId);
        string query = _txtSearch.Text.Trim();
        string typeFilter = _cmbTypeFilter.SelectedItem?.ToString() ?? "All Types";
        string statusFilter = _cmbStatusFilter.SelectedItem?.ToString() ?? "All Statuses";
        var agentFilter = _cmbAgentFilter?.SelectedItem as AgentFilterOption;

        IEnumerable<LeadDto> filtered = _allLeads;
        if (typeFilter != "All Types")
        {
            filtered = filtered.Where(l => string.Equals(l.LeadType, typeFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (statusFilter != "All Statuses")
        {
            filtered = filtered.Where(l => string.Equals(l.Status, statusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (agentFilter is not null)
        {
            if (agentFilter.UnassignedOnly)
            {
                filtered = filtered.Where(l => string.IsNullOrWhiteSpace(l.AssignedAgentUserId));
            }
            else if (!string.IsNullOrWhiteSpace(agentFilter.FilterKey))
            {
                filtered = filtered.Where(l => string.Equals(l.AssignedAgentUserId, agentFilter.FilterKey, StringComparison.Ordinal));
            }
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(l =>
                l.LeadCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                l.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (l.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.PhoneNumber?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.Source?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (l.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                LeadDialogHelper.ResolveAgentDisplay(l.AssignedAgentUserId, _agentLookup, _api.Session.User).Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var list = filtered.ToList();

        _isBindingMasterGrid = true;
        try
        {
            _leadsGrid.SuspendLayout();
            _leadsGrid.Rows.Clear();

            int rowToSelect = list.Count > 0 ? 0 : -1;
            for (int i = 0; i < list.Count; i++)
            {
                var lead = list[i];
                string contact = string.Join(" • ", new[] { lead.Email, lead.PhoneNumber }.Where(s => !string.IsNullOrWhiteSpace(s)));
                string agentDisplay = LeadDialogHelper.ResolveAgentDisplay(lead.AssignedAgentUserId, _agentLookup, _api.Session.User);
                DateTime displayDate = lead.UpdatedAt ?? lead.CreatedAt;

                int idx = _leadsGrid.Rows.Add(
                    lead.LeadCode,
                    lead.LeadType,
                    lead.FullName,
                    string.IsNullOrWhiteSpace(contact) ? "—" : contact,
                    lead.Status,
                    lead.Source ?? "—",
                    agentDisplay,
                    FormatLocalShortDate(displayDate));

                _leadsGrid.Rows[idx].Tag = lead;
                if (targetId.HasValue && lead.LeadId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _leadsGrid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
            {
                _leadsGrid.Rows[rowToSelect].Selected = true;
                _leadsGrid.CurrentCell = _leadsGrid.Rows[rowToSelect].Cells[0];
            }

            _leadsGrid.ResumeLayout();
        }
        finally
        {
            _isBindingMasterGrid = false;
        }

        UpdateMasterEmptyAndFooter(list.Count);
        _ = OnSelectedLeadChangedAsync(forceReload: true);
    }

    private void UpdateMasterEmptyAndFooter(int visibleCount)
    {
        if (_isLoadingLeads)
        {
            _lblMasterFooter.Text = "Loading leads from API...";
        }
        else if (_hasMasterLoadError)
        {
            _lblMasterFooter.Text = "Unable to load leads.";
        }
        else if (_allLeads.Count == visibleCount)
        {
            _lblMasterFooter.Text = $"Showing {visibleCount} active lead(s).";
        }
        else
        {
            _lblMasterFooter.Text = $"Showing {visibleCount} of {_allLeads.Count} active lead(s).";
        }

        if (_leadsGrid.Rows.Count > 0)
        {
            _lblMasterEmpty.Visible = false;
            return;
        }

        if (_isLoadingLeads)
        {
            _lblMasterEmpty.Text = "Loading leads...";
        }
        else if (_hasMasterLoadError)
        {
            _lblMasterEmpty.Text = "Unable to load leads. Use Retry above to try again.";
        }
        else if (_allLeads.Count == 0)
        {
            _lblMasterEmpty.Text = IsAgent
                ? "No active leads are currently assigned to you. Click 'Add Lead' to create one."
                : "No active leads exist in this tenant database.";
        }
        else
        {
            _lblMasterEmpty.Text = "No active leads match your current search or filter criteria.";
        }

        _lblMasterEmpty.Visible = true;
        _lblMasterEmpty.BringToFront();
    }

    private static string FormatLocalShortDate(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return utc.ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture);
    }

    private static string FormatLocalDateTime(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return utc.ToLocalTime().ToString("MMM d, yyyy h:mm tt", Formatters.Culture);
    }

    private LeadDto? GetSelectedLead() =>
        _leadsGrid.SelectedRows.Count > 0 ? _leadsGrid.SelectedRows[0].Tag as LeadDto : null;

    private void UpdateLeadActionButtons()
    {
        var selected = GetSelectedLead();
        bool hasLead = selected is not null;
        bool masterBusy = _isLoadingLeads || _isMutatingLead;

        _btnRefreshLeads.Enabled = !masterBusy;
        _btnMasterRetry.Enabled = !masterBusy;
        _cmbTypeFilter.Enabled = !masterBusy;
        _cmbStatusFilter.Enabled = !masterBusy;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = !masterBusy;
        }

        _btnLeadDetails.Enabled = !masterBusy && hasLead;

        if (_btnAddLead is not null)
        {
            _btnAddLead.Enabled = !masterBusy && IsAgent;
        }

        if (_btnAssignLead is not null)
        {
            _btnAssignLead.Enabled = !masterBusy && hasLead && IsAdmin;
        }

        if (_btnEditLead is not null)
        {
            _btnEditLead.Enabled = !masterBusy && hasLead && IsAgent;
        }

        if (_btnArchiveLead is not null)
        {
            _btnArchiveLead.Enabled = !masterBusy && hasLead && IsAgent;
        }
    }

    private async Task OnSelectedLeadChangedAsync(bool forceReload = false)
    {
        UpdateLeadActionButtons();
        var selected = GetSelectedLead();

        if (selected is null)
        {
            _childLoadCts?.Cancel();
            _loadedChildLeadId = null;
            _hasChildLoadError = false;
            _inquiries = [];
            _submissions = [];
            _interactions = [];
            _detailCard.Title = "Lead Workspace";
            _detailCard.Subtitle = "Select an active lead above to inspect its records.";
            HideBanner(_childBanner, _btnChildRetry);
            UpdateTabLabels();
            UpdateChildViewState();
            return;
        }

        string agentDisplay = LeadDialogHelper.ResolveAgentDisplay(selected.AssignedAgentUserId, _agentLookup, _api.Session.User);
        _detailCard.Title = $"Lead Workspace — {selected.FullName} ({selected.LeadCode} • {selected.LeadType})";
        _detailCard.Subtitle = $"Status: {selected.Status} • Agent: {agentDisplay}";

        // Auto-switch between Buyer Inquiries (tab 0) and Property Submissions (tab 1) when selecting the opposite LeadType.
        if (LeadTypes.IsSeller(selected.LeadType) && _activeTab == 0)
        {
            _activeTab = 1;
        }
        else if (LeadTypes.IsBuyer(selected.LeadType) && _activeTab == 1)
        {
            _activeTab = 0;
        }

        if (forceReload || _loadedChildLeadId != selected.LeadId)
        {
            await LoadChildrenForLeadAsync(selected, forceReload: true);
        }
        else
        {
            UpdateChildViewState();
        }
    }

    private void ViewSelectedLeadDetails()
    {
        var selected = GetSelectedLead();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new LeadDetailsDialog(_api, selected, _agentLookup);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated && dialog.CurrentLead.LeadId == selected.LeadId)
        {
            int idx = _allLeads.FindIndex(l => l.LeadId == selected.LeadId);
            if (idx >= 0)
            {
                _allLeads[idx] = dialog.CurrentLead;
                ApplyLeadFilter(preferredLeadId: selected.LeadId);
            }
        }
    }

    private async Task AddLeadAsync()
    {
        if (!IsAgent || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        using var dialog = new LeadEditorDialog(_api, existing: null);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var created = dialog.SavedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: created?.LeadId);
            if (!_hasMasterLoadError && created is not null)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    $"Created lead '{created.LeadCode} — {created.FullName}'.",
                    BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedLeadAsync()
    {
        if (!IsAgent || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedLead();
        if (selected is null)
        {
            return;
        }

        using var dialog = new LeadEditorDialog(_api, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.SavedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: updated?.LeadId ?? selected.LeadId);
            if (!_hasMasterLoadError && updated is not null)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    $"Updated lead '{updated.LeadCode} — {updated.FullName}'.",
                    BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task AssignSelectedLeadAsync()
    {
        if (!IsAdmin || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedLead();
        if (selected is null)
        {
            return;
        }

        string currentDisplay = LeadDialogHelper.ResolveAgentDisplay(selected.AssignedAgentUserId, _agentLookup, _api.Session.User);
        using var dialog = new AssignAgentDialog(_api, selected, _agents, currentDisplay);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: updated?.LeadId ?? selected.LeadId);
            if (!_hasMasterLoadError && updated is not null)
            {
                string assignedName = LeadDialogHelper.ResolveAgentDisplay(updated.AssignedAgentUserId, _agentLookup, _api.Session.User);
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    $"Assigned lead '{updated.LeadCode}' to {assignedName}.",
                    BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ArchiveSelectedLeadAsync()
    {
        if (!IsAgent || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        var selected = GetSelectedLead();
        if (selected is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Archive lead '{selected.LeadCode} — {selected.FullName}'?\n\nArchiving deactivates the lead and removes it from the active leads directory. This is blocked if active Scheduled/Confirmed viewing appointments, open sales opportunities, or Submitted offers exist.",
            "Confirm Archive Lead",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutatingLead = true;
        UpdateLeadActionButtons();
        ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, "Archiving lead...", BannerKind.Info, showRetry: false);

        try
        {
            await _api.ArchiveLeadAsync(selected.LeadId, _viewCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _isMutatingLead = false;
            await LoadLeadsAsync(clearSelection: false);
            if (!_hasMasterLoadError && !IsDisposed)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    $"Archived lead '{selected.LeadCode} — {selected.FullName}'.",
                    BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while archiving.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, $"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingLead = false;
            if (!IsDisposed)
            {
                UpdateLeadActionButtons();
            }
        }
    }

    // =======================================================================
    // Child Tabs & Operations
    // =======================================================================
    private void SelectTab(int index)
    {
        if (index < 0 || index >= _tabButtons.Length)
        {
            return;
        }

        _activeTab = index;
        HideBanner(_childBanner, _btnChildRetry);
        UpdateChildViewState();
    }

    private async Task LoadChildrenForLeadAsync(
        LeadDto lead,
        bool forceReload,
        int? selectChildIdAfterLoad = null,
        bool clearChildSelection = false)
    {
        if (!forceReload && _loadedChildLeadId == lead.LeadId)
        {
            return;
        }

        _childLoadCts?.Cancel();
        _childLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _childLoadCts = cts;

        _isLoadingChildren = true;
        _hasChildLoadError = false;
        HideBanner(_childBanner, _btnChildRetry);
        UpdateChildViewState();

        try
        {
            var interactionsTask = _api.GetInteractionsAsync(lead.LeadId, cts.Token);

            if (LeadTypes.IsBuyer(lead.LeadType))
            {
                var inquiriesTask = _api.GetInquiriesAsync(lead.LeadId, cts.Token);
                await Task.WhenAll(inquiriesTask, interactionsTask);
                if (IsDisposed || cts.IsCancellationRequested) return;
                _inquiries = inquiriesTask.Result;
                _submissions = [];
            }
            else
            {
                var submissionsTask = _api.GetSubmissionsAsync(lead.LeadId, cts.Token);
                await Task.WhenAll(submissionsTask, interactionsTask);
                if (IsDisposed || cts.IsCancellationRequested) return;
                _submissions = submissionsTask.Result;
                _inquiries = [];
            }

            _interactions = interactionsTask.Result;
            _loadedChildLeadId = lead.LeadId;
            _hasChildLoadError = false;

            PopulateChildGrids(selectChildIdAfterLoad, clearChildSelection);
            UpdateTabLabels();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer lead selection or view disposal.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _loadedChildLeadId = lead.LeadId;
                _hasChildLoadError = true;
                _inquiries = [];
                _submissions = [];
                _interactions = [];
                PopulateChildGrids(clearSelection: true);
                UpdateTabLabels();
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _loadedChildLeadId = lead.LeadId;
                _hasChildLoadError = true;
                _inquiries = [];
                _submissions = [];
                _interactions = [];
                PopulateChildGrids(clearSelection: true);
                UpdateTabLabels();
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Unexpected error loading child records: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingChildren = false;
                if (!IsDisposed)
                {
                    UpdateChildViewState();
                }
            }
        }
    }

    private void PopulateChildGrids(int? selectChildId = null, bool clearSelection = false)
    {
        _isBindingChildGrid = true;
        try
        {
            // 1. Buyer Inquiries
            int? prevInquiryId = clearSelection ? null : (selectChildId is not null && _activeTab == 0 ? selectChildId : (_inquiriesGrid.SelectedRows.Count > 0 ? (_inquiriesGrid.SelectedRows[0].Tag as BuyerInquiryDto)?.BuyerInquiryId : null));
            _inquiriesGrid.SuspendLayout();
            _inquiriesGrid.Rows.Clear();
            int inquiryRowToSelect = -1;

            foreach (var inq in _inquiries)
            {
                string propText = inq.PropertyId is int pid
                    ? (_propertyLookup.TryGetValue(pid, out var p) ? $"{p.PropertyCode} ({p.PropertyName})" : $"Property #{pid}")
                    : "—";

                string budget = (inq.MinBudget, inq.MaxBudget) switch
                {
                    (decimal min, decimal max) => $"{Formatters.Currency(min)} – {Formatters.Currency(max)}",
                    (decimal min, null) => $"From {Formatters.Currency(min)}",
                    (null, decimal max) => $"Up to {Formatters.Currency(max)}",
                    _ => "—",
                };

                int row = _inquiriesGrid.Rows.Add(
                    propText,
                    inq.PreferredPropertyType ?? "—",
                    inq.PreferredLocation ?? "—",
                    budget,
                    inq.Message ?? "—",
                    FormatLocalDateTime(inq.InquiryDate));
                _inquiriesGrid.Rows[row].Tag = inq;

                if (prevInquiryId.HasValue && inq.BuyerInquiryId == prevInquiryId.Value)
                {
                    inquiryRowToSelect = row;
                }
            }

            RestoreGridSelection(_inquiriesGrid, inquiryRowToSelect);
            _inquiriesGrid.ResumeLayout();

            // 2. Property Submissions
            int? prevSubId = clearSelection ? null : (selectChildId is not null && _activeTab == 1 ? selectChildId : (_submissionsGrid.SelectedRows.Count > 0 ? (_submissionsGrid.SelectedRows[0].Tag as PropertySubmissionDto)?.PropertySubmissionId : null));
            _submissionsGrid.SuspendLayout();
            _submissionsGrid.Rows.Clear();
            int subRowToSelect = -1;

            foreach (var sub in _submissions)
            {
                int row = _submissionsGrid.Rows.Add(
                    sub.PropertyName,
                    sub.PropertyType,
                    sub.Address,
                    Formatters.Currency(sub.AskingPrice),
                    sub.Status,
                    FormatLocalDateTime(sub.SubmittedAt));
                _submissionsGrid.Rows[row].Tag = sub;

                if (prevSubId.HasValue && sub.PropertySubmissionId == prevSubId.Value)
                {
                    subRowToSelect = row;
                }
            }

            RestoreGridSelection(_submissionsGrid, subRowToSelect);
            _submissionsGrid.ResumeLayout();

            // 3. Customer Interactions
            int? prevIntId = clearSelection ? null : (selectChildId is not null && _activeTab == 2 ? selectChildId : (_interactionsGrid.SelectedRows.Count > 0 ? (_interactionsGrid.SelectedRows[0].Tag as CustomerInteractionDto)?.CustomerInteractionId : null));
            _interactionsGrid.SuspendLayout();
            _interactionsGrid.Rows.Clear();
            int intRowToSelect = -1;

            foreach (var item in _interactions)
            {
                string recorderDisplay = LeadDialogHelper.ResolveAgentDisplay(
                    item.RecordedByUserId,
                    _agentLookup,
                    _api.Session.User,
                    unassignedText: "—",
                    fallbackText: "Company Agent");

                int row = _interactionsGrid.Rows.Add(
                    InteractionTypes.ToDisplayLabel(item.InteractionType),
                    FormatLocalDateTime(item.InteractionDate),
                    item.Subject ?? "—",
                    item.Notes,
                    item.Outcome ?? "—",
                    recorderDisplay);
                _interactionsGrid.Rows[row].Tag = item;

                if (prevIntId.HasValue && item.CustomerInteractionId == prevIntId.Value)
                {
                    intRowToSelect = row;
                }
            }

            RestoreGridSelection(_interactionsGrid, intRowToSelect);
            _interactionsGrid.ResumeLayout();
        }
        finally
        {
            _isBindingChildGrid = false;
        }
    }

    private static void RestoreGridSelection(DataGridView grid, int rowIndex)
    {
        grid.ClearSelection();
        if (rowIndex >= 0 && rowIndex < grid.Rows.Count)
        {
            grid.Rows[rowIndex].Selected = true;
            grid.CurrentCell = grid.Rows[rowIndex].Cells[0];
        }
    }

    private void UpdateTabLabels()
    {
        var lead = GetSelectedLead();
        if (lead is null || _hasChildLoadError)
        {
            _tabButtons[0].Text = "Buyer Inquiries";
            _tabButtons[1].Text = "Property Submissions";
            _tabButtons[2].Text = "Customer Interactions";
            return;
        }

        _tabButtons[0].Text = LeadTypes.IsBuyer(lead.LeadType) ? $"Buyer Inquiries ({_inquiries.Count})" : "Buyer Inquiries (—)";
        _tabButtons[1].Text = LeadTypes.IsSeller(lead.LeadType) ? $"Submissions ({_submissions.Count})" : "Submissions (—)";
        _tabButtons[2].Text = $"Interactions ({_interactions.Count})";
    }

    private void UpdateChildViewState()
    {
        for (int i = 0; i < _tabButtons.Length; i++)
        {
            _tabButtons[i].Selected = i == _activeTab;
        }

        if (_btnChildAdd is not null)
        {
            _btnChildAdd.Text = _activeTab switch
            {
                0 => "Add Inquiry",
                1 => "Add Submission",
                _ => "Add Interaction",
            };
        }

        var lead = GetSelectedLead();
        bool hasLead = lead is not null;
        bool tabMatchesLead = lead is not null &&
            ((_activeTab == 0 && LeadTypes.IsBuyer(lead.LeadType)) ||
             (_activeTab == 1 && LeadTypes.IsSeller(lead.LeadType)) ||
             _activeTab == 2);

        if (_btnSubmissionAccept is not null)
        {
            _btnSubmissionAccept.Visible = IsAgent && _activeTab == 1 && tabMatchesLead;
        }

        if (_btnSubmissionReject is not null)
        {
            _btnSubmissionReject.Visible = IsAgent && _activeTab == 1 && tabMatchesLead;
        }

        _btnChildRefresh.Enabled = hasLead && !_isLoadingChildren && !_isMutatingChild;
        _btnChildRetry.Enabled = hasLead && !_isLoadingChildren && !_isMutatingChild;

        if (lead is null)
        {
            HideAllChildGrids();
            _lblChildNotice.Text = "Select an active lead in the directory above to inspect its child records.";
            _lblChildNotice.Visible = true;
        }
        else if (!tabMatchesLead)
        {
            HideAllChildGrids();
            _lblChildNotice.Text = _activeTab == 0
                ? $"'{lead.FullName}' is a Seller lead. Buyer Inquiries apply only to Buyer leads — switch to Property Submissions or Customer Interactions."
                : $"'{lead.FullName}' is a Buyer lead. Property Submissions apply only to Seller leads — switch to Buyer Inquiries or Customer Interactions.";
            _lblChildNotice.Visible = true;
        }
        else if (_isLoadingChildren)
        {
            HideAllChildGrids();
            _lblChildNotice.Text = "Loading child records...";
            _lblChildNotice.Visible = true;
        }
        else if (_hasChildLoadError)
        {
            HideAllChildGrids();
            _lblChildNotice.Text = "Unable to load child records for this lead. Use Retry above to try again.";
            _lblChildNotice.Visible = true;
        }
        else
        {
            _inquiriesGrid.Visible = _activeTab == 0;
            _submissionsGrid.Visible = _activeTab == 1;
            _interactionsGrid.Visible = _activeTab == 2;

            var activeGrid = ActiveChildGrid;
            if (activeGrid.Rows.Count == 0)
            {
                _lblChildNotice.Text = BuildEmptyChildMessage(lead);
                _lblChildNotice.Visible = true;
            }
            else
            {
                _lblChildNotice.Visible = false;
            }
        }

        UpdateChildActionButtons();
        LayoutDetailCard();
    }

    private void HideAllChildGrids()
    {
        _inquiriesGrid.Visible = false;
        _submissionsGrid.Visible = false;
        _interactionsGrid.Visible = false;
    }

    private string BuildEmptyChildMessage(LeadDto lead)
    {
        bool closedOrLost = LeadStatuses.IsClosedOrLost(lead.Status);
        string moduleName = _activeTab switch
        {
            0 => "buyer inquiries",
            1 => "property submissions",
            _ => "customer interactions",
        };

        if (IsAdmin)
        {
            return $"No {moduleName} recorded for '{lead.FullName}'.";
        }

        if (closedOrLost)
        {
            return $"No {moduleName} recorded. This lead has status '{lead.Status}', so new child records cannot be added.";
        }

        return $"No {moduleName} recorded yet for '{lead.FullName}'. Use the Add button above to record one.";
    }

    private DataGridView ActiveChildGrid => _activeTab switch
    {
        0 => _inquiriesGrid,
        1 => _submissionsGrid,
        _ => _interactionsGrid,
    };

    private object? GetSelectedChildItem()
    {
        var grid = ActiveChildGrid;
        return grid.Visible && grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag : null;
    }

    private void UpdateChildActionButtons()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem();
        bool hasSelection = item is not null;
        bool busy = _isLoadingChildren || _isMutatingChild;

        bool tabMatchesLead = lead is not null &&
            ((_activeTab == 0 && LeadTypes.IsBuyer(lead.LeadType)) ||
             (_activeTab == 1 && LeadTypes.IsSeller(lead.LeadType)) ||
             _activeTab == 2);

        _btnChildDetails.Enabled = !busy && tabMatchesLead && hasSelection;

        bool canWriteLead = IsAgent &&
            lead is not null &&
            _loadedChildLeadId == lead.LeadId &&
            tabMatchesLead &&
            !LeadStatuses.IsClosedOrLost(lead.Status) &&
            !_hasChildLoadError &&
            !busy;

        bool submissionEditable = _activeTab != 1 || (item is PropertySubmissionDto sub && PropertySubmissionStatuses.IsPending(sub.Status));

        if (_btnChildAdd is not null)
        {
            _btnChildAdd.Enabled = canWriteLead;
        }

        if (_btnChildEdit is not null)
        {
            _btnChildEdit.Enabled = canWriteLead && hasSelection && submissionEditable;
        }

        if (_btnChildDelete is not null)
        {
            _btnChildDelete.Enabled = canWriteLead && hasSelection && submissionEditable;
        }

        if (_btnSubmissionAccept is not null)
        {
            _btnSubmissionAccept.Enabled = canWriteLead && _activeTab == 1 && item is PropertySubmissionDto s1 && PropertySubmissionStatuses.IsPending(s1.Status);
        }

        if (_btnSubmissionReject is not null)
        {
            _btnSubmissionReject.Enabled = canWriteLead && _activeTab == 1 && item is PropertySubmissionDto s2 && PropertySubmissionStatuses.IsPending(s2.Status);
        }

        _lblChildActionHint.Text = BuildChildActionHint(lead, tabMatchesLead, item);
    }

    private string BuildChildActionHint(LeadDto? lead, bool tabMatchesLead, object? selectedItem)
    {
        if (lead is null)
        {
            return "Select an active lead above to inspect buyer inquiries, property submissions, or customer interactions.";
        }

        if (!IsAgent)
        {
            return "Administrator view is read-only for lead child records. Double-click any row or click View Details to inspect.";
        }

        if (!tabMatchesLead)
        {
            return LeadTypes.IsBuyer(lead.LeadType)
                ? "Property Submissions apply to Seller leads only. Switch to Buyer Inquiries or Customer Interactions."
                : "Buyer Inquiries apply to Buyer leads only. Switch to Property Submissions or Customer Interactions.";
        }

        if (LeadStatuses.IsClosedOrLost(lead.Status))
        {
            return $"Lead status is '{lead.Status}'. Child records are read-only while the lead is Closed or Lost.";
        }

        if (_activeTab == 1 && selectedItem is PropertySubmissionDto sub)
        {
            if (PropertySubmissionStatuses.IsPending(sub.Status))
            {
                return $"'{sub.PropertyName}' is Pending — edit, delete, or finalize as Accepted or Rejected.";
            }

            return $"'{sub.PropertyName}' has terminal status '{sub.Status}' and cannot be edited, re-statused, or deleted.";
        }

        return _activeTab switch
        {
            0 => "Manage buyer property preferences and budget inquiries. Double-click any row for details.",
            1 => "Submissions start Pending. Accepted or Rejected submissions become terminal and read-only.",
            _ => "Record calls, emails, meetings, site visits, or messages. Recorded-by attribution is immutable.",
        };
    }

    private void ViewSelectedChildDetails()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem();
        if (lead is null || item is null || IsDisposed)
        {
            return;
        }

        using var dialog = item switch
        {
            BuyerInquiryDto inq => new LeadChildDetailsDialog(_api, lead, inq, _propertyLookup),
            PropertySubmissionDto sub => new LeadChildDetailsDialog(_api, lead, sub),
            CustomerInteractionDto ci => new LeadChildDetailsDialog(_api, lead, ci, _agentLookup),
            _ => null,
        };

        if (dialog is null)
        {
            return;
        }

        dialog.ShowDialog(FindForm());

        if (IsDisposed || !_api.Session.IsAuthenticated)
        {
            return;
        }

        if (dialog.CurrentInquiry is { } freshInq)
        {
            int idx = _inquiries.FindIndex(x => x.BuyerInquiryId == freshInq.BuyerInquiryId);
            if (idx >= 0)
            {
                _inquiries[idx] = freshInq;
                PopulateChildGrids(selectChildId: freshInq.BuyerInquiryId);
                UpdateChildActionButtons();
            }
        }
        else if (dialog.CurrentSubmission is { } freshSub)
        {
            int idx = _submissions.FindIndex(x => x.PropertySubmissionId == freshSub.PropertySubmissionId);
            if (idx >= 0)
            {
                _submissions[idx] = freshSub;
                PopulateChildGrids(selectChildId: freshSub.PropertySubmissionId);
                UpdateChildActionButtons();
            }
        }
        else if (dialog.CurrentInteraction is { } freshInt)
        {
            int idx = _interactions.FindIndex(x => x.CustomerInteractionId == freshInt.CustomerInteractionId);
            if (idx >= 0)
            {
                _interactions[idx] = freshInt;
                PopulateChildGrids(selectChildId: freshInt.CustomerInteractionId);
                UpdateChildActionButtons();
            }
        }
    }

    private async Task AddChildRecordAsync()
    {
        var lead = GetSelectedLead();
        if (!IsAgent || lead is null || LeadStatuses.IsClosedOrLost(lead.Status) || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        if ((_activeTab == 0 && !LeadTypes.IsBuyer(lead.LeadType)) ||
            (_activeTab == 1 && !LeadTypes.IsSeller(lead.LeadType)))
        {
            return;
        }

        Form dialog = _activeTab switch
        {
            0 => new BuyerInquiryEditorDialog(_api, lead.LeadId, _cachedProperties),
            1 => new PropertySubmissionEditorDialog(_api, lead.LeadId),
            _ => new CustomerInteractionEditorDialog(_api, lead.LeadId),
        };

        using (dialog)
        {
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
            {
                int? savedId = dialog switch
                {
                    BuyerInquiryEditorDialog bi => bi.SavedInquiry?.BuyerInquiryId,
                    PropertySubmissionEditorDialog ps => ps.SavedSubmission?.PropertySubmissionId,
                    CustomerInteractionEditorDialog ci => ci.SavedInteraction?.CustomerInteractionId,
                    _ => null,
                };

                await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: savedId);
                if (!_hasChildLoadError && !IsDisposed)
                {
                    ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, "Record created successfully.", BannerKind.Success, showRetry: false);
                }
            }
        }
    }

    private async Task EditChildRecordAsync()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem();
        if (!IsAgent || lead is null || item is null || LeadStatuses.IsClosedOrLost(lead.Status) || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        if (item is PropertySubmissionDto pendingCheck && !PropertySubmissionStatuses.IsPending(pendingCheck.Status))
        {
            return;
        }

        Form? dialog = (_activeTab, item) switch
        {
            (0, BuyerInquiryDto inq) => new BuyerInquiryEditorDialog(_api, lead.LeadId, _cachedProperties, inq),
            (1, PropertySubmissionDto sub) => new PropertySubmissionEditorDialog(_api, lead.LeadId, sub),
            (2, CustomerInteractionDto ci) => new CustomerInteractionEditorDialog(
                _api,
                lead.LeadId,
                ci,
                LeadDialogHelper.ResolveAgentDisplay(ci.RecordedByUserId, _agentLookup, _api.Session.User, unassignedText: "—", fallbackText: "Company Agent")),
            _ => null,
        };

        if (dialog is null)
        {
            return;
        }

        using (dialog)
        {
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
            {
                int? savedId = dialog switch
                {
                    BuyerInquiryEditorDialog bi => bi.SavedInquiry?.BuyerInquiryId,
                    PropertySubmissionEditorDialog ps => ps.SavedSubmission?.PropertySubmissionId,
                    CustomerInteractionEditorDialog ci => ci.SavedInteraction?.CustomerInteractionId,
                    _ => null,
                };

                await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: savedId);
                if (!_hasChildLoadError && !IsDisposed)
                {
                    ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, "Record updated successfully.", BannerKind.Success, showRetry: false);
                }
            }
        }
    }

    private async Task TransitionSubmissionStatusAsync(string targetStatus)
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem();
        if (!IsAgent ||
            _activeTab != 1 ||
            lead is null ||
            LeadStatuses.IsClosedOrLost(lead.Status) ||
            item is not PropertySubmissionDto sub ||
            !PropertySubmissionStatuses.IsPending(sub.Status) ||
            _isLoadingChildren ||
            _isMutatingChild ||
            IsDisposed)
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Mark property submission '{sub.PropertyName}' as {targetStatus}?\n\nThis decision is terminal: once {targetStatus}, this submission cannot be edited, reverted to Pending, or deleted.",
            $"Confirm {targetStatus} Submission",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutatingChild = true;
        UpdateChildActionButtons();
        ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Updating submission status to {targetStatus}...", BannerKind.Info, showRetry: false);

        try
        {
            var updated = await _api.UpdateSubmissionStatusAsync(lead.LeadId, sub.PropertySubmissionId, targetStatus, _viewCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _isMutatingChild = false;
            await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: updated.PropertySubmissionId);
            if (!_hasChildLoadError && !IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry,
                    $"Marked '{updated.PropertyName}' as {updated.Status}.",
                    BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while updating.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingChild = false;
            if (!IsDisposed)
            {
                UpdateChildActionButtons();
            }
        }
    }

    private async Task DeleteChildRecordAsync()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem();
        if (!IsAgent || lead is null || item is null || LeadStatuses.IsClosedOrLost(lead.Status) || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        if (item is PropertySubmissionDto subCheck && !PropertySubmissionStatuses.IsPending(subCheck.Status))
        {
            return;
        }

        string label = item switch
        {
            BuyerInquiryDto inq => $"Buyer Inquiry #{inq.BuyerInquiryId}",
            PropertySubmissionDto sub => $"Pending Property Submission '{sub.PropertyName}'",
            CustomerInteractionDto ci => $"Customer Interaction #{ci.CustomerInteractionId} ({InteractionTypes.ToDisplayLabel(ci.InteractionType)})",
            _ => "record",
        };

        var confirm = MessageBox.Show(
            FindForm(),
            $"Permanently delete {label}?",
            "Confirm Delete Record",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isMutatingChild = true;
        UpdateChildActionButtons();
        ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, "Deleting record...", BannerKind.Info, showRetry: false);

        try
        {
            switch (item)
            {
                case BuyerInquiryDto inq:
                    await _api.DeleteInquiryAsync(lead.LeadId, inq.BuyerInquiryId, _viewCts.Token);
                    break;
                case PropertySubmissionDto sub:
                    await _api.DeleteSubmissionAsync(lead.LeadId, sub.PropertySubmissionId, _viewCts.Token);
                    break;
                case CustomerInteractionDto ci:
                    await _api.DeleteInteractionAsync(lead.LeadId, ci.CustomerInteractionId, _viewCts.Token);
                    break;
            }

            if (IsDisposed)
            {
                return;
            }

            _isMutatingChild = false;
            await LoadChildrenForLeadAsync(lead, forceReload: true, clearChildSelection: true);
            if (!_hasChildLoadError && !IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Deleted {label}.", BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed while deleting.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingChild = false;
            if (!IsDisposed)
            {
                UpdateChildActionButtons();
            }
        }
    }

    private void ShowBanner(Panel banner, Label label, SecondaryButton retryBtn, string message, BannerKind kind, bool showRetry)
    {
        label.Text = message;
        retryBtn.Visible = showRetry && kind == BannerKind.Error;

        switch (kind)
        {
            case BannerKind.Success:
                banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                banner.BackColor = Theme.Blend(Theme.Beige, Theme.White, 0.35f);
                label.ForeColor = Theme.TextSecondary;
                break;
            default:
                banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.NegativeDelta;
                break;
        }

        banner.Visible = true;
        PerformLayout();
    }

    private void HideBanner(Panel banner, SecondaryButton retryBtn)
    {
        if (banner.Visible)
        {
            banner.Visible = false;
            retryBtn.Visible = false;
            PerformLayout();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _childLoadCts?.Cancel();
            _childLoadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

using System.Diagnostics;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Role-aware Master-Detail Leads workspace backed by RealEstate.api:
/// Active Leads + 4 child tabs (Buyer Inquiries, Property Submissions, Customer Interactions, Documents).
/// </summary>
public sealed class LeadsView : UserControl, IScrollHost
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private readonly CrmApiClient _api;
    private readonly LeadsController _controller;
    private readonly CustomerDocumentsController _documentsController;
    private readonly TemporaryPreviewFileManager _previewFiles = new();
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _childLoadCts;

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnAddLead;

    private static readonly GridColumnSpec[] LeadsColumnSpecs =
    [
        new("LeadCode", 122, 92f),
        new("LeadType", 94, 76f),
        new("FullName", 164, 134f),
        new("Contact", 176, 156f),
        new("Status", 118, 94f),
        new("Conversion", 114, 92f),
        new("Source", 104, 84f),
        new("AssignedAgent", 136, 102f),
        new("UpdatedAt", 132, 92f),
    ];

    private static readonly GridColumnSpec[] InquiryColumnSpecs =
    [
        new("Code", 124, 106f),
        new("Property", 168, 154f),
        new("PreferredType", 128, 96f),
        new("Location", 156, 130f),
        new("Budget", 168, 144f),
        new("Message", 200, 168f),
        new("InquiryDate", 148, 114f),
    ];

    private static readonly GridColumnSpec[] SubmissionColumnSpecs =
    [
        new("Code", 124, 106f),
        new("PropertyName", 172, 148f),
        new("PropertyType", 116, 92f),
        new("Address", 180, 158f),
        new("AskingPrice", 132, 104f),
        new("Status", 118, 92f),
        new("SubmittedAt", 148, 114f),
    ];

    private static readonly GridColumnSpec[] InteractionColumnSpecs =
    [
        new("Type", 116, 90f),
        new("Date", 148, 116f),
        new("Subject", 168, 144f),
        new("Notes", 220, 210f),
        new("Outcome", 156, 130f),
        new("RecordedBy", 136, 102f),
    ];

    private static readonly GridColumnSpec[] DocumentColumnSpecs =
    [
        new("DocumentType", 235, 195f),
        new("Property", 175, 145f),
        new("Requirement", 122, 102f),
        new("Status", 180, 148f),
        new("Version", 76, 62f),
        new("FileName", 185, 148f),
        new("SubmittedAt", 168, 134f),
        new("ExpiresAt", 116, 96f),
        new("Feedback", 210, 178f),
    ];

    // Master Leads card
    private readonly CardPanel _masterCard;
    private readonly TextBox _txtSearch;
    private readonly ComboBox _cmbTypeFilter;
    private readonly ComboBox _cmbStatusFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly SecondaryButton _btnRefreshLeads;
    private readonly SecondaryButton _btnLeadDetails;
    private readonly SecondaryButton _btnViewCustomer;
    private readonly SecondaryButton? _btnAssignLead;
    private readonly PrimaryButton? _btnConvertLead;
    private readonly SecondaryButton? _btnEditLead;
    private readonly SecondaryButton? _btnArchiveLead;

    private readonly Panel _masterBanner;
    private readonly Label _lblMasterBanner;
    private readonly SecondaryButton _btnMasterRetry;
    private readonly DataGridView _leadsGrid;
    private readonly Label _lblMasterEmpty;
    private readonly BufferedPanel _masterFooterPanel;
    private readonly Label _lblMasterFooter;

    // Detail Child Workspace card (4 Tabs)
    private readonly CardPanel _detailCard;
    private readonly BufferedPanel _tabStripPanel;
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
    private readonly PrimaryButton? _btnDocUpload;
    private readonly PrimaryButton? _btnDocReview;
    private readonly SecondaryButton _btnDocPreview;
    private readonly SecondaryButton _btnDocHistory;

    private readonly Panel _childBanner;
    private readonly Label _lblChildBanner;
    private readonly SecondaryButton _btnChildRetry;
    private readonly Label _lblChildNotice;
    private readonly DataGridView _inquiriesGrid;
    private readonly DataGridView _submissionsGrid;
    private readonly DataGridView _interactionsGrid;
    private readonly DataGridView _documentsGrid;

    private CustomerDocumentChecklistResponseDto? _leadDocumentsChecklist;
    private string? _documentsLoadError;
    private int? _loadedDocumentsLeadId;

    private int _activeTab; // 0=Buyer Inquiries, 1=Property Submissions, 2=Customer Interactions, 3=Documents
    private bool _isLoadingLeads;
    private bool _isLoadingChildren;
    private bool _isMutatingLead;
    private bool _isMutatingChild;
    private bool _isBindingMasterGrid;
    private bool _isBindingChildGrid;
    private bool _isUpdatingAgentFilter;
    private bool _isInitialized;
    private bool _layingOutCanvas;
    private int _scrollOffset;
    private int? _pendingSelectLeadId;

    private bool IsAdmin => _controller.IsAdmin;
    private bool IsAgent => _controller.IsAgent;

    public event EventHandler<CustomerDto>? LeadConverted;

    public LeadsView(CrmApiClient api)
        : this(api, new LeadsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public LeadsView(CrmApiClient api, LeadsController controller)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _documentsController = new CustomerDocumentsController(_api);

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
        GridStyler.ConfigureAutoDropDownWidth(_cmbTypeFilter, this);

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
        GridStyler.ConfigureAutoDropDownWidth(_cmbStatusFilter, this);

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

        _btnViewCustomer = new SecondaryButton { Text = "View Customer", Glyph = Glyphs.Customers, Enabled = false };
        _btnViewCustomer.Click += async (_, _) => await ViewSelectedCustomerAsync();

        if (IsAdmin)
        {
            _btnAssignLead = new SecondaryButton { Text = "Assign Agent", Glyph = Glyphs.Agents, Enabled = false };
            _btnAssignLead.Click += async (_, _) => await AssignSelectedLeadAsync();
        }

        if (IsAgent)
        {
            _btnConvertLead = new PrimaryButton { Text = "Convert to Customer", Glyph = Glyphs.Convert, Enabled = false };
            _btnConvertLead.Click += async (_, _) => await ConvertSelectedLeadAsync();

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
        GridStyler.EnableScrollForwarding(_leadsGrid);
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

        _masterFooterPanel = new BufferedPanel { BackColor = Theme.White };
        _masterFooterPanel.Paint += (_, e) => GridStyler.PaintTopDivider(e.Graphics, _masterFooterPanel);
        _lblMasterFooter = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _masterFooterPanel.Controls.Add(_lblMasterFooter);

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
            _btnViewCustomer,
        ]);

        if (_btnAssignLead is not null)
        {
            _masterCard.Controls.Add(_btnAssignLead);
        }

        if (_btnConvertLead is not null)
        {
            _masterCard.Controls.Add(_btnConvertLead);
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
            _masterFooterPanel,
        ]);

        // ---------------- Detail Workspace Card (3 Child Tabs) ----------------
        _detailCard = new CardPanel
        {
            Title = "Lead Workspace",
            Subtitle = "Select an active lead above to inspect its child records.",
        };

        _tabStripPanel = new BufferedPanel { BackColor = Theme.White };
        _tabStripPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Divider);
            e.Graphics.DrawLine(pen, 0, _tabStripPanel.Height - 1, _tabStripPanel.Width, _tabStripPanel.Height - 1);
        };

        _tabButtons =
        [
            new SecondaryButton { Text = "Buyer Inquiries" },
            new SecondaryButton { Text = "Property Submissions" },
            new SecondaryButton { Text = "Customer Interactions" },
            new SecondaryButton { Text = "Documents" },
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

        _tabStripPanel.Controls.AddRange(_tabButtons);
        _tabStripPanel.Controls.Add(_btnChildRefresh);

        _childActionPanel = new BufferedPanel
        {
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
        };
        _childActionPanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _childActionPanel);

        _lblChildActionHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _btnChildDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnChildDetails.Click += (_, _) => ViewSelectedChildDetails();

        _btnDocPreview = new SecondaryButton { Text = "Preview / Download", Visible = false, Enabled = false };
        _btnDocPreview.Click += async (_, _) => await PreviewSelectedLeadDocumentAsync();

        _btnDocHistory = new SecondaryButton { Text = "View History", Visible = false, Enabled = false };
        _btnDocHistory.Click += (_, _) => OpenSelectedDocumentHistory();

        _childActionPanel.Controls.Add(_lblChildActionHint);
        _childActionPanel.Controls.Add(_btnChildDetails);
        _childActionPanel.Controls.Add(_btnDocPreview);
        _childActionPanel.Controls.Add(_btnDocHistory);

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

            _btnDocUpload = new PrimaryButton { Text = "Upload Document", Visible = false, Enabled = false };
            _btnDocUpload.Click += async (_, _) => await UploadOrReplaceSelectedDocumentAsync();

            _childActionPanel.Controls.AddRange(
            [
                _btnChildAdd,
                _btnChildEdit,
                _btnSubmissionAccept,
                _btnSubmissionReject,
                _btnChildDelete,
                _btnDocUpload,
            ]);
        }
        else if (IsAdmin)
        {
            _btnDocReview = new PrimaryButton { Text = "Open Review", Visible = false, Enabled = false };
            _btnDocReview.Click += async (_, _) => await OpenAdminDocumentReviewAsync();
            _childActionPanel.Controls.Add(_btnDocReview);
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
        _interactionsGrid.CellPainting += OnInteractionsGridCellPainting;
        _documentsGrid = CreateChildGrid(BuildDocumentColumns);
        _documentsGrid.CellPainting += OnDocumentsGridCellPainting;

        _detailCard.Controls.AddRange(
        [
            _tabStripPanel,
            _childActionPanel,
            _childBanner,
            _inquiriesGrid,
            _submissionsGrid,
            _interactionsGrid,
            _documentsGrid,
            _lblChildNotice,
        ]);

        _canvas.Controls.Add(_pageTitle);
        if (_btnAddLead is not null)
        {
            _canvas.Controls.Add(_btnAddLead);
        }

        _canvas.Controls.Add(_masterCard);
        _canvas.Controls.Add(_detailCard);

        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport);
        Controls.Add(_scrollBar);

        UpdateLeadActionButtons();
        UpdateChildViewState();
        _isInitialized = true;
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    private DataGridView CreateChildGrid(Action<DataGridView> configureColumns)
    {
        var grid = new DataGridView { Visible = false };
        GridStyler.Apply(grid, this);
        GridStyler.EnableScrollForwarding(grid);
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
                if (_activeTab == 3)
                {
                    OnDocumentRowDoubleClicked();
                }
                else
                {
                    ViewSelectedChildDetails();
                }
            }
        };
        return grid;
    }

    private void BuildLeadsColumns()
    {
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadCode", HeaderText = "Code" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeadType", HeaderText = "Type" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FullName", HeaderText = "Client Name" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Contact", HeaderText = "Email / Phone" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Conversion", HeaderText = "Customer" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Source", HeaderText = "Source" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AssignedAgent", HeaderText = "Assigned Agent" });
        _leadsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UpdatedAt", HeaderText = "Updated" });
        GridStyler.ApplyResponsiveColumns(_leadsGrid, this, LeadsColumnSpecs);
    }

    private void BuildInquiryColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Linked Property" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PreferredType", HeaderText = "Preferred Type" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Location", HeaderText = "Preferred Location" });
        var budgetCol = new DataGridViewTextBoxColumn { Name = "Budget", HeaderText = "Budget Range (₱)" };
        GridStyler.AlignRight(budgetCol);
        grid.Columns.Add(budgetCol);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Message", HeaderText = "Message" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "InquiryDate", HeaderText = "Inquiry Date" });
        GridStyler.ApplyResponsiveColumns(grid, this, InquiryColumnSpecs);
    }

    private void BuildSubmissionColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PropertyName", HeaderText = "Property Name" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PropertyType", HeaderText = "Type" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Address", HeaderText = "Address" });
        var askingPriceCol = new DataGridViewTextBoxColumn { Name = "AskingPrice", HeaderText = "Asking Price (₱)" };
        GridStyler.AlignRight(askingPriceCol);
        grid.Columns.Add(askingPriceCol);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "SubmittedAt", HeaderText = "Submitted" });
        GridStyler.ApplyResponsiveColumns(grid, this, SubmissionColumnSpecs);
    }

    private void BuildInteractionColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "Channel" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Date", HeaderText = "Date & Time" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Subject", HeaderText = "Subject" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Outcome", HeaderText = "Outcome" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordedBy", HeaderText = "Recorded By" });
        GridStyler.ApplyResponsiveColumns(grid, this, InteractionColumnSpecs);
    }

    private void BuildDocumentColumns(DataGridView grid)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DocumentType", HeaderText = "Document Type" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Property / Scope" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Requirement", HeaderText = "Requirement" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Ver." });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "Uploaded File" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "SubmittedAt", HeaderText = "Submitted" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ExpiresAt", HeaderText = "Expires" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Feedback", HeaderText = "Admin Feedback" });
        GridStyler.ApplyResponsiveColumns(grid, this, DocumentColumnSpecs);
    }

    private void OnLeadsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _leadsGrid.Columns[e.ColumnIndex].Name;
        if (colName == "Conversion")
        {
            if (string.Equals(e.Value as string, "Converted", StringComparison.OrdinalIgnoreCase))
            {
                GridStyler.PaintBadgeCell(_leadsGrid, this, e, "Converted");
            }

            return;
        }

        if (colName != "LeadType" && colName != "Status")
        {
            return;
        }

        GridStyler.PaintBadgeCell(_leadsGrid, this, e, e.Value as string);
    }

    private void OnSubmissionsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _submissionsGrid.Columns[e.ColumnIndex].Name != "Status")
        {
            return;
        }

        string label = e.Value as string ?? PropertySubmissionStatuses.Pending;
        GridStyler.PaintBadgeCell(_submissionsGrid, this, e, label);
    }

    private void OnInteractionsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _interactionsGrid.Columns[e.ColumnIndex].Name != "Type")
        {
            return;
        }

        GridStyler.PaintBadgeCell(_interactionsGrid, this, e, e.Value as string);
    }

    private void OnDocumentsGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = _documentsGrid.Columns[e.ColumnIndex].Name;
        if (colName != "Requirement" && colName != "Status")
        {
            return;
        }

        GridStyler.PaintBadgeCell(_documentsGrid, this, e, e.Value as string);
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
            await LoadLeadsAsync();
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
            int gapCards = this.Px(Theme.Spacing.Large);
            int width = Math.Max(this.Px(540), hostWidth - pad * 2);

            if (_btnAddLead is not null)
            {
                int addBtnW = GridStyler.MeasureButtonWidth(this, _btnAddLead, 136);
                _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addBtnW - this.Px(16)), this.Px(60));
                _btnAddLead.Bounds = new Rectangle(pad + width - addBtnW, pad + this.Px(6), addBtnW, this.Px(40));
            }
            else
            {
                _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
            }

            int topStart = _pageTitle.Bottom + this.Px(12);
            int availableForCards = Math.Max(0, hostHeight - topStart - gapCards - pad);
            int minMasterHeight = this.Px(430);
            int minDetailHeight = this.Px(390);

            int masterHeight;
            int detailHeight;
            if (availableForCards >= minMasterHeight + minDetailHeight)
            {
                masterHeight = Math.Max(minMasterHeight, availableForCards / 2);
                detailHeight = Math.Max(minDetailHeight, availableForCards - masterHeight);
            }
            else
            {
                masterHeight = minMasterHeight;
                detailHeight = minDetailHeight;
            }

            _masterCard.Bounds = new Rectangle(pad, topStart, width, masterHeight);
            _detailCard.Bounds = new Rectangle(pad, _masterCard.Bottom + gapCards, width, detailHeight);

            LayoutMasterCard();
            LayoutDetailCard();

            int totalCanvasHeight = _detailCard.Bottom + pad;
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

        var area = _masterCard.DisplayRectangle;
        int y = area.Top;
        int ctrlH = this.Px(GridStyler.ControlHeight);
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int gap = this.Px(GridStyler.ToolbarGap);
        int rowGap = this.Px(GridStyler.ToolbarRowGap);
        int sectionGap = this.Px(GridStyler.SectionGap);

        int typeW = this.Px(104);
        int statusW = this.Px(120);
        int agentFilterW = _cmbAgentFilter is not null ? this.Px(168) : 0;
        int filterTotalW = typeW + gap + statusW + (agentFilterW > 0 ? gap + agentFilterW : 0);

        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefreshLeads, 96);
        int detailsW = GridStyler.MeasureButtonWidth(this, _btnLeadDetails, 112);
        int viewCustomerW = GridStyler.MeasureButtonWidth(this, _btnViewCustomer, 134);
        int assignW = _btnAssignLead is not null ? GridStyler.MeasureButtonWidth(this, _btnAssignLead, 126) : 0;
        int convertW = _btnConvertLead is not null ? GridStyler.MeasureButtonWidth(this, _btnConvertLead, 174) : 0;
        int editW = _btnEditLead is not null ? GridStyler.MeasureButtonWidth(this, _btnEditLead, 80) : 0;
        int archiveW = _btnArchiveLead is not null ? GridStyler.MeasureButtonWidth(this, _btnArchiveLead, 92) : 0;

        int actionButtonsW = refreshW + gap + detailsW + gap + viewCustomerW +
                             (assignW > 0 ? gap + assignW : 0) +
                             (convertW > 0 ? gap + convertW : 0) +
                             (editW > 0 ? gap + editW : 0) +
                             (archiveW > 0 ? gap + archiveW : 0);

        int minSearchW = this.Px(170);
        int nextY;

        if (area.Width - filterTotalW - actionButtonsW - gap * 2 >= minSearchW)
        {
            int right = LayoutMasterActionButtonsSingleRow(area.Right, y, btnH, gap, refreshW, detailsW, viewCustomerW, assignW, convertW, editW, archiveW);
            int searchW = Math.Max(minSearchW, right - gap - filterTotalW - area.Left);
            LayoutMasterFilterRow(area.Left, y + (btnH - ctrlH) / 2, searchW, typeW, statusW, agentFilterW, gap, ctrlH);
            nextY = y + btnH + sectionGap;
        }
        else
        {
            if (area.Width - filterTotalW - gap >= minSearchW)
            {
                int searchW = Math.Max(minSearchW, area.Width - filterTotalW - gap);
                LayoutMasterFilterRow(area.Left, y + (btnH - ctrlH) / 2, searchW, typeW, statusW, agentFilterW, gap, ctrlH);
                y += btnH + rowGap;
            }
            else
            {
                _txtSearch.Bounds = new Rectangle(area.Left, y + (btnH - ctrlH) / 2, area.Width, ctrlH);
                y += ctrlH + rowGap;
                LayoutMasterFilterDropdownsOnly(area.Left, y, typeW, statusW, agentFilterW, gap, ctrlH);
                y += ctrlH + rowGap;
            }

            nextY = LayoutMasterActionButtonsWrapped(area.Left, area.Width, y, btnH, gap, rowGap, refreshW, detailsW, viewCustomerW, assignW, convertW, editW, archiveW) + sectionGap;
        }

        if (_masterBanner.Visible)
        {
            nextY = LayoutBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(GridStyler.FooterHeight);
        int footerGap = this.Px(8);
        int gridH = Math.Max(this.Px(140), area.Bottom - nextY - footerH - footerGap);
        _leadsGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_leadsGrid, this, LeadsColumnSpecs);

        _masterFooterPanel.Bounds = new Rectangle(area.Left, _leadsGrid.Bottom + footerGap, area.Width, footerH);
        _lblMasterFooter.Bounds = new Rectangle(0, this.Px(4), area.Width, footerH - this.Px(4));

        int emptyTop = _leadsGrid.Top + _leadsGrid.ColumnHeadersHeight + this.Px(8);
        int emptyH = Math.Max(this.Px(40), _leadsGrid.Bottom - emptyTop - this.Px(8));
        _lblMasterEmpty.Bounds = new Rectangle(_leadsGrid.Left + this.Px(14), emptyTop, Math.Max(this.Px(100), _leadsGrid.Width - this.Px(28)), emptyH);
        if (_lblMasterEmpty.Visible)
        {
            _lblMasterEmpty.BringToFront();
        }
    }

    private void LayoutMasterFilterRow(int left, int y, int searchW, int typeW, int statusW, int agentFilterW, int gap, int ctrlH)
    {
        _txtSearch.Bounds = new Rectangle(left, y, searchW, ctrlH);
        _cmbTypeFilter.Bounds = new Rectangle(_txtSearch.Right + gap, y, typeW, ctrlH);
        _cmbStatusFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, y, statusW, ctrlH);
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, y, agentFilterW, ctrlH);
        }
    }

    private void LayoutMasterFilterDropdownsOnly(int left, int y, int typeW, int statusW, int agentFilterW, int gap, int ctrlH)
    {
        _cmbTypeFilter.Bounds = new Rectangle(left, y, typeW, ctrlH);
        _cmbStatusFilter.Bounds = new Rectangle(_cmbTypeFilter.Right + gap, y, statusW, ctrlH);
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Bounds = new Rectangle(_cmbStatusFilter.Right + gap, y, agentFilterW, ctrlH);
        }
    }

    private int LayoutMasterActionButtonsSingleRow(
        int right, int y, int btnH, int gap,
        int refreshW, int detailsW, int viewCustomerW, int assignW, int convertW, int editW, int archiveW)
    {
        if (_btnArchiveLead is not null)
        {
            _btnArchiveLead.Bounds = new Rectangle(right - archiveW, y, archiveW, btnH);
            right = _btnArchiveLead.Left - gap;
        }

        if (_btnEditLead is not null)
        {
            _btnEditLead.Bounds = new Rectangle(right - editW, y, editW, btnH);
            right = _btnEditLead.Left - gap;
        }

        if (_btnConvertLead is not null)
        {
            _btnConvertLead.Bounds = new Rectangle(right - convertW, y, convertW, btnH);
            right = _btnConvertLead.Left - gap;
        }

        if (_btnAssignLead is not null)
        {
            _btnAssignLead.Bounds = new Rectangle(right - assignW, y, assignW, btnH);
            right = _btnAssignLead.Left - gap;
        }

        _btnViewCustomer.Bounds = new Rectangle(right - viewCustomerW, y, viewCustomerW, btnH);
        right = _btnViewCustomer.Left - gap;

        _btnLeadDetails.Bounds = new Rectangle(right - detailsW, y, detailsW, btnH);
        right = _btnLeadDetails.Left - gap;

        _btnRefreshLeads.Bounds = new Rectangle(right - refreshW, y, refreshW, btnH);
        return _btnRefreshLeads.Left;
    }

    private int LayoutMasterActionButtonsWrapped(
        int left, int width, int y, int btnH, int gap, int rowGap,
        int refreshW, int detailsW, int viewCustomerW, int assignW, int convertW, int editW, int archiveW)
    {
        var ordered = new List<(Control Btn, int W)>(7);
        ordered.Add((_btnRefreshLeads, refreshW));
        ordered.Add((_btnLeadDetails, detailsW));
        ordered.Add((_btnViewCustomer, viewCustomerW));
        if (_btnAssignLead is not null) ordered.Add((_btnAssignLead, assignW));
        if (_btnConvertLead is not null) ordered.Add((_btnConvertLead, convertW));
        if (_btnEditLead is not null) ordered.Add((_btnEditLead, editW));
        if (_btnArchiveLead is not null) ordered.Add((_btnArchiveLead, archiveW));

        var rows = new List<List<(Control Btn, int W)>> { new() };
        int currentRowW = 0;
        foreach (var item in ordered)
        {
            int nextW = currentRowW == 0 ? item.W : currentRowW + gap + item.W;
            if (rows[^1].Count > 0 && nextW > width)
            {
                rows.Add(new List<(Control Btn, int W)> { item });
                currentRowW = item.W;
            }
            else
            {
                rows[^1].Add(item);
                currentRowW = nextW;
            }
        }

        int curY = y;
        foreach (var row in rows)
        {
            int totalW = row.Sum(r => r.W) + gap * Math.Max(0, row.Count - 1);
            int curX = Math.Max(left, left + width - totalW);
            foreach (var (btn, w) in row)
            {
                btn.Bounds = new Rectangle(curX, curY, w, btnH);
                curX += w + gap;
            }

            curY += btnH + rowGap;
        }

        return curY - rowGap;
    }

    private void LayoutDetailCard()
    {
        _lblChildBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblChildActionHint.Font = Theme.GetFont(ThemeFont.Small, this);
        _lblChildNotice.Font = Theme.GetFont(ThemeFont.Body, this);

        GridStyler.Apply(_inquiriesGrid, this);
        GridStyler.Apply(_submissionsGrid, this);
        GridStyler.Apply(_interactionsGrid, this);
        GridStyler.Apply(_documentsGrid, this);

        var area = _detailCard.DisplayRectangle;
        int btnH = this.Px(GridStyler.ToolbarButtonHeight);
        int gap = this.Px(GridStyler.ToolbarGap);
        int sectionGap = this.Px(GridStyler.SectionGap);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnChildRefresh, 96);
        int tabBottomPad = this.Px(8);
        ReadOnlySpan<int> minTabWidths = [this.Px(142), this.Px(144), this.Px(148), this.Px(120)];
        int[] tabWidths = new int[_tabButtons.Length];
        int totalTabsW = 0;
        for (int i = 0; i < _tabButtons.Length; i++)
        {
            tabWidths[i] = Math.Max(minTabWidths[i], GridStyler.MeasureButtonWidth(this, _tabButtons[i], 116));
            totalTabsW += tabWidths[i] + (i > 0 ? gap : 0);
        }

        if (totalTabsW + gap + refreshW <= area.Width)
        {
            int tabStripH = btnH + tabBottomPad;
            _tabStripPanel.Bounds = new Rectangle(area.Left, area.Top, area.Width, tabStripH);
            int tabX = 0;
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                _tabButtons[i].Bounds = new Rectangle(tabX, 0, tabWidths[i], btnH);
                tabX = _tabButtons[i].Right + gap;
            }
            _btnChildRefresh.Bounds = new Rectangle(area.Width - refreshW, 0, refreshW, btnH);
        }
        else
        {
            int rowGap = this.Px(6);
            int tabX = 0;
            int tabY = 0;
            int maxTabsRight = Math.Max(this.Px(160), area.Width - refreshW - gap);
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                if (tabX > 0 && tabX + tabWidths[i] > maxTabsRight)
                {
                    tabX = 0;
                    tabY += btnH + rowGap;
                }
                _tabButtons[i].Bounds = new Rectangle(tabX, tabY, tabWidths[i], btnH);
                tabX = _tabButtons[i].Right + gap;
            }
            _btnChildRefresh.Bounds = new Rectangle(area.Width - refreshW, 0, refreshW, btnH);
            _tabStripPanel.Bounds = new Rectangle(area.Left, area.Top, area.Width, tabY + btnH + tabBottomPad);
        }

        int actionY = _tabStripPanel.Bottom + sectionGap;
        LayoutChildActionPanel(area.Left, actionY, area.Width);

        int contentY = _childActionPanel.Bottom + sectionGap;
        if (_childBanner.Visible)
        {
            contentY = LayoutBanner(_childBanner, _lblChildBanner, _btnChildRetry, area.Left, contentY, area.Width, gap);
        }

        var contentRect = new Rectangle(area.Left, contentY, area.Width, Math.Max(this.Px(140), area.Bottom - contentY));
        _inquiriesGrid.Bounds = contentRect;
        _submissionsGrid.Bounds = contentRect;
        _interactionsGrid.Bounds = contentRect;
        _documentsGrid.Bounds = contentRect;

        GridStyler.ApplyResponsiveColumns(_inquiriesGrid, this, InquiryColumnSpecs);
        GridStyler.ApplyResponsiveColumns(_submissionsGrid, this, SubmissionColumnSpecs);
        GridStyler.ApplyResponsiveColumns(_interactionsGrid, this, InteractionColumnSpecs);
        GridStyler.ApplyResponsiveColumns(_documentsGrid, this, DocumentColumnSpecs);

        _lblChildNotice.Bounds = new Rectangle(contentRect.Left + this.Px(12), contentRect.Top + this.Px(12), Math.Max(this.Px(100), contentRect.Width - this.Px(24)), Math.Max(this.Px(40), contentRect.Height - this.Px(24)));
        if (_lblChildNotice.Visible)
        {
            _lblChildNotice.BringToFront();
        }
    }

    private int LayoutChildActionPanel(int left, int top, int width)
    {
        if (_activeTab == 3)
        {
            var docButtons = new List<Control> { _btnDocPreview, _btnDocHistory };
            Control? primaryDocBtn = null;
            if (_btnDocUpload is not null)
            {
                docButtons.Insert(0, _btnDocUpload);
                primaryDocBtn = _btnDocUpload;
            }
            else if (_btnDocReview is not null)
            {
                docButtons.Insert(0, _btnDocReview);
                primaryDocBtn = _btnDocReview;
            }

            return GridStyler.LayoutActionStrip(
                this,
                _childActionPanel,
                _lblChildActionHint,
                docButtons,
                left,
                top,
                width,
                minInlineHintLogicalWidth: 200,
                detailsLogicalMinWidth: 110,
                defaultButtonLogicalMinWidth: 96,
                primaryAddButton: primaryDocBtn);
        }

        var buttons = new List<Control> { _btnChildDetails };
        if (_btnChildDelete is not null) buttons.Insert(0, _btnChildDelete);
        if (_btnSubmissionReject is not null && _btnSubmissionReject.Visible) buttons.Insert(0, _btnSubmissionReject);
        if (_btnSubmissionAccept is not null && _btnSubmissionAccept.Visible) buttons.Insert(0, _btnSubmissionAccept);
        if (_btnChildEdit is not null) buttons.Insert(0, _btnChildEdit);
        if (_btnChildAdd is not null) buttons.Insert(0, _btnChildAdd);

        return GridStyler.LayoutActionStrip(
            this,
            _childActionPanel,
            _lblChildActionHint,
            buttons,
            left,
            top,
            width,
            minInlineHintLogicalWidth: 200,
            detailsLogicalMinWidth: 106,
            defaultButtonLogicalMinWidth: 80,
            primaryAddButton: _btnChildAdd);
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

        return banner.Bottom + this.Px(GridStyler.ToolbarRowGap);
    }

    private void UpdateSubtitle()
    {
        _pageTitle.Subtitle = _controller.BuildHeaderSubtitle();
    }

    // =======================================================================
    // Master Leads Operations
    // =======================================================================
    public async Task LoadLeadsAsync(int? selectLeadIdAfterLoad = null, bool clearSelection = false)
    {
        if (selectLeadIdAfterLoad.HasValue)
        {
            _pendingSelectLeadId = selectLeadIdAfterLoad;
        }

        if (_isLoadingLeads || IsDisposed)
        {
            return;
        }

        _isLoadingLeads = true;
        UpdateLeadActionButtons();
        UpdateMasterEmptyAndFooter(visibleCount: _leadsGrid.Rows.Count);

        try
        {
            var result = await _controller.LoadLeadsAsync(_viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded)
            {
                PopulateAgentFilterOptions();
                HideBanner(_masterBanner, _btnMasterRetry);
                int? effectiveTargetLeadId = _pendingSelectLeadId ?? selectLeadIdAfterLoad;
                _pendingSelectLeadId = null;
                ApplyLeadFilter(effectiveTargetLeadId, clearSelection);
            }
            else
            {
                ApplyLeadFilter(clearSelection: true);
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, result.ErrorMessage ?? "Unable to load leads.", BannerKind.Error, showRetry: true);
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

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null)
        {
            return;
        }

        var prev = _cmbAgentFilter.SelectedItem as LeadAgentFilterOption;
        _isUpdatingAgentFilter = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            foreach (var option in _controller.BuildAgentFilterOptions())
            {
                _cmbAgentFilter.Items.Add(option);
            }

            int idxToSelect = 0;
            if (prev is not null)
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is LeadAgentFilterOption opt &&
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
        string query = _txtSearch.Text;
        string? typeFilter = _cmbTypeFilter.SelectedItem?.ToString();
        string? statusFilter = _cmbStatusFilter.SelectedItem?.ToString();
        var agentFilter = _cmbAgentFilter?.SelectedItem as LeadAgentFilterOption;

        var list = _controller.FilterLeads(query, typeFilter, statusFilter, agentFilter);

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
                string agentDisplay = _controller.ResolveAgentDisplay(lead.AssignedAgentUserId);
                DateTime displayDate = lead.UpdatedAt ?? lead.CreatedAt;

                int idx = _leadsGrid.Rows.Add(
                    lead.LeadCode,
                    lead.LeadType,
                    lead.FullName,
                    string.IsNullOrWhiteSpace(contact) ? "—" : contact,
                    lead.Status,
                    lead.IsConverted ? "Converted" : "—",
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
        GridStyler.ApplyResponsiveColumns(_leadsGrid, this, LeadsColumnSpecs);
        _ = OnSelectedLeadChangedAsync(forceReload: true);
    }

    private void UpdateMasterEmptyAndFooter(int visibleCount)
    {
        _lblMasterFooter.Text = _controller.BuildMasterFooterMessage(visibleCount, _isLoadingLeads);

        if (_leadsGrid.Rows.Count > 0)
        {
            _lblMasterEmpty.Visible = false;
            return;
        }

        _lblMasterEmpty.Text = _controller.BuildMasterEmptyStateMessage(_isLoadingLeads);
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
        bool masterBusy = _isLoadingLeads || _isMutatingLead;
        var state = _controller.EvaluateLeadActionState(selected, masterBusy);

        _btnRefreshLeads.Enabled = state.CanRefresh;
        _btnMasterRetry.Enabled = state.CanRetry;
        _cmbTypeFilter.Enabled = state.CanFilter;
        _cmbStatusFilter.Enabled = state.CanFilter;
        if (_cmbAgentFilter is not null)
        {
            _cmbAgentFilter.Enabled = state.CanFilter;
        }

        _btnLeadDetails.Enabled = state.CanViewDetails;
        _btnViewCustomer.Enabled = state.CanViewCustomer;

        if (_btnAddLead is not null)
        {
            _btnAddLead.Enabled = state.CanAdd;
        }

        if (_btnAssignLead is not null)
        {
            _btnAssignLead.Enabled = state.CanAssign;
        }

        if (_btnConvertLead is not null)
        {
            _btnConvertLead.Enabled = state.CanConvert;
        }

        if (_btnEditLead is not null)
        {
            _btnEditLead.Enabled = state.CanEdit;
        }

        if (_btnArchiveLead is not null)
        {
            _btnArchiveLead.Enabled = state.CanArchive;
        }
    }

    private async Task OnSelectedLeadChangedAsync(bool forceReload = false)
    {
        UpdateLeadActionButtons();
        var selected = GetSelectedLead();

        if (selected is null)
        {
            _childLoadCts?.Cancel();
            _controller.ClearChildState();
            _leadDocumentsChecklist = null;
            _documentsLoadError = null;
            _loadedDocumentsLeadId = null;
            _detailCard.Title = "Lead Workspace";
            _detailCard.Subtitle = "Select an active lead above to inspect its records.";
            HideBanner(_childBanner, _btnChildRetry);
            UpdateTabLabels();
            UpdateChildViewState();
            return;
        }

        string agentDisplay = _controller.ResolveAgentDisplay(selected.AssignedAgentUserId);
        string customerSuffix = selected.IsConverted && !string.IsNullOrWhiteSpace(selected.CustomerCode)
            ? $" • Customer: {selected.CustomerCode}"
            : string.Empty;
        _detailCard.Title = $"Lead Workspace — {selected.FullName} ({selected.LeadCode} • {selected.LeadType})";
        _detailCard.Subtitle = $"Status: {selected.Status} • Agent: {agentDisplay}{customerSuffix}";

        // Auto-switch between Buyer Inquiries (tab 0) and Property Submissions (tab 1) when selecting the opposite LeadType.
        _activeTab = LeadsController.ResolvePreferredChildTab(selected, _activeTab);

        if (forceReload || _controller.LoadedChildLeadId != selected.LeadId)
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

        using var dialog = new LeadDetailsDialog(_api, _controller, selected, _controller.AgentLookup);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _controller.IsAuthenticated && dialog.CurrentLead.LeadId == selected.LeadId)
        {
            if (_controller.ReplaceCachedLead(dialog.CurrentLead))
            {
                ApplyLeadFilter(preferredLeadId: selected.LeadId);
            }
        }
    }

    private async Task ViewSelectedCustomerAsync()
    {
        var selected = GetSelectedLead();
        if (selected is not { IsConverted: true } || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        CustomerDto? customer = null;
        _isMutatingLead = true;
        UpdateLeadActionButtons();
        ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, "Loading customer record...", BannerKind.Info, showRetry: false);

        try
        {
            var result = await _controller.LoadCustomerForLeadAsync(selected.LeadId, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                customer = result.Data;
                HideBanner(_masterBanner, _btnMasterRetry);
            }
            else
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry, result.ErrorMessage ?? "Unable to load customer.", BannerKind.Error, showRetry: false);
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

        if (customer is not null && !IsDisposed)
        {
            using var dialog = new CustomerDetailsDialog(_api, customer, _controller.AgentLookup, allowNavigateToLead: false);
            dialog.ShowDialog(FindForm());
        }
    }

    private async Task ConvertSelectedLeadAsync()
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

        if (!_controller.CanConvertLead(selected, out _))
        {
            ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                "Only your active, unconverted Qualified leads can be converted to a customer.",
                BannerKind.Error, showRetry: false);
            return;
        }

        using var dialog = new ConvertLeadDialog(_controller, selected, _controller.AgentLookup);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.ConvertedCustomer is not null && !IsDisposed)
        {
            var converted = dialog.ConvertedCustomer;
            await LoadLeadsAsync(selectLeadIdAfterLoad: selected.LeadId);
            if (!_controller.HasMasterLoadError && !IsDisposed)
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    $"Converted lead '{selected.LeadCode} — {selected.FullName}' into customer '{converted.CustomerCode}'.",
                    BannerKind.Success, showRetry: false);
            }

            LeadConverted?.Invoke(this, converted);
        }
    }

    private async Task AddLeadAsync()
    {
        if (!IsAgent || _isLoadingLeads || _isMutatingLead || IsDisposed)
        {
            return;
        }

        using var dialog = new LeadEditorDialog(_controller, existing: null);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var created = dialog.SavedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: created?.LeadId);
            if (!_controller.HasMasterLoadError && created is not null)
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

        using var dialog = new LeadEditorDialog(_controller, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.SavedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: updated?.LeadId ?? selected.LeadId);
            if (!_controller.HasMasterLoadError && updated is not null)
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

        string currentDisplay = _controller.ResolveAgentDisplay(selected.AssignedAgentUserId);
        using var dialog = new AssignAgentDialog(_controller, selected, _controller.Agents, currentDisplay);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedLead;
            await LoadLeadsAsync(selectLeadIdAfterLoad: updated?.LeadId ?? selected.LeadId);
            if (!_controller.HasMasterLoadError && updated is not null)
            {
                string assignedName = _controller.ResolveAgentDisplay(updated.AssignedAgentUserId);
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
            var result = await _controller.ArchiveLeadAsync(selected, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded)
            {
                _isMutatingLead = false;
                await LoadLeadsAsync(clearSelection: false);
                if (!_controller.HasMasterLoadError && !IsDisposed)
                {
                    ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                        result.SuccessMessage ?? $"Archived lead '{selected.LeadCode} — {selected.FullName}'.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                ShowBanner(_masterBanner, _lblMasterBanner, _btnMasterRetry,
                    result.ErrorMessage ?? "Unable to archive lead.",
                    BannerKind.Error, showRetry: true);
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
        if (!forceReload &&
            _controller.LoadedChildLeadId == lead.LeadId &&
            _loadedDocumentsLeadId == lead.LeadId)
        {
            return;
        }

        _childLoadCts?.Cancel();
        _childLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _childLoadCts = cts;

        _isLoadingChildren = true;
        HideBanner(_childBanner, _btnChildRetry);
        UpdateChildViewState();

        try
        {
            var childrenTask = _controller.LoadChildrenForLeadAsync(lead, cts.Token);
            var docsTask = _documentsController.LoadLeadChecklistAsync(lead.LeadId, propertyId: null, cts.Token);
            await Task.WhenAll(childrenTask, docsTask);

            var result = childrenTask.Result;
            var docsResult = docsTask.Result;
            if (IsDisposed || cts.IsCancellationRequested || result.WasCanceled || result.SessionExpired || docsResult.SessionExpired)
            {
                return;
            }

            if (docsResult.Succeeded)
            {
                _leadDocumentsChecklist = docsResult.Checklist;
                _documentsLoadError = null;
                _loadedDocumentsLeadId = lead.LeadId;
            }
            else if (!docsResult.WasCanceled)
            {
                _leadDocumentsChecklist = null;
                _documentsLoadError = docsResult.ErrorMessage ?? "Unable to load customer document checklist.";
                _loadedDocumentsLeadId = null;
            }

            if (result.Succeeded)
            {
                PopulateChildGrids(selectChildIdAfterLoad, clearChildSelection);
                UpdateTabLabels();
            }
            else
            {
                PopulateChildGrids(clearSelection: true);
                UpdateTabLabels();
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, result.ErrorMessage ?? "Unable to load child records.", BannerKind.Error, showRetry: true);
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

            foreach (var inq in _controller.Inquiries)
            {
                string propText = _controller.ResolvePropertyDisplay(inq.PropertyId);

                string budget = (inq.MinBudget, inq.MaxBudget) switch
                {
                    (decimal min, decimal max) => $"{Formatters.Currency(min)} – {Formatters.Currency(max)}",
                    (decimal min, null) => $"From {Formatters.Currency(min)}",
                    (null, decimal max) => $"Up to {Formatters.Currency(max)}",
                    _ => "—",
                };

                int row = _inquiriesGrid.Rows.Add(
                    string.IsNullOrWhiteSpace(inq.InquiryCode) ? $"#{inq.BuyerInquiryId}" : inq.InquiryCode,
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

            foreach (var sub in _controller.Submissions)
            {
                int row = _submissionsGrid.Rows.Add(
                    string.IsNullOrWhiteSpace(sub.SubmissionCode) ? $"#{sub.PropertySubmissionId}" : sub.SubmissionCode,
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

            foreach (var item in _controller.Interactions)
            {
                string recorderDisplay = _controller.ResolveAgentDisplay(
                    item.RecordedByUserId,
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

            // 4. Customer & Seller-Property Verification Documents
            var prevDocKey = clearSelection
                ? default((string DocType, int? PropertyId)?)
                : (_documentsGrid.SelectedRows.Count > 0 && _documentsGrid.SelectedRows[0].Tag is CustomerDocumentChecklistItemDto prevItem
                    ? (prevItem.DocumentType, prevItem.PropertyId)
                    : default((string DocType, int? PropertyId)?));

            _documentsGrid.SuspendLayout();
            _documentsGrid.Rows.Clear();
            int docRowToSelect = -1;

            if (_leadDocumentsChecklist is not null)
            {
                foreach (var item in _leadDocumentsChecklist.Items)
                {
                    var doc = item.Document;
                    string propertyScope = CustomerDocumentDisplayFormatter.FormatPropertyScope(
                        item.IsPropertyScoped,
                        item.PropertyId,
                        item.PropertyCode,
                        item.PropertyName);
                    string effectiveStatus = CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc);
                    string versionText = doc is not null ? $"v{doc.CurrentVersionNumber}" : "—";
                    string fileName = doc is not null ? doc.OriginalFileName : "—";
                    string submittedText = doc is not null ? FormatLocalDateTime(doc.UploadedAtUtc) : "—";
                    string expiresText = doc is not null
                        ? CustomerDocumentDisplayFormatter.FormatExpirationDate(doc.ExpirationDate, doc.IsExpired)
                        : "—";
                    string feedbackText = CustomerDocumentDisplayFormatter.FormatFeedback(doc);

                    int row = _documentsGrid.Rows.Add(
                        item.DocumentTypeLabel,
                        propertyScope,
                        item.RequirementLevel,
                        effectiveStatus,
                        versionText,
                        fileName,
                        submittedText,
                        expiresText,
                        feedbackText);
                    _documentsGrid.Rows[row].Tag = item;

                    if (selectChildId.HasValue && doc?.CustomerDocumentId == selectChildId.Value)
                    {
                        docRowToSelect = row;
                    }
                    else if (prevDocKey.HasValue &&
                             string.Equals(prevDocKey.Value.DocType, item.DocumentType, StringComparison.OrdinalIgnoreCase) &&
                             prevDocKey.Value.PropertyId == item.PropertyId)
                    {
                        docRowToSelect = row;
                    }
                }
            }

            RestoreGridSelection(_documentsGrid, docRowToSelect);
            _documentsGrid.ResumeLayout();

            GridStyler.ApplyResponsiveColumns(_inquiriesGrid, this, InquiryColumnSpecs);
            GridStyler.ApplyResponsiveColumns(_submissionsGrid, this, SubmissionColumnSpecs);
            GridStyler.ApplyResponsiveColumns(_interactionsGrid, this, InteractionColumnSpecs);
            GridStyler.ApplyResponsiveColumns(_documentsGrid, this, DocumentColumnSpecs);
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
        var (inqLabel, subLabel, interLabel) = _controller.BuildTabLabels(GetSelectedLead());
        _tabButtons[0].Text = inqLabel;
        _tabButtons[1].Text = subLabel;
        _tabButtons[2].Text = interLabel;
        _tabButtons[3].Text = GetSelectedLead() is null
            ? "Documents"
            : CustomerDocumentsController.BuildDocumentsTabLabel(_leadDocumentsChecklist, _documentsLoadError is not null);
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
        bool tabMatchesLead = LeadsController.IsTabApplicableToLead(lead, _activeTab);
        bool hasTabError = _activeTab == 3 ? _documentsLoadError is not null : _controller.HasChildLoadError;

        if (lead is null || !tabMatchesLead || _isLoadingChildren || hasTabError)
        {
            HideAllChildGrids();
        }
        else
        {
            _inquiriesGrid.Visible = _activeTab == 0;
            _submissionsGrid.Visible = _activeTab == 1;
            _interactionsGrid.Visible = _activeTab == 2;
            _documentsGrid.Visible = _activeTab == 3;
        }

        string? notice;
        if (_activeTab == 3)
        {
            if (lead is null)
            {
                notice = "Select an active lead in the directory above to inspect or upload verification documents.";
            }
            else if (_isLoadingChildren)
            {
                notice = "Loading customer verification documents...";
            }
            else if (_documentsLoadError is not null)
            {
                notice = _documentsLoadError;
            }
            else if (_documentsGrid.Rows.Count == 0)
            {
                notice = "No document checklist items found for this lead.";
            }
            else
            {
                notice = null;
            }
        }
        else
        {
            notice = _controller.BuildChildNoticeMessage(
                lead,
                _activeTab,
                _isLoadingChildren,
                ActiveChildGrid.Rows.Count);
        }

        if (string.IsNullOrWhiteSpace(notice))
        {
            _lblChildNotice.Visible = false;
        }
        else
        {
            _lblChildNotice.Text = notice;
            _lblChildNotice.Visible = true;
        }

        UpdateChildActionButtons();
        LayoutDetailCard();
    }

    private void HideAllChildGrids()
    {
        _inquiriesGrid.Visible = false;
        _submissionsGrid.Visible = false;
        _interactionsGrid.Visible = false;
        _documentsGrid.Visible = false;
    }

    private DataGridView ActiveChildGrid => _activeTab switch
    {
        0 => _inquiriesGrid,
        1 => _submissionsGrid,
        2 => _interactionsGrid,
        _ => _documentsGrid,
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
        bool busy = _isLoadingChildren || _isMutatingChild;

        if (_activeTab == 3)
        {
            _btnChildDetails.Visible = false;
            if (_btnChildAdd is not null) _btnChildAdd.Visible = false;
            if (_btnChildEdit is not null) _btnChildEdit.Visible = false;
            if (_btnSubmissionAccept is not null) _btnSubmissionAccept.Visible = false;
            if (_btnSubmissionReject is not null) _btnSubmissionReject.Visible = false;
            if (_btnChildDelete is not null) _btnChildDelete.Visible = false;

            var docItem = item as CustomerDocumentChecklistItemDto;
            var docState = _documentsController.EvaluateChecklistActionState(
                docItem,
                LeadStatuses.IsClosedOrLost(lead?.Status),
                busy);

            _btnChildRefresh.Enabled = lead is not null && !busy;
            _btnChildRetry.Enabled = lead is not null && !busy;
            _btnDocPreview.Visible = true;
            _btnDocPreview.Enabled = docState.CanPreview;
            _btnDocHistory.Visible = true;
            _btnDocHistory.Enabled = docState.CanViewHistory;

            if (_btnDocUpload is not null)
            {
                _btnDocUpload.Visible = true;
                _btnDocUpload.Text = docState.UploadButtonText;
                _btnDocUpload.Enabled = docState.CanUpload || docState.CanReplace;
            }

            if (_btnDocReview is not null)
            {
                _btnDocReview.Visible = true;
                _btnDocReview.Enabled = docState.CanReview;
            }

            _lblChildActionHint.Text = _leadDocumentsChecklist is { VerificationSummary.Length: > 0 } && docItem is null
                ? _leadDocumentsChecklist.VerificationSummary
                : docState.ActionHint;
            return;
        }

        _btnDocPreview.Visible = false;
        _btnDocHistory.Visible = false;
        if (_btnDocUpload is not null) _btnDocUpload.Visible = false;
        if (_btnDocReview is not null) _btnDocReview.Visible = false;

        _btnChildDetails.Visible = true;
        if (_btnChildAdd is not null) _btnChildAdd.Visible = true;
        if (_btnChildEdit is not null) _btnChildEdit.Visible = true;
        if (_btnChildDelete is not null) _btnChildDelete.Visible = true;

        var state = _controller.EvaluateChildActionState(lead, _activeTab, item, busy);

        _btnChildRefresh.Enabled = state.CanRefresh;
        _btnChildRetry.Enabled = state.CanRetry;
        _btnChildDetails.Enabled = state.CanViewDetails;

        if (_btnSubmissionAccept is not null)
        {
            _btnSubmissionAccept.Visible = state.ShowSubmissionActions;
            _btnSubmissionAccept.Enabled = state.CanAcceptSubmission;
        }

        if (_btnSubmissionReject is not null)
        {
            _btnSubmissionReject.Visible = state.ShowSubmissionActions;
            _btnSubmissionReject.Enabled = state.CanRejectSubmission;
        }

        if (_btnChildAdd is not null)
        {
            _btnChildAdd.Enabled = state.CanAdd;
        }

        if (_btnChildEdit is not null)
        {
            _btnChildEdit.Enabled = state.CanEdit;
        }

        if (_btnChildDelete is not null)
        {
            _btnChildDelete.Enabled = state.CanDelete;
        }

        _lblChildActionHint.Text = state.ActionHint;
    }

    private void OnDocumentRowDoubleClicked()
    {
        var item = GetSelectedChildItem() as CustomerDocumentChecklistItemDto;
        if (item is null)
        {
            return;
        }

        if (IsAdmin && item.HasSubmission && item.Document is not null)
        {
            _ = OpenAdminDocumentReviewAsync();
            return;
        }

        if (IsAgent && (!item.HasSubmission || CustomerDocumentStatuses.CanAgentReplace(item.Document)))
        {
            _ = UploadOrReplaceSelectedDocumentAsync();
            return;
        }

        if (item.HasSubmission && item.Document is not null)
        {
            OpenSelectedDocumentHistory();
        }
    }

    private async Task UploadOrReplaceSelectedDocumentAsync()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem() as CustomerDocumentChecklistItemDto;
        if (!IsAgent ||
            lead is null ||
            item is null ||
            LeadStatuses.IsClosedOrLost(lead.Status) ||
            _isLoadingChildren ||
            _isMutatingChild ||
            IsDisposed)
        {
            return;
        }

        bool canUploadOrReplace = !item.HasSubmission || CustomerDocumentStatuses.CanAgentReplace(item.Document);
        if (!canUploadOrReplace)
        {
            return;
        }

        string leadLabel = $"{lead.LeadCode} — {lead.FullName}";
        using var dialog = new UploadCustomerDocumentDialog(_documentsController, lead.LeadId, leadLabel, item);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            int? docId = dialog.SavedDetail?.Document.CustomerDocumentId;
            await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: docId);
            if (!IsDisposed && _documentsLoadError is null)
            {
                string verb = item.HasSubmission ? "Replaced and resubmitted" : "Uploaded and submitted";
                ShowBanner(
                    _childBanner,
                    _lblChildBanner,
                    _btnChildRetry,
                    $"{verb} '{item.DocumentTypeLabel}' for Admin verification.",
                    BannerKind.Success,
                    showRetry: false);
            }
        }
    }

    private async Task OpenAdminDocumentReviewAsync()
    {
        var lead = GetSelectedLead();
        var item = GetSelectedChildItem() as CustomerDocumentChecklistItemDto;
        if (!IsAdmin ||
            lead is null ||
            item?.Document is null ||
            _isLoadingChildren ||
            _isMutatingChild ||
            IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentReviewDialog(_documentsController, item.Document.CustomerDocumentId);
        dialog.ShowDialog(FindForm());
        if (!IsDisposed && dialog.HasDecisionChanges)
        {
            await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: item.Document.CustomerDocumentId);
            if (!IsDisposed && _documentsLoadError is null)
            {
                ShowBanner(
                    _childBanner,
                    _lblChildBanner,
                    _btnChildRetry,
                    $"Updated verification decision for '{item.DocumentTypeLabel}'.",
                    BannerKind.Success,
                    showRetry: false);
            }
        }
    }

    private void OpenSelectedDocumentHistory()
    {
        var item = GetSelectedChildItem() as CustomerDocumentChecklistItemDto;
        if (item?.Document is null || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentHistoryDialog(
            _documentsController,
            item.Document.CustomerDocumentId,
            $"{item.Document.DocumentCode} ({item.DocumentTypeLabel})");
        dialog.ShowDialog(FindForm());
    }

    private async Task PreviewSelectedLeadDocumentAsync()
    {
        var item = GetSelectedChildItem() as CustomerDocumentChecklistItemDto;
        if (item?.Document is null || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        var doc = item.Document;
        _isMutatingChild = true;
        UpdateChildActionButtons();
        ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, "Decrypting document preview...", BannerKind.Info, showRetry: false);

        try
        {
            var result = await _documentsController.DownloadDocumentContentAsync(
                doc.CustomerDocumentId,
                download: false,
                doc.CurrentVersionNumber,
                _viewCts.Token);

            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (!result.Succeeded || result.File is null)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, result.ErrorMessage ?? "Unable to load document preview.", BannerKind.Error, showRetry: false);
                return;
            }

            HideBanner(_childBanner, _btnChildRetry);

            if (result.File.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                using var ms = new MemoryStream(result.File.Content, writable: false);
                using var decoded = Image.FromStream(ms);
                using var previewForm = new Form
                {
                    Text = $"{doc.DocumentCode} — {doc.DocumentTypeLabel} (v{doc.CurrentVersionNumber})",
                    StartPosition = FormStartPosition.CenterParent,
                    Size = new Size(this.Px(740), this.Px(560)),
                    BackColor = Theme.Ivory,
                    ShowInTaskbar = false,
                    KeyPreview = true,
                };
                var pic = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    Image = new Bitmap(decoded),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Theme.White,
                };
                previewForm.KeyDown += (_, ke) =>
                {
                    if (ke.KeyCode == Keys.Escape)
                    {
                        previewForm.Close();
                    }
                };
                previewForm.FormClosed += (_, _) =>
                {
                    var old = pic.Image;
                    pic.Image = null;
                    old?.Dispose();
                };
                previewForm.Controls.Add(pic);
                previewForm.ShowDialog(FindForm());
                return;
            }

            string tempPath = await _previewFiles.WritePreviewFileAsync(
                result.File.Content,
                result.File.FileName,
                result.File.ContentType,
                _viewCts.Token);

            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!IsDisposed)
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Unable to open preview: {ex.Message}", BannerKind.Error, showRetry: false);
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
            BuyerInquiryDto inq => new LeadChildDetailsDialog(_controller, lead, inq, _controller.PropertyLookup),
            PropertySubmissionDto sub => new LeadChildDetailsDialog(_controller, lead, sub),
            CustomerInteractionDto ci => new LeadChildDetailsDialog(_controller, lead, ci, _controller.AgentLookup),
            _ => null,
        };

        if (dialog is null)
        {
            return;
        }

        dialog.ShowDialog(FindForm());

        if (IsDisposed || !_controller.IsAuthenticated)
        {
            return;
        }

        if (dialog.CurrentInquiry is { } freshInq && _controller.ReplaceCachedInquiry(freshInq))
        {
            PopulateChildGrids(selectChildId: freshInq.BuyerInquiryId);
            UpdateChildActionButtons();
        }
        else if (dialog.CurrentSubmission is { } freshSub && _controller.ReplaceCachedSubmission(freshSub))
        {
            PopulateChildGrids(selectChildId: freshSub.PropertySubmissionId);
            UpdateChildActionButtons();
        }
        else if (dialog.CurrentInteraction is { } freshInt && _controller.ReplaceCachedInteraction(freshInt))
        {
            PopulateChildGrids(selectChildId: freshInt.CustomerInteractionId);
            UpdateChildActionButtons();
        }
    }

    private async Task AddChildRecordAsync()
    {
        var lead = GetSelectedLead();
        if (!IsAgent || lead is null || LeadStatuses.IsClosedOrLost(lead.Status) || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        if (!LeadsController.IsTabApplicableToLead(lead, _activeTab))
        {
            return;
        }

        Form dialog = _activeTab switch
        {
            0 => new BuyerInquiryEditorDialog(_controller, lead.LeadId, _controller.Properties),
            1 => new PropertySubmissionEditorDialog(_controller, lead.LeadId),
            _ => new CustomerInteractionEditorDialog(_controller, lead.LeadId),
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

                string? savedCode = dialog switch
                {
                    BuyerInquiryEditorDialog bi when !string.IsNullOrWhiteSpace(bi.SavedInquiry?.InquiryCode) => bi.SavedInquiry!.InquiryCode,
                    PropertySubmissionEditorDialog ps when !string.IsNullOrWhiteSpace(ps.SavedSubmission?.SubmissionCode) => ps.SavedSubmission!.SubmissionCode,
                    _ => null,
                };

                await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: savedId);
                if (!_controller.HasChildLoadError && !IsDisposed)
                {
                    string successMsg = string.IsNullOrWhiteSpace(savedCode)
                        ? "Record created successfully."
                        : $"Created record '{savedCode}' successfully.";
                    ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, successMsg, BannerKind.Success, showRetry: false);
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
            (0, BuyerInquiryDto inq) => new BuyerInquiryEditorDialog(_controller, lead.LeadId, _controller.Properties, inq),
            (1, PropertySubmissionDto sub) => new PropertySubmissionEditorDialog(_controller, lead.LeadId, sub),
            (2, CustomerInteractionDto ci) => new CustomerInteractionEditorDialog(
                _controller,
                lead.LeadId,
                ci,
                _controller.ResolveAgentDisplay(ci.RecordedByUserId, unassignedText: "—", fallbackText: "Company Agent")),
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
                if (!_controller.HasChildLoadError && !IsDisposed)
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
        if (_activeTab != 1 ||
            lead is null ||
            item is not PropertySubmissionDto sub ||
            _isLoadingChildren ||
            _isMutatingChild ||
            IsDisposed)
        {
            return;
        }

        if (!ActionConfirmationPolicy.CanTransitionSellerSubmission(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(lead.Status),
                currentStatus: sub.Status,
                targetStatus: targetStatus,
                out _))
        {
            return;
        }

        bool isReject = string.Equals(targetStatus.Trim(), PropertySubmissionStatuses.Rejected, StringComparison.OrdinalIgnoreCase);
        string code = string.IsNullOrWhiteSpace(sub.SubmissionCode)
            ? $"Submission #{sub.PropertySubmissionId}"
            : sub.SubmissionCode;

        bool confirmed = WorkflowConfirmationDialog.Confirm(FindForm(), new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm {targetStatus} Submission — {code}",
            HeaderTitle = isReject ? "Reject Seller Submission" : "Accept Seller Submission",
            HeaderSubtitle = $"{code}  •  {Formatters.CurrencyExact(sub.AskingPrice)}",
            BadgeText = sub.Status,
            SummaryTitle = "Pending Property Submission",
            SummarySubtitle = "Verify submission details before recording a final decision.",
            Rows =
            [
                ("Submission", $"{code} (ID #{sub.PropertySubmissionId})", UiValueKind.Text),
                ("Seller Lead", $"{lead.LeadCode} — {lead.FullName}", UiValueKind.Text),
                ("Property", $"{sub.PropertyName} ({sub.PropertyType})", UiValueKind.Text),
                ("Asking Price", Formatters.CurrencyExact(sub.AskingPrice), UiValueKind.Numeric),
                ("Status Transition", $"{sub.Status} -> {targetStatus}", UiValueKind.Text),
            ],
            ImpactMessage = $"This decision is terminal: once marked {targetStatus}, this seller submission cannot be edited, reverted to Pending, or deleted.",
            ConfirmButtonText = isReject ? "Yes, Reject" : "Yes, Accept",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Warning,
            DangerConfirmButton = isReject,
        });

        if (!confirmed || IsDisposed)
        {
            return;
        }

        _isMutatingChild = true;
        UpdateChildActionButtons();
        ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, $"Updating submission status to {targetStatus}...", BannerKind.Info, showRetry: false);

        try
        {
            var result = await _controller.TransitionSubmissionStatusAsync(lead, sub, targetStatus, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                _isMutatingChild = false;
                await LoadChildrenForLeadAsync(lead, forceReload: true, selectChildIdAfterLoad: result.Data.PropertySubmissionId);
                if (!_controller.HasChildLoadError && !IsDisposed)
                {
                    ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry,
                        result.SuccessMessage ?? $"Marked '{result.Data.PropertyName}' as {result.Data.Status}.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry,
                    result.ErrorMessage ?? "Unable to update submission status.",
                    BannerKind.Error, showRetry: true);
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
        if (lead is null || item is null || _isLoadingChildren || _isMutatingChild || IsDisposed)
        {
            return;
        }

        if (!ActionConfirmationPolicy.CanExecutePermanentDelete(
                isAgent: IsAgent,
                isLeadClosedOrLost: LeadStatuses.IsClosedOrLost(lead.Status),
                requiresPendingStatus: item is PropertySubmissionDto,
                recordStatus: (item as PropertySubmissionDto)?.Status,
                out _))
        {
            return;
        }

        using var confirmDialog = item switch
        {
            BuyerInquiryDto inq => PermanentDeleteConfirmationDialog.ForBuyerInquiry(lead, inq),
            PropertySubmissionDto sub => PermanentDeleteConfirmationDialog.ForSellerSubmission(lead, sub),
            CustomerInteractionDto ci => PermanentDeleteConfirmationDialog.ForCustomerInteraction(lead, ci),
            _ => null,
        };

        if (confirmDialog is null || confirmDialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        _isMutatingChild = true;
        UpdateChildActionButtons();
        ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry, "Deleting record...", BannerKind.Info, showRetry: false);

        try
        {
            var result = await _controller.DeleteChildRecordAsync(lead, item, _viewCts.Token);
            if (IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.Succeeded)
            {
                _isMutatingChild = false;
                await LoadChildrenForLeadAsync(lead, forceReload: true, clearChildSelection: true);
                if (!_controller.HasChildLoadError && !IsDisposed)
                {
                    ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry,
                        result.SuccessMessage ?? "Deleted record.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                ShowBanner(_childBanner, _lblChildBanner, _btnChildRetry,
                    result.ErrorMessage ?? "Unable to delete record.",
                    BannerKind.Error, showRetry: true);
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
        LayoutCanvas();
    }

    private void HideBanner(Panel banner, SecondaryButton retryBtn)
    {
        if (banner.Visible)
        {
            banner.Visible = false;
            retryBtn.Visible = false;
            LayoutCanvas();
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
            _previewFiles.Dispose();
        }

        base.Dispose(disposing);
    }
}

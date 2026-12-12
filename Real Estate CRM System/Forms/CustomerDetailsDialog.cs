using System.ComponentModel;
using System.Diagnostics;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal dialog showing Customer details, originating Lead metadata, payment history,
/// and Lead-linked Documents &amp; Verification fetched live via controllers.
/// </summary>
public sealed partial class CustomerDetailsDialog : Form
{
    private readonly CustomersController _controller;
    private readonly CustomerDocumentsController _documentsController;
    private readonly LoyaltyController _loyaltyController;
    private readonly TemporaryPreviewFileManager _previewFiles = new();
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly bool _allowNavigateToLead;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly BufferedPanel _tabStripPanel;
    private readonly SecondaryButton _btnTabOverview;
    private readonly SecondaryButton _btnTabDocuments;
    private readonly SecondaryButton _btnTabLoyalty;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _customerCard;
    private readonly CardPanel _originCard;
    private readonly CardPanel _paymentsCard;
    private readonly Label _lblPaymentsSummary;
    private readonly DataGridView _paymentsGrid;
    private readonly Label _lblPaymentsEmpty;

    private readonly CardPanel _documentsCard;
    private readonly Label _lblDocsSummary;
    private readonly BufferedPanel _docsActionPanel;
    private readonly Label _lblDocsActionHint;
    private readonly PrimaryButton? _btnDocUpload;
    private readonly PrimaryButton? _btnDocReview;
    private readonly SecondaryButton _btnDocPreview;
    private readonly SecondaryButton _btnDocHistory;
    private readonly DataGridView _documentsGrid;
    private readonly Label _lblDocsEmpty;

    private static readonly GridColumnSpec[] PaymentColumnSpecs =
    [
        new("PaymentCode", 122, 92f),
        new("PaymentDate", 114, 88f),
        new("Amount", 128, 108f),
        new("PaymentMethod", 124, 98f),
        new("PaymentType", 122, 94f),
        new("Status", 110, 86f),
        new("RecordedBy", 136, 114f),
        new("ReferenceNumber", 132, 112f),
    ];

    private static readonly GridColumnSpec[] DocumentColumnSpecs =
    [
        new("DocumentType", 230, 180f),
        new("Property", 175, 140f),
        new("Requirement", 120, 96f),
        new("Status", 175, 138f),
        new("Version", 76, 56f),
        new("FileName", 185, 140f),
        new("SubmittedAt", 162, 128f),
        new("Reviewer", 136, 108f),
        new("ReviewedAt", 162, 128f),
        new("ExpiresAt", 116, 94f),
        new("Feedback", 200, 168f),
    ];

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _customerRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _originRows = [];
    private CustomerPaymentHistoryDto? _paymentHistory;
    private List<CustomerPaymentDto> _payments = [];
    private string? _paymentsLoadError;
    private CustomerDocumentChecklistResponseDto? _docsChecklist;
    private string? _docsLoadError;
    private CustomerLoyaltyBundleDto? _loyaltyBundle;
    private bool _loyaltyLoadedOnce;
    private bool _isLoadingLoyalty;

    private readonly SecondaryButton? _btnViewLead;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private CustomerDto _customer;
    private int _activeTab;
    private bool _isLoading;
    private bool _isBusyDocAction;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerDto CurrentCustomer => _customer;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int? NavigateToLeadId { get; private set; }

    public CustomerDetailsDialog(
        CrmApiClient api,
        CustomerDto initialCustomer,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null,
        bool allowNavigateToLead = true)
        : this(
            new CustomersController(api ?? throw new ArgumentNullException(nameof(api))),
            initialCustomer,
            agentLookup,
            allowNavigateToLead)
    {
    }

    public CustomerDetailsDialog(
        CustomersController controller,
        CustomerDto initialCustomer,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null,
        bool allowNavigateToLead = true)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _documentsController = _controller.CreateCustomerDocumentsController();
        _loyaltyController = _controller.CreateLoyaltyController();
        _customer = initialCustomer ?? throw new ArgumentNullException(nameof(initialCustomer));
        _agentLookup = agentLookup ?? controller.AgentLookup;
        _allowNavigateToLead = allowNavigateToLead;

        Text = $"Customer Details — {initialCustomer.CustomerCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        BrandLogo.ApplyWindowIcon(this);
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 840, preferredLogicalHeight: 700, minLogicalWidth: 640, minLogicalHeight: 540);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _tabStripPanel = new BufferedPanel { BackColor = Theme.Ivory };
        _tabStripPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Divider);
            e.Graphics.DrawLine(pen, 0, _tabStripPanel.Height - 1, _tabStripPanel.Width, _tabStripPanel.Height - 1);
        };
        _btnTabOverview = new SecondaryButton { Text = "Overview & History", Selected = true };
        _btnTabOverview.Click += (_, _) => SelectTab(0);
        _btnTabDocuments = new SecondaryButton { Text = "Documents & Verification" };
        _btnTabDocuments.Click += (_, _) => SelectTab(1);
        _btnTabLoyalty = new SecondaryButton { Text = "Loyalty & Rewards" };
        _btnTabLoyalty.Click += async (_, _) => await SelectLoyaltyTabAsync();
        _tabStripPanel.Controls.AddRange([_btnTabOverview, _btnTabDocuments, _btnTabLoyalty]);

        _statusBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblStatus = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnRetry = new SecondaryButton
        {
            Text = "Retry",
            Visible = false,
        };
        _btnRetry.Click += async (_, _) => await RefreshDetailsAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _customerCard = new CardPanel
        {
            Title = "Customer Information",
            Subtitle = "Classification, contact details, assigned Agent, and conversion profile.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _originCard = new CardPanel
        {
            Title = "Originating Lead & Conversion History",
            Subtitle = "Audit trail connecting this Customer back to its source Lead.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _paymentsCard = new CardPanel
        {
            Title = "Payment History",
            Subtitle = "Posted, Voided, and Refunded payments for this Customer. Double-click any row for details.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _lblPaymentsSummary = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Loading payment history...",
        };

        _paymentsGrid = new DataGridView();
        GridStyler.Apply(_paymentsGrid, this);
        GridStyler.EnableScrollForwarding(_paymentsGrid);
        BuildPaymentColumns();
        _paymentsGrid.CellDoubleClick += async (_, args) =>
        {
            if (args.RowIndex >= 0 && _paymentsGrid.Rows[args.RowIndex].Tag is CustomerPaymentDto payment)
            {
                await ViewPaymentDetailsAsync(payment);
            }
        };
        _paymentsGrid.CellPainting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && _paymentsGrid.Columns[e.ColumnIndex].Name == "Status")
            {
                GridStyler.PaintBadgeCell(_paymentsGrid, this, e, e.Value as string);
            }
        };

        _lblPaymentsEmpty = new Label
        {
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No payments recorded yet for this customer.",
        };

        _paymentsCard.Controls.AddRange([_lblPaymentsSummary, _paymentsGrid, _lblPaymentsEmpty]);

        _documentsCard = new CardPanel
        {
            Title = "Documents & Verification",
            Subtitle = "Customer identity and property-specific Seller documents linked through the originating Lead.",
            ContentInset = Theme.Metrics.CardInset,
            Visible = false,
        };

        _lblDocsSummary = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Loading customer verification documents...",
        };

        _docsActionPanel = new BufferedPanel
        {
            BackColor = Theme.White,
            Padding = new Padding(
                this.Px(GridStyler.ActionStripPadX),
                this.Px(GridStyler.ActionStripPadY),
                this.Px(GridStyler.ActionStripPadX),
                this.Px(GridStyler.ActionStripPadY)),
        };
        _docsActionPanel.Paint += (_, e) => GridStyler.PaintActionStrip(e.Graphics, _docsActionPanel);

        _lblDocsActionHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _btnDocPreview = new SecondaryButton { Text = "Preview / Download", Enabled = false };
        _btnDocPreview.Click += async (_, _) => await PreviewSelectedCustomerDocumentAsync();

        _btnDocHistory = new SecondaryButton { Text = "View History", Enabled = false };
        _btnDocHistory.Click += (_, _) => OpenSelectedDocumentHistory();

        _docsActionPanel.Controls.AddRange([_lblDocsActionHint, _btnDocPreview, _btnDocHistory]);

        if (_documentsController.IsAgent)
        {
            _btnDocUpload = new PrimaryButton { Text = "Upload Document", Enabled = false };
            _btnDocUpload.Click += async (_, _) => await UploadOrReplaceSelectedCustomerDocumentAsync();
            _docsActionPanel.Controls.Add(_btnDocUpload);
        }
        else if (_documentsController.IsAdmin)
        {
            _btnDocReview = new PrimaryButton { Text = "Review Document", Enabled = false };
            _btnDocReview.Click += async (_, _) => await OpenAdminDocumentReviewAsync();
            _docsActionPanel.Controls.Add(_btnDocReview);
        }

        _documentsGrid = new DataGridView();
        GridStyler.Apply(_documentsGrid, this);
        BuildDocumentColumns();
        _documentsGrid.SelectionChanged += (_, _) => UpdateDocumentActionButtons();
        _documentsGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0)
            {
                OpenSelectedDocumentHistory();
            }
        };
        _documentsGrid.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string colName = _documentsGrid.Columns[e.ColumnIndex].Name;
            if (colName == "Requirement" || colName == "Status")
            {
                GridStyler.PaintBadgeCell(_documentsGrid, this, e, e.Value as string);
            }
        };

        _lblDocsEmpty = new Label
        {
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No verification documents found for this customer.",
        };

        _documentsCard.Controls.AddRange([_lblDocsSummary, _docsActionPanel, _documentsGrid, _lblDocsEmpty]);

        BuildRows();
        _scrollHost.Controls.Add(_customerCard);
        _scrollHost.Controls.Add(_originCard);
        _scrollHost.Controls.Add(_paymentsCard);

        if (_allowNavigateToLead)
        {
            _btnViewLead = new SecondaryButton
            {
                Text = "View Originating Lead",
                Glyph = Glyphs.Leads,
            };
            _btnViewLead.Click += (_, _) =>
            {
                NavigateToLeadId = _customer.LeadId;
                DialogResult = DialogResult.OK;
                Close();
            };
        }

        _btnRefresh = new SecondaryButton
        {
            Text = "Refresh",
            Glyph = Glyphs.Refresh,
        };
        _btnRefresh.Click += async (_, _) => await RefreshDetailsAsync();

        _btnClose = new PrimaryButton
        {
            Text = "Close",
        };
        _btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.AddRange(
        [
            _headerCard,
            _tabStripPanel,
            _statusBanner,
            _scrollHost,
            _documentsCard,
            _btnRefresh,
            _btnClose,
        ]);

        InitializeLoyaltyTab();

        if (_btnViewLead is not null)
        {
            Controls.Add(_btnViewLead);
        }

        Resize += (_, _) => LayoutDialog();
        ApplyCustomerData();
        LayoutDialog();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await RefreshDetailsAsync();
        }
    }

    private void BuildRows()
    {
        AddRow(_customerCard, _customerRows, "CustomerCode", "Customer Code");
        AddRow(_customerCard, _customerRows, "CustomerType", "Classification");
        AddRow(_customerCard, _customerRows, "Status", "Status");
        AddRow(_customerCard, _customerRows, "Email", "Email");
        AddRow(_customerCard, _customerRows, "PhoneNumber", "Phone Number");
        AddRow(_customerCard, _customerRows, "AssignedAgent", "Assigned Agent");
        AddRow(_customerCard, _customerRows, "CreatedAt", "Created At");
        AddRow(_customerCard, _customerRows, "UpdatedAt", "Last Updated");
        AddRow(_customerCard, _customerRows, "Notes", "Notes");

        AddRow(_originCard, _originRows, "LeadCode", "Lead Code");
        AddRow(_originCard, _originRows, "LeadType", "Lead Type");
        AddRow(_originCard, _originRows, "LeadStatus", "Lead Status");
        AddRow(_originCard, _originRows, "LeadState", "Lead Record State");
        AddRow(_originCard, _originRows, "LeadSource", "Lead Source");
        AddRow(_originCard, _originRows, "LeadCreatedAt", "Lead Created At");
        AddRow(_originCard, _originRows, "ConvertedAt", "Converted At");
        AddRow(_originCard, _originRows, "ConvertedBy", "Converted By");
    }

    private void AddRow(
        CardPanel card,
        List<(Label KeyLabel, Label ValueLabel)> bucket,
        string key,
        string caption)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            Text = caption,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };

        var valueLabel = new Label
        {
            AutoSize = false,
            Text = "—",
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };

        card.Controls.Add(keyLabel);
        card.Controls.Add(valueLabel);
        bucket.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
    }

    private void BuildPaymentColumns()
    {
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentCode", HeaderText = "Payment Code" });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentDate", HeaderText = "Date" });
        var amountCol = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Amount (₱)" };
        GridStyler.AlignRight(amountCol);
        _paymentsGrid.Columns.Add(amountCol);
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentMethod", HeaderText = "Method" });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentType", HeaderText = "Type" });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordedBy", HeaderText = "Recorded By" });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReferenceNumber", HeaderText = "Reference #" });
    }

    private void BuildDocumentColumns()
    {
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DocumentType", HeaderText = "Document Type" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Property / Scope" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Requirement", HeaderText = "Requirement" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Ver." });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "Uploaded File" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "SubmittedAt", HeaderText = "Submitted" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Reviewer", HeaderText = "Reviewer" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReviewedAt", HeaderText = "Reviewed" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ExpiresAt", HeaderText = "Expires" });
        _documentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Feedback", HeaderText = "Admin Feedback" });
    }

    private void BindPayments()
    {
        _paymentsGrid.Rows.Clear();
        foreach (var p in _payments)
        {
            string dateText = DateOnly.TryParse(p.PaymentDate, out var d)
                ? d.ToString("MMM d, yyyy", Formatters.Culture)
                : p.PaymentDate;

            int idx = _paymentsGrid.Rows.Add(
                p.PaymentCode,
                dateText,
                Formatters.CurrencyExact(p.Amount),
                CustomerPaymentMethods.ToDisplayLabel(p.PaymentMethod),
                CustomerPaymentTypes.ToDisplayLabel(p.PaymentType),
                p.Status,
                CustomerPaymentActorFormatter.FormatActorWithRole(p.RecordedByFullName, p.RecordedByRole, "CRM Staff"),
                string.IsNullOrWhiteSpace(p.ReferenceNumber) ? "—" : p.ReferenceNumber);
            _paymentsGrid.Rows[idx].Tag = p;
        }

        if (_paymentsLoadError is not null)
        {
            _lblPaymentsSummary.Text = _paymentsLoadError;
            _lblPaymentsEmpty.Text = _paymentsLoadError;
        }
        else if (_paymentHistory is null)
        {
            _lblPaymentsSummary.Text = "Loading payment history...";
            _lblPaymentsEmpty.Text = "Loading payment history...";
        }
        else
        {
            _lblPaymentsSummary.Text =
                $"Total Completed Paid: {Formatters.CurrencyExact(_paymentHistory.TotalCompletedAmount)}  •  {_paymentHistory.CompletedPaymentCount} completed of {_paymentHistory.TotalPaymentCount} payment(s)";
            _lblPaymentsEmpty.Text = "No payments recorded yet for this customer.";
        }

        _lblPaymentsEmpty.Visible = _payments.Count == 0;
        if (_lblPaymentsEmpty.Visible)
        {
            _lblPaymentsEmpty.BringToFront();
        }
    }

    private async Task ViewPaymentDetailsAsync(CustomerPaymentDto payment)
    {
        if (IsDisposed) return;

        using var dialog = new PaymentDetailsDialog(_controller.CreatePaymentsController(), payment, _agentLookup);
        dialog.ShowDialog(this);
        if (dialog.HasChanges && !IsDisposed)
        {
            await RefreshDetailsAsync();
        }
    }

    private async Task RefreshDetailsAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        _btnRefresh.Enabled = false;
        _btnRetry.Enabled = false;
        ShowStatusBanner("Refreshing latest customer details...", isError: false, showRetry: false);

        try
        {
            var customerTask = _controller.LoadCustomerDetailsAsync(_customer.CustomerId, _dialogCts.Token);
            var docsTask = _documentsController.LoadCustomerChecklistAsync(_customer.CustomerId, _dialogCts.Token);
            await Task.WhenAll(customerTask, docsTask);

            var result = customerTask.Result;
            var docsResult = docsTask.Result;

            if (IsDisposed || result.WasCanceled || docsResult.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired || docsResult.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (docsResult.Succeeded)
            {
                _docsChecklist = docsResult.Checklist;
                _docsLoadError = null;
            }
            else
            {
                _docsChecklist = null;
                _docsLoadError = docsResult.ErrorMessage ?? "Unable to load verification documents.";
            }

            if (!result.Succeeded || result.Customer is null)
            {
                BindDocuments();
                ShowStatusBanner(result.ErrorMessage ?? "Unable to refresh customer details.", isError: true, showRetry: true);
                return;
            }

            _customer = result.Customer;
            _paymentHistory = result.PaymentHistory;
            _payments = _paymentHistory?.Items.ToList() ?? [];
            _paymentsLoadError = result.PaymentsLoadError;

            Text = $"Customer Details — {_customer.CustomerCode}";
            HideStatusBanner();
            ApplyCustomerData();
            BindPayments();
            BindDocuments();
            if (_activeTab == 2 || _loyaltyLoadedOnce)
            {
                await RefreshLoyaltyTabAsync();
            }
            LayoutDialog();
            _headerCard.Invalidate();
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnRetry.Enabled = true;
                UpdateDocumentActionButtons();
            }
        }
    }

    private void SelectTab(int tab)
    {
        if (tab is < 0 or > 2)
        {
            return;
        }

        _activeTab = tab;
        _btnTabOverview.Selected = _activeTab == 0;
        _btnTabDocuments.Selected = _activeTab == 1;
        _btnTabLoyalty.Selected = _activeTab == 2;
        _scrollHost.Visible = _activeTab == 0;
        _documentsCard.Visible = _activeTab == 1;
        _loyaltyHost.Visible = _activeTab == 2;
        LayoutDialog();
        UpdateDocumentActionButtons();
        UpdateLoyaltyActionButtons();
    }

    private async Task SelectLoyaltyTabAsync()
    {
        SelectTab(2);
        if (!_loyaltyLoadedOnce && !_isLoadingLoyalty)
        {
            await RefreshLoyaltyTabAsync();
        }
    }

    private void BindDocuments()
    {
        _documentsGrid.Rows.Clear();

        if (_docsChecklist is not null)
        {
            foreach (var item in _docsChecklist.Items)
            {
                var doc = item.Document;
                string propertyScope = CustomerDocumentDisplayFormatter.FormatPropertyScope(
                    item.IsPropertyScoped,
                    item.PropertyId,
                    item.PropertyCode,
                    item.PropertyName);
                string statusLabel = CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc);
                string versionText = doc is not null ? $"v{doc.CurrentVersionNumber}" : "—";
                string fileName = doc is not null ? doc.OriginalFileName : "—";
                string submittedAt = doc is not null ? LeadDialogHelper.FormatTimestamp(doc.UploadedAtUtc) : "—";
                string reviewer = doc is { ReviewedByDisplayName.Length: > 0 } ? doc.ReviewedByDisplayName! : "—";
                string reviewedAt = doc?.ReviewedAtUtc.HasValue == true
                    ? LeadDialogHelper.FormatTimestamp(doc.ReviewedAtUtc.Value)
                    : "—";
                string expiresAt = doc is not null
                    ? CustomerDocumentDisplayFormatter.FormatExpirationDate(doc.ExpirationDate, doc.IsExpired)
                    : "—";
                string feedback = CustomerDocumentDisplayFormatter.FormatFeedback(doc);

                int idx = _documentsGrid.Rows.Add(
                    item.DocumentTypeLabel,
                    propertyScope,
                    item.RequirementLevel,
                    statusLabel,
                    versionText,
                    fileName,
                    submittedAt,
                    reviewer,
                    reviewedAt,
                    expiresAt,
                    feedback);
                _documentsGrid.Rows[idx].Tag = item;
            }
        }

        int submittedCount = _docsChecklist?.Items.Count(i => i.HasSubmission) ?? 0;
        int totalItems = _docsChecklist?.Items.Count ?? 0;
        _btnTabDocuments.Text = _docsChecklist is not null
            ? $"Documents & Verification ({submittedCount}/{totalItems})"
            : "Documents & Verification";

        if (_docsLoadError is not null)
        {
            _lblDocsSummary.Text = _docsLoadError;
            _lblDocsEmpty.Text = _docsLoadError;
        }
        else if (_docsChecklist is null)
        {
            _lblDocsSummary.Text = "Loading customer verification documents...";
            _lblDocsEmpty.Text = "Loading customer verification documents...";
        }
        else
        {
            string readySuffix = _docsChecklist.SellerPropertyReadiness.Count > 0
                ? $"  •  Seller Properties Ready: {_docsChecklist.SellerPropertyReadiness.Count(p => p.IsReadyForListingApprovalAndPublication)}/{_docsChecklist.SellerPropertyReadiness.Count}"
                : string.Empty;
            _lblDocsSummary.Text = $"{_docsChecklist.VerificationSummary}{readySuffix}";
            _lblDocsEmpty.Text = "No verification checklist items found for this customer.";
        }

        _lblDocsEmpty.Visible = _documentsGrid.Rows.Count == 0;
        if (_lblDocsEmpty.Visible)
        {
            _lblDocsEmpty.BringToFront();
        }

        UpdateDocumentActionButtons();
    }

    private CustomerDocumentChecklistItemDto? GetSelectedDocumentItem() =>
        _documentsGrid.SelectedRows.Count > 0
            ? _documentsGrid.SelectedRows[0].Tag as CustomerDocumentChecklistItemDto
            : null;

    private void UpdateDocumentActionButtons()
    {
        var item = GetSelectedDocumentItem();
        bool busy = _isLoading || _isBusyDocAction;
        bool leadEditable = _customer.LeadIsActive && !LeadStatuses.IsClosedOrLost(_customer.LeadStatus);
        var state = _documentsController.EvaluateChecklistActionState(item, !leadEditable, busy);

        _btnDocPreview.Enabled = state.CanPreview;
        _btnDocHistory.Enabled = state.CanViewHistory;
        if (_btnDocUpload is not null)
        {
            _btnDocUpload.Text = state.UploadButtonText;
            _btnDocUpload.Enabled = state.CanUpload || state.CanReplace;
        }

        if (_btnDocReview is not null)
        {
            _btnDocReview.Enabled = state.CanReview;
        }

        _lblDocsActionHint.Text = state.ActionHint;
    }

    private void OpenSelectedDocumentHistory()
    {
        var item = GetSelectedDocumentItem();
        if (item?.Document is null || _isLoading || _isBusyDocAction || IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentHistoryDialog(
            _documentsController,
            item.Document.CustomerDocumentId,
            $"{item.Document.DocumentCode} ({item.DocumentTypeLabel})");
        dialog.ShowDialog(this);
    }

    private async Task PreviewSelectedCustomerDocumentAsync()
    {
        var item = GetSelectedDocumentItem();
        if (item?.Document is null || _isLoading || _isBusyDocAction || IsDisposed)
        {
            return;
        }

        var doc = item.Document;
        _isBusyDocAction = true;
        UpdateDocumentActionButtons();
        ShowStatusBanner("Decrypting document preview...", isError: false, showRetry: false);

        try
        {
            var result = await _documentsController.DownloadDocumentContentAsync(
                doc.CustomerDocumentId,
                download: false,
                doc.CurrentVersionNumber,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded || result.File is null)
            {
                ShowStatusBanner(result.ErrorMessage ?? "Unable to preview document.", isError: true, showRetry: false);
                return;
            }

            HideStatusBanner();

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
                previewForm.ShowDialog(this);
                return;
            }

            string tempPath = await _previewFiles.WritePreviewFileAsync(
                result.File.Content,
                result.File.FileName,
                result.File.ContentType,
                _dialogCts.Token);

            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!IsDisposed)
            {
                ShowStatusBanner($"Unable to open preview: {ex.Message}", isError: true, showRetry: false);
            }
        }
        finally
        {
            _isBusyDocAction = false;
            if (!IsDisposed)
            {
                UpdateDocumentActionButtons();
            }
        }
    }

    private async Task UploadOrReplaceSelectedCustomerDocumentAsync()
    {
        var item = GetSelectedDocumentItem();
        bool leadEditable = _customer.LeadIsActive && !LeadStatuses.IsClosedOrLost(_customer.LeadStatus);
        if (!_documentsController.IsAgent || item is null || !leadEditable || _isLoading || _isBusyDocAction || IsDisposed)
        {
            return;
        }

        if (item.HasSubmission && !CustomerDocumentStatuses.CanAgentReplace(item.Document))
        {
            return;
        }

        string label = $"{_customer.CustomerCode} — {_customer.FullName} (Lead {_customer.LeadCode})";
        using var dialog = new UploadCustomerDocumentDialog(_documentsController, _customer.LeadId, label, item);
        if (dialog.ShowDialog(this) == DialogResult.OK && !IsDisposed)
        {
            await RefreshDetailsAsync();
        }
    }

    private async Task OpenAdminDocumentReviewAsync()
    {
        var item = GetSelectedDocumentItem();
        if (!_documentsController.IsAdmin || item?.Document is null || _isLoading || _isBusyDocAction || IsDisposed)
        {
            return;
        }

        using var dialog = new DocumentReviewDialog(_documentsController, item.Document.CustomerDocumentId);
        dialog.ShowDialog(this);
        if (!IsDisposed && dialog.HasDecisionChanges)
        {
            await RefreshDetailsAsync();
        }
    }

    private void ApplyCustomerData()
    {
        _valueLabels["CustomerCode"].Text = _customer.CustomerCode;
        _valueLabels["CustomerType"].Text = $"{_customer.CustomerType} Customer";
        _valueLabels["Status"].Text = _customer.Status;
        _valueLabels["Email"].Text = string.IsNullOrWhiteSpace(_customer.Email) ? "—" : _customer.Email!;
        _valueLabels["PhoneNumber"].Text = string.IsNullOrWhiteSpace(_customer.PhoneNumber) ? "—" : _customer.PhoneNumber!;
        _valueLabels["AssignedAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _customer.AssignedAgentUserId,
            _agentLookup,
            _controller.CurrentUser);
        _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_customer.CreatedAt);
        _valueLabels["UpdatedAt"].Text = LeadDialogHelper.FormatTimestamp(_customer.UpdatedAt);

        bool hasNotes = !string.IsNullOrWhiteSpace(_customer.Notes);
        _valueLabels["Notes"].Text = hasNotes ? _customer.Notes! : "No notes recorded.";
        _valueLabels["Notes"].ForeColor = hasNotes ? Theme.TextPrimary : Theme.TextSecondary;

        _valueLabels["LeadCode"].Text = string.IsNullOrWhiteSpace(_customer.LeadCode) ? $"#{_customer.LeadId}" : _customer.LeadCode;
        _valueLabels["LeadType"].Text = $"{_customer.LeadType} Lead";
        _valueLabels["LeadStatus"].Text = _customer.LeadStatus;
        _valueLabels["LeadState"].Text = _customer.LeadIsActive ? "Active Lead" : "Archived Lead (Inactive)";
        _valueLabels["LeadSource"].Text = string.IsNullOrWhiteSpace(_customer.LeadSource) ? "—" : _customer.LeadSource!;
        _valueLabels["LeadCreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_customer.LeadCreatedAt);
        _valueLabels["ConvertedAt"].Text = LeadDialogHelper.FormatTimestamp(_customer.ConvertedAt);
        _valueLabels["ConvertedBy"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _customer.ConvertedByUserId,
            _agentLookup,
            _controller.CurrentUser,
            unassignedText: "Unknown",
            fallbackText: "Converting Agent");

        if (_btnViewLead is not null)
        {
            _btnViewLead.Visible = _allowNavigateToLead && _customer.LeadIsActive;
            _btnViewLead.Enabled = _customer.LeadIsActive;
        }
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            string.IsNullOrWhiteSpace(_customer.Status) ? CustomerStatuses.Active : _customer.Status,
            _headerCard.Width - rightPad,
            badgeY + this.Px(10),
            alignRight: true);

        var typeRect = Badge.Draw(
            g,
            _headerCard,
            string.IsNullOrWhiteSpace(_customer.CustomerType) ? LeadTypes.Buyer : _customer.CustomerType,
            statusRect.Left - this.Px(8),
            badgeY + this.Px(10),
            alignRight: true);

        var convertedRect = Badge.Draw(
            g,
            _headerCard,
            "Converted",
            typeRect.Left - this.Px(8),
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            string.IsNullOrWhiteSpace(_customer.FullName) ? _customer.CustomerCode : _customer.FullName,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        int codeW = Math.Max(this.Px(120), convertedRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"Customer Code: {_customer.CustomerCode}  •  Lead: {_customer.LeadCode}",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, codeW, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutDialog()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int width = Math.Max(this.Px(360), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
        int tabH = this.Px(GridStyler.ToolbarButtonHeight);
        int tabGap = this.Px(8);
        _tabStripPanel.Bounds = new Rectangle(pad, _headerCard.Bottom + this.Px(10), width, tabH + this.Px(8));
        int overviewW = GridStyler.MeasureButtonWidth(this, _btnTabOverview, 152);
        int docsTabW = GridStyler.MeasureButtonWidth(this, _btnTabDocuments, 224);
        int loyaltyTabW = GridStyler.MeasureButtonWidth(this, _btnTabLoyalty, 172);
        _btnTabOverview.Bounds = new Rectangle(0, 0, overviewW, tabH);
        _btnTabDocuments.Bounds = new Rectangle(_btnTabOverview.Right + tabGap, 0, docsTabW, tabH);
        _btnTabLoyalty.Bounds = new Rectangle(_btnTabDocuments.Right + tabGap, 0, loyaltyTabW, tabH);

        int nextY = _tabStripPanel.Bottom + this.Px(10);

        if (_statusBanner.Visible)
        {
            var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblStatus.Font = bannerFont;
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int textW = width - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0);
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, bannerFont, textW, this.Px(40));

            _statusBanner.Bounds = new Rectangle(pad, nextY, width, bannerH);
            if (_btnRetry.Visible)
            {
                int retryH = this.Px(28);
                _btnRetry.Bounds = new Rectangle(_statusBanner.Width - this.Px(10) - retryW, (_statusBanner.Height - retryH) / 2, retryW, retryH);
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), textW, _statusBanner.Height - this.Px(8));
            }
            else
            {
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), _statusBanner.Width - this.Px(24), _statusBanner.Height - this.Px(8));
            }

            nextY = _statusBanner.Bottom + this.Px(10);
        }

        int footerH = this.Px(38);
        int footerY = ClientSize.Height - pad - footerH;
        int closeW = GridStyler.MeasureButtonWidth(this, _btnClose, 108);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 104);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, footerH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, footerH);

        if (_btnViewLead is not null && _btnViewLead.Visible)
        {
            int leadBtnW = GridStyler.MeasureButtonWidth(this, _btnViewLead, 170);
            _btnViewLead.Bounds = new Rectangle(pad, footerY, Math.Min(leadBtnW, _btnRefresh.Left - this.Px(12) - pad), footerH);
        }

        int scrollH = Math.Max(this.Px(180), footerY - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);
        _documentsCard.Bounds = new Rectangle(pad, nextY, width, scrollH);
        _loyaltyHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
        LayoutDocumentsCard();
        LayoutLoyaltyHost();
    }

    private void LayoutDocumentsCard()
    {
        if (!_documentsCard.Visible)
        {
            return;
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(260), _documentsCard.Width - inset * 2);

        _lblDocsSummary.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblDocsActionHint.Font = Theme.GetFont(ThemeFont.Small, this);
        _lblDocsEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
        GridStyler.Apply(_documentsGrid, this);

        int sumH = LeadDialogHelper.MeasureHeight(this, _lblDocsSummary.Text, _lblDocsSummary.Font, innerW, this.Px(22), verticalPadding: 4);
        _lblDocsSummary.Bounds = new Rectangle(inset, y, innerW, sumH);
        y = _lblDocsSummary.Bottom + this.Px(10);

        var buttons = new List<Control> { _btnDocPreview, _btnDocHistory };
        Control? primaryBtn = null;
        if (_btnDocUpload is not null)
        {
            buttons.Insert(0, _btnDocUpload);
            primaryBtn = _btnDocUpload;
        }
        else if (_btnDocReview is not null)
        {
            buttons.Insert(0, _btnDocReview);
            primaryBtn = _btnDocReview;
        }

        GridStyler.LayoutActionStrip(
            this,
            _docsActionPanel,
            _lblDocsActionHint,
            buttons,
            inset,
            y,
            innerW,
            minInlineHintLogicalWidth: 160,
            detailsLogicalMinWidth: 108,
            defaultButtonLogicalMinWidth: 96,
            primaryAddButton: primaryBtn);

        int gridTop = _docsActionPanel.Bottom + this.Px(10);
        int gridH = Math.Max(this.Px(140), _documentsCard.Height - bottomPad - gridTop);
        _documentsGrid.Bounds = new Rectangle(inset, gridTop, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(_documentsGrid, this, DocumentColumnSpecs);

        _lblDocsEmpty.Bounds = new Rectangle(
            _documentsGrid.Left + this.Px(10),
            _documentsGrid.Top + _documentsGrid.ColumnHeadersHeight + this.Px(6),
            Math.Max(this.Px(100), _documentsGrid.Width - this.Px(20)),
            Math.Max(this.Px(36), _documentsGrid.Height - _documentsGrid.ColumnHeadersHeight - this.Px(12)));
        if (_lblDocsEmpty.Visible)
        {
            _lblDocsEmpty.BringToFront();
        }
    }

    private void LayoutScrollCards()
    {
        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(300), _scrollHost.ClientSize.Width);

        int ComputeAll(int w, out int cH, out int oH, out int pH)
        {
            cH = LayoutCardRows(_customerRows, w);
            oH = LayoutCardRows(_originRows, w);
            pH = LayoutPaymentsCard(w);
            return cH + cardGap + oH + cardGap + pH;
        }

        int totalH = ComputeAll(cardWidth, out int custH, out int origH, out int payH);

        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = ComputeAll(cardWidth, out custH, out origH, out payH);
            }
        }

        _customerCard.Bounds = new Rectangle(0, 0, cardWidth, custH);
        _originCard.Bounds = new Rectangle(0, _customerCard.Bottom + cardGap, cardWidth, origH);
        _paymentsCard.Bounds = new Rectangle(0, _originCard.Bottom + cardGap, cardWidth, payH);
        LayoutPaymentsCard(cardWidth);
        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutPaymentsCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), cardWidth - inset * 2);

        _lblPaymentsSummary.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        _lblPaymentsEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
        GridStyler.Apply(_paymentsGrid, this);

        _lblPaymentsSummary.Bounds = new Rectangle(inset, y, innerW, this.Px(22));
        int gridTop = _lblPaymentsSummary.Bottom + this.Px(8);
        int rowCount = Math.Max(1, Math.Min(5, _payments.Count));
        int gridH = _paymentsGrid.ColumnHeadersHeight + rowCount * _paymentsGrid.RowTemplate.Height + this.Px(16);
        gridH = Math.Max(this.Px(150), gridH);

        _paymentsGrid.Bounds = new Rectangle(inset, gridTop, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(_paymentsGrid, this, PaymentColumnSpecs);

        _lblPaymentsEmpty.Bounds = new Rectangle(
            _paymentsGrid.Left + this.Px(10),
            _paymentsGrid.Top + _paymentsGrid.ColumnHeadersHeight + this.Px(6),
            Math.Max(this.Px(100), _paymentsGrid.Width - this.Px(20)),
            Math.Max(this.Px(36), _paymentsGrid.Height - _paymentsGrid.ColumnHeadersHeight - this.Px(12)));

        if (_lblPaymentsEmpty.Visible)
        {
            _lblPaymentsEmpty.BringToFront();
        }

        return _paymentsGrid.Bottom + bottomPad;
    }

    private int LayoutCardRows(List<(Label KeyLabel, Label ValueLabel)> rows, int cardWidth) =>
        GridStyler.LayoutKeyValueRows(this, rows, cardWidth, keyColLogicalWidth: 155, rowGapLogical: 10);

    private void ShowStatusBanner(string message, bool isError, bool showRetry)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        _btnRetry.Visible = showRetry && isError;
        _statusBanner.Visible = true;
        LayoutDialog();
    }

    private void HideStatusBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            _btnRetry.Visible = false;
            LayoutDialog();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_disposed)
        {
            _dialogCts.Cancel();
            _previewFiles.CleanupAll();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _dialogCts.Cancel();
            _dialogCts.Dispose();
            _previewFiles.Dispose();
        }

        base.Dispose(disposing);
    }
}

using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing Customer details, originating Lead metadata,
/// and conversion audit history fetched live from RealEstate.api.
/// </summary>
public sealed class CustomerDetailsDialog : Form
{
    private readonly CrmApiClient _api;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly bool _allowNavigateToLead;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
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

    private static readonly GridColumnSpec[] PaymentColumnSpecs =
    [
        new("PaymentCode", 104, 86f),
        new("PaymentDate", 96, 82f),
        new("Amount", 110, 100f),
        new("PaymentMethod", 110, 94f),
        new("PaymentType", 106, 90f),
        new("Status", 88, 78f),
        new("RecordedBy", 118, 108f),
        new("ReferenceNumber", 102, 104f),
    ];

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _customerRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _originRows = [];
    private CustomerPaymentHistoryDto? _paymentHistory;
    private List<CustomerPaymentDto> _payments = [];
    private string? _paymentsLoadError;

    private readonly SecondaryButton? _btnViewLead;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private CustomerDto _customer;
    private bool _isLoading;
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
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _customer = initialCustomer ?? throw new ArgumentNullException(nameof(initialCustomer));
        _agentLookup = agentLookup;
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
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 680, preferredLogicalHeight: 660, minLogicalWidth: 580, minLogicalHeight: 520);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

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
            _statusBanner,
            _scrollHost,
            _btnRefresh,
            _btnClose,
        ]);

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

        using var dialog = new PaymentDetailsDialog(_api, payment, _agentLookup);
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
            var customerTask = _api.GetCustomerAsync(_customer.CustomerId, _dialogCts.Token);
            var historyTask = TryLoadPaymentHistorySafeAsync(_customer.CustomerId, _dialogCts.Token);
            await Task.WhenAll(customerTask, historyTask);
            if (IsDisposed)
            {
                return;
            }

            _customer = customerTask.Result;
            Text = $"Customer Details — {_customer.CustomerCode}";
            HideStatusBanner();
            ApplyCustomerData();
            BindPayments();
            LayoutDialog();
            _headerCard.Invalidate();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while refreshing.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
            {
                if (!IsDisposed)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }

                return;
            }

            if (!IsDisposed)
            {
                ShowStatusBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowStatusBanner($"Unexpected error while loading customer details: {ex.Message}", isError: true, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnRetry.Enabled = true;
            }
        }
    }

    private async Task TryLoadPaymentHistorySafeAsync(int customerId, CancellationToken ct)
    {
        try
        {
            _paymentHistory = await _api.GetCustomerPaymentsAsync(customerId, ct);
            _payments = _paymentHistory.Items.ToList();
            _paymentsLoadError = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancelled.
        }
        catch (ApiClientException ex)
        {
            _paymentHistory = null;
            _payments = [];
            _paymentsLoadError = ex.Message;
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
            _api.Session.User);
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
            _api.Session.User,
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
        int nextY = _headerCard.Bottom + this.Px(12);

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

        LayoutScrollCards();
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

    private int LayoutCardRows(List<(Label KeyLabel, Label ValueLabel)> rows, int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        int keyColW = this.Px(150);
        int colGap = this.Px(14);
        int valueColW = Math.Max(this.Px(120), innerWidth - keyColW - colGap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);
        int rowGap = this.Px(10);

        foreach (var (keyLabel, valueLabel) in rows)
        {
            keyLabel.Font = keyFont;
            valueLabel.Font = valFont;

            int rowH = LeadDialogHelper.MeasureHeight(this, valueLabel.Text, valFont, valueColW, this.Px(22), verticalPadding: 4);
            keyLabel.Bounds = new Rectangle(inset, y + this.Px(2), keyColW, this.Px(20));
            valueLabel.Bounds = new Rectangle(inset + keyColW + colGap, y, valueColW, rowH);
            y += rowH + rowGap;
        }

        return y - rowGap + bottomPad;
    }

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
        }

        base.Dispose(disposing);
    }
}

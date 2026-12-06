using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Displays a Sales Opportunity's Accepted Offer amount, Total Completed Paid,
/// Remaining Balance, Unpaid/PartiallyPaid/PaidInFull status, and payment history.
/// </summary>
public sealed class OpportunityPaymentSummaryDialog : Form
{
    private static readonly GridColumnSpec[] ColumnSpecs =
    [
        new("PaymentCode", 106, 88f),
        new("PaymentDate", 100, 86f),
        new("Amount", 114, 104f),
        new("PaymentType", 110, 94f),
        new("PaymentMethod", 112, 96f),
        new("Status", 92, 82f),
        new("RecordedBy", 122, 112f),
        new("ReferenceNumber", 108, 108f),
    ];

    private readonly PaymentsController _controller;
    private readonly SalesOpportunityDto _opportunity;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _summaryCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _summaryRows = [];
    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);

    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;

    private readonly CardPanel _historyCard;
    private readonly BufferedPanel _actionPanel;
    private readonly Label _lblActionHint;
    private readonly PrimaryButton _btnRecord;
    private readonly SecondaryButton _btnDetails;
    private readonly SecondaryButton? _btnVoid;
    private readonly SecondaryButton? _btnRefund;
    private readonly Control[] _actionButtons;
    private readonly DataGridView _grid;
    private readonly Label _lblEmpty;

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private OpportunityPaymentSummaryDto? _summary;
    private List<CustomerPaymentDto> _items = [];
    private bool _isLoading;
    private bool _isBinding;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasChanges { get; private set; }

    public OpportunityPaymentSummaryDialog(
        CrmApiClient api,
        SalesOpportunityDto opportunity,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new PaymentsController(api ?? throw new ArgumentNullException(nameof(api))),
            opportunity,
            agentLookup)
    {
    }

    public OpportunityPaymentSummaryDialog(
        PaymentsController controller,
        SalesOpportunityDto opportunity,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _opportunity = opportunity ?? throw new ArgumentNullException(nameof(opportunity));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Opportunity Payments — {opportunity.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(
            this,
            preferredLogicalWidth: 860,
            preferredLogicalHeight: 700,
            minLogicalWidth: 760,
            minLogicalHeight: 500);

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
        _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
        _btnRetry.Click += async (_, _) => await LoadSummaryAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _summaryCard = new CardPanel
        {
            Title = "Deal Financial Summary",
            Subtitle = "Totals include Completed payments only; Voided and Refunded payments remain in history below.",
            ContentInset = Theme.Metrics.CardInset,
        };
        AddSummaryRow("Customer", "Buyer Customer");
        AddSummaryRow("OfferAmount", "Accepted Offer Amount", UiValueKind.Numeric);
        AddSummaryRow("TotalPaid", "Total Completed Paid", UiValueKind.Numeric);
        AddSummaryRow("Remaining", "Remaining Balance", UiValueKind.Numeric);
        AddSummaryRow("Progress", "Payment Progress");

        _historyCard = new CardPanel
        {
            Title = "Opportunity Payment History",
            Subtitle = "Double-click any payment row for receipt and reversal audit details.",
        };

        _actionPanel = new BufferedPanel
        {
            BackColor = Theme.White,
            Padding = new Padding(this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY), this.Px(GridStyler.ActionStripPadX), this.Px(GridStyler.ActionStripPadY)),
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

        _btnRecord = new PrimaryButton { Text = "Record Payment", Glyph = Glyphs.Payments, Enabled = false };
        _btnRecord.Click += async (_, _) => await RecordPaymentAsync();

        _btnDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnDetails.Click += async (_, _) => await ViewSelectedDetailsAsync();

        var btns = new List<Control> { _btnRecord, _btnDetails };
        if (_controller.IsAdmin)
        {
            _btnVoid = new SecondaryButton { Text = "Void", Glyph = Glyphs.Reverse, Danger = true, Enabled = false };
            _btnVoid.Click += async (_, _) => await ReverseSelectedAsync(PaymentReversalKind.Void);

            _btnRefund = new SecondaryButton { Text = "Refund", Glyph = Glyphs.Reverse, Danger = true, Enabled = false };
            _btnRefund.Click += async (_, _) => await ReverseSelectedAsync(PaymentReversalKind.Refund);

            btns.Add(_btnVoid);
            btns.Add(_btnRefund);
        }

        _actionButtons = [.. btns];
        _actionPanel.Controls.Add(_lblActionHint);
        _actionPanel.Controls.AddRange(_actionButtons);

        _grid = new DataGridView();
        GridStyler.Apply(_grid, this);
        GridStyler.EnableScrollForwarding(_grid);
        BuildColumns();
        _grid.SelectionChanged += (_, _) =>
        {
            if (!_isBinding)
            {
                UpdateActionState();
            }
        };
        _grid.CellDoubleClick += async (_, args) =>
        {
            if (args.RowIndex >= 0)
            {
                await ViewSelectedDetailsAsync();
            }
        };
        _grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "Status")
            {
                GridStyler.PaintBadgeCell(_grid, this, e, e.Value as string);
            }
        };

        _lblEmpty = new Label
        {
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
        };

        _historyCard.Controls.AddRange([_actionPanel, _grid, _lblEmpty]);

        _scrollHost = new BufferedPanel
        {
            AutoScroll = true,
            BackColor = Theme.Ivory,
        };
        _scrollHost.Controls.AddRange([_summaryCard, _historyCard]);

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await LoadSummaryAsync();

        _btnClose = new PrimaryButton { Text = "Close" };
        _btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.AddRange([_headerCard, _statusBanner, _scrollHost, _btnRefresh, _btnClose]);
        Resize += (_, _) => LayoutDialog();
        LayoutDialog();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadSummaryAsync();
        }
    }

    private void AddSummaryRow(string key, string caption, UiValueKind valueKind = UiValueKind.Text)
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
        };
        UiAlignment.Apply(valueLabel, valueKind);

        _summaryCard.Controls.Add(keyLabel);
        _summaryCard.Controls.Add(valueLabel);
        _summaryRows.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
    }

    private void BuildColumns()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentCode", HeaderText = "Payment Code" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentDate", HeaderText = "Date" });
        var amountCol = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Amount (₱)" };
        GridStyler.AlignRight(amountCol);
        _grid.Columns.Add(amountCol);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentType", HeaderText = "Type" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PaymentMethod", HeaderText = "Method" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordedBy", HeaderText = "Recorded By" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReferenceNumber", HeaderText = "Reference #" });
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
    }

    private async Task LoadSummaryAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateActionState();
        ShowBanner("Loading opportunity payment summary...", isError: false, showRetry: false);

        try
        {
            var summary = await _controller.LoadOpportunityPaymentsAsync(_opportunity.SalesOpportunityId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _summary = summary;
            _items = summary.Items.ToList();
            ApplySummary();
            BindGrid();

            if (!summary.IsLeadConverted)
            {
                ShowBanner("Originating Lead must be converted to a Customer before recording payments for this opportunity.", isError: true, showRetry: false);
            }
            else
            {
                HideBanner();
            }

            _headerCard.Invalidate();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_controller.IsAuthenticated)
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
                ShowBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private void ApplySummary()
    {
        if (_summary is null)
        {
            return;
        }

        _valueLabels["Customer"].Text = _summary.IsLeadConverted
            ? $"{_summary.CustomerCode} — {_summary.CustomerFullName}"
            : $"Not converted (Lead {_summary.LeadCode})";
        _valueLabels["OfferAmount"].Text = _summary.AcceptedOfferAmount.HasValue
            ? Formatters.CurrencyExact(_summary.AcceptedOfferAmount.Value)
            : "—";
        _valueLabels["TotalPaid"].Text = Formatters.CurrencyExact(_summary.TotalCompletedAmount);
        _valueLabels["Remaining"].Text = _summary.RemainingBalance.HasValue
            ? Formatters.CurrencyExact(_summary.RemainingBalance.Value)
            : "—";
        _valueLabels["Progress"].Text =
            $"{DealPaymentProgressStatuses.ToDisplayLabel(_summary.PaymentProgressStatus)} ({_summary.CompletedPaymentCount} completed / {_summary.TotalPaymentCount} total)";
    }

    private void BindGrid()
    {
        _isBinding = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var p in _items)
            {
                int idx = _grid.Rows.Add(
                    p.PaymentCode,
                    DateOnly.TryParse(p.PaymentDate, out var d) ? d.ToString("MMM d, yyyy", Formatters.Culture) : p.PaymentDate,
                    Formatters.CurrencyExact(p.Amount),
                    CustomerPaymentTypes.ToDisplayLabel(p.PaymentType),
                    CustomerPaymentMethods.ToDisplayLabel(p.PaymentMethod),
                    p.Status,
                    CustomerPaymentActorFormatter.FormatActorWithRole(p.RecordedByFullName, p.RecordedByRole, "CRM Staff"),
                    string.IsNullOrWhiteSpace(p.ReferenceNumber) ? "—" : p.ReferenceNumber);
                _grid.Rows[idx].Tag = p;
            }

            if (_grid.Rows.Count > 0)
            {
                _grid.Rows[0].Selected = true;
            }
        }
        finally
        {
            _isBinding = false;
        }

        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);
        _lblEmpty.Visible = _grid.Rows.Count == 0;
        _lblEmpty.Text = _summary is { IsLeadConverted: false }
            ? "Convert the originating Buyer Lead to a Customer to record payments."
            : "No payments recorded yet for this Sales Opportunity.";
        if (_lblEmpty.Visible) _lblEmpty.BringToFront();
        UpdateActionState();
    }

    private CustomerPaymentDto? GetSelectedPayment() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as CustomerPaymentDto : null;

    private void UpdateActionState()
    {
        var selected = GetSelectedPayment();
        bool hasSel = selected is not null;
        bool isCompleted = selected is not null &&
                           string.Equals(selected.Status, CustomerPaymentStatuses.Completed, StringComparison.OrdinalIgnoreCase);

        _btnRefresh.Enabled = !_isLoading;
        _btnRetry.Enabled = !_isLoading;
        _btnRecord.Enabled = !_isLoading &&
                             _summary is { IsLeadConverted: true, AcceptedOfferId: > 0, RemainingBalance: > 0m };
        _btnDetails.Enabled = !_isLoading && hasSel;

        bool canReverse = !_isLoading && PaymentsController.CanReversePayment(selected, _controller.IsAdmin);
        if (_btnVoid is not null) _btnVoid.Enabled = canReverse;
        if (_btnRefund is not null) _btnRefund.Enabled = canReverse;

        _lblActionHint.Text = _summary is null
            ? "Loading payment summary..."
            : !_summary.IsLeadConverted
                ? "Convert the originating Lead to a Customer before recording payments."
                : _summary.RemainingBalance is <= 0m
                    ? "Deal is Paid in Full. Select a payment to inspect details."
                    : $"Remaining balance: {Formatters.CurrencyExact(_summary.RemainingBalance ?? 0m)}";
    }

    private async Task RecordPaymentAsync()
    {
        if (_summary is not { IsLeadConverted: true, CustomerId: > 0 } || IsDisposed)
        {
            return;
        }

        using var dialog = new RecordPaymentDialog(_controller, _summary.CustomerId, _opportunity.SalesOpportunityId);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.RecordedPayment is not null && !IsDisposed)
        {
            HasChanges = true;
            await LoadSummaryAsync();
        }
    }

    private async Task ViewSelectedDetailsAsync()
    {
        var selected = GetSelectedPayment();
        if (selected is null || IsDisposed)
        {
            return;
        }

        using var dialog = new PaymentDetailsDialog(_controller, selected, _agentLookup);
        dialog.ShowDialog(this);
        if (dialog.HasChanges && !IsDisposed)
        {
            HasChanges = true;
            await LoadSummaryAsync();
        }
    }

    private async Task ReverseSelectedAsync(PaymentReversalKind kind)
    {
        var selected = GetSelectedPayment();
        if (!PaymentsController.CanReversePayment(selected, _controller.IsAdmin) || IsDisposed)
        {
            return;
        }

        using var dialog = new ReversePaymentDialog(_controller, selected!, kind);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.UpdatedPayment is not null && !IsDisposed)
        {
            HasChanges = true;
            await LoadSummaryAsync();
        }
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        string progressLabel = DealPaymentProgressStatuses.ToDisplayLabel(
            _summary?.PaymentProgressStatus ?? DealPaymentProgressStatuses.Unpaid);

        var progressRect = Badge.Draw(
            g,
            _headerCard,
            progressLabel,
            _headerCard.Width - pad,
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            $"{_opportunity.OpportunityCode} — {_opportunity.Title}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), progressRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"Property: {_opportunity.PropertyCode} — {_opportunity.PropertyName}",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, subW, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutDialog()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int width = Math.Max(this.Px(420), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
        int y = _headerCard.Bottom + this.Px(10);

        if (_statusBanner.Visible)
        {
            var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblStatus.Font = bannerFont;
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int textW = width - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0);
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, bannerFont, textW, this.Px(40));
            _statusBanner.Bounds = new Rectangle(pad, y, width, bannerH);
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

            y = _statusBanner.Bottom + this.Px(10);
        }

        int footerH = this.Px(38);
        int footerY = ClientSize.Height - pad - footerH;
        int closeW = GridStyler.MeasureButtonWidth(this, _btnClose, 108);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 104);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, footerH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, footerH);

        int scrollHostH = Math.Max(this.Px(140), footerY - this.Px(12) - y);
        _scrollHost.Bounds = new Rectangle(pad, y, width, scrollHostH);

        int inset = this.Px(Theme.Metrics.CardInset);
        int rowHeader = this.Px(Theme.Metrics.CardHeader);
        int rowStep = this.Px(24);
        int summaryH = rowHeader + Math.Max(0, _summaryRows.Count * rowStep - this.Px(4)) + this.Px(Theme.Metrics.CardBottomInset);
        int cardGap = this.Px(12);
        int minHistoryH = this.Px(240);
        bool needsScroll = (summaryH + cardGap + minHistoryH) > scrollHostH;
        int innerW = needsScroll
            ? Math.Max(this.Px(360), width - SystemInformation.VerticalScrollBarWidth)
            : width;
        int historyH = needsScroll
            ? minHistoryH
            : Math.Max(minHistoryH, scrollHostH - summaryH - cardGap);

        int rowY = rowHeader;
        int keyW = this.Px(176);
        int valW = Math.Max(this.Px(160), innerW - inset * 2 - keyW - this.Px(12));
        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.BodySemibold, this);

        foreach (var (keyLabel, valueLabel) in _summaryRows)
        {
            keyLabel.Font = keyFont;
            valueLabel.Font = valFont;
            keyLabel.Bounds = new Rectangle(inset, rowY, keyW, this.Px(20));
            valueLabel.Bounds = new Rectangle(inset + keyW + this.Px(12), rowY, valW, this.Px(20));
            rowY += rowStep;
        }

        int scrollY = needsScroll ? _scrollHost.AutoScrollPosition.Y : 0;
        _summaryCard.Bounds = new Rectangle(0, scrollY, innerW, summaryH);
        _historyCard.Bounds = new Rectangle(0, _summaryCard.Bottom + cardGap, innerW, historyH);

        if (needsScroll)
        {
            _scrollHost.AutoScrollMinSize = new Size(0, summaryH + cardGap + historyH);
        }
        else
        {
            if (_scrollHost.AutoScrollPosition != Point.Empty)
            {
                _scrollHost.AutoScrollPosition = Point.Empty;
            }

            _scrollHost.AutoScrollMinSize = Size.Empty;
        }

        GridStyler.Apply(_grid, this);
        var area = _historyCard.DisplayRectangle;
        _lblActionHint.Font = Theme.GetFont(ThemeFont.Small, this);
        GridStyler.LayoutActionStrip(
            this,
            _actionPanel,
            _lblActionHint,
            _actionButtons,
            area.Left,
            area.Top,
            area.Width,
            minInlineHintLogicalWidth: 180,
            detailsLogicalMinWidth: 108,
            defaultButtonLogicalMinWidth: 132,
            primaryAddButton: _btnRecord);

        int gridTop = _actionPanel.Bottom + this.Px(10);
        int gridH = Math.Max(this.Px(120), area.Bottom - gridTop);
        _grid.Bounds = new Rectangle(area.Left, gridTop, area.Width, gridH);
        GridStyler.ApplyResponsiveColumns(_grid, this, ColumnSpecs);

        _lblEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
        _lblEmpty.Bounds = new Rectangle(_grid.Left + this.Px(12), _grid.Top + _grid.ColumnHeadersHeight + this.Px(8), Math.Max(this.Px(120), _grid.Width - this.Px(24)), Math.Max(this.Px(40), _grid.Height - _grid.ColumnHeadersHeight - this.Px(16)));
    }

    private void ShowBanner(string message, bool isError, bool showRetry)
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

    private void HideBanner()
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

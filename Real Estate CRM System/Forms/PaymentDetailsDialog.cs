using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only receipt, deal balance, and reversal-audit modal for a Customer Payment,
/// with Admin-only Void and Refund actions.
/// </summary>
public sealed class PaymentDetailsDialog : Form
{
    private readonly PaymentsController _controller;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _paymentCard;
    private readonly CardPanel _dealCard;
    private readonly CardPanel _auditCard;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _paymentRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _dealRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _auditRows = [];

    private readonly SecondaryButton? _btnVoid;
    private readonly SecondaryButton? _btnRefund;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private CustomerPaymentDto _payment;
    private bool _isLoading;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerPaymentDto CurrentPayment => _payment;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasChanges { get; private set; }

    public PaymentDetailsDialog(
        CrmApiClient api,
        CustomerPaymentDto initialPayment,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new PaymentsController(api ?? throw new ArgumentNullException(nameof(api))),
            initialPayment,
            agentLookup)
    {
    }

    public PaymentDetailsDialog(
        PaymentsController controller,
        CustomerPaymentDto initialPayment,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _payment = initialPayment ?? throw new ArgumentNullException(nameof(initialPayment));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Payment Details — {initialPayment.PaymentCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 700, preferredLogicalHeight: 680, minLogicalWidth: 600, minLogicalHeight: 540);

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
        _btnRetry.Click += async (_, _) => await RefreshDetailsAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _paymentCard = new CardPanel
        {
            Title = "Payment Receipt Information",
            Subtitle = "Immutable receipt fields, payment classification, and actor audit details.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _dealCard = new CardPanel
        {
            Title = "Customer, Deal & Balance Summary",
            Subtitle = "Originating Buyer Customer, Won Sales Opportunity, Accepted Offer, and live deal balance.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _auditCard = new CardPanel
        {
            Title = "Reversal Audit History",
            Subtitle = "Recorded void or refund details preserved in Payment History.",
            ContentInset = Theme.Metrics.CardInset,
        };

        BuildRows();
        _scrollHost.Controls.Add(_paymentCard);
        _scrollHost.Controls.Add(_dealCard);
        _scrollHost.Controls.Add(_auditCard);

        if (_controller.IsAdmin)
        {
            _btnVoid = new SecondaryButton
            {
                Text = "Void Payment",
                Glyph = Glyphs.Reverse,
                Danger = true,
                Enabled = false,
            };
            _btnVoid.Click += async (_, _) => await ReverseAsync(PaymentReversalKind.Void);

            _btnRefund = new SecondaryButton
            {
                Text = "Refund Payment",
                Glyph = Glyphs.Reverse,
                Danger = true,
                Enabled = false,
            };
            _btnRefund.Click += async (_, _) => await ReverseAsync(PaymentReversalKind.Refund);
        }

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await RefreshDetailsAsync();

        _btnClose = new PrimaryButton { Text = "Close" };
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

        if (_btnVoid is not null) Controls.Add(_btnVoid);
        if (_btnRefund is not null) Controls.Add(_btnRefund);

        Resize += (_, _) => LayoutDialog();
        ApplyPaymentData();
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
        AddRow(_paymentCard, _paymentRows, "PaymentCode", "Payment Code");
        AddRow(_paymentCard, _paymentRows, "Amount", "Amount", UiValueKind.Numeric);
        AddRow(_paymentCard, _paymentRows, "Status", "Status");
        AddRow(_paymentCard, _paymentRows, "PaymentDate", "Payment Date");
        AddRow(_paymentCard, _paymentRows, "PaymentType", "Payment Type");
        AddRow(_paymentCard, _paymentRows, "PaymentMethod", "Payment Method");
        AddRow(_paymentCard, _paymentRows, "ReferenceNumber", "Reference Number");
        AddRow(_paymentCard, _paymentRows, "AssignedAgent", "Assigned Agent");
        AddRow(_paymentCard, _paymentRows, "RecordedBy", "Recorded By");
        AddRow(_paymentCard, _paymentRows, "CreatedAt", "Recorded At");
        AddRow(_paymentCard, _paymentRows, "Notes", "Notes");

        AddRow(_dealCard, _dealRows, "Customer", "Buyer Customer");
        AddRow(_dealCard, _dealRows, "Lead", "Originating Lead");
        AddRow(_dealCard, _dealRows, "Opportunity", "Sales Opportunity");
        AddRow(_dealCard, _dealRows, "Property", "Property");
        AddRow(_dealCard, _dealRows, "AcceptedOffer", "Accepted Offer");
        AddRow(_dealCard, _dealRows, "DealTotalPaid", "Total Completed Paid", UiValueKind.Numeric);
        AddRow(_dealCard, _dealRows, "DealRemaining", "Remaining Balance", UiValueKind.Numeric);
        AddRow(_dealCard, _dealRows, "DealProgress", "Deal Payment Status");

        AddRow(_auditCard, _auditRows, "ReversedBy", "Reversed By");
        AddRow(_auditCard, _auditRows, "ReversedAt", "Reversed At");
        AddRow(_auditCard, _auditRows, "StatusReason", "Reversal Reason");
    }

    private void AddRow(
        CardPanel card,
        List<(Label KeyLabel, Label ValueLabel)> bucket,
        string key,
        string caption,
        UiValueKind valueKind = UiValueKind.Text)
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

        card.Controls.Add(keyLabel);
        card.Controls.Add(valueLabel);
        bucket.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
    }

    private async Task RefreshDetailsAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateActionState();
        ShowStatusBanner("Refreshing latest payment details...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadPaymentDetailsAsync(_payment.CustomerPaymentId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _payment = fresh;
            Text = $"Payment Details — {_payment.PaymentCode}";
            HideStatusBanner();
            ApplyPaymentData();
            LayoutDialog();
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
                ShowStatusBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowStatusBanner($"Unexpected error while loading payment details: {ex.Message}", isError: true, showRetry: true);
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

    private async Task ReverseAsync(PaymentReversalKind kind)
    {
        if (!PaymentsController.CanReversePayment(_payment, _controller.IsAdmin) || IsDisposed)
        {
            return;
        }

        using var dialog = new ReversePaymentDialog(_controller, _payment, kind);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.UpdatedPayment is not null && !IsDisposed)
        {
            _payment = dialog.UpdatedPayment;
            HasChanges = true;
            ApplyPaymentData();
            LayoutDialog();
            _headerCard.Invalidate();
            ShowStatusBanner(
                $"Payment '{_payment.PaymentCode}' marked as {_payment.Status}.",
                isError: false,
                showRetry: false);
        }
    }

    private void ApplyPaymentData()
    {
        _valueLabels["PaymentCode"].Text = _payment.PaymentCode;
        _valueLabels["Amount"].Text = Formatters.CurrencyExact(_payment.Amount);
        _valueLabels["Status"].Text = _payment.Status;
        _valueLabels["PaymentDate"].Text = FormatPaymentDate(_payment.PaymentDate);
        _valueLabels["PaymentType"].Text = CustomerPaymentTypes.ToDisplayLabel(_payment.PaymentType);
        _valueLabels["PaymentMethod"].Text = CustomerPaymentMethods.ToDisplayLabel(_payment.PaymentMethod);
        _valueLabels["ReferenceNumber"].Text = string.IsNullOrWhiteSpace(_payment.ReferenceNumber) ? "—" : _payment.ReferenceNumber!;
        _valueLabels["AssignedAgent"].Text = CustomerPaymentActorFormatter.FormatAssignedAgent(_payment.AssignedAgentFullName);
        _valueLabels["RecordedBy"].Text = CustomerPaymentActorFormatter.FormatActorWithRole(
            _payment.RecordedByFullName,
            _payment.RecordedByRole,
            fallback: "CRM Staff");
        _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_payment.CreatedAt);

        bool hasNotes = !string.IsNullOrWhiteSpace(_payment.Notes);
        _valueLabels["Notes"].Text = hasNotes ? _payment.Notes! : "No notes recorded.";
        _valueLabels["Notes"].ForeColor = hasNotes ? Theme.TextPrimary : Theme.TextSecondary;

        _valueLabels["Customer"].Text = $"{_payment.CustomerCode} — {_payment.CustomerFullName}";
        _valueLabels["Lead"].Text = _payment.LeadCode;
        _valueLabels["Opportunity"].Text = $"{_payment.OpportunityCode} — {_payment.OpportunityTitle} ({_payment.OpportunityStage})";
        _valueLabels["Property"].Text = $"{_payment.PropertyCode} — {_payment.PropertyName}";
        _valueLabels["AcceptedOffer"].Text = $"Offer #{_payment.OfferId} ({Formatters.CurrencyExact(_payment.OfferAmount)})";
        _valueLabels["DealTotalPaid"].Text = Formatters.CurrencyExact(_payment.DealTotalCompletedAmount);
        _valueLabels["DealRemaining"].Text = Formatters.CurrencyExact(_payment.DealRemainingBalance);
        _valueLabels["DealProgress"].Text = DealPaymentProgressStatuses.ToDisplayLabel(_payment.DealPaymentProgressStatus);

        bool isReversed = !string.Equals(_payment.Status, CustomerPaymentStatuses.Completed, StringComparison.OrdinalIgnoreCase);
        _auditCard.Visible = isReversed;
        if (isReversed)
        {
            _valueLabels["ReversedBy"].Text = CustomerPaymentActorFormatter.FormatActorWithRole(
                _payment.ReversedByFullName,
                _payment.ReversedByRole,
                fallback: "Administrator");
            _valueLabels["ReversedAt"].Text = LeadDialogHelper.FormatTimestamp(_payment.ReversedAt);
            _valueLabels["StatusReason"].Text = string.IsNullOrWhiteSpace(_payment.StatusReason) ? "—" : _payment.StatusReason!;
        }

        UpdateActionState();
    }

    private void UpdateActionState()
    {
        _btnRefresh.Enabled = !_isLoading;
        _btnRetry.Enabled = !_isLoading;
        bool canReverse = !_isLoading && PaymentsController.CanReversePayment(_payment, _controller.IsAdmin);

        if (_btnVoid is not null) _btnVoid.Enabled = canReverse;
        if (_btnRefund is not null) _btnRefund.Enabled = canReverse;
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            _payment.Status,
            _headerCard.Width - pad,
            badgeY + this.Px(10),
            alignRight: true);

        var progressRect = Badge.Draw(
            g,
            _headerCard,
            DealPaymentProgressStatuses.ToDisplayLabel(_payment.DealPaymentProgressStatus),
            statusRect.Left - this.Px(8),
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            $"{_payment.PaymentCode} — {Formatters.CurrencyExact(_payment.Amount)}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), progressRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"{_payment.CustomerCode} — {_payment.CustomerFullName}  •  {_payment.OpportunityCode}",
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

        int leftX = pad;
        if (_btnVoid is not null)
        {
            int voidW = GridStyler.MeasureButtonWidth(this, _btnVoid, 128);
            _btnVoid.Bounds = new Rectangle(leftX, footerY, voidW, footerH);
            leftX = _btnVoid.Right + this.Px(8);
        }

        if (_btnRefund is not null)
        {
            int refundW = GridStyler.MeasureButtonWidth(this, _btnRefund, 142);
            _btnRefund.Bounds = new Rectangle(leftX, footerY, refundW, footerH);
        }

        int scrollH = Math.Max(this.Px(180), footerY - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
    }

    private void LayoutScrollCards()
    {
        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(300), _scrollHost.ClientSize.Width);

        int ComputeTotal(int w, out int pH, out int dH, out int aH)
        {
            pH = LayoutCardRows(_paymentRows, w);
            dH = LayoutCardRows(_dealRows, w);
            aH = _auditCard.Visible ? LayoutCardRows(_auditRows, w) : 0;
            return pH + cardGap + dH + (_auditCard.Visible ? cardGap + aH : 0);
        }

        int totalH = ComputeTotal(cardWidth, out int payH, out int dealH, out int auditH);
        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = ComputeTotal(cardWidth, out payH, out dealH, out auditH);
            }
        }

        _paymentCard.Bounds = new Rectangle(0, 0, cardWidth, payH);
        _dealCard.Bounds = new Rectangle(0, _paymentCard.Bottom + cardGap, cardWidth, dealH);
        if (_auditCard.Visible)
        {
            _auditCard.Bounds = new Rectangle(0, _dealCard.Bottom + cardGap, cardWidth, auditH);
        }

        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutCardRows(List<(Label KeyLabel, Label ValueLabel)> rows, int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        int keyColW = this.Px(156);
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
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.PositiveDelta;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.PositiveDelta, Theme.White, 0.12f);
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

    private static string FormatPaymentDate(string raw) =>
        DateOnly.TryParse(raw, out var d)
            ? d.ToString("MMM d, yyyy", Formatters.Culture)
            : raw;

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

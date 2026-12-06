using System.ComponentModel;
using System.Drawing.Drawing2D;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only Commission details dialog showing immutable rate snapshot, permanent credited agent,
/// Won deal and informational payment progress context, and approval/payout/cancellation audit trail.
/// </summary>
public sealed class CommissionDetailsDialog : Form
{
    private readonly CommissionsController _controller;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _commissionCard;
    private readonly CardPanel _dealCard;
    private readonly CardPanel _auditCard;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _commissionRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _dealRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _auditRows = [];

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private AgentCommissionDto _commission;
    private bool _isLoading;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AgentCommissionDto CurrentCommission => _commission;

    public CommissionDetailsDialog(CrmApiClient api, AgentCommissionDto initialCommission)
        : this(new CommissionsController(api ?? throw new ArgumentNullException(nameof(api))), initialCommission)
    {
    }

    public CommissionDetailsDialog(CommissionsController controller, AgentCommissionDto initialCommission)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _commission = initialCommission ?? throw new ArgumentNullException(nameof(initialCommission));

        Text = $"Commission Details — {initialCommission.CommissionCode}";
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
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblStatus = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = Theme.NegativeDelta };
        _statusBanner.Controls.Add(_lblStatus);

        _scrollHost = new BufferedPanel { BackColor = Theme.Ivory, AutoScroll = true };

        _commissionCard = new CardPanel
        {
            Title = "Commission & Rate Snapshot",
            Subtitle = "Immutable calculation basis, snapshotted company rate, and credited agent.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _dealCard = new CardPanel
        {
            Title = "Won Deal & Payment Context",
            Subtitle = "Accepted Offer / Won Opportunity details and informational payment progress.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _auditCard = new CardPanel
        {
            Title = "Lifecycle & Audit Trail",
            Subtitle = "Creation, approval, payout, and cancellation timestamps.",
            ContentInset = Theme.Metrics.CardInset,
        };

        BuildRows();
        _scrollHost.Controls.Add(_commissionCard);
        _scrollHost.Controls.Add(_dealCard);
        _scrollHost.Controls.Add(_auditCard);

        _btnRefresh = new SecondaryButton { Text = "Refresh" };
        _btnRefresh.Click += async (_, _) => await RefreshDetailsAsync();

        _btnClose = new PrimaryButton { Text = "Close" };
        _btnClose.Click += (_, _) => Close();

        Controls.AddRange([_headerCard, _statusBanner, _scrollHost, _btnRefresh, _btnClose]);

        Resize += (_, _) => LayoutDialog();
        _scrollHost.Resize += (_, _) => LayoutCards();

        BindValues();
        LayoutDialog();
        Shown += async (_, _) => await RefreshDetailsAsync();
    }

    private void BuildRows()
    {
        AddRow(_commissionCard, _commissionRows, "Code", "Commission Code");
        AddRow(_commissionCard, _commissionRows, "Status", "Status");
        AddRow(_commissionCard, _commissionRows, "EarnedDate", "Earned Date (ClosedAt UTC)");
        AddRow(_commissionCard, _commissionRows, "CreditedAgent", "Credited Agent (Permanent Snapshot)");
        AddRow(_commissionCard, _commissionRows, "AppliedRule", "Applied Rule");
        AddRow(_commissionCard, _commissionRows, "BasisAmount", "Basis Amount (Accepted Offer)", UiValueKind.Numeric);
        AddRow(_commissionCard, _commissionRows, "AppliedRate", "Applied Rate (%)", UiValueKind.Numeric);
        AddRow(_commissionCard, _commissionRows, "CommissionAmount", "Calculated Commission", UiValueKind.Numeric);
        AddRow(_commissionCard, _commissionRows, "Notes", "Notes");

        AddRow(_dealCard, _dealRows, "Opportunity", "Won Opportunity");
        AddRow(_dealCard, _dealRows, "Property", "Property");
        AddRow(_dealCard, _dealRows, "Lead", "Originating Lead");
        AddRow(_dealCard, _dealRows, "Customer", "Converted Customer");
        AddRow(_dealCard, _dealRows, "PaymentProgress", "Deal Payment Progress (Info)");
        AddRow(_dealCard, _dealRows, "PaymentsCollected", "Completed Payments Collected", UiValueKind.Numeric);
        AddRow(_dealCard, _dealRows, "RemainingBalance", "Remaining Deal Balance", UiValueKind.Numeric);

        AddRow(_auditCard, _auditRows, "Created", "Created By / At");
        AddRow(_auditCard, _auditRows, "Approved", "Approved By / At");
        AddRow(_auditCard, _auditRows, "Paid", "Paid By / At");
        AddRow(_auditCard, _auditRows, "PayoutDetails", "Payout Date / Method / Reference");
        AddRow(_auditCard, _auditRows, "Cancelled", "Cancelled By / At");
        AddRow(_auditCard, _auditRows, "CancellationReason", "Cancellation Reason");
    }

    private void AddRow(
        CardPanel card,
        List<(Label KeyLabel, Label ValueLabel)> rows,
        string key,
        string labelText,
        UiValueKind valueKind = UiValueKind.Text)
    {
        var lblKey = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Text = labelText,
            TextAlign = ContentAlignment.TopLeft,
        };
        var lblValue = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "—",
        };
        UiAlignment.Apply(lblValue, valueKind);
        card.Controls.Add(lblKey);
        card.Controls.Add(lblValue);
        rows.Add((lblKey, lblValue));
        _valueLabels[key] = lblValue;
    }

    private void BindValues()
    {
        Text = $"Commission Details — {_commission.CommissionCode}";
        _valueLabels["Code"].Text = _commission.CommissionCode;
        _valueLabels["Status"].Text = _commission.Status;
        _valueLabels["EarnedDate"].Text = _commission.EarnedDate;
        _valueLabels["CreditedAgent"].Text = string.IsNullOrWhiteSpace(_commission.CreditedAgentEmail)
            ? _commission.CreditedAgentFullName ?? _commission.CreditedAgentUserId
            : $"{_commission.CreditedAgentFullName} ({_commission.CreditedAgentEmail})";
        _valueLabels["AppliedRule"].Text = $"{_commission.AppliedRuleCode} — {_commission.AppliedRuleName}";
        _valueLabels["BasisAmount"].Text = Formatters.CurrencyExact(_commission.BasisAmount);
        _valueLabels["AppliedRate"].Text = $"{_commission.AppliedRatePercent:0.####}% ({_commission.AppliedCalculationType})";
        _valueLabels["CommissionAmount"].Text = Formatters.CurrencyExact(_commission.CommissionAmount);
        _valueLabels["Notes"].Text = string.IsNullOrWhiteSpace(_commission.Notes) ? "—" : _commission.Notes;

        _valueLabels["Opportunity"].Text = $"{_commission.OpportunityCode} — {_commission.OpportunityTitle} (Offer #{_commission.OfferId})";
        _valueLabels["Property"].Text = $"{_commission.PropertyCode} — {_commission.PropertyName}";
        _valueLabels["Lead"].Text = $"{_commission.LeadCode} — {_commission.LeadFullName} ({_commission.LeadType})";
        _valueLabels["Customer"].Text = string.IsNullOrWhiteSpace(_commission.CustomerCode)
            ? "Not converted"
            : $"{_commission.CustomerCode} (ID #{_commission.CustomerId})";
        _valueLabels["PaymentProgress"].Text = _commission.DealPaymentProgressDisplay;
        _valueLabels["PaymentsCollected"].Text = string.Equals(_commission.DealPaymentProgressStatus, "NotApplicable", StringComparison.OrdinalIgnoreCase)
            ? "—"
            : Formatters.CurrencyExact(_commission.DealTotalCompletedAmount);
        _valueLabels["RemainingBalance"].Text = _commission.DealRemainingBalance.HasValue
            ? Formatters.CurrencyExact(_commission.DealRemainingBalance.Value)
            : "—";

        _valueLabels["Created"].Text = $"{_commission.CreatedByFullName ?? _commission.CreatedByUserId} on {LeadDialogHelper.FormatTimestamp(_commission.CreatedAt)}";
        _valueLabels["Approved"].Text = _commission.ApprovedAt.HasValue
            ? $"{_commission.ApprovedByFullName ?? _commission.ApprovedByUserId} on {LeadDialogHelper.FormatTimestamp(_commission.ApprovedAt.Value)}"
            : "—";
        _valueLabels["Paid"].Text = _commission.PaidAt.HasValue
            ? $"{_commission.PaidByFullName ?? _commission.PaidByUserId} on {LeadDialogHelper.FormatTimestamp(_commission.PaidAt.Value)}"
            : "—";
        _valueLabels["PayoutDetails"].Text = _commission.PaidAt.HasValue
            ? $"{_commission.PayoutDate ?? "—"}  •  {CommissionPayoutMethods.ToDisplayLabel(_commission.PayoutMethod)}" +
              (string.IsNullOrWhiteSpace(_commission.PayoutReference) ? string.Empty : $"  •  Ref: {_commission.PayoutReference}")
            : "—";
        _valueLabels["Cancelled"].Text = _commission.CancelledAt.HasValue
            ? $"{_commission.CancelledByFullName ?? _commission.CancelledByUserId} on {LeadDialogHelper.FormatTimestamp(_commission.CancelledAt.Value)}"
            : "—";
        _valueLabels["CancellationReason"].Text = string.IsNullOrWhiteSpace(_commission.CancellationReason)
            ? "—"
            : _commission.CancellationReason;

        _headerCard.Invalidate();
        LayoutDialog();
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Ivory);
        if (_headerCard.Width <= 20) return;

        GraphicsQuality.Apply(g);
        var rect = new RectangleF(0.5f, 0.5f, _headerCard.Width - 1.5f, _headerCard.Height - 1.5f);
        float radius = this.PxF(Theme.Radius.Card);
        using (var path = Shapes.RoundedRect(rect, radius))
        using (var fill = new SolidBrush(Theme.White))
        using (var pen = new Pen(Theme.Border))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        int inset = this.Px(16);
        TextDraw.Draw(g, $"{_commission.CommissionCode}  •  {Formatters.CurrencyExact(_commission.CommissionAmount)}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(inset, this.Px(12), _headerCard.Width - inset * 2 - this.Px(120), this.Px(26)),
            Theme.BrandNavy);
        TextDraw.Draw(g, $"Agent: {_commission.CreditedAgentFullName ?? _commission.CreditedAgentUserId}  •  Rate: {_commission.AppliedRatePercent:0.####}%  •  Earned {_commission.EarnedDate}",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(inset, this.Px(40), _headerCard.Width - inset * 2, this.Px(20)),
            Theme.TextSecondary);

        var badge = Theme.GetBadgeColors(_commission.Status);
        var badgeRect = new RectangleF(_headerCard.Width - inset - this.Px(96), this.Px(14), this.Px(96), this.Px(24));
        using (var bp = Shapes.RoundedRect(badgeRect, this.PxF(12)))
        using (var bf = new SolidBrush(badge.Back))
        {
            g.FillPath(bf, bp);
        }
        TextDraw.Draw(g, _commission.Status, Theme.GetFont(ThemeFont.SmallSemibold, this),
            Rectangle.Round(badgeRect), badge.Fore, TextDraw.CenterMiddle);
    }

    private void LayoutDialog()
    {
        if (_disposed) return;

        int pad = this.Px(16);
        int w = Math.Max(this.Px(300), ClientSize.Width - pad * 2);
        int y = pad;

        _headerCard.Bounds = new Rectangle(pad, y, w, this.Px(74));
        y = _headerCard.Bottom + this.Px(10);

        if (_statusBanner.Visible)
        {
            var errFont = Theme.GetFont(ThemeFont.Small, this);
            _lblStatus.Font = errFont;
            int bh = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, errFont, w - this.Px(24), this.Px(36), 12);
            _statusBanner.Bounds = new Rectangle(pad, y, w, bh);
            y = _statusBanner.Bottom + this.Px(10);
        }

        int btnH = this.Px(36);
        int footerY = ClientSize.Height - pad - btnH;
        int closeW = GridStyler.MeasureButtonWidth(this, _btnClose, 96);
        int refW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 96);
        _btnClose.Bounds = new Rectangle(pad + w - closeW, footerY, closeW, btnH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(8) - refW, footerY, refW, btnH);

        _scrollHost.Bounds = new Rectangle(pad, y, w, Math.Max(this.Px(140), footerY - this.Px(10) - y));
        LayoutCards();
    }

    private void LayoutCards()
    {
        if (_disposed || _scrollHost.ClientSize.Width <= 0) return;

        int width = _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4);
        width = Math.Max(this.Px(300), width);
        int y = 0;

        y = LayoutCard(_commissionCard, _commissionRows, width, y) + this.Px(12);
        y = LayoutCard(_dealCard, _dealRows, width, y) + this.Px(12);
        LayoutCard(_auditCard, _auditRows, width, y);
    }

    private int LayoutCard(CardPanel card, List<(Label KeyLabel, Label ValueLabel)> rows, int width, int top)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int headerH = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), width - inset * 2);
        int keyW = this.Px(190);
        int valW = Math.Max(this.Px(120), innerW - keyW - this.Px(12));
        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);

        int y = headerH;
        foreach (var (kl, vl) in rows)
        {
            kl.Font = keyFont;
            vl.Font = valFont;
            int rowH = LeadDialogHelper.MeasureHeight(this, vl.Text, valFont, valW, this.Px(26), 6);
            kl.Bounds = new Rectangle(inset, y, keyW, rowH);
            vl.Bounds = new Rectangle(inset + keyW + this.Px(12), y, valW, rowH);
            y += rowH + this.Px(6);
        }

        int totalH = y + bottomPad;
        card.Bounds = new Rectangle(0, top, width, totalH);
        return top + totalH;
    }

    private async Task RefreshDetailsAsync()
    {
        if (_isLoading || _disposed) return;

        _isLoading = true;
        _btnRefresh.Enabled = false;
        _statusBanner.Visible = false;

        try
        {
            var result = await _controller.GetCommissionAsync(_commission.AgentCommissionId, _dialogCts.Token);
            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                _commission = result.Data;
                BindValues();
            }
            else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                _lblStatus.Text = result.ErrorMessage;
                _statusBanner.Visible = true;
                LayoutDialog();
            }
        }
        finally
        {
            _isLoading = false;
            if (!_disposed)
            {
                _btnRefresh.Enabled = true;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

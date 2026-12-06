using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed Offer information refreshed live from RealEstate.api.
/// </summary>
public sealed class OfferDetailsDialog : Form
{
    private readonly SalesController _controller;
    private readonly SalesOpportunityDto _parent;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _lifecycleBanner;
    private readonly Label _lblLifecycleBanner;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _infoCard;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private OfferDto _offer;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OfferDto CurrentOffer => _offer;

    public OfferDetailsDialog(
        CrmApiClient api,
        SalesOpportunityDto parentOpportunity,
        OfferDto initialOffer,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            parentOpportunity,
            initialOffer,
            agentLookup)
    {
    }

    public OfferDetailsDialog(
        SalesController controller,
        SalesOpportunityDto parentOpportunity,
        OfferDto initialOffer,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _parent = parentOpportunity ?? throw new ArgumentNullException(nameof(parentOpportunity));
        _offer = initialOffer ?? throw new ArgumentNullException(nameof(initialOffer));
        _agentLookup = agentLookup ?? (controller.AgentsLoaded ? controller.AgentLookup : null);

        string offerCodeDisplay = string.IsNullOrWhiteSpace(initialOffer.OfferCode)
            ? $"#{initialOffer.OfferId}"
            : initialOffer.OfferCode;
        Text = $"Offer Details — {offerCodeDisplay} ({parentOpportunity.OpportunityCode})";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 710, preferredLogicalHeight: 700, minLogicalWidth: 580, minLogicalHeight: 550);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _lifecycleBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblLifecycleBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _lifecycleBanner.Controls.Add(_lblLifecycleBanner);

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

        _infoCard = new CardPanel
        {
            Title = "Offer Record",
            Subtitle = "Offer terms, submission/response dates, decision notes, and parent opportunity context.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildRows();
        _scrollHost.Controls.Add(_infoCard);

        _btnRefresh = new SecondaryButton
        {
            Text = "Refresh",
            Glyph = Glyphs.Refresh,
        };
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
            _lifecycleBanner,
            _statusBanner,
            _scrollHost,
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
        ApplyOfferData();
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
        AddRow("OfferCode", "Offer Code");
        AddRow("OfferAmount", "Offer Amount", UiValueKind.Numeric);
        AddRow("Status", "Offer Status");
        AddRow("ActiveState", "Record Status");
        AddRow("ParentOpportunity", "Sales Opportunity");
        AddRow("BuyerLead", "Buyer Lead");
        AddRow("Property", "Property");
        AddRow("AssignedAgent", "Assigned Agent");
        AddRow("FinancingType", "Financing Type");
        AddRow("ExpirationDate", "Expiration Date (UTC Date)");
        AddRow("ProposedClosingDate", "Proposed Closing Date");
        AddRow("SubmittedAt", "Submitted At");
        AddRow("RespondedAt", "Responded At");
        AddRow("DecisionNotes", "Decision Notes");
        AddRow("WithdrawnAt", "Withdrawn At");
        AddRow("WithdrawalReason", "Withdrawal Reason");
        AddRow("TermsAndConditions", "Terms & Conditions");
        AddRow("CreatedAt", "Created At");
        AddRow("UpdatedAt", "Updated At");
    }

    private void AddRow(string key, string caption, UiValueKind valueKind = UiValueKind.Text)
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

        _infoCard.Controls.Add(keyLabel);
        _infoCard.Controls.Add(valueLabel);
        _rows.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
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
        ShowStatusBanner("Refreshing offer details from API...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadOfferDetailsAsync(_parent.SalesOpportunityId, _offer.OfferId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _offer = fresh;
            HideStatusBanner();
            ApplyOfferData();
            LayoutDialog();
            _headerCard.Invalidate();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while refreshing.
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
                ShowStatusBanner($"Unexpected error while loading offer details: {ex.Message}", isError: true, showRetry: true);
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

    private void ApplyOfferData()
    {
        _valueLabels["OfferCode"].Text = string.IsNullOrWhiteSpace(_offer.OfferCode) ? $"#{_offer.OfferId}" : _offer.OfferCode;
        _valueLabels["OfferAmount"].Text = SalesOpportunityDetailsDialog.FormatCurrencyExact(_offer.OfferAmount);
        _valueLabels["Status"].Text = _offer.Status;
        _valueLabels["ActiveState"].Text = _offer.IsActive ? "Active" : "Archived";
        _valueLabels["ParentOpportunity"].Text = $"{_parent.OpportunityCode} — {_parent.Title} ({SalesOpportunityStages.ToDisplayLabel(_parent.Stage)})";
        _valueLabels["BuyerLead"].Text = string.IsNullOrWhiteSpace(_parent.LeadName) ? $"Lead #{_parent.LeadId}" : _parent.LeadName;
        _valueLabels["Property"].Text = string.IsNullOrWhiteSpace(_parent.PropertyCode)
            ? $"Property #{_parent.PropertyId}"
            : $"{_parent.PropertyCode} — {_parent.PropertyName}";
        _valueLabels["AssignedAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _parent.AssignedAgentUserId,
            _agentLookup,
            _controller.CurrentUser,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");

        SetOptionalValue("FinancingType", _offer.FinancingType, "—");
        _valueLabels["ExpirationDate"].Text = SalesOpportunityDetailsDialog.FormatDateOnly(_offer.ExpirationDate);
        _valueLabels["ProposedClosingDate"].Text = SalesOpportunityDetailsDialog.FormatDateOnly(_offer.ProposedClosingDate);
        _valueLabels["SubmittedAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_offer.SubmittedAt);
        _valueLabels["RespondedAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_offer.RespondedAt);
        SetOptionalValue("DecisionNotes", _offer.DecisionNotes, "—");
        _valueLabels["WithdrawnAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_offer.WithdrawnAt);
        SetOptionalValue("WithdrawalReason", _offer.WithdrawalReason, "—");
        SetOptionalValue("TermsAndConditions", _offer.TermsAndConditions, "No terms and conditions recorded.");
        _valueLabels["CreatedAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_offer.CreatedAt);
        _valueLabels["UpdatedAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_offer.UpdatedAt);

        string? banner = null;
        var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!_offer.IsActive)
        {
            banner = "This offer is archived (IsActive = false) and is read-only.";
        }
        else if (OfferStatuses.IsTerminal(_offer.Status))
        {
            banner = $"Offer status is '{_offer.Status}'. Terminal offers are immutable.";
        }
        else if (OfferStatuses.IsSubmitted(_offer.Status) && _offer.ExpirationDate.HasValue && _offer.ExpirationDate.Value < todayUtc)
        {
            banner = $"This Submitted offer passed its Expiration Date ({_offer.ExpirationDate.Value:yyyy-MM-dd} UTC). Acceptance is blocked; Mark Expired or Withdraw remain available.";
        }

        _lifecycleBanner.Visible = banner is not null;
        if (banner is not null)
        {
            _lblLifecycleBanner.Text = banner;
        }
    }

    private void SetOptionalValue(string key, string? value, string emptyText)
    {
        bool hasValue = !string.IsNullOrWhiteSpace(value);
        _valueLabels[key].Text = hasValue ? value! : emptyText;
        _valueLabels[key].ForeColor = hasValue ? Theme.TextPrimary : Theme.TextSecondary;
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            _offer.Status,
            _headerCard.Width - rightPad,
            topPad + this.Px(14),
            alignRight: true);

        int leftLimit = statusRect.Left;
        if (!_offer.IsActive)
        {
            var archivedRect = Badge.Draw(
                g,
                _headerCard,
                "Archived",
                statusRect.Left - this.Px(8),
                topPad + this.Px(14),
                alignRight: true);
            leftLimit = archivedRect.Left;
        }

        string offerCodeDisplay = string.IsNullOrWhiteSpace(_offer.OfferCode)
            ? $"#{_offer.OfferId}"
            : _offer.OfferCode;

        int titleW = Math.Max(this.Px(140), leftLimit - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"Offer {offerCodeDisplay} — {SalesOpportunityDetailsDialog.FormatCurrencyExact(_offer.OfferAmount)}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, titleW, this.Px(28)),
            Theme.TextPrimary);

        string leadText = string.IsNullOrWhiteSpace(_parent.LeadName) ? $"Lead #{_parent.LeadId}" : _parent.LeadName;
        string propText = string.IsNullOrWhiteSpace(_parent.PropertyCode)
            ? $"Property #{_parent.PropertyId}"
            : _parent.PropertyCode;

        TextDraw.Draw(
            g,
            $"Opportunity: {_parent.OpportunityCode} • Buyer: {leadText} • Property: {propText}",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, topPad + this.Px(34), _headerCard.Width - pad - rightPad, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutDialog()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int width = Math.Max(this.Px(340), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
        int nextY = _headerCard.Bottom + this.Px(12);

        if (_lifecycleBanner.Visible)
        {
            _lblLifecycleBanner.Font = Theme.GetFont(ThemeFont.Small, this);
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblLifecycleBanner.Text, _lblLifecycleBanner.Font, width - this.Px(24), this.Px(40));
            _lifecycleBanner.Bounds = new Rectangle(pad, nextY, width, bannerH);
            nextY = _lifecycleBanner.Bottom + this.Px(10);
        }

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
                _lblStatus.Bounds = new Rectangle(this.Px(10), this.Px(4), textW, _statusBanner.Height - this.Px(8));
            }
            else
            {
                _lblStatus.Bounds = new Rectangle(this.Px(10), this.Px(4), _statusBanner.Width - this.Px(20), _statusBanner.Height - this.Px(8));
            }

            nextY = _statusBanner.Bottom + this.Px(10);
        }

        int btnH = this.Px(38);
        int footerY = ClientSize.Height - pad - btnH;
        int scrollH = Math.Max(this.Px(140), footerY - this.Px(12) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        int closeW = this.Px(112);
        int refreshW = this.Px(116);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, btnH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, btnH);

        LayoutInfoCard();
    }

    private void LayoutInfoCard()
    {
        int cardW = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
        int inset = _infoCard.ContentInset;
        int contentW = Math.Max(this.Px(200), cardW - inset * 2);

        int keyW = Math.Clamp((int)(contentW * 0.30f), this.Px(150), this.Px(205));
        int gap = this.Px(12);
        int valW = Math.Max(this.Px(120), contentW - keyW - gap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);

        int rowY = this.Px(74);
        int rowSpacing = this.Px(8);

        foreach (var (keyLabel, valLabel) in _rows)
        {
            keyLabel.Font = keyFont;
            valLabel.Font = valFont;

            int rowH = LeadDialogHelper.MeasureHeight(this, valLabel.Text, valFont, valW, this.Px(24), verticalPadding: 6);
            keyLabel.Bounds = new Rectangle(inset, rowY + this.Px(2), keyW, Math.Max(this.Px(20), rowH));
            valLabel.Bounds = new Rectangle(inset + keyW + gap, rowY, valW, rowH);
            rowY += rowH + rowSpacing;
        }

        _infoCard.Bounds = new Rectangle(0, 0, cardW, rowY + inset);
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
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _dialogCts.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed Sales Opportunity information refreshed live from RealEstate.api.
/// </summary>
public sealed class SalesOpportunityDetailsDialog : Form
{
    private readonly SalesController _controller;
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

    private SalesOpportunityDto _item;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto CurrentItem => _item;

    public SalesOpportunityDetailsDialog(
        CrmApiClient api,
        SalesOpportunityDto initialItem,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            initialItem,
            agentLookup)
    {
    }

    public SalesOpportunityDetailsDialog(
        SalesController controller,
        SalesOpportunityDto initialItem,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _item = initialItem ?? throw new ArgumentNullException(nameof(initialItem));
        _agentLookup = agentLookup ?? (controller.AgentsLoaded ? controller.AgentLookup : null);

        Text = $"Sales Opportunity — {initialItem.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 740, preferredLogicalHeight: 720, minLogicalWidth: 600, minLogicalHeight: 560);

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
            Title = "Sales Opportunity Record",
            Subtitle = "Deal pipeline metadata, financial valuation, ownership, outcomes, and timestamps.",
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
        ApplyItemData();
        LayoutDialog();
    }

    internal static string FormatCurrencyExact(decimal? amount)
    {
        if (!amount.HasValue)
        {
            return "—";
        }

        return decimal.Truncate(amount.Value) != amount.Value
            ? amount.Value.ToString("C2", Formatters.Culture)
            : Formatters.Currency(amount.Value);
    }

    internal static string FormatDateOnly(DateOnly? date) =>
        date.HasValue
            ? date.Value.ToDateTime(TimeOnly.MinValue).ToString("MMM d, yyyy", Formatters.Culture)
            : "—";

    internal static string FormatTimestampWithUtc(DateTime? timestamp)
    {
        if (!timestamp.HasValue)
        {
            return "—";
        }

        DateTime utc = AppointmentDetailsDialog.NormalizeUtc(timestamp.Value);
        string localText = LeadDialogHelper.FormatTimestamp(utc);
        string utcText = utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        return $"{localText} ({utcText})";
    }

    internal static bool TryParsePositiveAmount(string raw, out decimal value, out string? error)
    {
        string cleaned = (raw ?? string.Empty).Replace("₱", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Trim();

        if (cleaned.Length == 0)
        {
            value = 0m;
            error = "Amount is required.";
            return false;
        }

        if (!decimal.TryParse(
                cleaned,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out value))
        {
            error = "Enter a valid numeric amount (e.g., 4500000 or 4500000.50).";
            return false;
        }

        if (value <= 0m)
        {
            error = "Amount must be greater than zero.";
            return false;
        }

        if (value >= 10_000_000_000_000_000m)
        {
            error = "Amount exceeds the maximum allowed value.";
            return false;
        }

        if (decimal.Round(value, 2) != value)
        {
            error = "Amount cannot have more than 2 decimal places.";
            return false;
        }

        error = null;
        return true;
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
        AddRow("OpportunityCode", "Opportunity Code");
        AddRow("Stage", "Pipeline Stage");
        AddRow("ActiveState", "Record Status");
        AddRow("BuyerLead", "Buyer Lead");
        AddRow("Property", "Property");
        AddRow("AssignedAgent", "Assigned Agent");
        AddRow("EstimatedValue", "Estimated Value", UiValueKind.Numeric);
        AddRow("ClosedAmount", "Closed Amount", UiValueKind.Numeric);
        AddRow("ExpectedCloseDate", "Expected Close Date");
        AddRow("StageChangedAt", "Stage Changed At");
        AddRow("AssignedAt", "Assigned At");
        AddRow("ClosedAt", "Closed At");
        AddRow("CancelledAt", "Cancelled At");
        AddRow("LossReason", "Loss Reason");
        AddRow("CancellationReason", "Cancellation Reason");
        AddRow("OutcomeNotes", "Outcome Notes");
        AddRow("Notes", "Notes");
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
        ShowStatusBanner("Refreshing sales opportunity details from API...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadOpportunityDetailsAsync(_item.SalesOpportunityId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _item = fresh;
            HideStatusBanner();
            ApplyItemData();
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
                ShowStatusBanner($"Unexpected error while loading opportunity details: {ex.Message}", isError: true, showRetry: true);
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

    private void ApplyItemData()
    {
        _valueLabels["OpportunityCode"].Text = _item.OpportunityCode;
        _valueLabels["Stage"].Text = SalesOpportunityStages.ToDisplayLabel(_item.Stage);
        _valueLabels["ActiveState"].Text = _item.IsActive ? "Active" : "Archived";
        _valueLabels["BuyerLead"].Text = string.IsNullOrWhiteSpace(_item.LeadName) ? $"Lead #{_item.LeadId}" : _item.LeadName;
        _valueLabels["Property"].Text = string.IsNullOrWhiteSpace(_item.PropertyCode) && string.IsNullOrWhiteSpace(_item.PropertyName)
            ? $"Property #{_item.PropertyId}"
            : $"{_item.PropertyCode} — {_item.PropertyName}";
        _valueLabels["AssignedAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _item.AssignedAgentUserId,
            _agentLookup,
            _controller.CurrentUser,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");
        _valueLabels["EstimatedValue"].Text = FormatCurrencyExact(_item.EstimatedValue);
        _valueLabels["ClosedAmount"].Text = FormatCurrencyExact(_item.ClosedAmount);
        _valueLabels["ExpectedCloseDate"].Text = FormatDateOnly(_item.ExpectedCloseDate);
        _valueLabels["StageChangedAt"].Text = FormatTimestampWithUtc(_item.StageChangedAt);
        _valueLabels["AssignedAt"].Text = FormatTimestampWithUtc(_item.AssignedAt);
        _valueLabels["ClosedAt"].Text = FormatTimestampWithUtc(_item.ClosedAt);
        _valueLabels["CancelledAt"].Text = FormatTimestampWithUtc(_item.CancelledAt);

        SetOptionalValue("LossReason", _item.LossReason, "—");
        SetOptionalValue("CancellationReason", _item.CancellationReason, "—");
        SetOptionalValue("OutcomeNotes", _item.OutcomeNotes, "No outcome notes recorded.");
        SetOptionalValue("Notes", _item.Notes, "No notes recorded.");

        _valueLabels["CreatedAt"].Text = FormatTimestampWithUtc(_item.CreatedAt);
        _valueLabels["UpdatedAt"].Text = FormatTimestampWithUtc(_item.UpdatedAt);

        string? banner = null;
        if (!_item.IsActive)
        {
            banner = "This sales opportunity is archived (IsActive = false) and is read-only.";
        }
        else if (SalesOpportunityStages.IsWon(_item.Stage))
        {
            banner = $"Stage is Won (closed at {FormatCurrencyExact(_item.ClosedAmount)}). Terminal Won opportunities cannot be edited, re-staged, or archived.";
        }
        else if (SalesOpportunityStages.IsLost(_item.Stage) || SalesOpportunityStages.IsCancelled(_item.Stage))
        {
            banner = $"Stage is {SalesOpportunityStages.ToDisplayLabel(_item.Stage)}. Terminal opportunities are read-only for edits and offer mutations.";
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

        string stageLabel = SalesOpportunityStages.ToDisplayLabel(_item.Stage);
        var stageRect = Badge.Draw(
            g,
            _headerCard,
            stageLabel,
            _headerCard.Width - rightPad,
            topPad + this.Px(14),
            alignRight: true);

        int leftLimit = stageRect.Left;
        if (!_item.IsActive)
        {
            var archivedRect = Badge.Draw(
                g,
                _headerCard,
                "Archived",
                stageRect.Left - this.Px(8),
                topPad + this.Px(14),
                alignRight: true);
            leftLimit = archivedRect.Left;
        }

        int titleW = Math.Max(this.Px(140), leftLimit - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"{_item.OpportunityCode} — {_item.Title}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, titleW, this.Px(28)),
            Theme.TextPrimary);

        string propText = string.IsNullOrWhiteSpace(_item.PropertyCode)
            ? $"Property #{_item.PropertyId}"
            : $"{_item.PropertyCode} — {_item.PropertyName}";
        string leadText = string.IsNullOrWhiteSpace(_item.LeadName) ? $"Lead #{_item.LeadId}" : _item.LeadName;

        TextDraw.Draw(
            g,
            $"Lead: {leadText} • Property: {propText}",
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

        int keyW = Math.Clamp((int)(contentW * 0.28f), this.Px(140), this.Px(195));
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

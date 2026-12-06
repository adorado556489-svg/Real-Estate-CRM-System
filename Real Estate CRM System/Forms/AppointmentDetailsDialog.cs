using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed Viewing Appointment information refreshed live from RealEstate.api.
/// </summary>
public sealed class AppointmentDetailsDialog : Form
{
    private readonly AppointmentsController _controller;
    private readonly IReadOnlyDictionary<int, LeadDto>? _leadLookup;
    private readonly IReadOnlyDictionary<int, PropertyDto>? _propertyLookup;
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

    private ViewingAppointmentDto _item;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ViewingAppointmentDto CurrentItem => _item;

    public AppointmentDetailsDialog(
        CrmApiClient api,
        ViewingAppointmentDto initialItem,
        IReadOnlyDictionary<int, LeadDto>? leadLookup = null,
        IReadOnlyDictionary<int, PropertyDto>? propertyLookup = null,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new AppointmentsController(api ?? throw new ArgumentNullException(nameof(api))),
            initialItem,
            leadLookup,
            propertyLookup,
            agentLookup)
    {
    }

    public AppointmentDetailsDialog(
        AppointmentsController controller,
        ViewingAppointmentDto initialItem,
        IReadOnlyDictionary<int, LeadDto>? leadLookup = null,
        IReadOnlyDictionary<int, PropertyDto>? propertyLookup = null,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _item = initialItem ?? throw new ArgumentNullException(nameof(initialItem));
        _leadLookup = leadLookup ?? (controller.LeadsLoaded ? controller.LeadLookup : null);
        _propertyLookup = propertyLookup ?? (controller.PropertiesLoaded ? controller.PropertyLookup : null);
        _agentLookup = agentLookup ?? (controller.AgentsLoaded ? controller.AgentLookup : null);

        string codeDisplay = string.IsNullOrWhiteSpace(initialItem.AppointmentCode)
            ? $"#{initialItem.ViewingAppointmentId}"
            : initialItem.AppointmentCode;
        Text = $"Viewing Appointment Details — {codeDisplay}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 700, preferredLogicalHeight: 680, minLogicalWidth: 580, minLogicalHeight: 540);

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
            Title = "Viewing Appointment Record",
            Subtitle = "Schedule window, related Lead and Property, ownership, notes, and audit timestamps.",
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

    internal static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

    internal static string FormatLocalScheduleRange(DateTime startValue, DateTime endValue)
    {
        DateTime startLocal = NormalizeUtc(startValue).ToLocalTime();
        DateTime endLocal = NormalizeUtc(endValue).ToLocalTime();

        return startLocal.Date == endLocal.Date
            ? $"{startLocal.ToString("MMM d, yyyy", Formatters.Culture)} • {startLocal.ToString("h:mm tt", Formatters.Culture)} – {endLocal.ToString("h:mm tt", Formatters.Culture)}"
            : $"{startLocal.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)} – {endLocal.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)}";
    }

    internal static string FormatUtcScheduleRange(DateTime startValue, DateTime endValue)
    {
        DateTime startUtc = NormalizeUtc(startValue);
        DateTime endUtc = NormalizeUtc(endValue);

        return startUtc.Date == endUtc.Date
            ? $"{startUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} – {endUtc.ToString("HH:mm 'UTC'", CultureInfo.InvariantCulture)}"
            : $"{startUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} – {endUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)}";
    }

    internal static string ResolveLeadDisplay(
        int leadId,
        IReadOnlyDictionary<int, LeadDto>? leadLookup,
        out LeadDto? lead)
    {
        if (leadLookup is not null && leadLookup.TryGetValue(leadId, out lead))
        {
            return $"{lead.LeadCode} — {lead.FullName} ({lead.LeadType} • {lead.Status})";
        }

        lead = null;
        return $"Lead #{leadId} (Archived or Outside Current Scope)";
    }

    internal static string ResolvePropertyDisplay(
        int propertyId,
        IReadOnlyDictionary<int, PropertyDto>? propertyLookup,
        out PropertyDto? property)
    {
        if (propertyLookup is not null && propertyLookup.TryGetValue(propertyId, out property))
        {
            string statusLabel = PropertyListingStatuses.ToDisplayLabel(property.ListingStatus);
            return $"{property.PropertyCode} — {property.PropertyName} ({statusLabel})";
        }

        property = null;
        return $"Property #{propertyId} (Unavailable / Unpublished)";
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
        AddRow("AppointmentCode", "Appointment Code");
        AddRow("ScheduleLocal", "Schedule (Local)");
        AddRow("ScheduleUtc", "Schedule (UTC)");
        AddRow("Status", "Status");
        AddRow("RelatedLead", "Related Lead");
        AddRow("RelatedProperty", "Related Property");
        AddRow("AssignedAgent", "Assigned Agent");
        AddRow("Notes", "Notes");
        AddRow("OutcomeNotes", "Outcome Notes");
        AddRow("CancellationReason", "Cancellation Reason");
        AddRow("CompletedAt", "Completed At");
        AddRow("CancelledAt", "Cancelled At");
        AddRow("CreatedAt", "Created At");
        AddRow("UpdatedAt", "Updated At");
    }

    private void AddRow(string key, string caption)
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
        ShowStatusBanner("Refreshing viewing appointment details from API...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadAppointmentDetailsAsync(_item.ViewingAppointmentId, _dialogCts.Token);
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
                ShowStatusBanner($"Unexpected error while loading appointment details: {ex.Message}", isError: true, showRetry: true);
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
        string leadText = ResolveLeadDisplay(_item.LeadId, _leadLookup, out var lead);
        string propText = ResolvePropertyDisplay(_item.PropertyId, _propertyLookup, out var property);

        _valueLabels["AppointmentCode"].Text = string.IsNullOrWhiteSpace(_item.AppointmentCode) ? $"#{_item.ViewingAppointmentId}" : _item.AppointmentCode;
        _valueLabels["ScheduleLocal"].Text = FormatLocalScheduleRange(_item.ScheduledStartAt, _item.ScheduledEndAt);
        _valueLabels["ScheduleUtc"].Text = FormatUtcScheduleRange(_item.ScheduledStartAt, _item.ScheduledEndAt);
        _valueLabels["Status"].Text = ViewingAppointmentStatuses.ToDisplayLabel(_item.Status);
        _valueLabels["RelatedLead"].Text = leadText;
        _valueLabels["RelatedProperty"].Text = propText;
        _valueLabels["AssignedAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _item.AssignedAgentUserId,
            _agentLookup,
            _controller.CurrentUser,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");

        SetOptionalValue("Notes", _item.Notes, "No scheduling notes provided.");
        SetOptionalValue("OutcomeNotes", _item.OutcomeNotes, "No outcome notes recorded.");
        SetOptionalValue("CancellationReason", _item.CancellationReason, "—");

        _valueLabels["CompletedAt"].Text = LeadDialogHelper.FormatTimestamp(_item.CompletedAt);
        _valueLabels["CancelledAt"].Text = LeadDialogHelper.FormatTimestamp(_item.CancelledAt);
        _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_item.CreatedAt);
        _valueLabels["UpdatedAt"].Text = LeadDialogHelper.FormatTimestamp(_item.UpdatedAt);

        string? lifecycleWarning = null;
        if (ViewingAppointmentStatuses.IsTerminal(_item.Status))
        {
            lifecycleWarning = $"Status is '{ViewingAppointmentStatuses.ToDisplayLabel(_item.Status)}'. Completed, Cancelled, and No-Show appointments are read-only.";
        }
        else if (lead is not null && LeadStatuses.IsClosedOrLost(lead.Status))
        {
            lifecycleWarning = $"Related Lead '{lead.LeadCode}' has status '{lead.Status}'. Rescheduling or confirming is blocked while Closed or Lost; only Complete, Cancel, or No-Show transitions remain available.";
        }
        else if (lead is null || property is null)
        {
            var missingParts = new List<string>();
            if (lead is null) missingParts.Add("related Lead is reassigned/archived");
            if (property is null) missingParts.Add("related Property is unpublished, archived, or not Approved/Published");
            lifecycleWarning = $"Note: {string.Join(" and ", missingParts)}. Updating or confirming requires selecting an active eligible Buyer Lead and Approved/Published Property.";
        }

        _lifecycleBanner.Visible = lifecycleWarning is not null;
        if (lifecycleWarning is not null)
        {
            _lblLifecycleBanner.Text = lifecycleWarning;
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

        string statusLabel = ViewingAppointmentStatuses.ToDisplayLabel(_item.Status);
        var badgeRect = Badge.Draw(
            g,
            _headerCard,
            statusLabel,
            _headerCard.Width - rightPad,
            topPad + this.Px(14),
            alignRight: true);

        string codeDisplay = string.IsNullOrWhiteSpace(_item.AppointmentCode)
            ? $"#{_item.ViewingAppointmentId}"
            : _item.AppointmentCode;

        string heading = _propertyLookup is not null && _propertyLookup.TryGetValue(_item.PropertyId, out var prop)
            ? $"{codeDisplay} • {prop.PropertyCode} — {prop.PropertyName}"
            : $"Viewing Appointment {codeDisplay}";

        int titleW = Math.Max(this.Px(140), badgeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, titleW, this.Px(28)),
            Theme.TextPrimary);

        string leadSummary = _leadLookup is not null && _leadLookup.TryGetValue(_item.LeadId, out var lead)
            ? $"Lead: {lead.LeadCode} — {lead.FullName} • {FormatLocalScheduleRange(_item.ScheduledStartAt, _item.ScheduledEndAt)}"
            : $"Lead #{_item.LeadId} • {FormatLocalScheduleRange(_item.ScheduledStartAt, _item.ScheduledEndAt)}";

        TextDraw.Draw(
            g,
            leadSummary,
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
        var area = _infoCard.DisplayRectangle;
        int inset = _infoCard.ContentInset;
        int contentW = Math.Max(this.Px(200), cardW - inset * 2);

        int keyW = Math.Clamp((int)(contentW * 0.28f), this.Px(135), this.Px(185));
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
        _ = area;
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

using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing full details for a Buyer Inquiry, Property Submission,
/// or Customer Interaction record fetched live from RealEstate.api.
/// </summary>
public sealed class LeadChildDetailsDialog : Form
{
    private enum ChildKind
    {
        Inquiry,
        Submission,
        Interaction,
    }

    private readonly LeadsController _controller;
    private readonly LeadDto _lead;
    private readonly ChildKind _kind;
    private readonly IReadOnlyDictionary<int, PropertyDto>? _propertyLookup;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _infoCard;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];

    private BuyerInquiryDto? _inquiry;
    private PropertySubmissionDto? _submission;
    private CustomerInteractionDto? _interaction;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BuyerInquiryDto? CurrentInquiry => _inquiry;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertySubmissionDto? CurrentSubmission => _submission;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerInteractionDto? CurrentInteraction => _interaction;

    public LeadChildDetailsDialog(
        CrmApiClient api,
        LeadDto lead,
        BuyerInquiryDto initialInquiry,
        IReadOnlyDictionary<int, PropertyDto>? propertyLookup = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            lead,
            initialInquiry,
            propertyLookup)
    {
    }

    public LeadChildDetailsDialog(
        LeadsController controller,
        LeadDto lead,
        BuyerInquiryDto initialInquiry,
        IReadOnlyDictionary<int, PropertyDto>? propertyLookup = null)
        : this(controller, lead, ChildKind.Inquiry)
    {
        _inquiry = initialInquiry ?? throw new ArgumentNullException(nameof(initialInquiry));
        _propertyLookup = propertyLookup ?? controller.PropertyLookup;

        string codeDisplay = string.IsNullOrWhiteSpace(initialInquiry.InquiryCode)
            ? $"#{initialInquiry.BuyerInquiryId}"
            : initialInquiry.InquiryCode;
        Text = $"Buyer Inquiry Details — {codeDisplay}";
        _infoCard.Title = "Buyer Inquiry Details";
        _infoCard.Subtitle = "Property preferences, budget range, and client inquiry message.";
        BuildInquiryRows();
        ApplyRecordData();
        LayoutDialog();
    }

    public LeadChildDetailsDialog(
        CrmApiClient api,
        LeadDto lead,
        PropertySubmissionDto initialSubmission)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            lead,
            initialSubmission)
    {
    }

    public LeadChildDetailsDialog(
        LeadsController controller,
        LeadDto lead,
        PropertySubmissionDto initialSubmission)
        : this(controller, lead, ChildKind.Submission)
    {
        _submission = initialSubmission ?? throw new ArgumentNullException(nameof(initialSubmission));

        string codeDisplay = string.IsNullOrWhiteSpace(initialSubmission.SubmissionCode)
            ? $"#{initialSubmission.PropertySubmissionId}"
            : initialSubmission.SubmissionCode;
        Text = $"Property Submission Details — {codeDisplay}";
        _infoCard.Title = "Property Submission Details";
        _infoCard.Subtitle = "Seller property details, asking price, and review state.";
        BuildSubmissionRows();
        ApplyRecordData();
        LayoutDialog();
    }

    public LeadChildDetailsDialog(
        CrmApiClient api,
        LeadDto lead,
        CustomerInteractionDto initialInteraction,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            lead,
            initialInteraction,
            agentLookup)
    {
    }

    public LeadChildDetailsDialog(
        LeadsController controller,
        LeadDto lead,
        CustomerInteractionDto initialInteraction,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(controller, lead, ChildKind.Interaction)
    {
        _interaction = initialInteraction ?? throw new ArgumentNullException(nameof(initialInteraction));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Customer Interaction Details — #{initialInteraction.CustomerInteractionId}";
        _infoCard.Title = "Customer Interaction Details";
        _infoCard.Subtitle = "Communication channel, outcome, recorder attribution, and notes.";
        BuildInteractionRows();
        ApplyRecordData();
        LayoutDialog();
    }

    private LeadChildDetailsDialog(LeadsController controller, LeadDto lead, ChildKind kind)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _lead = lead ?? throw new ArgumentNullException(nameof(lead));
        _kind = kind;

        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 640, preferredLogicalHeight: 560, minLogicalWidth: 540, minLogicalHeight: 460);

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

        _infoCard = new CardPanel
        {
            ContentInset = Theme.Metrics.CardInset,
        };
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
            _statusBanner,
            _scrollHost,
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await RefreshDetailsAsync();
        }
    }

    private void BuildInquiryRows()
    {
        AddRow("InquiryCode", "Inquiry Code");
        AddRow("LinkedProperty", "Linked Property");
        AddRow("PreferredType", "Preferred Type");
        AddRow("PreferredLocation", "Preferred Location");
        AddRow("BudgetRange", "Budget Range", UiValueKind.Numeric);
        AddRow("InquiryDate", "Inquiry Date");
        AddRow("CreatedAt", "Created At");
        AddRow("Message", "Message");
    }

    private void BuildSubmissionRows()
    {
        AddRow("SubmissionCode", "Submission Code");
        AddRow("PropertyName", "Property Name");
        AddRow("PropertyType", "Property Type");
        AddRow("AskingPrice", "Asking Price", UiValueKind.Numeric);
        AddRow("Status", "Review Status");
        AddRow("SubmittedAt", "Submitted At");
        AddRow("CreatedAt", "Created At");
        AddRow("Address", "Address");
        AddRow("Description", "Description");
    }

    private void BuildInteractionRows()
    {
        AddRow("Channel", "Channel");
        AddRow("InteractionDate", "Interaction Date");
        AddRow("RecordedBy", "Recorded By");
        AddRow("CreatedAt", "Recorded At");
        AddRow("Subject", "Subject");
        AddRow("Outcome", "Outcome");
        AddRow("Notes", "Notes");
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
        ShowStatusBanner("Refreshing latest record details...", isError: false, showRetry: false);

        try
        {
            switch (_kind)
            {
                case ChildKind.Inquiry when _inquiry is not null:
                    _inquiry = await _controller.LoadInquiryDetailsAsync(_lead.LeadId, _inquiry.BuyerInquiryId, _dialogCts.Token);
                    break;
                case ChildKind.Submission when _submission is not null:
                    _submission = await _controller.LoadSubmissionDetailsAsync(_lead.LeadId, _submission.PropertySubmissionId, _dialogCts.Token);
                    break;
                case ChildKind.Interaction when _interaction is not null:
                    _interaction = await _controller.LoadInteractionDetailsAsync(_lead.LeadId, _interaction.CustomerInteractionId, _dialogCts.Token);
                    break;
            }

            if (IsDisposed)
            {
                return;
            }

            HideStatusBanner();
            ApplyRecordData();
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
                ShowStatusBanner($"Unexpected error while loading record details: {ex.Message}", isError: true, showRetry: true);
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

    private void ApplyRecordData()
    {
        switch (_kind)
        {
            case ChildKind.Inquiry when _inquiry is not null:
                _valueLabels["InquiryCode"].Text = string.IsNullOrWhiteSpace(_inquiry.InquiryCode) ? $"#{_inquiry.BuyerInquiryId}" : _inquiry.InquiryCode;
                _valueLabels["LinkedProperty"].Text = _inquiry.PropertyId is int pid
                    ? (_propertyLookup is not null && _propertyLookup.TryGetValue(pid, out var prop)
                        ? $"{prop.PropertyCode} — {prop.PropertyName}"
                        : $"Property #{pid}")
                    : "None specified";
                _valueLabels["PreferredType"].Text = string.IsNullOrWhiteSpace(_inquiry.PreferredPropertyType) ? "—" : _inquiry.PreferredPropertyType;
                _valueLabels["PreferredLocation"].Text = string.IsNullOrWhiteSpace(_inquiry.PreferredLocation) ? "—" : _inquiry.PreferredLocation;
                _valueLabels["BudgetRange"].Text = FormatBudgetRange(_inquiry.MinBudget, _inquiry.MaxBudget);
                _valueLabels["InquiryDate"].Text = LeadDialogHelper.FormatTimestamp(_inquiry.InquiryDate);
                _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_inquiry.CreatedAt);
                bool hasMsg = !string.IsNullOrWhiteSpace(_inquiry.Message);
                _valueLabels["Message"].Text = hasMsg ? _inquiry.Message! : "No inquiry message recorded.";
                _valueLabels["Message"].ForeColor = hasMsg ? Theme.TextPrimary : Theme.TextSecondary;
                break;

            case ChildKind.Submission when _submission is not null:
                _valueLabels["SubmissionCode"].Text = string.IsNullOrWhiteSpace(_submission.SubmissionCode) ? $"#{_submission.PropertySubmissionId}" : _submission.SubmissionCode;
                _valueLabels["PropertyName"].Text = _submission.PropertyName;
                _valueLabels["PropertyType"].Text = _submission.PropertyType;
                _valueLabels["AskingPrice"].Text = Formatters.Currency(_submission.AskingPrice);
                _valueLabels["Status"].Text = _submission.Status;
                _valueLabels["SubmittedAt"].Text = LeadDialogHelper.FormatTimestamp(_submission.SubmittedAt);
                _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_submission.CreatedAt);
                _valueLabels["Address"].Text = _submission.Address;
                bool hasDesc = !string.IsNullOrWhiteSpace(_submission.Description);
                _valueLabels["Description"].Text = hasDesc ? _submission.Description! : "No description provided.";
                _valueLabels["Description"].ForeColor = hasDesc ? Theme.TextPrimary : Theme.TextSecondary;
                break;

            case ChildKind.Interaction when _interaction is not null:
                _valueLabels["Channel"].Text = InteractionTypes.ToDisplayLabel(_interaction.InteractionType);
                _valueLabels["InteractionDate"].Text = LeadDialogHelper.FormatTimestamp(_interaction.InteractionDate);
                _valueLabels["RecordedBy"].Text = LeadDialogHelper.ResolveAgentDisplay(
                    _interaction.RecordedByUserId,
                    _agentLookup,
                    _controller.CurrentUser,
                    unassignedText: "—",
                    fallbackText: "Company Agent");
                _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_interaction.CreatedAt);
                _valueLabels["Subject"].Text = string.IsNullOrWhiteSpace(_interaction.Subject) ? "—" : _interaction.Subject;
                _valueLabels["Outcome"].Text = string.IsNullOrWhiteSpace(_interaction.Outcome) ? "—" : _interaction.Outcome;
                _valueLabels["Notes"].Text = _interaction.Notes;
                break;
        }
    }

    private static string FormatBudgetRange(decimal? min, decimal? max) => (min, max) switch
    {
        (decimal lo, decimal hi) => $"{Formatters.Currency(lo)} – {Formatters.Currency(hi)}",
        (decimal lo, null) => $"From {Formatters.Currency(lo)}",
        (null, decimal hi) => $"Up to {Formatters.Currency(hi)}",
        _ => "—",
    };

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);

        string inquiryCodeDisplay = string.IsNullOrWhiteSpace(_inquiry?.InquiryCode)
            ? $"#{_inquiry?.BuyerInquiryId}"
            : _inquiry!.InquiryCode;
        string submissionCodeDisplay = string.IsNullOrWhiteSpace(_submission?.SubmissionCode)
            ? _submission?.PropertyName ?? "Property Submission"
            : $"{_submission!.SubmissionCode} — {_submission.PropertyName}";

        string title = _kind switch
        {
            ChildKind.Inquiry => $"Buyer Inquiry {inquiryCodeDisplay}",
            ChildKind.Submission => submissionCodeDisplay,
            _ => $"Customer Interaction #{_interaction?.CustomerInteractionId}",
        };

        string subText = $"Lead: {_lead.FullName} ({_lead.LeadCode} • {_lead.LeadType})";
        int badgeY = topPad + this.Px(34);
        int subW = _headerCard.Width - pad - rightPad;

        if (_kind == ChildKind.Submission && _submission is not null)
        {
            var badgeRect = Badge.Draw(
                g,
                _headerCard,
                _submission.Status,
                _headerCard.Width - rightPad,
                badgeY + this.Px(10),
                alignRight: true);
            subW = Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(12));
        }
        else if (_kind == ChildKind.Interaction && _interaction is not null)
        {
            var badgeRect = Badge.Draw(
                g,
                _headerCard,
                InteractionTypes.ToDisplayLabel(_interaction.InteractionType),
                _headerCard.Width - rightPad,
                badgeY + this.Px(10),
                alignRight: true);
            subW = Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(12));
        }

        TextDraw.Draw(
            g,
            title,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            subText,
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
        int width = Math.Max(this.Px(340), ClientSize.Width - pad * 2);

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
        int closeW = this.Px(112);
        int refreshW = this.Px(104);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, footerH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, footerH);

        int scrollH = Math.Max(this.Px(160), footerY - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCard();
    }

    private void LayoutScrollCard()
    {
        int cardWidth = Math.Max(this.Px(300), _scrollHost.ClientSize.Width);
        int totalH = LayoutCardRows(cardWidth);

        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = LayoutCardRows(cardWidth);
            }
        }

        _infoCard.Bounds = new Rectangle(0, 0, cardWidth, totalH);
        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutCardRows(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        int keyColW = this.Px(140);
        int colGap = this.Px(14);
        int valueColW = Math.Max(this.Px(120), innerWidth - keyColW - colGap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);
        int rowGap = this.Px(10);

        foreach (var (keyLabel, valueLabel) in _rows)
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

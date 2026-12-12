using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed Lead information fetched live from RealEstate.api.
/// </summary>
public sealed class LeadDetailsDialog : Form
{
    private readonly CrmApiClient _api;
    private readonly LeadsController _controller;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _closedBanner;
    private readonly Label _lblClosedBanner;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _infoCard;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];

    private readonly SecondaryButton _btnViewCustomer;
    private readonly SecondaryButton _btnEditReferral;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private LeadDto _lead;
    private bool _isLoading;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LeadDto CurrentLead => _lead;

    public LeadDetailsDialog(
        CrmApiClient api,
        LeadDto initialLead,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            api,
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            initialLead,
            agentLookup)
    {
    }

    public LeadDetailsDialog(
        CrmApiClient api,
        LeadsController controller,
        LeadDto initialLead,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _lead = initialLead ?? throw new ArgumentNullException(nameof(initialLead));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Lead Details — {initialLead.LeadCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 660, preferredLogicalHeight: 610, minLogicalWidth: 560, minLogicalHeight: 500);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _closedBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblClosedBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _closedBanner.Controls.Add(_lblClosedBanner);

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
            Title = "Lead Information",
            Subtitle = "Contact details, source, agent assignment, and activity notes.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildRows();
        _scrollHost.Controls.Add(_infoCard);

        _btnViewCustomer = new SecondaryButton
        {
            Text = "View Customer",
            Glyph = Glyphs.Customers,
            Visible = false,
        };
        _btnViewCustomer.Click += async (_, _) => await ViewLinkedCustomerAsync();

        _btnEditReferral = new SecondaryButton
        {
            Text = "Edit Referral",
            Glyph = Glyphs.Edit,
            Visible = false,
        };
        _btnEditReferral.Click += async (_, _) => await EditReferralAsync();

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
            _closedBanner,
            _statusBanner,
            _scrollHost,
            _btnViewCustomer,
            _btnEditReferral,
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
        ApplyLeadData();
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
        AddRow("Email", "Email");
        AddRow("PhoneNumber", "Phone Number");
        AddRow("Source", "Lead Source");
        AddRow("ReferredBy", "Referred By");
        AddRow("ReferralNotes", "Referral Notes");
        AddRow("Customer", "Customer Record");
        AddRow("AssignedAgent", "Assigned Agent");
        AddRow("AssignedAt", "Assigned At");
        AddRow("CreatedAt", "Created At");
        AddRow("UpdatedAt", "Last Updated");
        AddRow("Notes", "Notes");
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
        _btnEditReferral.Enabled = false;
        _btnRetry.Enabled = false;
        ShowStatusBanner("Refreshing latest lead details...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadLeadDetailsAsync(_lead.LeadId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _lead = fresh;
            Text = $"Lead Details — {_lead.LeadCode}";
            HideStatusBanner();
            ApplyLeadData();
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
                ShowStatusBanner($"Unexpected error while loading lead details: {ex.Message}", isError: true, showRetry: true);
            }
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnEditReferral.Enabled = _controller.CanEditLeadReferral(_lead);
                _btnRetry.Enabled = true;
            }
        }
    }

    private void ApplyLeadData()
    {
        _valueLabels["Email"].Text = string.IsNullOrWhiteSpace(_lead.Email) ? "—" : _lead.Email;
        _valueLabels["PhoneNumber"].Text = string.IsNullOrWhiteSpace(_lead.PhoneNumber) ? "—" : _lead.PhoneNumber;
        _valueLabels["Source"].Text = string.IsNullOrWhiteSpace(_lead.Source) ? "—" : _lead.Source;
        _valueLabels["ReferredBy"].Text = _lead.ReferredByCustomerId.HasValue
            ? (!string.IsNullOrWhiteSpace(_lead.ReferredByCustomerCode)
                ? $"{_lead.ReferredByCustomerCode} (Customer #{_lead.ReferredByCustomerId.Value})"
                : $"Customer #{_lead.ReferredByCustomerId.Value}")
            : "None";
        _valueLabels["ReferredBy"].ForeColor = _lead.ReferredByCustomerId.HasValue ? Theme.TextPrimary : Theme.TextSecondary;
        bool hasRefNotes = !string.IsNullOrWhiteSpace(_lead.ReferralNotes);
        _valueLabels["ReferralNotes"].Text = hasRefNotes ? _lead.ReferralNotes! : "—";
        _valueLabels["ReferralNotes"].ForeColor = hasRefNotes ? Theme.TextPrimary : Theme.TextSecondary;

        bool canEditRef = _controller.CanEditLeadReferral(_lead);
        _btnEditReferral.Visible = canEditRef;
        _btnEditReferral.Enabled = canEditRef && !_isLoading;
        _valueLabels["Customer"].Text = _lead.IsConverted
            ? (!string.IsNullOrWhiteSpace(_lead.CustomerCode)
                ? $"Converted ({_lead.CustomerCode}) on {LeadDialogHelper.FormatTimestamp(_lead.ConvertedAt)}"
                : $"Converted on {LeadDialogHelper.FormatTimestamp(_lead.ConvertedAt)}")
            : "Not converted";
        _valueLabels["Customer"].ForeColor = _lead.IsConverted ? Theme.PositiveDelta : Theme.TextSecondary;
        _btnViewCustomer.Visible = _lead.IsConverted;
        _btnViewCustomer.Enabled = _lead.IsConverted && !_isLoading;
        _valueLabels["AssignedAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _lead.AssignedAgentUserId,
            _agentLookup,
            _controller.CurrentUser);
        _valueLabels["AssignedAt"].Text = LeadDialogHelper.FormatTimestamp(_lead.AssignedAt);
        _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_lead.CreatedAt);
        _valueLabels["UpdatedAt"].Text = LeadDialogHelper.FormatTimestamp(_lead.UpdatedAt);

        bool hasNotes = !string.IsNullOrWhiteSpace(_lead.Notes);
        _valueLabels["Notes"].Text = hasNotes ? _lead.Notes! : "No notes recorded.";
        _valueLabels["Notes"].ForeColor = hasNotes ? Theme.TextPrimary : Theme.TextSecondary;

        bool isClosedOrLost = LeadStatuses.IsClosedOrLost(_lead.Status);
        _closedBanner.Visible = isClosedOrLost;
        if (isClosedOrLost)
        {
            _lblClosedBanner.Text = $"This lead has status '{_lead.Status}'. Child buyer inquiries, property submissions, and customer interactions are read-only while the lead is Closed or Lost.";
        }
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);

        int badgeY = topPad + this.Px(34);
        var statusRect = Badge.Draw(
            g,
            _headerCard,
            string.IsNullOrWhiteSpace(_lead.Status) ? LeadStatuses.New : _lead.Status,
            _headerCard.Width - rightPad,
            badgeY + this.Px(10),
            alignRight: true);

        var typeRect = Badge.Draw(
            g,
            _headerCard,
            string.IsNullOrWhiteSpace(_lead.LeadType) ? LeadTypes.Buyer : _lead.LeadType,
            statusRect.Left - this.Px(8),
            badgeY + this.Px(10),
            alignRight: true);

        Rectangle leftMostBadge = typeRect;
        if (_lead.IsConverted)
        {
            leftMostBadge = Badge.Draw(
                g,
                _headerCard,
                "Converted",
                typeRect.Left - this.Px(8),
                badgeY + this.Px(10),
                alignRight: true);
        }

        TextDraw.Draw(
            g,
            string.IsNullOrWhiteSpace(_lead.FullName) ? _lead.LeadCode : _lead.FullName,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        int codeW = Math.Max(this.Px(120), leftMostBadge.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"Lead Code: {_lead.LeadCode}",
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
        int width = Math.Max(this.Px(340), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
        int nextY = _headerCard.Bottom + this.Px(12);

        if (_closedBanner.Visible)
        {
            _lblClosedBanner.Font = Theme.GetFont(ThemeFont.Small, this);
            int closedH = LeadDialogHelper.MeasureHeight(this, _lblClosedBanner.Text, _lblClosedBanner.Font, width - this.Px(24), this.Px(40));
            _closedBanner.Bounds = new Rectangle(pad, nextY, width, closedH);
            nextY = _closedBanner.Bottom + this.Px(10);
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

        int leftBtnX = pad;
        if (_btnViewCustomer.Visible)
        {
            int custBtnW = GridStyler.MeasureButtonWidth(this, _btnViewCustomer, 146);
            int maxW = Math.Max(this.Px(90), _btnRefresh.Left - this.Px(12) - leftBtnX);
            _btnViewCustomer.Bounds = new Rectangle(leftBtnX, footerY, Math.Min(custBtnW, maxW), footerH);
            leftBtnX = _btnViewCustomer.Right + this.Px(8);
        }

        if (_btnEditReferral.Visible)
        {
            int refBtnW = GridStyler.MeasureButtonWidth(this, _btnEditReferral, 132);
            int maxW = Math.Max(this.Px(90), _btnRefresh.Left - this.Px(12) - leftBtnX);
            _btnEditReferral.Bounds = new Rectangle(leftBtnX, footerY, Math.Min(refBtnW, maxW), footerH);
        }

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

    private int LayoutCardRows(int cardWidth) =>
        GridStyler.LayoutKeyValueRows(this, _rows, cardWidth, keyColLogicalWidth: 145, rowGapLogical: 10);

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

    private async Task ViewLinkedCustomerAsync()
    {
        if (!_lead.IsConverted || _isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        _btnRefresh.Enabled = false;
        _btnViewCustomer.Enabled = false;
        ShowStatusBanner("Loading linked customer record...", isError: false, showRetry: false);

        try
        {
            var result = await _controller.LoadCustomerForLeadAsync(_lead.LeadId, _dialogCts.Token);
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

            if (!result.Succeeded || result.Data is null)
            {
                ShowStatusBanner(result.ErrorMessage ?? "Unable to load linked customer.", isError: true, showRetry: false);
                return;
            }

            HideStatusBanner();
            using var dialog = new CustomerDetailsDialog(_api, result.Data, _agentLookup, allowNavigateToLead: false);
            dialog.ShowDialog(this);
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnViewCustomer.Enabled = _lead.IsConverted;
                _btnEditReferral.Enabled = _controller.CanEditLeadReferral(_lead);
            }
        }
    }

    private async Task EditReferralAsync()
    {
        if (!_controller.CanEditLeadReferral(_lead) || _isLoading || IsDisposed)
        {
            return;
        }

        using var dialog = new LeadReferralEditorDialog(_controller, _lead);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.UpdatedLead is not null && !IsDisposed)
        {
            _lead = dialog.UpdatedLead;
            ApplyLeadData();
            LayoutDialog();
            ShowStatusBanner("Lead referral attribution updated.", isError: false, showRetry: false);
            await RefreshDetailsAsync();
        }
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

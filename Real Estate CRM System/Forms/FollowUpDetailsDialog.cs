using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed Follow-Up Activity information fetched live from RealEstate.api.
/// </summary>
public sealed class FollowUpDetailsDialog : Form
{
    private readonly CrmApiClient _api;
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

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private FollowUpAgendaItemDto _item;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FollowUpAgendaItemDto CurrentItem => _item;

    public FollowUpDetailsDialog(
        CrmApiClient api,
        FollowUpAgendaItemDto initialItem,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _item = initialItem ?? throw new ArgumentNullException(nameof(initialItem));
        _agentLookup = agentLookup;

        Text = $"Follow-Up Details — #{initialItem.FollowUpActivityId}";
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
            Title = "Follow-Up Details",
            Subtitle = "Scheduled time, lifecycle state, lead context, and activity notes.",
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
            _closedBanner,
            _statusBanner,
            _scrollHost,
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
        ApplyItemData();
        LayoutDialog();
    }

    internal static string GetScheduleIndicator(string? status, DateTime dueDateUtc)
    {
        if (!FollowUpStatuses.IsPending(status))
        {
            return "—";
        }

        DateTime utc = NormalizeUtc(dueDateUtc);
        if (utc < DateTime.UtcNow)
        {
            return "Overdue";
        }

        return utc.ToLocalTime().Date == DateTime.Now.Date ? "Due Today" : "Upcoming";
    }

    internal static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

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
        AddRow("DueDateLocal", "Due Date (Local)");
        AddRow("DueDateUtc", "Due Date (UTC)");
        AddRow("Status", "Status");
        AddRow("CompletedAt", "Completed At");
        AddRow("RelatedLead", "Related Lead");
        AddRow("ActivityAgent", "Activity Agent");
        AddRow("CreatedAt", "Created At");
        AddRow("Description", "Description");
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
        ShowStatusBanner("Refreshing latest follow-up details...", isError: false, showRetry: false);

        try
        {
            var fresh = await _api.GetFollowUpAsync(_item.LeadId, _item.FollowUpActivityId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _item = new FollowUpAgendaItemDto
            {
                FollowUpActivityId = fresh.FollowUpActivityId,
                LeadId = fresh.LeadId,
                Title = fresh.Title,
                Description = fresh.Description,
                DueDate = fresh.DueDate,
                Status = fresh.Status,
                CompletedAt = fresh.CompletedAt,
                AssignedAgentUserId = fresh.AssignedAgentUserId,
                CreatedAt = fresh.CreatedAt,
                LeadCode = _item.LeadCode,
                LeadFullName = _item.LeadFullName,
                LeadType = _item.LeadType,
                LeadStatus = _item.LeadStatus,
            };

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
                ShowStatusBanner($"Unexpected error while loading follow-up details: {ex.Message}", isError: true, showRetry: true);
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
        DateTime dueUtc = NormalizeUtc(_item.DueDate);

        _valueLabels["DueDateLocal"].Text = LeadDialogHelper.FormatTimestamp(dueUtc);
        _valueLabels["DueDateUtc"].Text = dueUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        _valueLabels["Status"].Text = _item.Status;
        _valueLabels["CompletedAt"].Text = LeadDialogHelper.FormatTimestamp(_item.CompletedAt);
        _valueLabels["RelatedLead"].Text = $"{_item.LeadCode} — {_item.LeadFullName} ({_item.LeadType} • {_item.LeadStatus})";
        _valueLabels["ActivityAgent"].Text = LeadDialogHelper.ResolveAgentDisplay(
            _item.AssignedAgentUserId,
            _agentLookup,
            _api.Session.User,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");
        _valueLabels["CreatedAt"].Text = LeadDialogHelper.FormatTimestamp(_item.CreatedAt);

        bool hasDescription = !string.IsNullOrWhiteSpace(_item.Description);
        _valueLabels["Description"].Text = hasDescription ? _item.Description! : "No description provided.";
        _valueLabels["Description"].ForeColor = hasDescription ? Theme.TextPrimary : Theme.TextSecondary;

        bool isClosedOrLost = LeadStatuses.IsClosedOrLost(_item.LeadStatus);
        _closedBanner.Visible = isClosedOrLost;
        if (isClosedOrLost)
        {
            _lblClosedBanner.Text = $"Related Lead '{_item.LeadCode}' has status '{_item.LeadStatus}'. Follow-up activities under Closed or Lost leads are read-only.";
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
            string.IsNullOrWhiteSpace(_item.Status) ? FollowUpStatuses.Pending : _item.Status,
            _headerCard.Width - rightPad,
            badgeY + this.Px(10),
            alignRight: true);

        int leftLimit = statusRect.Left;
        string urgency = GetScheduleIndicator(_item.Status, _item.DueDate);
        if (urgency == "Overdue" || urgency == "Due Today")
        {
            var urgencyRect = Badge.Draw(
                g,
                _headerCard,
                urgency,
                statusRect.Left - this.Px(8),
                badgeY + this.Px(10),
                alignRight: true);
            leftLimit = urgencyRect.Left;
        }

        TextDraw.Draw(
            g,
            _item.Title,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        int leadW = Math.Max(this.Px(120), leftLimit - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"{_item.LeadCode} — {_item.LeadFullName} ({_item.LeadType})",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, leadW, this.Px(22)),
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

        int keyColW = this.Px(145);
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

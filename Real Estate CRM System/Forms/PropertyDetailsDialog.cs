using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing detailed property information and, for Administrators,
/// workflow review and publication metadata fetched live from RealEstate.api.
/// </summary>
public sealed class PropertyDetailsDialog : Form
{
    private readonly PropertiesController _controller;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _listingCard;
    private readonly CardPanel _reviewCard;

    private readonly Dictionary<string, Label> _listingValueLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _reviewValueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _listingRows = [];
    private readonly List<(Label KeyLabel, Label ValueLabel)> _reviewRows = [];

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private PropertyDto _property;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertyDto CurrentProperty => _property;

    public PropertyDetailsDialog(
        PropertiesController controller,
        PropertyDto initialProperty,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _property = initialProperty ?? throw new ArgumentNullException(nameof(initialProperty));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Property Details — {initialProperty.PropertyCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 680, preferredLogicalHeight: 640, minLogicalWidth: 580, minLogicalHeight: 520);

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

        _listingCard = new CardPanel
        {
            Title = "Listing Information",
            Subtitle = "Core property attributes and portfolio schedule.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildListingRows();

        _reviewCard = new CardPanel
        {
            Title = "Review & Lifecycle",
            Subtitle = "Approval workflow, reviewer audit trail, and publication status.",
            ContentInset = Theme.Metrics.CardInset,
            Visible = _controller.IsAdmin,
        };
        if (_controller.IsAdmin)
        {
            BuildReviewRows();
        }

        _scrollHost.Controls.Add(_listingCard);
        if (_controller.IsAdmin)
        {
            _scrollHost.Controls.Add(_reviewCard);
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

        Resize += (_, _) => LayoutDialog();
        ApplyPropertyData();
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

    private void BuildListingRows()
    {
        AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "Address", "Address");
        AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "AssignedAgent", "Assigned Agent");
        AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "Description", "Description");
        AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "CreatedAt", "Created At");
        AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "UpdatedAt", "Last Updated");

        if (!_controller.IsAdmin)
        {
            AddDetailRow(_listingCard, _listingRows, _listingValueLabels, "PublishedAt", "Published At");
        }
    }

    private void BuildReviewRows()
    {
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "ListingStatus", "Listing Status");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "SubmittedForReviewAt", "Submitted for Review");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "PublishedAt", "Published At");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "ReviewedAt", "Reviewed At");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "ReviewedBy", "Reviewed By");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "ReviewNotes", "Review Notes");
        AddDetailRow(_reviewCard, _reviewRows, _reviewValueLabels, "RejectionReason", "Rejection Reason");
    }

    private void AddDetailRow(
        CardPanel parentCard,
        List<(Label KeyLabel, Label ValueLabel)> rowList,
        Dictionary<string, Label> lookup,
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

        parentCard.Controls.Add(keyLabel);
        parentCard.Controls.Add(valueLabel);
        rowList.Add((keyLabel, valueLabel));
        lookup[key] = valueLabel;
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
        ShowStatusBanner("Refreshing latest property details...", isError: false, showRetry: false);

        try
        {
            var fresh = await _controller.LoadPropertyDetailsAsync(_property.PropertyId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _property = fresh;
            Text = $"Property Details — {_property.PropertyCode}";
            HideStatusBanner();
            ApplyPropertyData();
            LayoutDialog();
            _headerCard.Invalidate();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while refreshing; ignore cancellation.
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
                ShowStatusBanner($"Unexpected error while loading details: {ex.Message}", isError: true, showRetry: true);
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

    private void ApplyPropertyData()
    {
        _listingValueLabels["Address"].Text = string.IsNullOrWhiteSpace(_property.Address)
            ? "—"
            : _property.Address;

        _listingValueLabels["AssignedAgent"].Text = ResolveAssignedAgentLabel(_property.AssignedAgentUserId);

        _listingValueLabels["Description"].Text = string.IsNullOrWhiteSpace(_property.Description)
            ? "No description provided."
            : _property.Description;
        _listingValueLabels["Description"].ForeColor = string.IsNullOrWhiteSpace(_property.Description)
            ? Theme.TextSecondary
            : Theme.TextPrimary;

        _listingValueLabels["CreatedAt"].Text = FormatTimestamp(_property.CreatedAt);
        _listingValueLabels["UpdatedAt"].Text = _property.UpdatedAt.HasValue
            ? FormatTimestamp(_property.UpdatedAt)
            : "—";

        if (_listingValueLabels.TryGetValue("PublishedAt", out var agentPublishedLabel))
        {
            agentPublishedLabel.Text = FormatTimestamp(_property.PublishedAt);
        }

        if (_controller.IsAdmin)
        {
            _reviewValueLabels["ListingStatus"].Text = PropertyListingStatuses.ToDisplayLabel(_property.ListingStatus);
            _reviewValueLabels["SubmittedForReviewAt"].Text = FormatTimestamp(_property.SubmittedForReviewAt);
            _reviewValueLabels["PublishedAt"].Text = FormatTimestamp(_property.PublishedAt);
            _reviewValueLabels["ReviewedAt"].Text = FormatTimestamp(_property.ReviewedAt);
            _reviewValueLabels["ReviewedBy"].Text = ResolveReviewerLabel(_property.ReviewedByUserId);
            _reviewValueLabels["ReviewNotes"].Text = string.IsNullOrWhiteSpace(_property.ReviewNotes)
                ? "—"
                : _property.ReviewNotes;

            bool hasRejectionReason = !string.IsNullOrWhiteSpace(_property.RejectionReason);
            _reviewValueLabels["RejectionReason"].Text = hasRejectionReason
                ? _property.RejectionReason!
                : "—";
            _reviewValueLabels["RejectionReason"].ForeColor = hasRejectionReason
                ? Theme.NegativeDelta
                : Theme.TextPrimary;
        }
    }

    private string ResolveAssignedAgentLabel(string? assignedAgentUserId)
    {
        if (string.IsNullOrWhiteSpace(assignedAgentUserId))
        {
            return "Unassigned";
        }

        if (_agentLookup is not null && _agentLookup.TryGetValue(assignedAgentUserId.Trim(), out var agent))
        {
            string baseLabel = string.IsNullOrWhiteSpace(agent.FullName)
                ? agent.Email
                : string.IsNullOrWhiteSpace(agent.Email)
                    ? agent.FullName
                    : $"{agent.FullName} ({agent.Email})";

            return agent.IsActive ? baseLabel : $"{baseLabel} (Inactive)";
        }

        return "Assigned Agent";
    }

    private string ResolveReviewerLabel(string? reviewedByUserId)
    {
        if (string.IsNullOrWhiteSpace(reviewedByUserId))
        {
            return "—";
        }

        var currentUser = _controller.CurrentUser;
        if (currentUser is not null &&
            string.Equals(reviewedByUserId.Trim(), currentUser.Id, StringComparison.Ordinal))
        {
            return $"{currentUser.FullName} (You)";
        }

        return "Company Administrator";
    }

    private static string FormatTimestamp(DateTime? timestamp)
    {
        if (!timestamp.HasValue)
        {
            return "—";
        }

        DateTime value = timestamp.Value;
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        return Formatters.Timestamp(utc.ToLocalTime());
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);

        string priceText = Formatters.Currency(_property.Price);
        var priceFont = Theme.GetFont(ThemeFont.CardTitle, this);
        var priceSize = TextDraw.Measure(g, priceText, priceFont);
        int priceBoxW = priceSize.Width + this.Px(10);

        int titleMaxW = Math.Max(this.Px(180), _headerCard.Width - pad - rightPad - priceBoxW - this.Px(16));
        TextDraw.Draw(
            g,
            _property.PropertyName,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, titleMaxW, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            priceText,
            priceFont,
            new Rectangle(_headerCard.Width - rightPad - priceBoxW, topPad, priceBoxW, this.Px(28)),
            Theme.AccentStrong,
            TextDraw.RightMiddle);

        string subMeta = $"{_property.PropertyCode}  •  {_property.PropertyType}";
        int subY = topPad + this.Px(34);
        var badgeRect = Badge.Draw(
            g,
            _headerCard,
            PropertyListingStatuses.ToDisplayLabel(_property.ListingStatus),
            _headerCard.Width - rightPad,
            subY + this.Px(10),
            alignRight: true);

        int subW = Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            subMeta,
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, subY, subW, this.Px(22)),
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
            _statusBanner.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int bannerTextW = width - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0);
            int bannerH = MeasureLabelHeight(_lblStatus.Text, Theme.GetFont(ThemeFont.SmallSemibold, this), bannerTextW, this.Px(40));

            _statusBanner.Bounds = new Rectangle(pad, nextY, width, bannerH);
            if (_btnRetry.Visible)
            {
                int retryH = this.Px(28);
                _btnRetry.Bounds = new Rectangle(
                    _statusBanner.Width - this.Px(10) - retryW,
                    (_statusBanner.Height - retryH) / 2,
                    retryW,
                    retryH);
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), bannerTextW, _statusBanner.Height - this.Px(8));
            }
            else
            {
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), _statusBanner.Width - this.Px(24), _statusBanner.Height - this.Px(8));
            }

            nextY = _statusBanner.Bottom + this.Px(12);
        }

        int footerH = this.Px(38);
        int footerY = ClientSize.Height - pad - footerH;
        int closeW = this.Px(112);
        int refreshW = this.Px(104);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, footerH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, footerH);

        int scrollH = Math.Max(this.Px(160), footerY - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
    }

    private void LayoutScrollCards()
    {
        int cardWidth = Math.Max(this.Px(320), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
        if (!_scrollHost.VerticalScroll.Visible)
        {
            int contentFullW = Math.Max(this.Px(320), _scrollHost.ClientSize.Width);
            cardWidth = contentFullW;
        }

        int y = 0;
        int listingHeight = LayoutDetailCard(_listingCard, _listingRows, cardWidth);
        _listingCard.Bounds = new Rectangle(0, y, cardWidth, listingHeight);
        y = _listingCard.Bottom + this.Px(14);

        if (_controller.IsAdmin && _reviewCard.Visible)
        {
            int reviewHeight = LayoutDetailCard(_reviewCard, _reviewRows, cardWidth);
            _reviewCard.Bounds = new Rectangle(0, y, cardWidth, reviewHeight);
            y = _reviewCard.Bottom + this.Px(8);
        }

        // Re-layout if total height exceeds viewport so card widths account cleanly for the scrollbar.
        if (y > _scrollHost.ClientSize.Height)
        {
            int scrollbarAdjustedW = Math.Max(this.Px(320), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (scrollbarAdjustedW != cardWidth)
            {
                cardWidth = scrollbarAdjustedW;
                y = 0;
                listingHeight = LayoutDetailCard(_listingCard, _listingRows, cardWidth);
                _listingCard.Bounds = new Rectangle(0, y, cardWidth, listingHeight);
                y = _listingCard.Bottom + this.Px(14);

                if (_controller.IsAdmin && _reviewCard.Visible)
                {
                    int reviewHeight = LayoutDetailCard(_reviewCard, _reviewRows, cardWidth);
                    _reviewCard.Bounds = new Rectangle(0, y, cardWidth, reviewHeight);
                    y = _reviewCard.Bottom + this.Px(8);
                }
            }
        }

        _scrollHost.AutoScrollMinSize = new Size(0, y);
    }

    private int LayoutDetailCard(CardPanel card, List<(Label KeyLabel, Label ValueLabel)> rows, int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int headerTop = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(220), cardWidth - inset * 2);

        int keyColW = this.Px(150);
        int colGap = this.Px(14);
        int valueColW = Math.Max(this.Px(120), innerWidth - keyColW - colGap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);

        int y = headerTop;
        int rowGap = this.Px(10);

        foreach (var (keyLabel, valueLabel) in rows)
        {
            keyLabel.Font = keyFont;
            valueLabel.Font = valFont;

            int rowH = MeasureLabelHeight(valueLabel.Text, valFont, valueColW, this.Px(22));
            keyLabel.Bounds = new Rectangle(inset, y + this.Px(2), keyColW, this.Px(20));
            valueLabel.Bounds = new Rectangle(inset + keyColW + colGap, y, valueColW, rowH);

            y += rowH + rowGap;
        }

        return y - rowGap + bottomPad;
    }

    private int MeasureLabelHeight(string text, Font font, int width, int minHeight)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return minHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(this.Px(100), width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        return Math.Max(minHeight, measured.Height + this.Px(4));
    }

    private void ShowStatusBanner(string message, bool isError, bool showRetry)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        _btnRetry.Visible = showRetry;

        if (!_statusBanner.Visible)
        {
            _statusBanner.Visible = true;
        }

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

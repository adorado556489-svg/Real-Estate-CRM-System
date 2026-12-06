using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only modal dialog showing safe Company User details refreshed live from RealEstate.api.
/// Sensitive Identity fields (PasswordHash, SecurityStamp, ConcurrencyStamp, reset tokens) are never fetched or shown.
/// </summary>
public sealed class UserDetailsDialog : Form
{
    private readonly CrmApiClient _api;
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

    private CompanyUserDto _user;
    private bool _isLoading;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CompanyUserDto CurrentUser => _user;

    public UserDetailsDialog(CrmApiClient api, CompanyUserDto initialUser)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _user = initialUser ?? throw new ArgumentNullException(nameof(initialUser));

        Text = $"User Account — {initialUser.DisplayName}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(this, preferredLogicalWidth: 680, preferredLogicalHeight: 640, minLogicalWidth: 580, minLogicalHeight: 530);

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
            Title = "User Account Profile",
            Subtitle = "Role assignment, access state, lockout status, and audit timestamps.",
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
        ApplyUserData();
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
        AddRow("FullName", "Full Name");
        AddRow("Email", "Email / Sign-In");
        AddRow("PhoneNumber", "Phone Number");
        AddRow("Role", "Assigned Role");
        AddRow("AccountStatus", "Account Status");
        AddRow("LockoutStatus", "Lockout State");
        AddRow("LockoutEnd", "Lockout Ends");
        AddRow("FailedAttempts", "Failed Sign-In Attempts", UiValueKind.Numeric);
        AddRow("Company", "Company");
        AddRow("CreatedAt", "Created At");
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
        ShowStatusBanner("Refreshing user details from API...", isError: false, showRetry: false);

        try
        {
            var fresh = await _api.GetCompanyUserAsync(_user.Id, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _user = fresh;
            HideStatusBanner();
            ApplyUserData();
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
                ShowStatusBanner($"Unexpected error loading user details: {ex.Message}", isError: true, showRetry: true);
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

    private void ApplyUserData()
    {
        bool isSelf = string.Equals(_user.Id, _api.Session.User?.Id, StringComparison.Ordinal);

        _valueLabels["FullName"].Text = isSelf ? $"{_user.DisplayName} (You)" : _user.DisplayName;
        _valueLabels["Email"].Text = _user.Email;
        SetOptionalValue("PhoneNumber", _user.PhoneNumber, "Not provided");
        _valueLabels["Role"].Text = _user.RoleLabel;
        _valueLabels["AccountStatus"].Text = _user.StatusLabel;
        _valueLabels["LockoutStatus"].Text = _user.IsLockedOut ? "Locked Out" : "Not Locked Out";
        _valueLabels["LockoutStatus"].ForeColor = _user.IsLockedOut ? Theme.NegativeDelta : Theme.TextPrimary;
        _valueLabels["LockoutEnd"].Text = _user.LockoutEnd.HasValue
            ? SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_user.LockoutEnd.Value.UtcDateTime)
            : "—";
        _valueLabels["FailedAttempts"].Text = _user.AccessFailedCount.ToString(CultureInfo.InvariantCulture);

        string companyName = _api.Session.Company is not null && !string.IsNullOrWhiteSpace(_api.Session.Company.CompanyName)
            ? _api.Session.Company.CompanyName
            : $"Company #{_user.CompanyId}";
        _valueLabels["Company"].Text = companyName;
        _valueLabels["CreatedAt"].Text = SalesOpportunityDetailsDialog.FormatTimestampWithUtc(_user.CreatedAt);

        var notices = new List<string>();
        if (isSelf)
        {
            notices.Add("This is your currently signed-in Administrator account (self-demotion and self-deactivation are blocked).");
        }

        if (!_user.IsActive)
        {
            notices.Add("This account is Inactive and cannot sign in or receive new lead/opportunity assignments.");
        }

        if (_user.IsLockedOut)
        {
            string endText = _user.LockoutEnd.HasValue
                ? $" until {LeadDialogHelper.FormatTimestamp(_user.LockoutEnd.Value.UtcDateTime)}"
                : string.Empty;
            notices.Add($"This account is currently Locked Out due to failed sign-in attempts{endText}.");
        }

        _lifecycleBanner.Visible = notices.Count > 0;
        if (notices.Count > 0)
        {
            _lblLifecycleBanner.Text = string.Join(" ", notices);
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
            _user.StatusLabel,
            _headerCard.Width - rightPad,
            topPad + this.Px(14),
            alignRight: true);

        var roleRect = Badge.Draw(
            g,
            _headerCard,
            _user.RoleLabel,
            statusRect.Left - this.Px(8),
            topPad + this.Px(14),
            alignRight: true);

        int leftLimit = roleRect.Left;
        if (_user.IsLockedOut)
        {
            var lockRect = Badge.Draw(
                g,
                _headerCard,
                "Locked Out",
                roleRect.Left - this.Px(8),
                topPad + this.Px(14),
                alignRight: true);
            leftLimit = lockRect.Left;
        }

        bool isSelf = string.Equals(_user.Id, _api.Session.User?.Id, StringComparison.Ordinal);
        string title = isSelf ? $"{_user.DisplayName} (You)" : _user.DisplayName;
        int titleW = Math.Max(this.Px(140), leftLimit - pad - this.Px(12));

        TextDraw.Draw(
            g,
            title,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, titleW, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            _user.Email,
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

        int keyW = Math.Clamp((int)(contentW * 0.30f), this.Px(145), this.Px(195));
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

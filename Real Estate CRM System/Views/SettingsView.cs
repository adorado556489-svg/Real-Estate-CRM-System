using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Application and account settings screen supporting:
/// 1) Read-only authenticated account summary, session refresh (/auth/me),
///    in-memory tenant database selection/switching, and connectivity check;
/// 2) API Base URL configuration persisted locally (without secrets or silent session redirects);
/// 3) Authenticated self-service password change via POST /auth/change-password.
/// </summary>
public sealed class SettingsView : UserControl, IScrollHost
{
    private readonly SettingsController _controller;
    private readonly CancellationTokenSource _viewCts = new();

    private readonly BufferedPanel _viewport = new();
    private readonly BufferedPanel _canvas = new();
    private readonly ThinScrollBar _scrollBar = new();
    private readonly PageTitle _pageTitle = new();

    // Card 1: Account & Active Tenant Database
    private readonly CardPanel _sessionCard = new() { ContentInset = Theme.Metrics.CardInset };
    private readonly Label _lblAccountCaption = CreateFieldCaption("Signed-In Account");
    private readonly Label _lblAccountValue = CreateReadOnlyValue();
    private readonly Label _lblCompanyCaption = CreateFieldCaption("Company");
    private readonly Label _lblCompanyValue = CreateReadOnlyValue();
    private readonly Label _lblExpiresCaption = CreateFieldCaption("Current Token Expires");
    private readonly Label _lblExpiresValue = CreateReadOnlyValue();
    private readonly Label _lblTenantDbCaption = CreateFieldCaption("Active Tenant Database");
    private readonly ComboBox _cmbTenantDatabases = new();
    private readonly Label _lblTenantDbNote = CreateHelperLabel();
    private readonly PrimaryButton _btnSwitchDatabase = new() { Text = "Switch Database" };
    private readonly SecondaryButton _btnTestConnection = new() { Text = "Test Connection", Glyph = Glyphs.Plug };
    private readonly SecondaryButton _btnRefreshSession = new() { Text = "Refresh Session", Glyph = Glyphs.Refresh };
    private readonly Panel _sessionBanner = CreateBannerPanel();
    private readonly Label _lblSessionStatus = CreateBannerLabel();
    private readonly SecondaryButton _btnSessionRetry = new() { Text = "Retry", Visible = false };

    // Card 2: API Connection
    private readonly CardPanel _connectionCard = new() { ContentInset = Theme.Metrics.CardInset };
    private readonly Label _lblActiveServerCaption = CreateFieldCaption("Current Active API Server");
    private readonly Label _lblActiveServerValue = CreateReadOnlyValue();
    private readonly Label _lblBaseUrlCaption = CreateFieldCaption("API Base URL *");
    private readonly TextBox _txtBaseUrl = new();
    private readonly SecondaryButton _btnPresetHttp = new() { Text = "HTTP (:5068)" };
    private readonly SecondaryButton _btnPresetHttps = new() { Text = "HTTPS (:7284)" };
    private readonly SecondaryButton _btnResetDefaultUrl = new() { Text = "Default URL" };
    private readonly Label _lblConnectionNotice = CreateHelperLabel();
    private readonly Panel _connectionBanner = CreateBannerPanel();
    private readonly Label _lblConnectionStatus = CreateBannerLabel();
    private readonly PrimaryButton _btnSaveBaseUrl = new() { Text = "Save Base URL" };

    // Card 3: Change Password
    private readonly CardPanel _passwordCard = new() { ContentInset = Theme.Metrics.CardInset };
    private readonly Label _lblPasswordNotice = CreateHelperLabel();
    private readonly Label _lblCurrentPasswordCaption = CreateFieldCaption("Current Password *");
    private readonly TextBox _txtCurrentPassword = CreatePasswordBox("Current password");
    private readonly Label _lblNewPasswordCaption = CreateFieldCaption("New Password *");
    private readonly TextBox _txtNewPassword = CreatePasswordBox("New password");
    private readonly Label _lblConfirmPasswordCaption = CreateFieldCaption("Confirm New Password *");
    private readonly TextBox _txtConfirmPassword = CreatePasswordBox("Confirm new password");
    private readonly CheckBox _chkShowPasswords = new();
    private readonly Panel _passwordBanner = CreateBannerPanel();
    private readonly Label _lblPasswordStatus = CreateBannerLabel();
    private readonly PrimaryButton _btnChangePassword = new() { Text = "Change Password" };
    private readonly SecondaryButton _btnClearPassword = new() { Text = "Clear" };

    private SettingsBannerTone _sessionBannerTone = SettingsBannerTone.Info;
    private SettingsBannerTone _connectionBannerTone = SettingsBannerTone.Info;
    private SettingsBannerTone _passwordBannerTone = SettingsBannerTone.Info;

    private bool _layingOut;
    private int _scrollOffset;
    private bool _isBusySessionAction;
    private bool _isChangingPassword;
    private bool _isTransitioningOut;
    private bool _disposed;

    public SettingsView(CrmApiClient api)
        : this(new SettingsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public SettingsView(SettingsController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        SuspendLayout();

        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;
        DoubleBuffered = true;
        AccessibleName = "Settings";

        _viewport.Dock = DockStyle.Fill;
        _viewport.BackColor = Theme.Ivory;
        _viewport.Resize += (_, _) => SyncCanvasToViewport();

        _scrollBar.Dock = DockStyle.Right;
        _scrollBar.Width = this.Px(12);
        _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

        _canvas.Location = Point.Empty;
        _canvas.BackColor = Theme.Ivory;
        _canvas.Layout += (_, _) => LayoutCanvas();

        _pageTitle.Title = "Settings";
        _pageTitle.Subtitle = "Manage your tenant database connection, API server URL, and account password.";

        ConfigureSessionCard();
        ConfigureConnectionCard();
        ConfigurePasswordCard();

        _sessionCard.TabIndex = 0;
        _connectionCard.TabIndex = 1;
        _passwordCard.TabIndex = 2;

        _canvas.Controls.AddRange(
        [
            _pageTitle,
            _sessionCard,
            _connectionCard,
            _passwordCard,
        ]);

        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport);
        Controls.Add(_scrollBar);

        AttachFocusTracking(_canvas);

        _controller.SessionChanged += OnSessionChanged;
        _controller.SettingsChanged += OnSettingsChanged;

        ResumeLayout(false);

        BindSessionState();
        BindConnectionState();
        LayoutCanvas();
    }

    /// <summary>
    /// Raised when a settings operation requires signing out and re-authenticating
    /// (changing the API Base URL while signed in, or rotating SecurityStamp via password change).
    /// </summary>
    public event EventHandler? ReauthenticationRequested;

    /// <summary>
    /// Raised when the authenticated user switches the active in-memory tenant database,
    /// allowing MainForm to clear cached tenant-scoped workspace views.
    /// </summary>
    public event EventHandler? ActiveTenantDatabaseChanged;

    /// <inheritdoc />
    public void ScrollByWheel(int wheelDelta)
    {
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines <= 0
            ? _viewport.ClientSize.Height
            : lines * this.Px(20);
        SetScrollOffset(_scrollOffset - (int)(wheelDelta / 120f * step));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollByWheel(e.Delta);
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _controller.SessionChanged -= OnSessionChanged;
            _controller.SettingsChanged -= OnSettingsChanged;

            ClearPasswordInputs();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ConfigureSessionCard()
    {
        _sessionCard.Title = "Account & Active Tenant Database";
        _sessionCard.Subtitle = "Authenticated company identity and available tenant databases for your active session.";

        _cmbTenantDatabases.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbTenantDatabases.BackColor = Theme.White;
        _cmbTenantDatabases.ForeColor = Theme.TextPrimary;
        _cmbTenantDatabases.AccessibleName = "Active tenant database";
        _cmbTenantDatabases.TabIndex = 0;
        GridStyler.ConfigureAutoDropDownWidth(_cmbTenantDatabases, this);

        _lblAccountValue.AutoEllipsis = true;
        _lblAccountValue.UseMnemonic = false;
        _lblCompanyValue.AutoEllipsis = true;
        _lblCompanyValue.UseMnemonic = false;
        _lblExpiresValue.AutoEllipsis = true;
        _lblExpiresValue.UseMnemonic = false;
        _lblActiveServerValue.AutoEllipsis = true;
        _lblActiveServerValue.UseMnemonic = false;

        _btnSwitchDatabase.TabIndex = 1;
        _btnSwitchDatabase.Click += (_, _) => SwitchActiveTenantDatabase();

        _btnTestConnection.TabIndex = 2;
        _btnTestConnection.Click += async (_, _) => await TestActiveConnectionAsync();

        _btnRefreshSession.TabIndex = 3;
        _btnRefreshSession.Click += async (_, _) => await RefreshSessionAsync();

        _btnSessionRetry.Click += async (_, _) => await RetryFailedSessionActionAsync();
        _sessionBanner.Controls.Add(_btnSessionRetry);
        _sessionBanner.Controls.Add(_lblSessionStatus);

        _sessionCard.Controls.AddRange(
        [
            _lblAccountCaption,
            _lblAccountValue,
            _lblCompanyCaption,
            _lblCompanyValue,
            _lblExpiresCaption,
            _lblExpiresValue,
            _lblTenantDbCaption,
            _cmbTenantDatabases,
            _lblTenantDbNote,
            _btnSwitchDatabase,
            _btnTestConnection,
            _btnRefreshSession,
            _sessionBanner,
        ]);
    }

    private void ConfigureConnectionCard()
    {
        _connectionCard.Title = "API Connection";
        _connectionCard.Subtitle = "Configure the RealEstate.api Base URL stored locally on this device.";

        _txtBaseUrl.BorderStyle = BorderStyle.FixedSingle;
        _txtBaseUrl.BackColor = Theme.White;
        _txtBaseUrl.ForeColor = Theme.TextPrimary;
        _txtBaseUrl.MaxLength = 256;
        _txtBaseUrl.AccessibleName = "API Base URL";
        _txtBaseUrl.TabIndex = 0;

        _btnPresetHttp.TabIndex = 1;
        _btnPresetHttp.Click += (_, _) => ApplyUrlDraft(_controller.DefaultHttpUrl);

        _btnPresetHttps.TabIndex = 2;
        _btnPresetHttps.Click += (_, _) => ApplyUrlDraft(_controller.DefaultHttpsUrl);

        _btnResetDefaultUrl.TabIndex = 3;
        _btnResetDefaultUrl.Click += (_, _) => ApplyUrlDraft(_controller.DefaultHttpUrl);

        _lblConnectionNotice.Text = _controller.ConnectionNotice;

        _connectionBanner.Controls.Add(_lblConnectionStatus);

        _btnSaveBaseUrl.TabIndex = 4;
        _btnSaveBaseUrl.Click += (_, _) => SaveBaseUrl();

        _connectionCard.Controls.AddRange(
        [
            _lblActiveServerCaption,
            _lblActiveServerValue,
            _lblBaseUrlCaption,
            _txtBaseUrl,
            _btnPresetHttp,
            _btnPresetHttps,
            _btnResetDefaultUrl,
            _lblConnectionNotice,
            _connectionBanner,
            _btnSaveBaseUrl,
        ]);
    }

    private void ConfigurePasswordCard()
    {
        _passwordCard.Title = "Change Password";
        _passwordCard.Subtitle = "Update your own login password via the authenticated account endpoint.";

        _lblPasswordNotice.Text =
            "Security notice: Changing your password rotates your account SecurityStamp on the server and " +
            "immediately invalidates your current JWT session. Upon success, you will be signed out so you " +
            "can sign in again with your new password.";

        _txtCurrentPassword.TabIndex = 0;
        _txtNewPassword.TabIndex = 1;
        _txtConfirmPassword.TabIndex = 2;

        _chkShowPasswords.Text = "Show passwords";
        _chkShowPasswords.AutoSize = false;
        _chkShowPasswords.BackColor = Theme.White;
        _chkShowPasswords.ForeColor = Theme.TextSecondary;
        _chkShowPasswords.TabIndex = 3;
        _chkShowPasswords.CheckedChanged += (_, _) => TogglePasswordVisibility();

        _passwordBanner.Controls.Add(_lblPasswordStatus);

        _btnChangePassword.TabIndex = 4;
        _btnChangePassword.Click += async (_, _) => await SubmitChangePasswordAsync();

        _btnClearPassword.TabIndex = 5;
        _btnClearPassword.Click += (_, _) =>
        {
            if (!_isChangingPassword)
            {
                ClearPasswordInputs();
                HideBanner(_passwordBanner);
            }
        };

        _passwordCard.Controls.AddRange(
        [
            _lblPasswordNotice,
            _lblCurrentPasswordCaption,
            _txtCurrentPassword,
            _lblNewPasswordCaption,
            _txtNewPassword,
            _lblConfirmPasswordCaption,
            _txtConfirmPassword,
            _chkShowPasswords,
            _passwordBanner,
            _btnChangePassword,
            _btnClearPassword,
        ]);
    }

    private void BindSessionState()
    {
        var state = _controller.BuildSessionState();

        _lblAccountValue.Text = state.AccountDisplay;
        _lblCompanyValue.Text = state.CompanyDisplay;
        _lblExpiresValue.Text = state.ExpiresDisplay;

        _cmbTenantDatabases.Items.Clear();
        foreach (var option in state.DatabaseOptions)
        {
            _cmbTenantDatabases.Items.Add(option);
        }

        if (state.SelectedDatabaseIndex >= 0 && state.SelectedDatabaseIndex < _cmbTenantDatabases.Items.Count)
        {
            _cmbTenantDatabases.SelectedIndex = state.SelectedDatabaseIndex;
        }

        _cmbTenantDatabases.Enabled = state.HasMultipleDatabases && !_isBusySessionAction;
        _btnSwitchDatabase.Visible = state.HasMultipleDatabases;
        _btnSwitchDatabase.Enabled = state.HasMultipleDatabases && !_isBusySessionAction;

        _btnTestConnection.Enabled = state.HasAnyDatabases && !_isBusySessionAction;
        _btnRefreshSession.Enabled = state.IsAuthenticated && !_isBusySessionAction;
        _lblTenantDbNote.Text = state.TenantDatabaseNote;
    }

    private void BindConnectionState()
    {
        _lblActiveServerValue.Text = _controller.CurrentBaseUrl;
        _txtBaseUrl.Text = _controller.CurrentBaseUrl;
    }

    private void SwitchActiveTenantDatabase()
    {
        if (_isBusySessionAction)
        {
            return;
        }

        var result = _controller.SwitchActiveTenantDatabase(_cmbTenantDatabases.SelectedItem as SettingsTenantDatabaseOption);
        ShowSessionBanner(result.Message, result.Tone, SettingsFailedSessionAction.None);

        if (result.DatabaseChanged)
        {
            ActiveTenantDatabaseChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task TestActiveConnectionAsync()
    {
        if (_isBusySessionAction || _isTransitioningOut)
        {
            return;
        }

        int? selectedDbId = (_cmbTenantDatabases.SelectedItem as SettingsTenantDatabaseOption)?.Database.CompanyDatabaseId;
        int? targetDbId = _controller.ResolveTestConnectionDatabaseId(selectedDbId);

        if (targetDbId.HasValue && targetDbId.Value > 0)
        {
            SetSessionBusyState(true);
            _btnTestConnection.Text = "Testing...";
            ShowSessionBanner(
                _controller.BuildTestingConnectionMessage(targetDbId.Value),
                SettingsBannerTone.Info,
                SettingsFailedSessionAction.None);
        }

        try
        {
            var result = await _controller.TestActiveConnectionAsync(selectedDbId, _viewCts.Token);
            if (_disposed || IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            ShowSessionBanner(
                result.Message ?? string.Empty,
                result.Tone,
                result.RetryAction);
        }
        finally
        {
            SetSessionBusyState(false);
        }
    }

    private async Task RefreshSessionAsync()
    {
        if (_isBusySessionAction || _isTransitioningOut)
        {
            return;
        }

        SetSessionBusyState(true);
        _btnRefreshSession.Text = "Refreshing...";
        ShowSessionBanner("Refreshing authenticated session details...", SettingsBannerTone.Info, SettingsFailedSessionAction.None);

        try
        {
            var result = await _controller.RefreshSessionAsync(_viewCts.Token);
            if (_disposed || IsDisposed || result.WasCanceled || result.SessionExpired)
            {
                return;
            }

            if (result.ActiveDatabaseChanged)
            {
                ActiveTenantDatabaseChanged?.Invoke(this, EventArgs.Empty);
            }

            ShowSessionBanner(
                result.Message ?? string.Empty,
                result.Tone,
                result.RetryAction);
        }
        finally
        {
            SetSessionBusyState(false);
        }
    }

    private Task RetryFailedSessionActionAsync() => _controller.LastFailedSessionAction switch
    {
        SettingsFailedSessionAction.TestConnection => TestActiveConnectionAsync(),
        SettingsFailedSessionAction.RefreshSession => RefreshSessionAsync(),
        _ => Task.CompletedTask,
    };

    private void SetSessionBusyState(bool busy)
    {
        _isBusySessionAction = busy;
        if (_disposed || IsDisposed)
        {
            return;
        }

        if (!busy)
        {
            _btnTestConnection.Text = "Test Connection";
            _btnRefreshSession.Text = "Refresh Session";
        }

        bool hasMultipleDatabases = _controller.HasMultipleDatabases;
        _cmbTenantDatabases.Enabled = !busy && hasMultipleDatabases;
        _btnSwitchDatabase.Enabled = !busy && hasMultipleDatabases;
        _btnTestConnection.Enabled = !busy && _controller.HasAnyDatabases;
        _btnRefreshSession.Enabled = !busy && _controller.IsAuthenticated;
        _btnSessionRetry.Enabled = !busy;
    }

    private void ApplyUrlDraft(string url)
    {
        _txtBaseUrl.Text = url;
        HideBanner(_connectionBanner);
        _txtBaseUrl.Focus();
    }

    private void SaveBaseUrl()
    {
        if (_isTransitioningOut)
        {
            return;
        }

        var evaluation = _controller.EvaluateBaseUrlChange(_txtBaseUrl.Text);
        if (!evaluation.IsValid)
        {
            ShowBanner(_connectionBanner, _lblConnectionStatus, evaluation.ErrorMessage ?? string.Empty, SettingsBannerTone.Error);
            _connectionBannerTone = SettingsBannerTone.Error;
            _txtBaseUrl.Focus();
            _txtBaseUrl.SelectAll();
            return;
        }

        _txtBaseUrl.Text = evaluation.NormalizedUrl;

        if (evaluation.IsUnchanged)
        {
            var saveResult = _controller.ApplyBaseUrl(evaluation.NormalizedUrl);
            ShowBanner(
                _connectionBanner,
                _lblConnectionStatus,
                saveResult.Message ?? string.Empty,
                saveResult.Tone);
            _connectionBannerTone = saveResult.Tone;
            return;
        }

        if (evaluation.RequiresConfirmation)
        {
            var confirm = MessageBox.Show(
                FindForm(),
                evaluation.ConfirmationMessage,
                AppInfo.ApplicationName,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
            {
                ShowBanner(
                    _connectionBanner,
                    _lblConnectionStatus,
                    _controller.BuildBaseUrlChangeCancelledMessage(evaluation.CurrentBaseUrl),
                    SettingsBannerTone.Info);
                _connectionBannerTone = SettingsBannerTone.Info;
                return;
            }
        }

        _isTransitioningOut = true;
        _viewCts.Cancel();
        ClearPasswordInputs();

        _controller.ApplyBaseUrl(evaluation.NormalizedUrl);
        ReauthenticationRequested?.Invoke(this, EventArgs.Empty);
    }

    private void TogglePasswordVisibility()
    {
        bool show = _chkShowPasswords.Checked;
        _txtCurrentPassword.UseSystemPasswordChar = !show;
        _txtNewPassword.UseSystemPasswordChar = !show;
        _txtConfirmPassword.UseSystemPasswordChar = !show;
    }

    private async Task SubmitChangePasswordAsync()
    {
        if (_isChangingPassword || _isTransitioningOut || _disposed || IsDisposed)
        {
            return;
        }

        // Preserve intentional leading/trailing whitespace matching AuthEndpoints.ValidateChangePasswordInput.
        string currentPassword = _txtCurrentPassword.Text;
        string newPassword = _txtNewPassword.Text;
        string confirmPassword = _txtConfirmPassword.Text;

        var validation = _controller.ValidateChangePassword(currentPassword, newPassword, confirmPassword);
        if (!validation.IsValid)
        {
            ShowPasswordBanner(validation.ErrorMessage ?? string.Empty, SettingsBannerTone.Error);
            FocusPasswordField(validation.InvalidField, selectAll: false);
            return;
        }

        SetPasswordBusyState(true);
        ShowPasswordBanner("Updating password on the server...", SettingsBannerTone.Info);

        try
        {
            var result = await _controller.ChangePasswordAsync(
                currentPassword,
                newPassword,
                confirmPassword,
                _viewCts.Token);

            if (_disposed || IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired)
            {
                ClearPasswordInputs();
                return;
            }

            if (result.Succeeded)
            {
                ClearPasswordInputs();

                string message = result.Message ?? string.Empty;
                ShowPasswordBanner(message, SettingsBannerTone.Success);

                _isTransitioningOut = true;
                _viewCts.Cancel();

                MessageBox.Show(
                    FindForm(),
                    message,
                    AppInfo.ApplicationName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                ReauthenticationRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            // Preserve user inputs on API validation/error responses so corrections are easy.
            ShowPasswordBanner(result.Message ?? string.Empty, SettingsBannerTone.Error);
            FocusPasswordField(result.FocusField, result.SelectFocusedFieldText);
        }
        finally
        {
            if (!_disposed && !IsDisposed && !_isTransitioningOut)
            {
                SetPasswordBusyState(false);
            }
        }
    }

    private void FocusPasswordField(SettingsPasswordField field, bool selectAll)
    {
        TextBox? target = field switch
        {
            SettingsPasswordField.CurrentPassword => _txtCurrentPassword,
            SettingsPasswordField.NewPassword => _txtNewPassword,
            SettingsPasswordField.ConfirmPassword => _txtConfirmPassword,
            _ => null,
        };

        if (target is null)
        {
            return;
        }

        target.Focus();
        if (selectAll)
        {
            target.SelectAll();
        }
    }

    private void SetPasswordBusyState(bool busy)
    {
        _isChangingPassword = busy;
        _txtCurrentPassword.Enabled = !busy;
        _txtNewPassword.Enabled = !busy;
        _txtConfirmPassword.Enabled = !busy;
        _chkShowPasswords.Enabled = !busy;
        _btnChangePassword.Enabled = !busy;
        _btnClearPassword.Enabled = !busy;
        _btnChangePassword.Text = busy ? "Updating..." : "Change Password";
    }

    private void ClearPasswordInputs()
    {
        _txtCurrentPassword.Text = string.Empty;
        _txtNewPassword.Text = string.Empty;
        _txtConfirmPassword.Text = string.Empty;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_disposed || IsDisposed || _isTransitioningOut)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() =>
            {
                if (!_disposed && !IsDisposed && !_isTransitioningOut)
                {
                    BindSessionState();
                    LayoutCanvas();
                }
            });
            return;
        }

        BindSessionState();
        LayoutCanvas();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed || IsDisposed || _isTransitioningOut)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() =>
            {
                if (!_disposed && !IsDisposed && !_isTransitioningOut)
                {
                    BindConnectionState();
                    LayoutCanvas();
                }
            });
            return;
        }

        BindConnectionState();
        LayoutCanvas();
    }

    private void ShowSessionBanner(string message, SettingsBannerTone tone, SettingsFailedSessionAction retryAction)
    {
        _sessionBannerTone = tone;
        _btnSessionRetry.Visible = retryAction != SettingsFailedSessionAction.None;
        ShowBanner(_sessionBanner, _lblSessionStatus, message, tone);
    }

    private void ShowPasswordBanner(string message, SettingsBannerTone tone)
    {
        _passwordBannerTone = tone;
        ShowBanner(_passwordBanner, _lblPasswordStatus, message, tone);
    }

    private void ShowBanner(Panel banner, Label label, string message, SettingsBannerTone tone)
    {
        label.Text = message;
        ApplyBannerPalette(banner, label, tone);
        banner.Visible = true;
        LayoutCanvas();
    }

    private void HideBanner(Panel banner)
    {
        if (!banner.Visible)
        {
            return;
        }

        banner.Visible = false;
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        if (_layingOut || _viewport.ClientSize.Width <= 0 || _disposed || IsDisposed)
        {
            return;
        }

        _layingOut = true;
        try
        {
            ApplyFonts();

            int pad = this.Px(Theme.Spacing.Page);
            int width = Math.Max(this.Px(360), _canvas.Width - pad * 2);
            int cardWidth = Math.Min(width, this.Px(820));
            int cardGap = this.Px(18);

        int titleH = this.Px(PageTitle.RecommendedLogicalHeight(!string.IsNullOrEmpty(_pageTitle.Eyebrow)));
        _pageTitle.Bounds = new Rectangle(pad, pad, width, titleH);

            int y = _pageTitle.Bottom + this.Px(16);

            // Card 1: Account & Tenant Database
            int sessionHeight = LayoutSessionCard(cardWidth);
            _sessionCard.Bounds = new Rectangle(pad, y, cardWidth, sessionHeight);
            y = _sessionCard.Bottom + cardGap;

            // Card 2: API Connection
            int connectionHeight = LayoutConnectionCard(cardWidth);
            _connectionCard.Bounds = new Rectangle(pad, y, cardWidth, connectionHeight);
            y = _connectionCard.Bottom + cardGap;

            // Card 3: Change Password
            int passwordHeight = LayoutPasswordCard(cardWidth);
            _passwordCard.Bounds = new Rectangle(pad, y, cardWidth, passwordHeight);
            y = _passwordCard.Bottom + pad;

            if (_canvas.Height != y)
            {
                _canvas.Height = y;
            }

            UpdateScrollRange();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private int LayoutSessionCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int header = this.Px(Theme.Metrics.CardHeader);
        int bottom = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(260), cardWidth - inset * 2);
        bool compact = innerWidth < this.Px(540);
        int y = header + this.Px(4);

        if (compact)
        {
            _lblAccountCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
            _lblAccountValue.Bounds = new Rectangle(inset, _lblAccountCaption.Bottom + this.Px(2), innerWidth, this.Px(22));
            y = _lblAccountValue.Bottom + this.Px(12);

            _lblCompanyCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
            _lblCompanyValue.Bounds = new Rectangle(inset, _lblCompanyCaption.Bottom + this.Px(2), innerWidth, this.Px(22));
            y = _lblCompanyValue.Bottom + this.Px(12);

            _lblExpiresCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
            _lblExpiresValue.Bounds = new Rectangle(inset, _lblExpiresCaption.Bottom + this.Px(2), innerWidth, this.Px(22));
            y = _lblExpiresValue.Bottom + this.Px(14);
        }
        else
        {
            int colGap = this.Px(18);
            int half = (innerWidth - colGap) / 2;

            _lblAccountCaption.Bounds = new Rectangle(inset, y, half, this.Px(18));
            _lblAccountValue.Bounds = new Rectangle(inset, _lblAccountCaption.Bottom + this.Px(2), half, this.Px(22));

            _lblCompanyCaption.Bounds = new Rectangle(inset + half + colGap, y, innerWidth - half - colGap, this.Px(18));
            _lblCompanyValue.Bounds = new Rectangle(inset + half + colGap, _lblCompanyCaption.Bottom + this.Px(2), innerWidth - half - colGap, this.Px(22));

            y = _lblAccountValue.Bottom + this.Px(12);

            _lblExpiresCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
            _lblExpiresValue.Bounds = new Rectangle(inset, _lblExpiresCaption.Bottom + this.Px(2), innerWidth, this.Px(22));
            y = _lblExpiresValue.Bottom + this.Px(14);
        }

        _lblTenantDbCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
        y = _lblTenantDbCaption.Bottom + this.Px(4);

        _cmbTenantDatabases.Bounds = new Rectangle(inset, y, innerWidth, this.Px(32));
        y = _cmbTenantDatabases.Bottom + this.Px(6);

        int noteHeight = MeasureWrappedHeight(_lblTenantDbNote.Text, _lblTenantDbNote.Font, innerWidth, this.Px(32));
        _lblTenantDbNote.Bounds = new Rectangle(inset, y, innerWidth, noteHeight);
        y = _lblTenantDbNote.Bottom + this.Px(10);

        if (_sessionBanner.Visible)
        {
            int retryW = _btnSessionRetry.Visible ? this.Px(82) : 0;
            int retryGap = retryW > 0 ? this.Px(10) : 0;
            int padX = this.Px(12);
            int padY = this.Px(8);
            int textAvail = Math.Max(this.Px(120), innerWidth - padX * 2 - retryW - retryGap);
            int textH = MeasureWrappedHeight(_lblSessionStatus.Text, _lblSessionStatus.Font, textAvail, this.Px(24));
            int bannerH = Math.Max(this.Px(42), textH + padY * 2);

            _sessionBanner.Padding = new Padding(padX, padY, padX, padY);
            _sessionBanner.Bounds = new Rectangle(inset, y, innerWidth, bannerH);

            if (_btnSessionRetry.Visible)
            {
                int retryH = this.Px(30);
                _btnSessionRetry.Bounds = new Rectangle(
                    innerWidth - padX - retryW,
                    (bannerH - retryH) / 2,
                    retryW,
                    retryH);
            }

            _lblSessionStatus.Bounds = new Rectangle(
                padX,
                padY,
                textAvail,
                Math.Max(this.Px(20), bannerH - padY * 2));

            y = _sessionBanner.Bottom + this.Px(12);
        }

        int btnH = this.Px(36);
        int gap = this.Px(10);
        int x = inset;

        if (_btnSwitchDatabase.Visible)
        {
            int switchW = this.Px(156);
            _btnSwitchDatabase.Bounds = new Rectangle(x, y, switchW, btnH);
            x = _btnSwitchDatabase.Right + gap;
        }

        int testW = this.Px(164);
        int refreshW = this.Px(164);
        if (x + testW + gap + refreshW <= inset + innerWidth)
        {
            _btnTestConnection.Bounds = new Rectangle(x, y, testW, btnH);
            _btnRefreshSession.Bounds = new Rectangle(_btnTestConnection.Right + gap, y, refreshW, btnH);
            y += btnH;
        }
        else if (x + testW <= inset + innerWidth)
        {
            _btnTestConnection.Bounds = new Rectangle(x, y, testW, btnH);
            y += btnH + this.Px(8);
            _btnRefreshSession.Bounds = new Rectangle(inset, y, refreshW, btnH);
            y += btnH;
        }
        else
        {
            y += (_btnSwitchDatabase.Visible ? btnH + this.Px(8) : 0);
            _btnTestConnection.Bounds = new Rectangle(inset, y, testW, btnH);
            _btnRefreshSession.Bounds = new Rectangle(_btnTestConnection.Right + gap, y, refreshW, btnH);
            y += btnH;
        }

        return y + bottom;
    }

    private int LayoutConnectionCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int header = this.Px(Theme.Metrics.CardHeader);
        int bottom = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(260), cardWidth - inset * 2);
        int y = header + this.Px(4);

        _lblActiveServerCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
        _lblActiveServerValue.Bounds = new Rectangle(inset, _lblActiveServerCaption.Bottom + this.Px(2), innerWidth, this.Px(22));
        y = _lblActiveServerValue.Bottom + this.Px(12);

        _lblBaseUrlCaption.Bounds = new Rectangle(inset, y, innerWidth, this.Px(18));
        y = _lblBaseUrlCaption.Bottom + this.Px(4);

        int presetW = this.Px(116);
        int defaultW = this.Px(106);
        int gap = this.Px(8);
        int presetsWidth = presetW * 2 + defaultW + gap * 3;
        int inputH = this.Px(30);

        if (innerWidth >= this.Px(580))
        {
            int urlW = innerWidth - presetsWidth;
            _txtBaseUrl.Bounds = new Rectangle(inset, y, urlW, inputH);
            _btnPresetHttp.Bounds = new Rectangle(_txtBaseUrl.Right + gap, y - this.Px(1), presetW, this.Px(32));
            _btnPresetHttps.Bounds = new Rectangle(_btnPresetHttp.Right + gap, y - this.Px(1), presetW, this.Px(32));
            _btnResetDefaultUrl.Bounds = new Rectangle(_btnPresetHttps.Right + gap, y - this.Px(1), defaultW, this.Px(32));
            y += this.Px(36);
        }
        else
        {
            _txtBaseUrl.Bounds = new Rectangle(inset, y, innerWidth, inputH);
            y = _txtBaseUrl.Bottom + this.Px(8);
            _btnPresetHttp.Bounds = new Rectangle(inset, y, presetW, this.Px(32));
            _btnPresetHttps.Bounds = new Rectangle(_btnPresetHttp.Right + gap, y, presetW, this.Px(32));
            _btnResetDefaultUrl.Bounds = new Rectangle(_btnPresetHttps.Right + gap, y, defaultW, this.Px(32));
            y += this.Px(38);
        }

        int noticeH = MeasureWrappedHeight(_lblConnectionNotice.Text, _lblConnectionNotice.Font, innerWidth, this.Px(34));
        _lblConnectionNotice.Bounds = new Rectangle(inset, y, innerWidth, noticeH);
        y = _lblConnectionNotice.Bottom + this.Px(10);

        if (_connectionBanner.Visible)
        {
            int padX = this.Px(12);
            int padY = this.Px(8);
            int textH = MeasureWrappedHeight(_lblConnectionStatus.Text, _lblConnectionStatus.Font, innerWidth - padX * 2, this.Px(22));
            int bannerH = Math.Max(this.Px(40), textH + padY * 2);
            _connectionBanner.Padding = new Padding(padX, padY, padX, padY);
            _connectionBanner.Bounds = new Rectangle(inset, y, innerWidth, bannerH);
            _lblConnectionStatus.Bounds = new Rectangle(padX, padY, innerWidth - padX * 2, Math.Max(this.Px(20), bannerH - padY * 2));
            y = _connectionBanner.Bottom + this.Px(12);
        }

        int btnH = this.Px(36);
        _btnSaveBaseUrl.Bounds = new Rectangle(inset, y, this.Px(152), btnH);
        y += btnH;

        return y + bottom;
    }

    private int LayoutPasswordCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int header = this.Px(Theme.Metrics.CardHeader);
        int bottom = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(260), cardWidth - inset * 2);
        int y = header + this.Px(4);

        int noticeH = MeasureWrappedHeight(_lblPasswordNotice.Text, _lblPasswordNotice.Font, innerWidth, this.Px(34));
        _lblPasswordNotice.Bounds = new Rectangle(inset, y, innerWidth, noticeH);
        y = _lblPasswordNotice.Bottom + this.Px(12);

        int fieldWidth = Math.Min(innerWidth, this.Px(420));
        int inputH = this.Px(30);

        _lblCurrentPasswordCaption.Bounds = new Rectangle(inset, y, fieldWidth, this.Px(18));
        _txtCurrentPassword.Bounds = new Rectangle(inset, _lblCurrentPasswordCaption.Bottom + this.Px(4), fieldWidth, inputH);
        y = _txtCurrentPassword.Bottom + this.Px(12);

        _lblNewPasswordCaption.Bounds = new Rectangle(inset, y, fieldWidth, this.Px(18));
        _txtNewPassword.Bounds = new Rectangle(inset, _lblNewPasswordCaption.Bottom + this.Px(4), fieldWidth, inputH);
        y = _txtNewPassword.Bottom + this.Px(12);

        _lblConfirmPasswordCaption.Bounds = new Rectangle(inset, y, fieldWidth, this.Px(18));
        _txtConfirmPassword.Bounds = new Rectangle(inset, _lblConfirmPasswordCaption.Bottom + this.Px(4), fieldWidth, inputH);
        y = _txtConfirmPassword.Bottom + this.Px(8);

        _chkShowPasswords.Bounds = new Rectangle(inset, y, fieldWidth, this.Px(24));
        y = _chkShowPasswords.Bottom + this.Px(10);

        if (_passwordBanner.Visible)
        {
            int padX = this.Px(12);
            int padY = this.Px(8);
            int textH = MeasureWrappedHeight(_lblPasswordStatus.Text, _lblPasswordStatus.Font, innerWidth - padX * 2, this.Px(22));
            int bannerH = Math.Max(this.Px(40), textH + padY * 2);
            _passwordBanner.Padding = new Padding(padX, padY, padX, padY);
            _passwordBanner.Bounds = new Rectangle(inset, y, innerWidth, bannerH);
            _lblPasswordStatus.Bounds = new Rectangle(padX, padY, innerWidth - padX * 2, Math.Max(this.Px(20), bannerH - padY * 2));
            y = _passwordBanner.Bottom + this.Px(12);
        }

        int btnH = this.Px(36);
        _btnChangePassword.Bounds = new Rectangle(inset, y, this.Px(170), btnH);
        _btnClearPassword.Bounds = new Rectangle(_btnChangePassword.Right + this.Px(10), y, this.Px(96), btnH);
        y += btnH;

        return y + bottom;
    }

    private void ApplyFonts()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var bodySemibold = Theme.GetFont(ThemeFont.BodySemibold, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var smallSemibold = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _lblAccountCaption.Font = smallSemibold;
        _lblCompanyCaption.Font = smallSemibold;
        _lblExpiresCaption.Font = smallSemibold;
        _lblTenantDbCaption.Font = smallSemibold;
        _lblActiveServerCaption.Font = smallSemibold;
        _lblBaseUrlCaption.Font = smallSemibold;
        _lblCurrentPasswordCaption.Font = smallSemibold;
        _lblNewPasswordCaption.Font = smallSemibold;
        _lblConfirmPasswordCaption.Font = smallSemibold;

        _lblAccountValue.Font = bodySemibold;
        _lblCompanyValue.Font = bodyFont;
        _lblExpiresValue.Font = bodyFont;
        _lblActiveServerValue.Font = bodySemibold;

        _cmbTenantDatabases.Font = bodyFont;
        _txtBaseUrl.Font = bodyFont;
        _txtCurrentPassword.Font = bodyFont;
        _txtNewPassword.Font = bodyFont;
        _txtConfirmPassword.Font = bodyFont;

        _lblTenantDbNote.Font = smallFont;
        _lblConnectionNotice.Font = smallFont;
        _lblPasswordNotice.Font = smallFont;
        _chkShowPasswords.Font = smallFont;

        _lblSessionStatus.Font = smallSemibold;
        _lblConnectionStatus.Font = smallSemibold;
        _lblPasswordStatus.Font = smallSemibold;

        ApplyBannerPalette(_sessionBanner, _lblSessionStatus, _sessionBannerTone);
        ApplyBannerPalette(_connectionBanner, _lblConnectionStatus, _connectionBannerTone);
        ApplyBannerPalette(_passwordBanner, _lblPasswordStatus, _passwordBannerTone);
    }

    private void SyncCanvasToViewport()
    {
        int width = _viewport.ClientSize.Width;
        if (_canvas.Width != width)
        {
            _canvas.Width = width;
        }

        LayoutCanvas();
    }

    private void UpdateScrollRange()
    {
        int viewportHeight = _viewport.ClientSize.Height;
        _scrollBar.Configure(_canvas.Height, viewportHeight);
        SetScrollOffset(_scrollOffset);
    }

    private void SetScrollOffset(int offset)
    {
        int maximum = Math.Max(0, _canvas.Height - _viewport.ClientSize.Height);
        _scrollOffset = Math.Clamp(offset, 0, maximum);
        if (_canvas.Top != -_scrollOffset)
        {
            _canvas.Top = -_scrollOffset;
        }

        _scrollBar.Value = _scrollOffset;
    }

    private void AttachFocusTracking(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            child.GotFocus += (sender, _) =>
            {
                if (sender is Control focused)
                {
                    EnsureVisible(focused);
                }
            };
            AttachFocusTracking(child);
        }
    }

    private void EnsureVisible(Control control)
    {
        int top = 0;
        Control? current = control;
        while (current is not null && current != _canvas)
        {
            top += current.Top;
            current = current.Parent;
        }

        if (current is null)
        {
            return;
        }

        int margin = this.Px(16);
        int bottom = top + control.Height;
        int viewportHeight = _viewport.ClientSize.Height;

        if (top - margin < _scrollOffset)
        {
            SetScrollOffset(top - margin);
        }
        else if (bottom + margin > _scrollOffset + viewportHeight)
        {
            SetScrollOffset(Math.Min(top - margin, bottom + margin - viewportHeight));
        }
    }

    private int MeasureWrappedHeight(string text, Font font, int width, int minimumHeight)
    {
        if (string.IsNullOrWhiteSpace(text) || width <= 0)
        {
            return minimumHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(1, width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);

        return Math.Max(minimumHeight, measured.Height + this.Px(4));
    }

    private static void ApplyBannerPalette(Panel banner, Label label, SettingsBannerTone tone)
    {
        switch (tone)
        {
            case SettingsBannerTone.Success:
                banner.BackColor = Theme.GetBadgeColors("Available").Back;
                label.ForeColor = Theme.PositiveDelta;
                break;
            case SettingsBannerTone.Error:
                banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.NegativeDelta;
                break;
            default:
                banner.BackColor = Theme.Ivory;
                label.ForeColor = Theme.TextSecondary;
                break;
        }
    }

    private static Label CreateFieldCaption(string text) => new()
    {
        Text = text,
        AutoSize = false,
        ForeColor = Theme.TextSecondary,
        BackColor = Theme.White,
    };

    private static Label CreateReadOnlyValue() => new()
    {
        Text = string.Empty,
        AutoSize = false,
        AutoEllipsis = true,
        ForeColor = Theme.TextPrimary,
        BackColor = Theme.White,
    };

    private static Label CreateHelperLabel() => new()
    {
        Text = string.Empty,
        AutoSize = false,
        ForeColor = Theme.TextSecondary,
        BackColor = Theme.White,
    };

    private static TextBox CreatePasswordBox(string accessibleName) => new()
    {
        MaxLength = 128,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
        UseSystemPasswordChar = true,
        AccessibleName = accessibleName,
    };

    private static Panel CreateBannerPanel() => new()
    {
        Visible = false,
        BackColor = Theme.Ivory,
    };

    private static Label CreateBannerLabel() => new()
    {
        AutoSize = false,
        BackColor = Color.Transparent,
        ForeColor = Theme.TextPrimary,
        TextAlign = ContentAlignment.MiddleLeft,
    };
}

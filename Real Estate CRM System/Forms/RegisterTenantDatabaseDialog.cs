using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// SuperAdmin modal dialog for registering tenant database metadata (ServerName, DatabaseName,
/// and symbolic server-side CredentialKey) for an existing MasterCRM company.
/// Never collects SQL usernames, SQL passwords, or raw connection strings.
/// </summary>
public sealed class RegisterTenantDatabaseDialog : Form
{
    private readonly PlatformCompaniesController _controller;
    private readonly int _companyId;
    private readonly string _companyCode;
    private readonly string _companyName;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtServerName;
    private readonly TextBox _txtDatabaseName;
    private readonly TextBox _txtCredentialKey;
    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PlatformCompanyDetailDto? UpdatedCompanyDetail { get; private set; }

    public RegisterTenantDatabaseDialog(
        PlatformCompaniesController controller,
        int companyId,
        string companyCode,
        string companyName)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(companyId), "CompanyId must be positive.");
        }

        _companyId = companyId;
        _companyCode = string.IsNullOrWhiteSpace(companyCode) ? $"#{companyId}" : companyCode.Trim();
        _companyName = string.IsNullOrWhiteSpace(companyName) ? string.Empty : companyName.Trim();

        Text = $"Register Tenant Database — {_companyCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 580, minClientWidthLogical: 460);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtServerName = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. localhost\\SQLEXPRESS or sql-server-host",
            TabIndex = 0,
        };

        _txtDatabaseName = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. RealEstate_Tenant_Acme",
            TabIndex = 1,
        };

        _txtCredentialKey = new TextBox
        {
            MaxLength = 100,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Symbolic server config key (e.g. TenantAcme) — NOT a password",
            TabIndex = 2,
        };

        _infoBanner = new Panel
        {
            BackColor = Theme.SkyTint,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Theme.TextPrimary,
            Font = Theme.GetFont(ThemeFont.Small, this),
            Text = "Credential Key is a symbolic reference to server-side TenantCredentials:<CredentialKey> configuration. Do not enter SQL usernames, passwords, or connection strings.",
        };
        _infoBanner.Controls.Add(_lblInfo);

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.ErrorFill,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblError = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Theme.ErrorText,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
        };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton
        {
            Text = "Cancel",
            TabIndex = 4,
        };
        _btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnSubmit = new PrimaryButton
        {
            Text = "Register Database",
            Glyph = Glyphs.Add,
            TabIndex = 3,
        };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _validation = new FieldValidationFeedback(_shell, onAutoCleared: HideErrorIfResolved);
        _validation.AttachAutoClear(_txtServerName, _txtDatabaseName, _txtCredentialKey);

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtServerName,
            _txtDatabaseName,
            _txtCredentialKey,
            _infoBanner,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange(
        [
            _btnCancel,
            _btnSubmit,
        ]);

        AcceptButton = null;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && !_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        LayoutControls();
        Resize += (_, _) => LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        int pad = this.Px(22);
        int width = Math.Max(this.Px(260), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(
            g,
            $"Register Tenant Database — {_companyCode}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), width, this.Px(26)),
            Theme.TextPrimary);

        string subtitle = string.IsNullOrWhiteSpace(_companyName)
            ? $"Registers MasterCRM database metadata for Company #{_companyId}."
            : $"Company: {_companyName} (#{_companyId}) — Registers database metadata only.";

        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(43), width, this.Px(20)),
            Theme.TextSecondary);

        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        TextDraw.Draw(
            g,
            "Server Name * (SQL host or instance, max 200 chars)",
            labelFont,
            new Rectangle(_txtServerName.Left, _txtServerName.Top - this.Px(20), _txtServerName.Width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(
            g,
            "Database Name * (SQL catalog name, max 200 chars)",
            labelFont,
            new Rectangle(_txtDatabaseName.Left, _txtDatabaseName.Top - this.Px(20), _txtDatabaseName.Width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(
            g,
            "Credential Key * (symbolic key, A-Z, a-z, 0-9, '_', '-')",
            labelFont,
            new Rectangle(_txtCredentialKey.Left, _txtCredentialKey.Top - this.Px(20), _txtCredentialKey.Width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int submitW = this.Px(182);
        int cancelW = this.Px(102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(320), canvasWidth - pad * 2);
                int y = this.Px(100);

                _txtServerName.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(58);
                _txtDatabaseName.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(58);
                _txtCredentialKey.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(46);
                int infoH = MeasureBannerHeight(_lblInfo.Text, _lblInfo.Font, width - this.Px(24), this.Px(52));
                _infoBanner.Bounds = new Rectangle(pad, y, width, infoH);
                y = _infoBanner.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    int errH = MeasureBannerHeight(_lblError.Text, _lblError.Font, width - this.Px(24), this.Px(42));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(320), footerWidth - pad * 2);
                _btnSubmit.Bounds = new Rectangle(pad + width - submitW, footerPadY, submitW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private int MeasureBannerHeight(string text, Font font, int maxWidth, int minHeight)
    {
        if (string.IsNullOrWhiteSpace(text) || maxWidth <= 0)
        {
            return minHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(maxWidth, int.MaxValue),
            TextFormatFlags.WordBreak);

        return Math.Max(minHeight, measured.Height + this.Px(18));
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting || IsDisposed)
        {
            return;
        }

        _validation.Clear();
        HideErrorBanner();

        var validationErrors = PlatformCompaniesController.ValidateDatabaseRegistrationInput(
            _txtServerName.Text,
            _txtDatabaseName.Text,
            _txtCredentialKey.Text,
            out _,
            out _,
            out _);

        if (validationErrors.Count > 0)
        {
            MarkFieldErrors(validationErrors.Keys);
            ShowErrorBanner(string.Join(Environment.NewLine, validationErrors.Values));
            _validation.FocusFirstInvalid();
            return;
        }

        SetSubmittingState(true);
        try
        {
            var result = await _controller.RegisterCompanyDatabaseAsync(
                _companyId,
                _txtServerName.Text,
                _txtDatabaseName.Text,
                _txtCredentialKey.Text,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Detail is not null)
            {
                UpdatedCompanyDetail = result.Detail;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.FieldErrors is not null)
            {
                MarkFieldErrors(result.FieldErrors.Keys);
            }

            ShowErrorBanner(result.ErrorMessage ?? "Unable to register tenant database.");
            _validation.FocusFirstInvalid();
        }
        finally
        {
            if (!IsDisposed)
            {
                SetSubmittingState(false);
            }
        }
    }

    private void MarkFieldErrors(IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            if (string.Equals(key, "ServerName", StringComparison.OrdinalIgnoreCase))
            {
                _validation.MarkInvalid(_txtServerName);
            }
            else if (string.Equals(key, "DatabaseName", StringComparison.OrdinalIgnoreCase))
            {
                _validation.MarkInvalid(_txtDatabaseName);
            }
            else if (string.Equals(key, "CredentialKey", StringComparison.OrdinalIgnoreCase))
            {
                _validation.MarkInvalid(_txtCredentialKey);
            }
        }
    }

    private void SetSubmittingState(bool submitting)
    {
        _isSubmitting = submitting;
        _txtServerName.Enabled = !submitting;
        _txtDatabaseName.Enabled = !submitting;
        _txtCredentialKey.Enabled = !submitting;
        _btnCancel.Enabled = !submitting;
        _btnSubmit.Enabled = !submitting;
        _btnSubmit.Text = submitting ? "Registering..." : "Register Database";
    }

    private void ShowErrorBanner(string message)
    {
        _lblError.Text = string.IsNullOrWhiteSpace(message)
            ? "Unable to register tenant database."
            : message;
        _errorBanner.Visible = true;
        LayoutControls();
    }

    private void HideErrorBanner()
    {
        if (!_errorBanner.Visible)
        {
            return;
        }

        _errorBanner.Visible = false;
        _lblError.Text = string.Empty;
        LayoutControls();
    }

    private void HideErrorIfResolved()
    {
        if (!_validation.HasErrors)
        {
            HideErrorBanner();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _dialogCts.Cancel();
        _dialogCts.Dispose();
        base.OnFormClosed(e);
    }
}

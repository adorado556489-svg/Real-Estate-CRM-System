using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// SuperAdmin modal dialog for registering a new company in MasterCRM.
/// Newly registered companies always begin Inactive until a tenant database is configured.
/// </summary>
public sealed class RegisterCompanyDialog : Form
{
    private readonly PlatformCompaniesController _controller;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCompanyCode;
    private readonly TextBox _txtCompanyName;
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
    public PlatformCompanyDetailDto? CreatedCompany { get; private set; }

    public RegisterCompanyDialog(PlatformCompaniesController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        Text = "Register New Company";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 560, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtCompanyCode = new TextBox
        {
            MaxLength = 50,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            CharacterCasing = CharacterCasing.Upper,
            PlaceholderText = "e.g. ACME_REALTY",
            TabIndex = 0,
        };

        _txtCompanyName = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. Acme Premier Realty Corp.",
            TabIndex = 1,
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
            Text = "New companies always start Inactive and cannot accept sign-ins until at least one active, valid tenant database is registered and activated.",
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
            TabIndex = 3,
        };
        _btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnSubmit = new PrimaryButton
        {
            Text = "Register Company",
            Glyph = Glyphs.Add,
            TabIndex = 2,
        };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _validation = new FieldValidationFeedback(_shell, onAutoCleared: HideErrorIfResolved);
        _validation.AttachAutoClear(_txtCompanyCode, _txtCompanyName);

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtCompanyCode,
            _txtCompanyName,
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
            "Register New Platform Company",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), width, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            "Creates an Inactive MasterCRM company record without creating tenant databases or users.",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(43), width, this.Px(20)),
            Theme.TextSecondary);

        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        TextDraw.Draw(
            g,
            "Company Code * (2-50 chars, A-Z, 0-9, '_', '-')",
            labelFont,
            new Rectangle(_txtCompanyCode.Left, _txtCompanyCode.Top - this.Px(20), _txtCompanyCode.Width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(
            g,
            "Company Name * (2-200 chars)",
            labelFont,
            new Rectangle(_txtCompanyName.Left, _txtCompanyName.Top - this.Px(20), _txtCompanyName.Width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int submitW = this.Px(174);
        int cancelW = this.Px(102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int y = this.Px(100);

                _txtCompanyCode.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(58);
                _txtCompanyName.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(46);
                int infoH = MeasureBannerHeight(_lblInfo.Text, _lblInfo.Font, width - this.Px(24), this.Px(48));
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
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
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

        var validationErrors = PlatformCompaniesController.ValidateRegistrationInput(
            _txtCompanyCode.Text,
            _txtCompanyName.Text,
            out _,
            out _);

        if (validationErrors.Count > 0)
        {
            if (validationErrors.ContainsKey("CompanyCode"))
            {
                _validation.MarkInvalid(_txtCompanyCode);
            }

            if (validationErrors.ContainsKey("CompanyName"))
            {
                _validation.MarkInvalid(_txtCompanyName);
            }

            ShowErrorBanner(string.Join(Environment.NewLine, validationErrors.Values));
            _validation.FocusFirstInvalid();
            return;
        }

        SetSubmittingState(true);
        try
        {
            var result = await _controller.RegisterCompanyAsync(
                _txtCompanyCode.Text,
                _txtCompanyName.Text,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Detail is not null)
            {
                CreatedCompany = result.Detail;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.FieldErrors is not null)
            {
                if (result.FieldErrors.ContainsKey("CompanyCode"))
                {
                    _validation.MarkInvalid(_txtCompanyCode);
                }

                if (result.FieldErrors.ContainsKey("CompanyName"))
                {
                    _validation.MarkInvalid(_txtCompanyName);
                }
            }

            ShowErrorBanner(result.ErrorMessage ?? "Unable to register company.");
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

    private void SetSubmittingState(bool submitting)
    {
        _isSubmitting = submitting;
        _txtCompanyCode.Enabled = !submitting;
        _txtCompanyName.Enabled = !submitting;
        _btnCancel.Enabled = !submitting;
        _btnSubmit.Enabled = !submitting;
        _btnSubmit.Text = submitting ? "Registering..." : "Register Company";
    }

    private void ShowErrorBanner(string message)
    {
        _lblError.Text = string.IsNullOrWhiteSpace(message)
            ? "Unable to register company."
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

using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin-only modal dialog for resetting a company user's password via POST /users/{userId}/reset-password.
/// Password reset tokens are generated and consumed strictly on the server and never exposed.
/// </summary>
public sealed class ResetUserPasswordDialog : Form
{
    private readonly AgentsUsersController _controller;
    private readonly CompanyUserDto _target;
    private readonly bool _isSelf;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly TextBox _txtNewPassword;
    private readonly TextBox _txtConfirmPassword;
    private readonly SecondaryButton _btnTogglePassword;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly SecondaryButton _btnReset;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _passwordVisible;
    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? ResultMessage { get; private set; }

    public ResetUserPasswordDialog(CrmApiClient api, CompanyUserDto targetUser)
        : this(
            new AgentsUsersController(api ?? throw new ArgumentNullException(nameof(api))),
            targetUser)
    {
    }

    public ResetUserPasswordDialog(AgentsUsersController controller, CompanyUserDto targetUser)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _target = targetUser ?? throw new ArgumentNullException(nameof(targetUser));
        _isSelf = _controller.IsCurrentUser(targetUser.Id);

        Text = $"Reset Password — {targetUser.DisplayName}";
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

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _txtNewPassword = new TextBox
        {
            MaxLength = 128,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            UseSystemPasswordChar = true,
        };

        _txtConfirmPassword = new TextBox
        {
            MaxLength = 128,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            UseSystemPasswordChar = true,
        };

        _btnTogglePassword = new SecondaryButton { Text = "Show" };
        _btnTogglePassword.Click += (_, _) => TogglePasswordVisibility();

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _lblError = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
            ForeColor = Theme.NegativeDelta,
        };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                ClearPasswordInputs();
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnReset = new SecondaryButton
        {
            Text = "Reset Password",
            Danger = true,
        };
        _btnReset.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _summaryCard,
            _txtNewPassword,
            _txtConfirmPassword,
            _btnTogglePassword,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnReset]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtNewPassword, _txtConfirmPassword);

        LayoutControls();
    }

    private void TogglePasswordVisibility()
    {
        _passwordVisible = !_passwordVisible;
        _txtNewPassword.UseSystemPasswordChar = !_passwordVisible;
        _txtConfirmPassword.UseSystemPasswordChar = !_passwordVisible;
        _btnTogglePassword.Text = _passwordVisible ? "Hide" : "Show";
    }

    private void OnPaintSummaryCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _summaryCard, Theme.Border);

        int pad = this.Px(14);
        var statusRect = Badge.Draw(g, _summaryCard, _target.StatusLabel, _summaryCard.Width - pad, pad + this.Px(11), alignRight: true);
        var roleRect = Badge.Draw(g, _summaryCard, _target.RoleLabel, statusRect.Left - this.Px(8), pad + this.Px(11), alignRight: true);

        string displayTitle = _isSelf ? $"{_target.DisplayName} (You)" : _target.DisplayName;
        TextDraw.Draw(
            g,
            displayTitle,
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, pad, Math.Max(this.Px(120), roleRect.Left - pad - this.Px(8)), this.Px(22)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            $"Email: {_target.Email}",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, pad + this.Px(28), _summaryCard.Width - pad * 2, this.Px(18)),
            Theme.TextSecondary);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(
            g,
            "Administrative Password Reset",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subtitle = _isSelf
            ? "Warning: Resetting your own password rotates your SecurityStamp and signs out this session on the next request."
            : "Sets a new password on the server (reset token stays internal) and rotates SecurityStamp to invalidate all active sessions for this user.";

        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            _isSelf ? Theme.NegativeDelta : Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        TextDraw.Draw(g, "New Password *", lblFont,
            new Rectangle(_txtNewPassword.Left, _txtNewPassword.Top - this.Px(19), _txtNewPassword.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Confirm New Password *", lblFont,
            new Rectangle(_txtConfirmPassword.Left, _txtConfirmPassword.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(
            g,
            "Password must meet Identity policy (min 6 characters, uppercase, lowercase, digit, and symbol).",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, _txtConfirmPassword.Bottom + this.Px(4), width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int resetW = this.Px(162);
        int cancelW = this.Px(98);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(10);

                int y = this.Px(84);
                _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(64));

                y = _summaryCard.Bottom + this.Px(32);
                int toggleW = this.Px(74);
                _txtNewPassword.Bounds = new Rectangle(pad, y, width - toggleW - gap, this.Px(30));
                _btnTogglePassword.Bounds = new Rectangle(_txtNewPassword.Right + gap, y, toggleW, this.Px(30));

                y += this.Px(54);
                _txtConfirmPassword.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y = _txtConfirmPassword.Bottom + this.Px(30);
                if (_errorBanner.Visible)
                {
                    int bannerH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(40));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, bannerH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(6);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnReset.Bounds = new Rectangle(pad + width - resetW, footerPadY, resetW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnReset.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!_controller.IsAdmin)
        {
            ShowError("Only Administrators can reset user passwords.");
            return;
        }

        _validation.Clear();
        // Preserve intentional leading/trailing whitespace matching backend AdminResetPasswordRequest.
        string newPassword = _txtNewPassword.Text;
        string confirmPassword = _txtConfirmPassword.Text;

        var errors = new List<string>();
        if (!InputValidation.ValidateIdentityPassword(
                newPassword,
                confirmPassword,
                "New Password",
                out string? pwdErr,
                out string? confirmErr))
        {
            if (pwdErr is not null)
            {
                errors.Add($"• {pwdErr}");
                _validation.MarkInvalid(_txtNewPassword);
            }

            if (confirmErr is not null)
            {
                errors.Add($"• {confirmErr}");
                _validation.MarkInvalid(_txtConfirmPassword);
            }
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        string confirmText = _isSelf
            ? "Reset your own password now?\n\nYour current desktop session will immediately become invalid and you will need to sign in with the new password."
            : $"Reset password for '{_target.DisplayName}' ({_target.Email})?\n\nAll active sessions for this user will be invalidated immediately.";

        var confirmResult = MessageBox.Show(
            this,
            confirmText,
            "Confirm Password Reset",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirmResult != DialogResult.Yes || IsDisposed)
        {
            return;
        }

        _isSubmitting = true;
        SetInputsEnabled(false);
        HideError();

        try
        {
            var result = await _controller.ResetUserPasswordAsync(
                _target.Id,
                new AdminResetPasswordDto { NewPassword = newPassword },
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired)
            {
                ClearPasswordInputs();
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded)
            {
                if (result.ApiError is not null)
                {
                    _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["NewPassword"] = _txtNewPassword,
                    });
                }

                ShowError(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("resetting the password"));
                return;
            }

            ResultMessage = result.Message;
            ClearPasswordInputs();
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                SetInputsEnabled(true);
            }
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        _txtNewPassword.Enabled = enabled;
        _txtConfirmPassword.Enabled = enabled;
        _btnTogglePassword.Enabled = enabled;
        _btnCancel.Enabled = enabled;
        _btnReset.Enabled = enabled;
    }

    private void ClearPasswordInputs()
    {
        _txtNewPassword.Text = string.Empty;
        _txtConfirmPassword.Text = string.Empty;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private void HideError()
    {
        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
            _shell.BodyCanvas.Invalidate();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
        {
            ClearPasswordInputs();
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        ClearPasswordInputs();
        _dialogCts.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClearPasswordInputs();
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

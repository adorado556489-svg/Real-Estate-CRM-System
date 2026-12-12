using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin-only modal dialog for creating a new company user (POST /users) or updating an existing
/// company user's profile and role (PUT /users/{userId}). Password fields are Create-only and never trimmed.
/// </summary>
public sealed class UserEditorDialog : Form
{
    private readonly AgentsUsersController _controller;
    private readonly CompanyUserDto? _existing;
    private readonly bool _isSelf;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtFirstName;
    private readonly TextBox _txtMiddleName;
    private readonly TextBox _txtLastName;
    private readonly TextBox _txtEmail;
    private readonly TextBox _txtPhone;
    private readonly ComboBox _cmbRole;

    private readonly TextBox? _txtPassword;
    private readonly TextBox? _txtConfirmPassword;
    private readonly SecondaryButton? _btnTogglePassword;

    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _passwordVisible;
    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CompanyUserDto? SavedUser { get; private set; }

    public UserEditorDialog(CrmApiClient api)
        : this(
            new AgentsUsersController(api ?? throw new ArgumentNullException(nameof(api))),
            existing: null,
            internalInit: true)
    {
    }

    public UserEditorDialog(CrmApiClient api, CompanyUserDto existing)
        : this(
            new AgentsUsersController(api ?? throw new ArgumentNullException(nameof(api))),
            existing ?? throw new ArgumentNullException(nameof(existing)),
            internalInit: true)
    {
    }

    public UserEditorDialog(AgentsUsersController controller)
        : this(controller, existing: null, internalInit: true)
    {
    }

    public UserEditorDialog(AgentsUsersController controller, CompanyUserDto existing)
        : this(controller, existing ?? throw new ArgumentNullException(nameof(existing)), internalInit: true)
    {
    }

    private UserEditorDialog(AgentsUsersController controller, CompanyUserDto? existing, bool internalInit)
    {
        _ = internalInit;
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;
        _isSelf = existing is not null && _controller.IsCurrentUser(existing.Id);

        Text = existing is null
            ? "Create Company User"
            : $"Edit User — {existing.DisplayName}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 600, minClientWidthLogical: 480);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtFirstName = new TextBox
        {
            MaxLength = 100,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.FirstName ?? string.Empty,
        };

        _txtMiddleName = new TextBox
        {
            MaxLength = 100,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.MiddleName ?? string.Empty,
            PlaceholderText = "Optional",
        };

        _txtLastName = new TextBox
        {
            MaxLength = 100,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.LastName ?? string.Empty,
        };

        _txtEmail = new TextBox
        {
            MaxLength = 256,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Email ?? string.Empty,
            PlaceholderText = "name@company.com",
        };

        _txtPhone = new TextBox
        {
            MaxLength = 30,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PhoneNumber ?? string.Empty,
            PlaceholderText = "Optional (up to 30 characters)",
        };

        _cmbRole = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbRole.Items.AddRange([AppRoles.Admin, AppRoles.Agent]);
        SelectMatchingRole(existing?.Role ?? AppRoles.Agent);
        GridStyler.ConfigureAutoDropDownWidth(_cmbRole, this);

        if (_isSelf)
        {
            _cmbRole.Enabled = false;
        }

        if (existing is null)
        {
            _txtPassword = new TextBox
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
        }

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
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton { Text = existing is null ? "Create User" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtFirstName,
            _txtMiddleName,
            _txtLastName,
            _txtEmail,
            _txtPhone,
            _cmbRole,
        ]);

        if (_txtPassword is not null && _txtConfirmPassword is not null && _btnTogglePassword is not null)
        {
            _shell.BodyCanvas.Controls.AddRange([_txtPassword, _txtConfirmPassword, _btnTogglePassword]);
        }

        _shell.BodyCanvas.Controls.Add(_errorBanner);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtFirstName, _txtMiddleName, _txtLastName, _txtEmail, _txtPhone, _cmbRole, _txtPassword, _txtConfirmPassword);
        LayoutControls();
    }

    private void SelectMatchingRole(string role)
    {
        for (int i = 0; i < _cmbRole.Items.Count; i++)
        {
            if (string.Equals(_cmbRole.Items[i]?.ToString(), role, StringComparison.OrdinalIgnoreCase))
            {
                _cmbRole.SelectedIndex = i;
                return;
            }
        }

        _cmbRole.SelectedIndex = 1; // Agent fallback
    }

    private void TogglePasswordVisibility()
    {
        if (_txtPassword is null || _txtConfirmPassword is null || _btnTogglePassword is null)
        {
            return;
        }

        _passwordVisible = !_passwordVisible;
        _txtPassword.UseSystemPasswordChar = !_passwordVisible;
        _txtConfirmPassword.UseSystemPasswordChar = !_passwordVisible;
        _btnTogglePassword.Text = _passwordVisible ? "Hide" : "Show";
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _existing is null
            ? "Create Company User"
            : $"Update User — {_existing.DisplayName}";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string companyName = _controller.GetCompanyDisplayName();
        string subLine = _existing is null
            ? $"New user is created in {companyName} with IsActive = true and lockout protection enabled."
            : _isSelf
                ? $"Editing your own Administrator account in {companyName}. Role is locked to prevent self-demotion."
                : $"Editing account profile and role in {companyName}. Changing a user's role invalidates their active sessions.";

        TextDraw.Draw(
            g,
            subLine,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        TextDraw.Draw(g, "First Name *", lblFont,
            new Rectangle(_txtFirstName.Left, _txtFirstName.Top - this.Px(19), _txtFirstName.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Middle Name", lblFont,
            new Rectangle(_txtMiddleName.Left, _txtMiddleName.Top - this.Px(19), _txtMiddleName.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Last Name *", lblFont,
            new Rectangle(_txtLastName.Left, _txtLastName.Top - this.Px(19), _txtLastName.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Email (Sign-In Username) *", lblFont,
            new Rectangle(_txtEmail.Left, _txtEmail.Top - this.Px(19), _txtEmail.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Phone Number (Optional)", lblFont,
            new Rectangle(_txtPhone.Left, _txtPhone.Top - this.Px(19), _txtPhone.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, _isSelf ? "Role * (Self-demotion locked)" : "Role *", lblFont,
            new Rectangle(_cmbRole.Left, _cmbRole.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);

        if (_txtPassword is not null && _txtConfirmPassword is not null)
        {
            TextDraw.Draw(g, "Initial Password *", lblFont,
                new Rectangle(_txtPassword.Left, _txtPassword.Top - this.Px(19), _txtPassword.Width, this.Px(18)), Theme.TextSecondary);
            TextDraw.Draw(g, "Confirm Password *", lblFont,
                new Rectangle(_txtConfirmPassword.Left, _txtConfirmPassword.Top - this.Px(19), _txtConfirmPassword.Width, this.Px(18)), Theme.TextSecondary);
            TextDraw.Draw(
                g,
                "Password must meet Identity policy (min 6 characters, uppercase, lowercase, digit, and symbol).",
                Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(pad, _txtPassword.Bottom + this.Px(4), width, this.Px(18)),
                Theme.TextSecondary);
        }
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = this.Px(156);
        int cancelW = this.Px(102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int thirdW = (width - gap * 2) / 3;
                int thirdLastW = width - (thirdW + gap) * 2;
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;

                int y = this.Px(104);
                _txtFirstName.Bounds = new Rectangle(pad, y, thirdW, this.Px(30));
                _txtMiddleName.Bounds = new Rectangle(_txtFirstName.Right + gap, y, thirdW, this.Px(30));
                _txtLastName.Bounds = new Rectangle(_txtMiddleName.Right + gap, y, thirdLastW, this.Px(30));

                y += this.Px(54);
                _txtEmail.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtPhone.Bounds = new Rectangle(_txtEmail.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(54);
                _cmbRole.Bounds = new Rectangle(pad, y, width, this.Px(30));

                if (_txtPassword is not null && _txtConfirmPassword is not null && _btnTogglePassword is not null)
                {
                    y += this.Px(54);
                    int toggleW = this.Px(72);
                    int passAreaW = width - toggleW - gap;
                    int passW = (passAreaW - gap) / 2;
                    int confirmW = passAreaW - passW - gap;

                    _txtPassword.Bounds = new Rectangle(pad, y, passW, this.Px(30));
                    _txtConfirmPassword.Bounds = new Rectangle(_txtPassword.Right + gap, y, confirmW, this.Px(30));
                    _btnTogglePassword.Bounds = new Rectangle(_txtConfirmPassword.Right + gap, y, toggleW, this.Px(30));
                    y += this.Px(24);
                }

                y += this.Px(44);
                if (_errorBanner.Visible)
                {
                    int bannerH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(42));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, bannerH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(6);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnSave.Bounds = new Rectangle(pad + width - saveW, footerPadY, saveW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_controller.IsAdmin)
        {
            ShowError("Only Administrators can create or update company users.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        if (!InputValidation.ValidatePersonName(_txtFirstName.Text, "First Name", 100, out string firstName, out string? firstErr))
        {
            errors.Add($"• {firstErr}");
            _validation.MarkInvalid(_txtFirstName);
        }

        if (!InputValidation.ValidateOptionalPersonName(_txtMiddleName.Text, "Middle Name", 100, out string? middleName, out string? middleErr))
        {
            errors.Add($"• {middleErr}");
            _validation.MarkInvalid(_txtMiddleName);
        }

        if (!InputValidation.ValidatePersonName(_txtLastName.Text, "Last Name", 100, out string lastName, out string? lastErr))
        {
            errors.Add($"• {lastErr}");
            _validation.MarkInvalid(_txtLastName);
        }

        if (!InputValidation.ValidateEmail(_txtEmail.Text, "Email", required: true, out string? validatedEmail, out string? emailErr, forIdentityUsername: true) ||
            validatedEmail is null)
        {
            errors.Add($"• {emailErr}");
            _validation.MarkInvalid(_txtEmail);
        }

        if (!InputValidation.ValidateOptionalPhone(_txtPhone.Text, "Phone Number", InputValidation.MaxPhoneLength, out string? phone, out string? phoneErr))
        {
            errors.Add($"• {phoneErr}");
            _validation.MarkInvalid(_txtPhone);
        }

        string role = _cmbRole.SelectedItem?.ToString() ?? string.Empty;
        if (!AppRoles.IsAdmin(role) && !AppRoles.IsAgent(role))
        {
            errors.Add("• Role must be Admin or Agent.");
            _validation.MarkInvalid(_cmbRole);
        }

        if (_existing is null && _txtPassword is not null && _txtConfirmPassword is not null)
        {
            // Preserve intentional leading/trailing whitespace matching backend CreateUserRequest.Password.
            if (!InputValidation.ValidateIdentityPassword(
                    _txtPassword.Text,
                    _txtConfirmPassword.Text,
                    "Initial Password",
                    out string? pwdErr,
                    out string? confirmErr))
            {
                if (pwdErr is not null)
                {
                    errors.Add($"• {pwdErr}");
                    _validation.MarkInvalid(_txtPassword);
                }

                if (confirmErr is not null)
                {
                    errors.Add($"• {confirmErr}");
                    _validation.MarkInvalid(_txtConfirmPassword);
                }
            }
        }

        if (_existing is not null && _isSelf && !AppRoles.IsAdmin(role))
        {
            errors.Add("• Administrators cannot demote their own account from the Admin role.");
            _validation.MarkInvalid(_cmbRole);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        string email = validatedEmail!;

        if (_existing is not null &&
            !string.Equals(_existing.Role, role, StringComparison.OrdinalIgnoreCase))
        {
            string extraNote = AppRoles.IsAdmin(_existing.Role) && !AppRoles.IsAdmin(role)
                ? "\n\nNote: If this user is the last active Administrator in the company, the server will reject the demotion."
                : string.Empty;

            var confirmRole = MessageBox.Show(
                this,
                $"Change role for '{_existing.DisplayName}' from '{_existing.RoleLabel}' to '{role}'?\n\nChanging a user's role immediately invalidates their active JWT sessions.{extraNote}",
                "Confirm Role Change",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (confirmRole != DialogResult.Yes || IsDisposed)
            {
                return;
            }
        }

        _isSaving = true;
        SetInputsEnabled(false);
        HideError();

        try
        {
            CompanyUserMutationResult result;
            if (_existing is null)
            {
                var dto = new CreateUserDto
                {
                    FirstName = firstName,
                    MiddleName = middleName,
                    LastName = lastName,
                    Email = email,
                    PhoneNumber = phone,
                    Password = _txtPassword!.Text,
                    Role = role,
                };
                result = await _controller.CreateUserAsync(dto, _dialogCts.Token);
            }
            else
            {
                var dto = new UpdateUserDto
                {
                    FirstName = firstName,
                    MiddleName = middleName,
                    LastName = lastName,
                    Email = email,
                    PhoneNumber = phone,
                    Role = role,
                };
                result = await _controller.UpdateUserAsync(_existing.Id, dto, _dialogCts.Token);
            }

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
                    var fieldMap = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["FirstName"] = _txtFirstName,
                        ["MiddleName"] = _txtMiddleName,
                        ["LastName"] = _txtLastName,
                        ["Email"] = _txtEmail,
                        ["PhoneNumber"] = _txtPhone,
                        ["Role"] = _cmbRole,
                    };
                    if (_txtPassword is not null) fieldMap["Password"] = _txtPassword;

                    bool focused = _validation.ApplyApiFieldErrors(result.ApiError, fieldMap);
                    if (!focused && result.ApiError.IsConflict)
                    {
                        _validation.MarkInvalid(_txtEmail);
                        _validation.FocusFirstInvalid();
                    }
                }

                ShowError(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("saving this user account"));
                return;
            }

            SavedUser = result.User;
            ClearPasswordInputs();
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                SetInputsEnabled(true);
            }
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        _txtFirstName.Enabled = enabled;
        _txtMiddleName.Enabled = enabled;
        _txtLastName.Enabled = enabled;
        _txtEmail.Enabled = enabled;
        _txtPhone.Enabled = enabled;
        _cmbRole.Enabled = enabled && !_isSelf;
        if (_txtPassword is not null) _txtPassword.Enabled = enabled;
        if (_txtConfirmPassword is not null) _txtConfirmPassword.Enabled = enabled;
        if (_btnTogglePassword is not null) _btnTogglePassword.Enabled = enabled;
        _btnCancel.Enabled = enabled;
        _btnSave.Enabled = enabled;
    }

    private void ClearPasswordInputs()
    {
        if (_txtPassword is not null) _txtPassword.Text = string.Empty;
        if (_txtConfirmPassword is not null) _txtConfirmPassword.Text = string.Empty;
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
        if (keyData == Keys.Escape && !_isSaving)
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

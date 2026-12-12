using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

internal static class LeadDialogHelper
{
    public static int MeasureHeight(Control owner, string? text, Font font, int width, int minHeight, int verticalPadding = 16)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return minHeight;
        }

        int measuredH = TextDraw.MeasureWrapped(text, font, Math.Max(owner.Px(16), width)).Height;
        return Math.Max(minHeight, measuredH + owner.Px(verticalPadding));
    }

    public static string FormatTimestamp(DateTime? timestamp)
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

    public static string ResolveAgentDisplay(
        string? agentUserId,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup,
        AuthenticatedUserDto? currentUser = null,
        string unassignedText = "Unassigned",
        string fallbackText = "Assigned Agent")
    {
        if (string.IsNullOrWhiteSpace(agentUserId))
        {
            return unassignedText;
        }

        string trimmedId = agentUserId.Trim();
        if (agentLookup is not null && agentLookup.TryGetValue(trimmedId, out var agent))
        {
            string baseLabel = FormatAgentNameAndEmail(agent);
            if (!agent.IsActive)
            {
                baseLabel = $"{baseLabel} (Inactive)";
            }

            if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
            {
                return $"{baseLabel} (You)";
            }

            return baseLabel;
        }

        if (currentUser is not null && string.Equals(currentUser.Id, trimmedId, StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(currentUser.FullName)
                ? "You"
                : $"{currentUser.FullName} (You)";
        }

        return fallbackText;
    }

    public static string FormatAgentNameAndEmail(AgentDirectoryItemDto agent) =>
        string.IsNullOrWhiteSpace(agent.FullName)
            ? agent.Email
            : string.IsNullOrWhiteSpace(agent.Email)
                ? agent.FullName
                : $"{agent.FullName} ({agent.Email})";
}

/// <summary>
/// Agent modal dialog for creating or editing a Buyer or Seller Lead via RealEstate.api.
/// Ownership is derived from authenticated JWT claims and cannot be edited here.
/// </summary>
public sealed class LeadEditorDialog : Form
{
    private static readonly string[] SourceSuggestions =
    [
        "Website",
        "Referral",
        "Walk-in",
        "Facebook",
        "Property Portal",
        "Cold Call",
    ];

    private readonly LeadsController _controller;
    private readonly LeadDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCode;
    private readonly ComboBox _cmbType;
    private readonly ComboBox _cmbStatus;
    private readonly TextBox _txtFirstName;
    private readonly TextBox _txtMiddleName;
    private readonly TextBox _txtLastName;
    private readonly TextBox _txtEmail;
    private readonly TextBox _txtPhone;
    private readonly ComboBox _cmbSource;
    private readonly ComboBox _cmbReferrer;
    private readonly TextBox _txtReferralNotes;
    private readonly TextBox _txtNotes;
    private readonly int? _originalReferredByCustomerId;
    private bool _isLoadingReferrers;

    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LeadDto? SavedLead { get; private set; }

    public LeadEditorDialog(CrmApiClient api, LeadDto? existing = null)
        : this(new LeadsController(api ?? throw new ArgumentNullException(nameof(api))), existing)
    {
    }

    public LeadEditorDialog(LeadsController controller, LeadDto? existing = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;

        Text = existing is null ? "Add Lead" : $"Edit Lead — {existing.LeadCode}";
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

        bool isCreate = existing is null;
        _txtCode = new TextBox
        {
            MaxLength = 50,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            ReadOnly = true,
            TabStop = false,
            BackColor = Theme.Ivory,
            ForeColor = isCreate ? Theme.TextSecondary : Theme.TextPrimary,
            Text = isCreate ? "Automatically generated by the system." : existing!.LeadCode,
        };

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Enabled = existing?.IsConverted != true,
        };
        _cmbType.Items.AddRange(LeadTypes.All);
        SelectMatchingItem(_cmbType, existing?.LeadType ?? LeadTypes.Buyer);
        GridStyler.ConfigureAutoDropDownWidth(_cmbType, this);

        _cmbStatus = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbStatus.Items.AddRange(LeadStatuses.All);
        SelectMatchingItem(_cmbStatus, existing?.Status ?? LeadStatuses.New);
        GridStyler.ConfigureAutoDropDownWidth(_cmbStatus, this);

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
        };

        _txtPhone = new TextBox
        {
            MaxLength = 30,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PhoneNumber ?? string.Empty,
        };

        _cmbSource = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbSource.Items.AddRange(SourceSuggestions);
        _cmbSource.Text = existing?.Source ?? string.Empty;
        GridStyler.ConfigureAutoDropDownWidth(_cmbSource, this);

        _originalReferredByCustomerId = existing?.ReferredByCustomerId;
        _cmbReferrer = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto { CustomerId = null, DisplayText = "(None — No Referrer)" });
        if (existing?.ReferredByCustomerId.HasValue == true)
        {
            _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto
            {
                CustomerId = existing.ReferredByCustomerId.Value,
                CustomerCode = existing.ReferredByCustomerCode ?? string.Empty,
                DisplayText = !string.IsNullOrWhiteSpace(existing.ReferredByCustomerCode)
                    ? $"{existing.ReferredByCustomerCode} (Current)"
                    : $"Customer #{existing.ReferredByCustomerId.Value} (Current)",
            });
            _cmbReferrer.SelectedIndex = 1;
        }
        else
        {
            _cmbReferrer.SelectedIndex = 0;
        }
        _cmbReferrer.SelectedIndexChanged += (_, _) => SyncReferralNotesState();
        GridStyler.ConfigureAutoDropDownWidth(_cmbReferrer, this);

        _txtReferralNotes = new TextBox
        {
            MaxLength = 500,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.ReferralNotes ?? string.Empty,
            PlaceholderText = "Optional referral context...",
        };

        _txtNotes = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Notes ?? string.Empty,
        };

        _infoBanner = new Panel
        {
            Visible = existing is not null,
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
            ForeColor = Theme.TextPrimary,
            Text = existing?.IsConverted == true
                ? "This lead has already been converted to a customer, so Lead Type (Buyer/Seller) is locked. Setting Status to Closed or Lost makes child records read-only and is blocked while open sales opportunities or submitted offers exist."
                : "Note: Changing Lead Type is blocked if incompatible child records exist. Setting Status to Closed or Lost makes child records read-only and is blocked while open sales opportunities or submitted offers exist.",
        };
        _infoBanner.Controls.Add(_lblInfo);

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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Lead" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtCode,
            _cmbType,
            _cmbStatus,
            _txtFirstName,
            _txtMiddleName,
            _txtLastName,
            _txtEmail,
            _txtPhone,
            _cmbSource,
            _cmbReferrer,
            _txtReferralNotes,
            _txtNotes,
            _infoBanner,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtCode, _cmbType, _cmbStatus, _txtFirstName, _txtMiddleName, _txtLastName, _txtEmail, _txtPhone, _cmbSource, _cmbReferrer, _txtReferralNotes, _txtNotes);

        SyncReferralNotesState();
        LayoutControls();
    }

    private static void SelectMatchingItem(ComboBox combo, string target)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (string.Equals(combo.Items[i]?.ToString(), target, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(
            g,
            _existing is null ? "New Lead Record" : $"Update Lead #{_existing.LeadId}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(28)),
            Theme.TextPrimary);

        string ownerNote = _existing is null
            ? "Assigned automatically to your authenticated Agent account."
            : "Lead reassignment between company Agents is managed by an Administrator.";

        TextDraw.Draw(
            g,
            ownerNote,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(44), width, this.Px(18)),
            Theme.TextSecondary);

        DrawLabel(g, labelFont, "Lead Code", _txtCode.Left, _txtCode.Top - this.Px(20), _txtCode.Width);
        DrawLabel(g, labelFont, "Lead Type *", _cmbType.Left, _cmbType.Top - this.Px(20), _cmbType.Width);
        DrawLabel(g, labelFont, "Status *", _cmbStatus.Left, _cmbStatus.Top - this.Px(20), _cmbStatus.Width);
        DrawLabel(g, labelFont, "First Name *", _txtFirstName.Left, _txtFirstName.Top - this.Px(20), _txtFirstName.Width);
        DrawLabel(g, labelFont, "Middle Name", _txtMiddleName.Left, _txtMiddleName.Top - this.Px(20), _txtMiddleName.Width);
        DrawLabel(g, labelFont, "Last Name *", _txtLastName.Left, _txtLastName.Top - this.Px(20), _txtLastName.Width);
        DrawLabel(g, labelFont, "Email (Email or Phone req.)", _txtEmail.Left, _txtEmail.Top - this.Px(20), _txtEmail.Width);
        DrawLabel(g, labelFont, "Phone Number", _txtPhone.Left, _txtPhone.Top - this.Px(20), _txtPhone.Width);
        DrawLabel(g, labelFont, "Source (Optional)", _cmbSource.Left, _cmbSource.Top - this.Px(20), _cmbSource.Width);
        DrawLabel(g, labelFont, "Referred By Customer (Optional)", _cmbReferrer.Left, _cmbReferrer.Top - this.Px(20), _cmbReferrer.Width);
        DrawLabel(g, labelFont, "Referral Notes (Optional)", _txtReferralNotes.Left, _txtReferralNotes.Top - this.Px(20), _txtReferralNotes.Width);
        DrawLabel(g, labelFont, "Notes (Optional)", _txtNotes.Left, _txtNotes.Top - this.Px(20), _txtNotes.Width);
    }

    private void DrawLabel(Graphics g, Font font, string text, int x, int y, int width) =>
        TextDraw.Draw(g, text, font, new Rectangle(x, y, Math.Max(this.Px(40), width), this.Px(18)), Theme.TextSecondary);

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(146);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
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

                int y = this.Px(90);
                _txtCode.Bounds = new Rectangle(pad, y, thirdW, this.Px(30));
                _cmbType.Bounds = new Rectangle(_txtCode.Right + gap, y, thirdW, this.Px(30));
                _cmbStatus.Bounds = new Rectangle(_cmbType.Right + gap, y, thirdLastW, this.Px(30));

                y += this.Px(56);
                _txtFirstName.Bounds = new Rectangle(pad, y, thirdW, this.Px(30));
                _txtMiddleName.Bounds = new Rectangle(_txtFirstName.Right + gap, y, thirdW, this.Px(30));
                _txtLastName.Bounds = new Rectangle(_txtMiddleName.Right + gap, y, thirdLastW, this.Px(30));

                y += this.Px(56);
                _txtEmail.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtPhone.Bounds = new Rectangle(_txtEmail.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _cmbSource.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _cmbReferrer.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtReferralNotes.Bounds = new Rectangle(_cmbReferrer.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(74));

                y = _txtNotes.Bottom + this.Px(14);
                if (_infoBanner.Visible)
                {
                    int infoH = LeadDialogHelper.MeasureHeight(this, _lblInfo.Text, _lblInfo.Font, width - this.Px(20), this.Px(46));
                    _infoBanner.Bounds = new Rectangle(pad, y, width, infoH);
                    y = _infoBanner.Bottom + this.Px(12);
                }

                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(14);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnSave.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        await LoadEligibleReferrersAsync();
    }

    private async Task LoadEligibleReferrersAsync()
    {
        if (_isLoadingReferrers || IsDisposed)
        {
            return;
        }

        _isLoadingReferrers = true;
        _cmbReferrer.Enabled = false;
        try
        {
            var options = await _controller.GetReferrerCustomerOptionsAsync(_existing?.LeadId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            int? selectedId = (_cmbReferrer.SelectedItem as ReferrerCustomerOptionDto)?.CustomerId ?? _originalReferredByCustomerId;
            _cmbReferrer.Items.Clear();
            _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto { CustomerId = null, DisplayText = "(None — No Referrer)" });

            int selectedIdx = 0;
            foreach (var opt in options)
            {
                int idx = _cmbReferrer.Items.Add(opt);
                if (selectedId.HasValue && opt.CustomerId == selectedId.Value)
                {
                    selectedIdx = idx;
                }
            }

            if (selectedId.HasValue && selectedIdx == 0)
            {
                int currentIdx = _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto
                {
                    CustomerId = selectedId.Value,
                    CustomerCode = _existing?.ReferredByCustomerCode ?? string.Empty,
                    DisplayText = !string.IsNullOrWhiteSpace(_existing?.ReferredByCustomerCode)
                        ? $"{_existing.ReferredByCustomerCode} (Current)"
                        : $"Customer #{selectedId.Value} (Current)",
                });
                selectedIdx = currentIdx;
            }

            _cmbReferrer.SelectedIndex = selectedIdx;
            GridStyler.ConfigureAutoDropDownWidth(_cmbReferrer, this);
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
        }
        catch
        {
            // Keep existing selection fallback if referrer lookup temporarily fails.
        }
        finally
        {
            _isLoadingReferrers = false;
            if (!IsDisposed)
            {
                _cmbReferrer.Enabled = !_isSaving;
                SyncReferralNotesState();
            }
        }
    }

    private void SyncReferralNotesState()
    {
        int? referrerId = (_cmbReferrer.SelectedItem as ReferrerCustomerOptionDto)?.CustomerId;
        bool hasReferrer = referrerId.HasValue;
        _txtReferralNotes.Enabled = !_isSaving && hasReferrer;
        if (!hasReferrer)
        {
            _txtReferralNotes.Clear();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSaving)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_controller.IsAgent)
        {
            ShowError("Only Agents can create or update leads.");
            return;
        }

        _validation.Clear();
        var clientErrors = new List<string>();

        string leadType = _cmbType.SelectedItem?.ToString() ?? string.Empty;
        if (!LeadTypes.All.Any(t => string.Equals(t, leadType, StringComparison.OrdinalIgnoreCase)))
        {
            clientErrors.Add($"• Lead Type must be one of: {string.Join(", ", LeadTypes.All)}.");
            _validation.MarkInvalid(_cmbType);
        }

        string status = _cmbStatus.SelectedItem?.ToString() ?? string.Empty;
        if (!LeadStatuses.All.Any(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase)))
        {
            clientErrors.Add($"• Status must be one of: {string.Join(", ", LeadStatuses.All)}.");
            _validation.MarkInvalid(_cmbStatus);
        }

        if (!InputValidation.ValidatePersonName(_txtFirstName.Text, "First Name", 100, out string firstName, out string? firstErr))
        {
            clientErrors.Add($"• {firstErr}");
            _validation.MarkInvalid(_txtFirstName);
        }

        if (!InputValidation.ValidateOptionalPersonName(_txtMiddleName.Text, "Middle Name", 100, out string? middleName, out string? middleErr))
        {
            clientErrors.Add($"• {middleErr}");
            _validation.MarkInvalid(_txtMiddleName);
        }

        if (!InputValidation.ValidatePersonName(_txtLastName.Text, "Last Name", 100, out string lastName, out string? lastErr))
        {
            clientErrors.Add($"• {lastErr}");
            _validation.MarkInvalid(_txtLastName);
        }

        bool emailValid = InputValidation.ValidateEmail(_txtEmail.Text, "Email", required: false, out string? email, out string? emailErr);
        if (!emailValid)
        {
            clientErrors.Add($"• {emailErr}");
            _validation.MarkInvalid(_txtEmail);
        }

        bool phoneValid = InputValidation.ValidateOptionalPhone(_txtPhone.Text, "Phone Number", InputValidation.MaxPhoneLength, out string? phone, out string? phoneErr);
        if (!phoneValid)
        {
            clientErrors.Add($"• {phoneErr}");
            _validation.MarkInvalid(_txtPhone);
        }

        if (emailValid && phoneValid && email is null && phone is null)
        {
            clientErrors.Add("• Provide at least an Email address or a Phone Number.");
            _validation.MarkInvalid(_txtEmail);
            _validation.MarkInvalid(_txtPhone);
        }

        if (!InputValidation.ValidateOptionalText(_cmbSource.Text, "Source", 50, out string? source, out string? sourceErr))
        {
            clientErrors.Add($"• {sourceErr}");
            _validation.MarkInvalid(_cmbSource);
        }

        int? selectedReferrerId = (_cmbReferrer.SelectedItem as ReferrerCustomerOptionDto)?.CustomerId;
        string? referralNotes = null;
        if (selectedReferrerId.HasValue &&
            !InputValidation.ValidateOptionalText(_txtReferralNotes.Text, "Referral Notes", 500, out referralNotes, out string? refNotesErr))
        {
            clientErrors.Add($"• {refNotesErr}");
            _validation.MarkInvalid(_txtReferralNotes);
        }

        if (!InputValidation.ValidateOptionalText(_txtNotes.Text, "Notes", 1000, out string? notes, out string? notesErr, allowMultiline: true))
        {
            clientErrors.Add($"• {notesErr}");
            _validation.MarkInvalid(_txtNotes);
        }

        if (clientErrors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, clientErrors));
            _validation.FocusFirstInvalid();
            return;
        }

        if (ActionConfirmationPolicy.RequiresLeadCloseOrLostConfirmation(_existing?.Status, status))
        {
            string fullName = InputValidation.FormatFullName(firstName, middleName, lastName);
            string leadHeader = _existing is not null ? $"{_existing.LeadCode} — {fullName}" : fullName;
            string statusTransition = _existing is null ? $"New -> {status}" : $"{_existing.Status} -> {status}";
            string convertedText = _existing?.IsConverted == true
                ? $"Converted ({_existing.CustomerCode ?? "Customer"})"
                : "Not Converted";

            bool confirmed = WorkflowConfirmationDialog.Confirm(this, new WorkflowConfirmationRequest
            {
                WindowTitle = $"Confirm Lead Status — {status}",
                HeaderTitle = $"Mark Lead as {status}",
                HeaderSubtitle = leadHeader,
                BadgeText = status,
                SummaryTitle = "Lead Status Change",
                SummarySubtitle = "Review the status impact before saving this Lead.",
                Rows =
                [
                    ("Lead", leadHeader, UiValueKind.Text),
                    ("Lead Type", leadType, UiValueKind.Text),
                    ("Status Change", statusTransition, UiValueKind.Text),
                    ("Customer Status", convertedText, UiValueKind.Text),
                ],
                ImpactMessage = $"Setting this Lead's status to {status} makes all child records (inquiries, submissions, interactions, and follow-ups) read-only. This change is blocked if active open sales opportunities or submitted offers exist.",
                ConfirmButtonText = $"Yes, Mark {status}",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Warning,
                DangerConfirmButton = true,
            });

            if (!confirmed || IsDisposed)
            {
                return;
            }
        }

        var dto = new SaveLeadDto
        {
            LeadCode = _existing?.LeadCode,
            LeadType = leadType,
            Status = status,
            FirstName = firstName,
            MiddleName = middleName,
            LastName = lastName,
            Email = email,
            PhoneNumber = phone,
            Source = source,
            Notes = notes,
            ReferredByCustomerId = selectedReferrerId,
            ReferralNotes = selectedReferrerId.HasValue ? referralNotes : null,
            ClearReferral = _existing is not null && _originalReferredByCustomerId.HasValue && !selectedReferrerId.HasValue,
        };

        _isSaving = true;
        SetInputsEnabled(false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedLead = _existing is null
                ? await _controller.CreateLeadAsync(dto, _dialogCts.Token)
                : await _controller.UpdateLeadAsync(_existing.LeadId, dto, _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while saving; ignore cancellation.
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
                bool focused = _validation.ApplyApiFieldErrors(ex, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LeadCode"] = _txtCode,
                    ["LeadType"] = _cmbType,
                    ["Status"] = _cmbStatus,
                    ["FirstName"] = _txtFirstName,
                    ["MiddleName"] = _txtMiddleName,
                    ["LastName"] = _txtLastName,
                    ["Email"] = _txtEmail,
                    ["PhoneNumber"] = _txtPhone,
                    ["Source"] = _cmbSource,
                    ["ReferredByCustomerId"] = _cmbReferrer,
                    ["ReferralNotes"] = _txtReferralNotes,
                    ["Notes"] = _txtNotes,
                });
                if (!focused && ex.IsConflict)
                {
                    _validation.MarkInvalid(_txtCode);
                    _validation.FocusFirstInvalid();
                }

                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("saving this lead"));
            }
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
        _txtCode.Enabled = enabled;
        _cmbType.Enabled = enabled && (_existing is null || !_existing.IsConverted);
        _cmbStatus.Enabled = enabled;
        _txtFirstName.Enabled = enabled;
        _txtMiddleName.Enabled = enabled;
        _txtLastName.Enabled = enabled;
        _txtEmail.Enabled = enabled;
        _txtPhone.Enabled = enabled;
        _cmbSource.Enabled = enabled;
        _cmbReferrer.Enabled = enabled && !_isLoadingReferrers;
        SyncReferralNotesState();
        _txtNotes.Enabled = enabled;
        _btnSave.Enabled = enabled;
        _btnCancel.Enabled = enabled;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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

/// <summary>
/// Admin-only modal dialog for assigning or reassigning a Lead via PATCH /leads/{leadId}/assign
/// using the active company Agent Directory.
/// </summary>
public sealed class AssignAgentDialog : Form
{
    private sealed record AgentChoice(string DisplayText, string UserId)
    {
        public override string ToString() => DisplayText;
    }

    private readonly LeadsController _controller;
    private readonly LeadDto _lead;
    private readonly string _currentAgentDisplay;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox _cmbAgent;
    private readonly Label _lblHint;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private readonly bool _needsDirectoryLoad;
    private bool _isLoadingAgents;
    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LeadDto? UpdatedLead { get; private set; }

    public AssignAgentDialog(
        CrmApiClient api,
        LeadDto lead,
        IReadOnlyList<AgentDirectoryItemDto>? eligibleAgents = null,
        string? currentAgentDisplay = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            lead,
            eligibleAgents,
            currentAgentDisplay)
    {
    }

    public AssignAgentDialog(
        LeadsController controller,
        LeadDto lead,
        IReadOnlyList<AgentDirectoryItemDto>? eligibleAgents = null,
        string? currentAgentDisplay = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _lead = lead ?? throw new ArgumentNullException(nameof(lead));
        _currentAgentDisplay = string.IsNullOrWhiteSpace(currentAgentDisplay)
            ? "Unassigned"
            : currentAgentDisplay.Trim();

        Text = $"Assign Agent — {lead.LeadCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 520, minClientWidthLogical: 420);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbAgent = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbAgent, this);

        _lblHint = new Label
        {
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.Ivory,
            Text = "Reassigning transfers Lead, inquiry, property submission, and interaction access to the selected active Agent. Historical interaction recorder attribution remains unchanged.",
        };

        _statusBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _lblStatus = new Label
        {
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
            ForeColor = Theme.NegativeDelta,
        };
        _btnRetry = new SecondaryButton
        {
            Text = "Retry",
            Visible = false,
        };
        _btnRetry.Click += async (_, _) => await LoadEligibleAgentsAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton { Text = "Assign Agent", Enabled = false };
        _btnSave.Click += async (_, _) => await ApplyAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _cmbAgent,
            _lblHint,
            _statusBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbAgent);

        var activeAgents = eligibleAgents?
            .Where(a => a.IsActive && !string.IsNullOrWhiteSpace(a.Id))
            .ToList() ?? [];

        if (activeAgents.Count > 0)
        {
            PopulateAgentChoices(activeAgents);
            _needsDirectoryLoad = false;
        }
        else
        {
            _cmbAgent.Enabled = false;
            _needsDirectoryLoad = true;
        }

        LayoutControls();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode && _needsDirectoryLoad)
        {
            await LoadEligibleAgentsAsync();
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
    }

    private void PopulateAgentChoices(IReadOnlyList<AgentDirectoryItemDto> activeAgents)
    {
        _cmbAgent.Items.Clear();

        int selectedIndex = 0;
        for (int i = 0; i < activeAgents.Count; i++)
        {
            var agent = activeAgents[i];
            int idx = _cmbAgent.Items.Add(new AgentChoice(LeadDialogHelper.FormatAgentNameAndEmail(agent), agent.Id));
            if (!string.IsNullOrWhiteSpace(_lead.AssignedAgentUserId) &&
                string.Equals(agent.Id, _lead.AssignedAgentUserId, StringComparison.Ordinal))
            {
                selectedIndex = idx;
            }
        }

        bool hasAgents = _cmbAgent.Items.Count > 0;
        _cmbAgent.Enabled = hasAgents;
        _btnSave.Enabled = hasAgents;

        if (hasAgents)
        {
            _cmbAgent.SelectedIndex = selectedIndex;
            HideBanner();
        }
        else
        {
            ShowBanner("No active eligible agents found for this company.", isError: true, showRetry: true);
        }
    }

    private async Task LoadEligibleAgentsAsync()
    {
        if (_isLoadingAgents || IsDisposed)
        {
            return;
        }

        _isLoadingAgents = true;
        _cmbAgent.Enabled = false;
        _btnSave.Enabled = false;
        _btnRetry.Enabled = false;
        ShowBanner("Loading active company agents...", isError: false, showRetry: false);

        try
        {
            var active = await _controller.LoadEligibleActiveAgentsAsync(_dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            PopulateAgentChoices(active);
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while loading agents.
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
                ShowBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedLoadError("company agents"), isError: true, showRetry: true);
            }
        }
        finally
        {
            _isLoadingAgents = false;
            if (!IsDisposed)
            {
                _btnRetry.Enabled = true;
                bool hasChoices = _cmbAgent.Items.Count > 0 && !_isSaving;
                _cmbAgent.Enabled = hasChoices;
                _btnSave.Enabled = hasChoices;
            }
        }
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(
            g,
            $"Assign Lead: {_lead.FullName} ({_lead.LeadCode})",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), width, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            $"Current Agent: {_currentAgentDisplay}",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(46), width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(
            g,
            "Select Active Agent *",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, _cmbAgent.Top - this.Px(20), width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = this.Px(134);
        int cancelW = this.Px(100);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                int y = this.Px(90);
                _cmbAgent.Bounds = new Rectangle(pad, y, width, this.Px(30));

                int hintH = LeadDialogHelper.MeasureHeight(this, _lblHint.Text, _lblHint.Font, width, this.Px(36), verticalPadding: 4);
                _lblHint.Bounds = new Rectangle(pad, _cmbAgent.Bottom + this.Px(8), width, hintH);

                y = _lblHint.Bottom + this.Px(10);
                if (_statusBanner.Visible)
                {
                    int retryW = _btnRetry.Visible ? this.Px(78) : 0;
                    int textW = width - this.Px(20) - (retryW > 0 ? retryW + this.Px(8) : 0);
                    int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, _lblStatus.Font, textW, this.Px(42));
                    _statusBanner.Bounds = new Rectangle(pad, y, width, bannerH);

                    if (_btnRetry.Visible)
                    {
                        int retryH = this.Px(28);
                        _btnRetry.Bounds = new Rectangle(_statusBanner.Width - this.Px(8) - retryW, (_statusBanner.Height - retryH) / 2, retryW, retryH);
                        _lblStatus.Bounds = new Rectangle(this.Px(10), this.Px(4), textW, _statusBanner.Height - this.Px(8));
                    }
                    else
                    {
                        _lblStatus.Bounds = new Rectangle(this.Px(10), this.Px(4), _statusBanner.Width - this.Px(20), _statusBanner.Height - this.Px(8));
                    }

                    y = _statusBanner.Bottom + this.Px(12);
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

    private async Task ApplyAsync()
    {
        if (_isSaving || _isLoadingAgents)
        {
            return;
        }

        if (!_controller.IsAdmin)
        {
            ShowBanner("Only Administrators can assign or reassign leads.", isError: true, showRetry: false);
            return;
        }

        _validation.Clear();
        if (!_lead.IsActive || _lead.LeadId <= 0)
        {
            ShowBanner("Archived or invalid leads cannot be assigned.", isError: true, showRetry: false);
            return;
        }

        if (_cmbAgent.SelectedItem is not AgentChoice selectedAgent || string.IsNullOrWhiteSpace(selectedAgent.UserId))
        {
            _validation.MarkInvalid(_cmbAgent);
            ShowBanner("Please select an active company Agent.", isError: true, showRetry: false);
            _validation.FocusFirstInvalid();
            return;
        }

        if (!string.IsNullOrWhiteSpace(_lead.AssignedAgentUserId) &&
            string.Equals(selectedAgent.UserId, _lead.AssignedAgentUserId, StringComparison.Ordinal))
        {
            _validation.MarkInvalid(_cmbAgent);
            ShowBanner("This lead is already assigned to the selected agent.", isError: true, showRetry: false);
            _validation.FocusFirstInvalid();
            return;
        }

        if (ActionConfirmationPolicy.RequiresConvertedLeadReassignmentConfirmation(
                _lead.IsConverted,
                _lead.AssignedAgentUserId,
                selectedAgent.UserId))
        {
            string customerText = string.IsNullOrWhiteSpace(_lead.CustomerCode)
                ? (_lead.CustomerId.HasValue ? $"Customer #{_lead.CustomerId.Value}" : "Linked Customer")
                : _lead.CustomerCode!;

            bool confirmed = WorkflowConfirmationDialog.Confirm(this, new WorkflowConfirmationRequest
            {
                WindowTitle = $"Confirm Converted Lead Reassignment — {_lead.LeadCode}",
                HeaderTitle = "Reassign Converted Lead & Customer",
                HeaderSubtitle = $"{_lead.LeadCode} — {_lead.FullName}",
                BadgeText = "Converted",
                SummaryTitle = "Ownership Reassignment Summary",
                SummarySubtitle = "This Lead has already been converted to a Customer record.",
                Rows =
                [
                    ("Lead", $"{_lead.LeadCode} — {_lead.FullName}", UiValueKind.Text),
                    ("Linked Customer", customerText, UiValueKind.Text),
                    ("Current Agent", _currentAgentDisplay, UiValueKind.Text),
                    ("New Assigned Agent", selectedAgent.DisplayText, UiValueKind.Text),
                ],
                ImpactMessage = "Reassigning a converted Lead also cascades ownership (AssignedAgentUserId) to the linked Customer record and its Customer Payments, transferring agent visibility and access. Historical interaction recorder attribution remains unchanged.",
                ConfirmButtonText = "Yes, Reassign",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Warning,
                DangerConfirmButton = false,
            });

            if (!confirmed || IsDisposed)
            {
                return;
            }
        }

        _isSaving = true;
        _cmbAgent.Enabled = false;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        HideBanner();

        try
        {
            UpdatedLead = await _controller.AssignLeadAsync(_lead.LeadId, selectedAgent.UserId, _dialogCts.Token);
            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while saving.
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
                _validation.ApplyApiFieldErrors(ex, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["AssignedAgentUserId"] = _cmbAgent,
                });
                ShowBanner(ex.Message, isError: true, showRetry: false);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedSaveError("assigning this lead"), isError: true, showRetry: false);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                bool hasChoices = _cmbAgent.Items.Count > 0;
                _cmbAgent.Enabled = hasChoices;
                _btnSave.Enabled = hasChoices;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowBanner(string message, bool isError, bool showRetry)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        _btnRetry.Visible = showRetry && isError;
        _statusBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_statusBanner);
    }

    private void HideBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            _btnRetry.Visible = false;
            LayoutControls();
            _shell.BodyCanvas.Invalidate();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSaving)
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

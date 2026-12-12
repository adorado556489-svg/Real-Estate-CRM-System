using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public enum CommissionSettingDialogMode
{
    ConfigureInitial,
    ChangeRate,
    EditDetails,
}

/// <summary>
/// Admin dialog for configuring, changing, or updating the active company-wide percentage Commission Setting.
/// Leaves the commission percentage blank when creating/changing a rate (never hardcodes a default percentage)
/// and locks the percentage when editing a setting already referenced by commission records.
/// </summary>
public sealed class CommissionRuleEditorDialog : Form
{
    private readonly CommissionsController _controller;
    private readonly CommissionSettingDialogMode _mode;
    private readonly CommissionRuleDto? _existing;
    private readonly bool _isRateLocked;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly Label _lblName;
    private readonly TextBox _txtName;
    private readonly Label _lblRate;
    private readonly TextBox _txtRate;
    private readonly Label _lblRateHint;
    private readonly Label _lblDescription;
    private readonly TextBox _txtDescription;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSubmitting;
    private bool _isClosingProgrammatically;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CommissionRuleDto? SavedRule { get; private set; }

    public CommissionRuleEditorDialog(
        CrmApiClient api,
        CommissionSettingDialogMode mode,
        CommissionRuleDto? currentRule = null)
        : this(new CommissionsController(api ?? throw new ArgumentNullException(nameof(api))), mode, currentRule)
    {
    }

    public CommissionRuleEditorDialog(
        CommissionsController controller,
        CommissionSettingDialogMode mode,
        CommissionRuleDto? currentRule = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        if (mode == CommissionSettingDialogMode.EditDetails && currentRule is null)
        {
            throw new ArgumentNullException(nameof(currentRule));
        }

        _mode = mode == CommissionSettingDialogMode.ChangeRate && currentRule is null
            ? CommissionSettingDialogMode.ConfigureInitial
            : mode;
        _existing = _mode == CommissionSettingDialogMode.ConfigureInitial ? null : currentRule;
        _isRateLocked = _mode == CommissionSettingDialogMode.EditDetails && currentRule!.IsReferencedByCommissions == true;

        Text = _mode switch
        {
            CommissionSettingDialogMode.ConfigureInitial => "Set Company Commission Rate",
            CommissionSettingDialogMode.ChangeRate => "Change Company Commission Rate",
            _ => "Edit Company Commission Setting",
        };
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 540, minClientWidthLogical: 420);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeader;

        bool showInfoBanner = _mode is CommissionSettingDialogMode.ChangeRate or CommissionSettingDialogMode.EditDetails;
        string infoText = _mode switch
        {
            CommissionSettingDialogMode.ChangeRate =>
                $"Current active rate: {currentRule!.RatePercent:0.####}% ({currentRule.Name}). Saving activates the new rate immediately and replaces the previous active setting. Existing commission records always retain their original rate.",
            CommissionSettingDialogMode.EditDetails when _isRateLocked =>
                $"The active rate ({currentRule!.RatePercent:0.####}%) is already used by {currentRule.ReferencedCommissionCount ?? 1} commission record(s) and cannot be edited directly. Use 'Change Commission Rate' to activate a new percentage.",
            CommissionSettingDialogMode.EditDetails =>
                "No commission records use this setting yet, so you can update its details or percentage directly.",
            _ => string.Empty,
        };

        _infoBanner = new Panel
        {
            Visible = showInfoBanner,
            BackColor = Theme.Blend(Theme.BrandBlue, Theme.White, 0.10f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.BrandNavy,
            Text = infoText,
        };
        _infoBanner.Controls.Add(_lblInfo);

        _lblName = CreateFieldLabel("Rule Name *");
        _txtName = new TextBox
        {
            MaxLength = 150,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. Standard Company Commission",
            Text = _existing?.Name ?? string.Empty,
        };

        _lblRate = CreateFieldLabel(_mode == CommissionSettingDialogMode.ChangeRate
            ? "New Commission Percentage (%) *"
            : "Commission Percentage (%) *");
        _txtRate = new TextBox
        {
            MaxLength = 16,
            BorderStyle = BorderStyle.FixedSingle,
            TextAlign = HorizontalAlignment.Right,
            BackColor = _isRateLocked ? Theme.SurfaceSubtle : Theme.White,
            ForeColor = _isRateLocked ? Theme.TextSecondary : Theme.TextPrimary,
            ReadOnly = _isRateLocked,
            Enabled = !_isRateLocked,
            PlaceholderText = _mode == CommissionSettingDialogMode.ChangeRate
                ? "Enter new commission percentage"
                : "Enter commission percentage",
            Text = _mode == CommissionSettingDialogMode.EditDetails
                ? currentRule!.RatePercent.ToString("0.####", CultureInfo.InvariantCulture)
                : string.Empty,
        };

        _lblRateHint = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            Text = "Enter a percentage greater than 0 and up to 100 (up to 4 decimal places). Applied to Accepted Offer amounts on new commissions.",
        };

        _lblDescription = CreateFieldLabel("Short Description (Optional)");
        _txtDescription = new TextBox
        {
            MaxLength = 500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Optional short note describing this company commission rate...",
            Text = _existing?.Description ?? string.Empty,
        };

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblError = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
        };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton
        {
            Text = _mode switch
            {
                CommissionSettingDialogMode.ConfigureInitial => "Save & Activate Rate",
                CommissionSettingDialogMode.ChangeRate => "Activate New Rate",
                _ => "Save Changes",
            },
        };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _infoBanner,
            _lblName,
            _txtName,
            _lblRate,
            _txtRate,
            _lblRateHint,
            _lblDescription,
            _txtDescription,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtName, _txtRate, _txtDescription);

        if (!IsRuleEditable(out string? blockReason))
        {
            _txtName.Enabled = false;
            _txtRate.Enabled = false;
            _txtDescription.Enabled = false;
            _btnSave.Enabled = false;
            ShowError(blockReason!);
        }

        LayoutControls();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
    }

    private Label CreateFieldLabel(string text) => new()
    {
        AutoSize = false,
        BackColor = Theme.Ivory,
        ForeColor = Theme.TextPrimary,
        Text = text,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private void OnPaintHeader(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Ivory);
        string title = _mode switch
        {
            CommissionSettingDialogMode.ConfigureInitial => "Set Default Company Commission Rate",
            CommissionSettingDialogMode.ChangeRate => "Change Default Company Commission Rate",
            _ => "Edit Current Commission Setting",
        };
        string sub = _mode switch
        {
            CommissionSettingDialogMode.ConfigureInitial => "Define the company-wide commission percentage applied to newly created commissions from Accepted Offers.",
            CommissionSettingDialogMode.ChangeRate => "Creates and activates a new company-wide commission rate for future commissions.",
            _ => "Update the name or description of the active company commission setting.",
        };
        var titleFont = Theme.GetFont(ThemeFont.CardTitle, this);
        var subFont = Theme.GetFont(ThemeFont.Small, this);
        TextDraw.Draw(g, title, titleFont, new Rectangle(0, this.Px(2), _headerCard.Width, this.Px(26)), Theme.BrandNavy);
        TextDraw.Draw(g, sub, subFont, new Rectangle(0, this.Px(30), _headerCard.Width, this.Px(34)), Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);
    }

    private void LayoutControls()
    {
        if (_disposed) return;

        int pad = this.Px(20);
        int btnH = this.Px(36);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int w = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int y = pad;

                _headerCard.Bounds = new Rectangle(pad, y, w, this.Px(68));
                y = _headerCard.Bottom + this.Px(10);

                if (_infoBanner.Visible)
                {
                    var smallFont = Theme.GetFont(ThemeFont.Small, this);
                    _lblInfo.Font = smallFont;
                    int infoH = LeadDialogHelper.MeasureHeight(this, _lblInfo.Text, smallFont, w - this.Px(24), this.Px(46), 12);
                    _infoBanner.Bounds = new Rectangle(pad, y, w, infoH);
                    y = _infoBanner.Bottom + this.Px(12);
                }

                var bodyFont = Theme.GetFont(ThemeFont.Body, this);
                var smallLabelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _lblName.Font = smallLabelFont;
                _txtName.Font = bodyFont;
                _lblRate.Font = smallLabelFont;
                _txtRate.Font = bodyFont;
                _lblRateHint.Font = Theme.GetFont(ThemeFont.Small, this);
                _lblDescription.Font = smallLabelFont;
                _txtDescription.Font = bodyFont;

                _lblName.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblName.Bottom + this.Px(4);
                _txtName.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _txtName.Bottom + this.Px(12);

                _lblRate.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblRate.Bottom + this.Px(4);
                _txtRate.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _txtRate.Bottom + this.Px(4);
                _lblRateHint.Bounds = new Rectangle(pad, y, w, this.Px(34));
                y = _lblRateHint.Bottom + this.Px(10);

                _lblDescription.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblDescription.Bottom + this.Px(4);
                _txtDescription.Bounds = new Rectangle(pad, y, w, this.Px(74));
                y = _txtDescription.Bottom + this.Px(10);

                if (_errorBanner.Visible)
                {
                    var errFont = Theme.GetFont(ThemeFont.Small, this);
                    _lblError.Font = errFont;
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, errFont, w - this.Px(24), this.Px(36), 12);
                    _errorBanner.Bounds = new Rectangle(pad, y, w, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int w = Math.Max(this.Px(300), footerWidth - pad * 2);
                int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 148);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 94);
                _btnSave.Bounds = new Rectangle(pad + w - saveW, footerPadY, saveW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(8) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private bool IsRuleEditable(out string? reason)
    {
        if (!_controller.IsAdmin)
        {
            reason = "Only Administrators can configure the company commission setting.";
            return false;
        }

        reason = null;
        return true;
    }

    private async Task SaveAsync()
    {
        if (_isSubmitting || _disposed) return;

        if (!IsRuleEditable(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        if (!InputValidation.ValidateRequiredText(_txtName.Text, "Rule Name", 150, out string name, out string? nameError))
        {
            errors.Add($"• {nameError}");
            _validation.MarkInvalid(_txtName);
        }

        decimal? parsedRate = null;
        if (!_isRateLocked)
        {
            if (!InputValidation.TryParseCommissionRatePercent(_txtRate.Text, "Commission Percentage", out decimal rate, out string? rateError))
            {
                errors.Add($"• {rateError}");
                _validation.MarkInvalid(_txtRate);
            }
            else
            {
                parsedRate = rate;
            }
        }

        if (!InputValidation.ValidateOptionalText(_txtDescription.Text, "Short Description", 500, out string? desc, out string? descError, allowMultiline: true))
        {
            errors.Add($"• {descError}");
            _validation.MarkInvalid(_txtDescription);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        bool isCreateAndActivate = _mode is CommissionSettingDialogMode.ConfigureInitial or CommissionSettingDialogMode.ChangeRate;
        bool hasExistingActive = _existing is not null && _existing.IsActive;
        if (ActionConfirmationPolicy.RequiresReplaceActiveCommissionRuleConfirmation(isCreateAndActivate, hasExistingActive))
        {
            bool confirmed = WorkflowConfirmationDialog.Confirm(this, new WorkflowConfirmationRequest
            {
                WindowTitle = "Confirm New Active Commission Rate",
                HeaderTitle = "Replace Active Company Commission Rate",
                HeaderSubtitle = $"{_existing!.RatePercent:0.####}% -> {parsedRate!.Value:0.####}%",
                BadgeText = "Rate Change",
                SummaryTitle = "Active Commission Rate Replacement",
                SummarySubtitle = "Review the active rate change before creating and activating the new rule.",
                Rows =
                [
                    ("Current Active Rule", $"{_existing.Name} ({_existing.RatePercent:0.####}%)", UiValueKind.Text),
                    ("New Rule Name", name, UiValueKind.Text),
                    ("New Active Rate", $"{parsedRate.Value:0.####}%", UiValueKind.Numeric),
                ],
                ImpactMessage = "Creating and activating this rule immediately deactivates the current active company commission rate for all future commissions. Existing commission records retain their original rate.",
                ConfirmButtonText = "Yes, Activate New Rate",
                CancelButtonText = "No",
                Severity = WorkflowConfirmationSeverity.Warning,
                DangerConfirmButton = false,
            });

            if (!confirmed || _disposed)
            {
                return;
            }
        }

        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
        }
        _isSubmitting = true;
        _txtName.Enabled = false;
        _txtRate.Enabled = false;
        _txtDescription.Enabled = false;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;

        try
        {
            CommissionOperationResult<CommissionRuleDto> result;
            if (_mode is CommissionSettingDialogMode.ConfigureInitial or CommissionSettingDialogMode.ChangeRate)
            {
                result = await _controller.CreateCommissionRuleAsync(new CreateCommissionRuleRequestDto
                {
                    Name = name,
                    Description = desc,
                    RatePercent = parsedRate!.Value,
                    ActivateImmediately = true,
                }, _dialogCts.Token);
            }
            else
            {
                result = await _controller.UpdateCommissionRuleAsync(_existing!.CommissionRuleId, new UpdateCommissionRuleRequestDto
                {
                    Name = name,
                    Description = desc,
                    RatePercent = _isRateLocked ? null : parsedRate,
                }, _dialogCts.Token);
            }

            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                CloseProgrammatically(DialogResult.Cancel);
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                SavedRule = result.Data;
                CloseProgrammatically(DialogResult.OK);
                return;
            }

            if (result.ApiError is not null)
            {
                _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Name"] = _txtName,
                    ["RatePercent"] = _txtRate,
                    ["Description"] = _txtDescription,
                });
            }

            ShowError(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("saving the company commission setting"));
        }
        finally
        {
            _isSubmitting = false;
            if (!_disposed && !_isClosingProgrammatically)
            {
                bool editable = IsRuleEditable(out _);
                _txtName.Enabled = editable;
                _txtRate.Enabled = editable && !_isRateLocked;
                _txtDescription.Enabled = editable;
                _btnSave.Enabled = editable;
                _btnCancel.Enabled = true;
                LayoutControls();
            }
        }
    }

    private void CloseProgrammatically(DialogResult result)
    {
        if (_disposed)
        {
            return;
        }

        _isClosingProgrammatically = true;
        _isSubmitting = false;
        DialogResult = result;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isSubmitting && !_isClosingProgrammatically && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }

        if (!e.Cancel && !_disposed)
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

/// <summary>
/// Admin modal for transitioning an Approved Commission to Paid with required PayoutDate and PayoutMethod.
/// </summary>
public sealed class MarkCommissionPaidDialog : Form
{
    private sealed record MethodOption(string Label, string ApiValue)
    {
        public override string ToString() => Label;
    }

    private readonly CommissionsController _controller;
    private readonly AgentCommissionDto _commission;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Label _lblSummary;
    private readonly Label _lblPayoutDate;
    private readonly DateTimePicker _dtpPayoutDate;
    private readonly Label _lblPayoutMethod;
    private readonly ComboBox _cmbMethod;
    private readonly Label _lblReference;
    private readonly TextBox _txtReference;
    private readonly Panel _warningBanner;
    private readonly Label _lblWarning;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private bool _isSubmitting;
    private bool _isClosingProgrammatically;
    private bool _syncingConfirmation;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AgentCommissionDto? UpdatedCommission { get; private set; }

    public MarkCommissionPaidDialog(CrmApiClient api, AgentCommissionDto commission)
        : this(new CommissionsController(api ?? throw new ArgumentNullException(nameof(api))), commission)
    {
    }

    public MarkCommissionPaidDialog(CommissionsController controller, AgentCommissionDto commission)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _commission = commission ?? throw new ArgumentNullException(nameof(commission));

        Text = $"Mark Commission Paid — {commission.CommissionCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 500, minClientWidthLogical: 420);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.Clear(Theme.Ivory);
            TextDraw.Draw(g, $"Mark {commission.CommissionCode} as Paid", Theme.GetFont(ThemeFont.CardTitle, this),
                new Rectangle(0, this.Px(2), _headerCard.Width, this.Px(26)), Theme.BrandNavy);
            TextDraw.Draw(g, "Paid records become terminal and immutable for audit compliance.", Theme.GetFont(ThemeFont.Small, this),
                new Rectangle(0, this.Px(30), _headerCard.Width, this.Px(20)), Theme.TextSecondary);
        };

        _lblSummary = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
            Text = $"Agent: {commission.CreditedAgentFullName ?? commission.CreditedAgentUserId}  •  Commission: {Formatters.CurrencyExact(commission.CommissionAmount)}\r\nDeal: {commission.OpportunityCode}  •  Basis: {Formatters.CurrencyExact(commission.BasisAmount)} @ {commission.AppliedRatePercent:0.##}%\r\nEarned Date: {commission.EarnedDate}",
        };

        _lblPayoutDate = CreateLabel("Payout Date (Required, UTC calendar date)");
        _dtpPayoutDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Value = InputValidation.SafeDateTimeForPicker(DateTime.UtcNow.Date),
        };
        _dtpPayoutDate.ValueChanged += (_, _) => HandlePayoutDetailsChanged();

        _lblPayoutMethod = CreateLabel("Payout Method (Required)");
        _cmbMethod = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbMethod, this);
        foreach (var method in CommissionPayoutMethods.All)
        {
            _cmbMethod.Items.Add(new MethodOption(CommissionPayoutMethods.ToDisplayLabel(method), method));
        }
        _cmbMethod.SelectedIndex = 0;
        _cmbMethod.SelectedIndexChanged += (_, _) => HandlePayoutDetailsChanged();

        _lblReference = CreateLabel("Payout Reference (Optional, max 100 chars)");
        _txtReference = new TextBox
        {
            MaxLength = 100,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. BDO-TRF-20261128-001 or Check #1042",
        };
        _txtReference.TextChanged += (_, _) => HandlePayoutDetailsChanged();

        _warningBanner = new Panel
        {
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblWarning = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
        };
        _warningBanner.Controls.Add(_lblWarning);

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "I confirm this commission payout is finalized and understand Paid records cannot be edited or cancelled.",
            Checked = false,
        };
        _chkConfirm.CheckedChanged += (_, _) =>
        {
            if (_syncingConfirmation)
            {
                return;
            }

            _confirmState.SetConfirmed(_chkConfirm.Checked);
            UpdateActionState();
        };

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(10), this.Px(6), this.Px(10), this.Px(6)),
        };
        _lblError = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = Theme.NegativeDelta };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSubmit = new PrimaryButton { Text = "Confirm Payout", Enabled = false };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _lblSummary,
            _lblPayoutDate,
            _dtpPayoutDate,
            _lblPayoutMethod,
            _cmbMethod,
            _lblReference,
            _txtReference,
            _warningBanner,
            _chkConfirm,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_dtpPayoutDate, _cmbMethod, _txtReference, _chkConfirm);

        if (!IsPayoutEligible(out string? blockReason))
        {
            ShowError(blockReason!);
        }

        _confirmState.Reset(BuildConfirmationFingerprint());
        UpdateWarningBanner(relayout: false);
        UpdateActionState();
        LayoutControls();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        _confirmState.Reset(BuildConfirmationFingerprint());
        SetConfirmationChecked(false);
        UpdateWarningBanner(relayout: false);
        UpdateActionState();
        LayoutControls();
    }

    private Label CreateLabel(string text) => new()
    {
        AutoSize = false,
        BackColor = Theme.Ivory,
        ForeColor = Theme.TextPrimary,
        Text = text,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private void LayoutControls()
    {
        if (_disposed) return;

        int pad = this.Px(20);
        int btnH = this.Px(36);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int w = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int y = pad;

                _headerCard.Bounds = new Rectangle(pad, y, w, this.Px(54));
                y = _headerCard.Bottom + this.Px(8);

                var bodyFont = Theme.GetFont(ThemeFont.Body, this);
                var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                var smallFont = Theme.GetFont(ThemeFont.Small, this);
                _lblSummary.Font = smallFont;
                _lblPayoutDate.Font = labelFont;
                _dtpPayoutDate.Font = bodyFont;
                _lblPayoutMethod.Font = labelFont;
                _cmbMethod.Font = bodyFont;
                _lblReference.Font = labelFont;
                _txtReference.Font = bodyFont;

                int summaryH = LeadDialogHelper.MeasureHeight(this, _lblSummary.Text, smallFont, w - this.Px(22), this.Px(66), 18);
                _lblSummary.Bounds = new Rectangle(pad, y, w, summaryH);
                y = _lblSummary.Bottom + this.Px(12);

                _lblPayoutDate.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblPayoutDate.Bottom + this.Px(4);
                _dtpPayoutDate.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _dtpPayoutDate.Bottom + this.Px(10);

                _lblPayoutMethod.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblPayoutMethod.Bottom + this.Px(4);
                _cmbMethod.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _cmbMethod.Bottom + this.Px(10);

                _lblReference.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblReference.Bottom + this.Px(4);
                _txtReference.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _txtReference.Bottom + this.Px(12);

                _lblWarning.Font = smallFont;
                int warnH = LeadDialogHelper.MeasureHeight(this, _lblWarning.Text, smallFont, w - this.Px(24), this.Px(48), 18);
                _warningBanner.Bounds = new Rectangle(pad, y, w, warnH);
                y = _warningBanner.Bottom + this.Px(10);

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, w - this.Px(28), this.Px(26), 8);
                _chkConfirm.Bounds = new Rectangle(pad, y, w, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    _lblError.Font = smallFont;
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, smallFont, w - this.Px(20), this.Px(36), 10);
                    _errorBanner.Bounds = new Rectangle(pad, y, w, errH);
                    y = _errorBanner.Bottom + this.Px(10);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int w = Math.Max(this.Px(300), footerWidth - pad * 2);
                int subW = GridStyler.MeasureButtonWidth(this, _btnSubmit, 134);
                int canW = GridStyler.MeasureButtonWidth(this, _btnCancel, 94);
                _btnSubmit.Bounds = new Rectangle(pad + w - subW, footerPadY, subW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(8) - canW, footerPadY, canW, btnH);
            });
    }

    private string BuildConfirmationFingerprint() =>
        ActionConfirmationPolicy.BuildMarkCommissionPaidFingerprint(
            _commission.AgentCommissionId,
            DateOnly.FromDateTime(_dtpPayoutDate.Value.Date),
            (_cmbMethod.SelectedItem as MethodOption)?.ApiValue,
            _txtReference.Text);

    private void SetConfirmationChecked(bool isChecked)
    {
        _syncingConfirmation = true;
        try
        {
            _chkConfirm.Checked = isChecked;
        }
        finally
        {
            _syncingConfirmation = false;
        }
    }

    private void HandlePayoutDetailsChanged()
    {
        if (_confirmState.SyncContext(BuildConfirmationFingerprint()))
        {
            SetConfirmationChecked(false);
        }

        UpdateWarningBanner();
        UpdateActionState();
    }

    private void UpdateWarningBanner(bool relayout = true)
    {
        var payoutDate = DateOnly.FromDateTime(_dtpPayoutDate.Value.Date);
        string methodLabel = (_cmbMethod.SelectedItem as MethodOption)?.Label ?? "—";
        string refSuffix = string.IsNullOrWhiteSpace(_txtReference.Text)
            ? string.Empty
            : $" (Ref: {_txtReference.Text.Trim()})";
        string agentText = _commission.CreditedAgentFullName ?? _commission.CreditedAgentUserId;

        string text =
            $"Final payout settlement: {Formatters.CurrencyExact(_commission.CommissionAmount)} to {agentText} on {payoutDate:yyyy-MM-dd} UTC via {methodLabel}{refSuffix}.\r\n" +
            "Marking a commission Paid is permanent and locks the record against edits or cancellation.";

        if (string.Equals(_lblWarning.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _lblWarning.Text = text;
        if (relayout && !_disposed && IsHandleCreated)
        {
            LayoutControls();
        }
    }

    private void UpdateActionState()
    {
        bool eligible = IsPayoutEligible(out _);
        bool hasMethod = _cmbMethod.SelectedItem is MethodOption;
        _dtpPayoutDate.Enabled = !_isSubmitting && eligible;
        _cmbMethod.Enabled = !_isSubmitting && eligible;
        _txtReference.Enabled = !_isSubmitting && eligible;
        _chkConfirm.Enabled = !_isSubmitting && eligible;
        _btnCancel.Enabled = !_isSubmitting;
        _btnSubmit.Enabled = _confirmState.CanProceed(
            eligible,
            _isSubmitting,
            requiresConfirmation: true,
            hasRequiredInputs: hasMethod);
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private bool IsPayoutEligible(out string? reason)
    {
        if (!_controller.IsAdmin)
        {
            reason = "Only Administrators can mark commissions as Paid.";
            return false;
        }

        if (!string.Equals(_commission.Status, AgentCommissionStatuses.Approved, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"Commission '{_commission.CommissionCode}' has status '{_commission.Status}'. Only Approved commissions can be marked Paid.";
            return false;
        }

        reason = null;
        return true;
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting || _disposed) return;

        if (!IsPayoutEligible(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        var payoutDate = DateOnly.FromDateTime(_dtpPayoutDate.Value.Date);
        var utcToday = DateOnly.FromDateTime(DateTime.UtcNow);
        DateOnly? minEarnedDate = DateOnly.TryParseExact(
                _commission.EarnedDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedEarned)
            ? parsedEarned
            : new DateOnly(1900, 1, 1);
        string? minDesc = minEarnedDate == parsedEarned && minEarnedDate != default
            ? $"Earned Date ({parsedEarned:yyyy-MM-dd})"
            : null;

        if (!InputValidation.ValidateDateRange(
                payoutDate,
                minEarnedDate,
                utcToday,
                "Payout Date (UTC)",
                out string? dateError,
                minDescription: minDesc,
                maxDescription: $"today ({utcToday:yyyy-MM-dd} UTC)"))
        {
            errors.Add($"• {dateError}");
            _validation.MarkInvalid(_dtpPayoutDate);
        }

        var method = (_cmbMethod.SelectedItem as MethodOption)?.ApiValue;
        if (string.IsNullOrWhiteSpace(method))
        {
            errors.Add("• Payout Method is required.");
            _validation.MarkInvalid(_cmbMethod);
        }

        if (!InputValidation.ValidateOptionalText(_txtReference.Text, "Payout Reference", 100, out string? payoutReference, out string? refError))
        {
            errors.Add($"• {refError}");
            _validation.MarkInvalid(_txtReference);
        }

        if (!_chkConfirm.Checked)
        {
            errors.Add("• Confirm the final commission payout checkbox before continuing.");
            _validation.MarkInvalid(_chkConfirm);
        }

        if (errors.Count > 0 || string.IsNullOrWhiteSpace(method))
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
        }
        _isSubmitting = true;
        UpdateActionState();

        try
        {
            var result = await _controller.MarkCommissionPaidAsync(_commission.AgentCommissionId, new MarkCommissionPaidRequestDto
            {
                PayoutDate = payoutDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                PayoutMethod = method,
                PayoutReference = payoutReference,
            }, _dialogCts.Token);

            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                CloseProgrammatically(DialogResult.Cancel);
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                UpdatedCommission = result.Data;
                CloseProgrammatically(DialogResult.OK);
                return;
            }

            if (result.ApiError is not null)
            {
                _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["PayoutDate"] = _dtpPayoutDate,
                    ["PayoutMethod"] = _cmbMethod,
                    ["PayoutReference"] = _txtReference,
                });
            }

            ShowError(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("marking the commission as Paid"));
        }
        finally
        {
            _isSubmitting = false;
            if (!_disposed && !_isClosingProgrammatically)
            {
                UpdateActionState();
                LayoutControls();
            }
        }
    }

    private void CloseProgrammatically(DialogResult result)
    {
        if (_disposed)
        {
            return;
        }

        _isClosingProgrammatically = true;
        _isSubmitting = false;
        DialogResult = result;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isSubmitting && !_isClosingProgrammatically && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }

        if (!e.Cancel && !_disposed)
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

/// <summary>
/// Admin modal for cancelling a Pending or Approved commission with a mandatory audit reason.
/// </summary>
public sealed class CancelCommissionDialog : Form
{
    private readonly CommissionsController _controller;
    private readonly AgentCommissionDto _commission;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Label _lblSummary;
    private readonly Panel _warningBanner;
    private readonly Label _lblWarning;
    private readonly Label _lblReason;
    private readonly TextBox _txtReason;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly SecondaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private bool _isSubmitting;
    private bool _isClosingProgrammatically;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AgentCommissionDto? UpdatedCommission { get; private set; }

    public CancelCommissionDialog(CrmApiClient api, AgentCommissionDto commission)
        : this(new CommissionsController(api ?? throw new ArgumentNullException(nameof(api))), commission)
    {
    }

    public CancelCommissionDialog(CommissionsController controller, AgentCommissionDto commission)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _commission = commission ?? throw new ArgumentNullException(nameof(commission));

        Text = $"Cancel Commission — {commission.CommissionCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 500, minClientWidthLogical: 420);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.Clear(Theme.Ivory);
            TextDraw.Draw(g, $"Cancel Commission {commission.CommissionCode}", Theme.GetFont(ThemeFont.CardTitle, this),
                new Rectangle(0, this.Px(2), _headerCard.Width, this.Px(26)), Theme.BrandNavy);
            TextDraw.Draw(g, $"Agent: {commission.CreditedAgentFullName ?? commission.CreditedAgentUserId}  •  Amount: {Formatters.CurrencyExact(commission.CommissionAmount)}",
                Theme.GetFont(ThemeFont.Small, this), new Rectangle(0, this.Px(30), _headerCard.Width, this.Px(20)), Theme.TextSecondary);
        };

        _lblSummary = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
            Text = $"Status: {commission.Status}  •  Agent: {commission.CreditedAgentFullName ?? commission.CreditedAgentUserId}\r\nCommission: {Formatters.CurrencyExact(commission.CommissionAmount)}  •  Deal: {commission.OpportunityCode}  •  Basis: {Formatters.CurrencyExact(commission.BasisAmount)} @ {commission.AppliedRatePercent:0.##}%",
        };

        _warningBanner = new Panel
        {
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblWarning = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            Text = "Cancelling marks this commission record as Cancelled permanently (audit trail is preserved). Paid commissions cannot be cancelled.",
        };
        _warningBanner.Controls.Add(_lblWarning);

        _lblReason = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "Cancellation Reason (Required)",
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _txtReason = new TextBox
        {
            MaxLength = 500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Enter reason for cancelling this commission...",
        };
        _txtReason.TextChanged += (_, _) => UpdateActionState();

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "I confirm permanently cancelling this commission record.",
            Checked = false,
        };
        _chkConfirm.CheckedChanged += (_, _) =>
        {
            _confirmState.SetConfirmed(_chkConfirm.Checked);
            UpdateActionState();
        };

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(10), this.Px(6), this.Px(10), this.Px(6)),
        };
        _lblError = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = Theme.NegativeDelta };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton { Text = "Back" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSubmit = new SecondaryButton { Text = "Confirm Cancellation", Danger = true, Enabled = false };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _lblSummary,
            _warningBanner,
            _lblReason,
            _txtReason,
            _chkConfirm,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtReason, _chkConfirm);

        if (!IsCancellationEligible(out string? blockReason))
        {
            ShowError(blockReason!);
        }

        _confirmState.Reset();
        UpdateActionState();
        LayoutControls();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        _confirmState.Reset();
        _chkConfirm.Checked = false;
        UpdateActionState();
    }

    private void LayoutControls()
    {
        if (_disposed) return;

        int pad = this.Px(20);
        int btnH = this.Px(36);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int w = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int y = pad;

                _headerCard.Bounds = new Rectangle(pad, y, w, this.Px(54));
                y = _headerCard.Bottom + this.Px(8);

                var smallFont = Theme.GetFont(ThemeFont.Small, this);
                _lblSummary.Font = smallFont;
                int summaryH = LeadDialogHelper.MeasureHeight(this, _lblSummary.Text, smallFont, w - this.Px(22), this.Px(54), 16);
                _lblSummary.Bounds = new Rectangle(pad, y, w, summaryH);
                y = _lblSummary.Bottom + this.Px(10);

                _lblWarning.Font = smallFont;
                int warnH = LeadDialogHelper.MeasureHeight(this, _lblWarning.Text, smallFont, w - this.Px(24), this.Px(46), 12);
                _warningBanner.Bounds = new Rectangle(pad, y, w, warnH);
                y = _warningBanner.Bottom + this.Px(12);

                _lblReason.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _txtReason.Font = Theme.GetFont(ThemeFont.Body, this);
                _lblReason.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblReason.Bottom + this.Px(4);
                _txtReason.Bounds = new Rectangle(pad, y, w, this.Px(90));
                y = _txtReason.Bottom + this.Px(12);

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, w - this.Px(28), this.Px(26), 8);
                _chkConfirm.Bounds = new Rectangle(pad, y, w, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    _lblError.Font = smallFont;
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, smallFont, w - this.Px(20), this.Px(36), 10);
                    _errorBanner.Bounds = new Rectangle(pad, y, w, errH);
                    y = _errorBanner.Bottom + this.Px(10);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int w = Math.Max(this.Px(300), footerWidth - pad * 2);
                int subW = GridStyler.MeasureButtonWidth(this, _btnSubmit, 152);
                int canW = GridStyler.MeasureButtonWidth(this, _btnCancel, 86);
                _btnSubmit.Bounds = new Rectangle(pad + w - subW, footerPadY, subW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(8) - canW, footerPadY, canW, btnH);
            });
    }

    private void UpdateActionState()
    {
        bool eligible = IsCancellationEligible(out _);
        bool hasReason = !string.IsNullOrWhiteSpace(_txtReason.Text);
        _txtReason.Enabled = !_isSubmitting && eligible;
        _chkConfirm.Enabled = !_isSubmitting && eligible;
        _btnCancel.Enabled = !_isSubmitting;
        _btnSubmit.Enabled = _confirmState.CanProceed(
            eligible,
            _isSubmitting,
            requiresConfirmation: true,
            hasRequiredInputs: hasReason);
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private bool IsCancellationEligible(out string? reason)
    {
        if (!_controller.IsAdmin)
        {
            reason = "Only Administrators can cancel commissions.";
            return false;
        }

        bool validStatus = string.Equals(_commission.Status, AgentCommissionStatuses.Pending, StringComparison.OrdinalIgnoreCase)
                           || string.Equals(_commission.Status, AgentCommissionStatuses.Approved, StringComparison.OrdinalIgnoreCase);
        if (!validStatus)
        {
            reason = $"Commission '{_commission.CommissionCode}' has status '{_commission.Status}'. Only Pending or Approved commissions can be cancelled.";
            return false;
        }

        reason = null;
        return true;
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting || _disposed) return;

        if (!IsCancellationEligible(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();
        if (!InputValidation.ValidateRequiredText(_txtReason.Text, "Cancellation Reason", 500, out string reason, out string? reasonError, allowMultiline: true))
        {
            errors.Add($"• {reasonError}");
            _validation.MarkInvalid(_txtReason);
        }

        if (!_chkConfirm.Checked)
        {
            errors.Add("• Confirm the permanent cancellation checkbox before continuing.");
            _validation.MarkInvalid(_chkConfirm);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
        }
        _isSubmitting = true;
        UpdateActionState();

        try
        {
            var result = await _controller.CancelCommissionAsync(
                _commission.AgentCommissionId,
                new CancelCommissionRequestDto { Reason = reason },
                _dialogCts.Token);

            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                CloseProgrammatically(DialogResult.Cancel);
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                UpdatedCommission = result.Data;
                CloseProgrammatically(DialogResult.OK);
                return;
            }

            if (result.ApiError is not null)
            {
                _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Reason"] = _txtReason,
                });
            }

            ShowError(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("cancelling the commission"));
        }
        finally
        {
            _isSubmitting = false;
            if (!_disposed && !_isClosingProgrammatically)
            {
                UpdateActionState();
                LayoutControls();
            }
        }
    }

    private void CloseProgrammatically(DialogResult result)
    {
        if (_disposed)
        {
            return;
        }

        _isClosingProgrammatically = true;
        _isSubmitting = false;
        DialogResult = result;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isSubmitting && !_isClosingProgrammatically && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }

        if (!e.Cancel && !_disposed)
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

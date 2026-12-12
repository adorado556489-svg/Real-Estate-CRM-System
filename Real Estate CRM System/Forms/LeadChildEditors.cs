using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

internal static class UtcDateHelper
{
    public static DateTime FromUtcToLocal(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

        DateTime local = utc.ToLocalTime();
        if (local < DateTimePicker.MinimumDateTime) return DateTimePicker.MinimumDateTime;
        if (local > DateTimePicker.MaximumDateTime) return DateTimePicker.MaximumDateTime;
        return local;
    }

    public static bool ValidateNonFutureUtc(DateTime pickerLocalValue, out DateTime utcResult)
    {
        DateTime utc = DateTime.SpecifyKind(pickerLocalValue, DateTimeKind.Local).ToUniversalTime();
        DateTime now = DateTime.UtcNow;

        if (utc > now.AddSeconds(5))
        {
            utcResult = default;
            return false;
        }

        utcResult = utc > now ? now : utc;
        return true;
    }

    public static DateTime ToUtc(DateTime pickerLocalValue) =>
        DateTime.SpecifyKind(pickerLocalValue, DateTimeKind.Local).ToUniversalTime();

    public static DateTime StripSeconds(DateTime localValue) =>
        new(localValue.Year, localValue.Month, localValue.Day, localValue.Hour, localValue.Minute, 0, localValue.Kind == DateTimeKind.Unspecified ? DateTimeKind.Local : localValue.Kind);

    public static DateTimeOffset ToUtcOffset(DateTime pickerLocalValue) =>
        new(ToUtc(pickerLocalValue), TimeSpan.Zero);
}

// ===========================================================================
// 1. Buyer Inquiry Editor (Buyer Leads only; Agent only)
// ===========================================================================
public sealed class BuyerInquiryEditorDialog : Form
{
    private static readonly string[] PropertyTypes =
    [
        "",
        "Condominium",
        "House & Lot",
        "Townhouse",
        "Commercial",
        "Lot Only",
        "Apartment",
    ];

    private sealed record PropertyChoice(int? PropertyId, string Label, bool IsEligible = true)
    {
        public override string ToString() => Label;
    }

    private readonly LeadsController _controller;
    private readonly int _leadId;
    private readonly BuyerInquiryDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCode;
    private readonly ComboBox _cmbProperty;
    private readonly ComboBox _cmbPreferredType;
    private readonly TextBox _txtPreferredLocation;
    private readonly CheckBox _chkMinBudget;
    private readonly NumericUpDown _numMinBudget;
    private readonly CheckBox _chkMaxBudget;
    private readonly NumericUpDown _numMaxBudget;
    private readonly DateTimePicker _dtpInquiryDate;
    private readonly TextBox _txtMessage;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BuyerInquiryDto? SavedInquiry { get; private set; }

    public BuyerInquiryEditorDialog(
        CrmApiClient api,
        int leadId,
        IReadOnlyList<PropertyDto> availableProperties,
        BuyerInquiryDto? existing = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            leadId,
            availableProperties,
            existing)
    {
    }

    public BuyerInquiryEditorDialog(
        LeadsController controller,
        int leadId,
        IReadOnlyList<PropertyDto> availableProperties,
        BuyerInquiryDto? existing = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        ArgumentNullException.ThrowIfNull(availableProperties);
        _leadId = leadId;
        _existing = existing;

        string existingCode = string.IsNullOrWhiteSpace(existing?.InquiryCode)
            ? $"#{existing?.BuyerInquiryId}"
            : existing!.InquiryCode;

        Text = existing is null ? "Add Buyer Inquiry" : $"Edit Buyer Inquiry — {existingCode}";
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
            Text = isCreate ? "Automatically generated by the system." : existingCode,
        };

        var eligibleProperties = availableProperties
            .Where(p =>
                p.IsActive &&
                (string.Equals(p.ListingStatus, PropertyListingStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(p.ListingStatus, PropertyListingStatuses.Published, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        _cmbProperty = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbProperty.Items.Add(new PropertyChoice(null, "(No specific property linked)"));
        int selectedPropIndex = 0;
        for (int i = 0; i < eligibleProperties.Count; i++)
        {
            var p = eligibleProperties[i];
            int idx = _cmbProperty.Items.Add(new PropertyChoice(
                p.PropertyId,
                $"{p.PropertyCode} — {p.PropertyName} ({PropertyListingStatuses.ToDisplayLabel(p.ListingStatus)})"));
            if (existing?.PropertyId == p.PropertyId)
            {
                selectedPropIndex = idx;
            }
        }

        if (existing?.PropertyId is int orphanId && selectedPropIndex == 0)
        {
            int idx = _cmbProperty.Items.Add(new PropertyChoice(orphanId, $"Property #{orphanId} (not currently Approved/Published)", IsEligible: false));
            selectedPropIndex = idx;
        }

        _cmbProperty.SelectedIndex = selectedPropIndex;
        GridStyler.ConfigureAutoDropDownWidth(_cmbProperty, this);

        _cmbPreferredType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbPreferredType, this);
        _cmbPreferredType.Items.AddRange(PropertyTypes);
        _cmbPreferredType.Text = existing?.PreferredPropertyType ?? string.Empty;

        _txtPreferredLocation = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PreferredLocation ?? string.Empty,
        };

        _chkMinBudget = new CheckBox
        {
            Text = "Min Budget (₱)",
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.Ivory,
            AutoSize = true,
            Checked = existing?.MinBudget.HasValue ?? false,
        };
        _numMinBudget = new NumericUpDown
        {
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Minimum = 0m,
            Maximum = InputValidation.MaxMoneyDecimal18_2,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Enabled = _chkMinBudget.Checked,
            Value = existing?.MinBudget is decimal min ? Math.Clamp(min, 0m, InputValidation.MaxMoneyDecimal18_2) : 1_000_000m,
        };
        UiAlignment.ApplyNumeric(_numMinBudget);
        _chkMinBudget.CheckedChanged += (_, _) => _numMinBudget.Enabled = _chkMinBudget.Checked;

        _chkMaxBudget = new CheckBox
        {
            Text = "Max Budget (₱)",
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.Ivory,
            AutoSize = true,
            Checked = existing?.MaxBudget.HasValue ?? false,
        };
        _numMaxBudget = new NumericUpDown
        {
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Minimum = 0m,
            Maximum = InputValidation.MaxMoneyDecimal18_2,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Enabled = _chkMaxBudget.Checked,
            Value = existing?.MaxBudget is decimal max ? Math.Clamp(max, 0m, InputValidation.MaxMoneyDecimal18_2) : 5_000_000m,
        };
        UiAlignment.ApplyNumeric(_numMaxBudget);
        _chkMaxBudget.CheckedChanged += (_, _) => _numMaxBudget.Enabled = _chkMaxBudget.Checked;

        _dtpInquiryDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = existing is not null ? UtcDateHelper.FromUtcToLocal(existing.InquiryDate) : DateTime.Now,
        };

        _txtMessage = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Message ?? string.Empty,
        };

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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Inquiry" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtCode,
            _cmbProperty,
            _cmbPreferredType,
            _txtPreferredLocation,
            _chkMinBudget,
            _numMinBudget,
            _chkMaxBudget,
            _numMaxBudget,
            _dtpInquiryDate,
            _txtMessage,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbProperty, _cmbPreferredType, _txtPreferredLocation, _chkMinBudget, _numMinBudget, _chkMaxBudget, _numMaxBudget, _dtpInquiryDate, _txtMessage);

        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string existingCodeDisplay = string.IsNullOrWhiteSpace(_existing?.InquiryCode)
            ? $"#{_existing?.BuyerInquiryId}"
            : _existing!.InquiryCode;

        TextDraw.Draw(g, _existing is null ? "New Buyer Inquiry" : $"Edit Buyer Inquiry {existingCodeDisplay}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(g, "Inquiry Code", lblFont, new Rectangle(_txtCode.Left, _txtCode.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Linked Property (Approved/Published)", lblFont, new Rectangle(_cmbProperty.Left, _cmbProperty.Top - this.Px(19), _cmbProperty.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Inquiry Date (not future) *", lblFont, new Rectangle(_dtpInquiryDate.Left, _dtpInquiryDate.Top - this.Px(19), _dtpInquiryDate.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Preferred Property Type", lblFont, new Rectangle(_cmbPreferredType.Left, _cmbPreferredType.Top - this.Px(19), _cmbPreferredType.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Preferred Location", lblFont, new Rectangle(_txtPreferredLocation.Left, _txtPreferredLocation.Top - this.Px(19), _txtPreferredLocation.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Inquiry Message / Requirements", lblFont, new Rectangle(_txtMessage.Left, _txtMessage.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 146);
        int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;

                int y = this.Px(68);
                _txtCode.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _cmbProperty.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _dtpInquiryDate.Bounds = new Rectangle(_cmbProperty.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _cmbPreferredType.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtPreferredLocation.Bounds = new Rectangle(_cmbPreferredType.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(40);
                _chkMinBudget.Location = new Point(pad, y);
                _chkMaxBudget.Location = new Point(pad + halfW + gap, y);

                y += this.Px(22);
                _numMinBudget.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _numMaxBudget.Bounds = new Rectangle(pad + halfW + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtMessage.Bounds = new Rectangle(pad, y, width, this.Px(74));

                y = _txtMessage.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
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

        if (!_controller.IsAgent)
        {
            ShowError("Only Agents can create or modify buyer inquiries.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        PropertyChoice? selectedProp = _cmbProperty.SelectedItem as PropertyChoice;
        int? propertyId = selectedProp?.PropertyId;
        if (selectedProp is { IsEligible: false })
        {
            errors.Add("• The linked property is no longer Approved or Published. Select an eligible property or '(No specific property linked)'.");
            _validation.MarkInvalid(_cmbProperty);
        }

        if (!InputValidation.ValidateOptionalText(_cmbPreferredType.Text, "Preferred Property Type", 50, out string? preferredType, out string? typeErr))
        {
            errors.Add($"• {typeErr}");
            _validation.MarkInvalid(_cmbPreferredType);
        }

        if (!InputValidation.ValidateOptionalText(_txtPreferredLocation.Text, "Preferred Location", 200, out string? preferredLocation, out string? locErr))
        {
            errors.Add($"• {locErr}");
            _validation.MarkInvalid(_txtPreferredLocation);
        }

        decimal? minBudget = null;
        bool minValid = true;
        if (_chkMinBudget.Checked)
        {
            if (FieldValidationFeedback.ValidateNumericUpDownMoney(_numMinBudget, "Minimum Budget", out decimal minVal, out string? minErr))
            {
                minBudget = minVal;
            }
            else
            {
                errors.Add($"• {minErr}");
                _validation.MarkInvalid(_numMinBudget);
                minValid = false;
            }
        }

        decimal? maxBudget = null;
        bool maxValid = true;
        if (_chkMaxBudget.Checked)
        {
            if (FieldValidationFeedback.ValidateNumericUpDownMoney(_numMaxBudget, "Maximum Budget", out decimal maxVal, out string? maxErr))
            {
                maxBudget = maxVal;
            }
            else
            {
                errors.Add($"• {maxErr}");
                _validation.MarkInvalid(_numMaxBudget);
                maxValid = false;
            }
        }

        if (minBudget.HasValue && maxBudget.HasValue && minValid && maxValid && minBudget.Value > maxBudget.Value)
        {
            errors.Add("• Minimum Budget cannot exceed Maximum Budget.");
            _validation.MarkInvalid(_numMinBudget);
            _validation.MarkInvalid(_numMaxBudget);
        }

        if (!InputValidation.ValidateOptionalText(_txtMessage.Text, "Inquiry Message", 1000, out string? message, out string? msgErr, allowMultiline: true))
        {
            errors.Add($"• {msgErr}");
            _validation.MarkInvalid(_txtMessage);
        }

        if (!propertyId.HasValue &&
            preferredType is null &&
            preferredLocation is null &&
            !minBudget.HasValue &&
            !maxBudget.HasValue &&
            message is null)
        {
            errors.Add("• Provide at least one detail (Linked Property, Preferred Type, Location, Budget, or Message).");
            _validation.MarkInvalid(_cmbPreferredType);
        }

        if (!InputValidation.ValidateNonFutureUtc(_dtpInquiryDate.Value, "Inquiry Date", out DateTime inquiryDateUtc, out string? dateErr))
        {
            errors.Add($"• {dateErr}");
            _validation.MarkInvalid(_dtpInquiryDate);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        var dto = new SaveBuyerInquiryDto
        {
            PropertyId = propertyId,
            PreferredPropertyType = preferredType,
            PreferredLocation = preferredLocation,
            MinBudget = minBudget,
            MaxBudget = maxBudget,
            Message = message,
            InquiryDate = inquiryDateUtc,
        };

        _isSaving = true;
        SetInputsEnabled(false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedInquiry = _existing is null
                ? await _controller.CreateInquiryAsync(_leadId, dto, _dialogCts.Token)
                : await _controller.UpdateInquiryAsync(_leadId, _existing.BuyerInquiryId, dto, _dialogCts.Token);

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
                    ["PropertyId"] = _cmbProperty,
                    ["PreferredPropertyType"] = _cmbPreferredType,
                    ["PreferredLocation"] = _txtPreferredLocation,
                    ["MinBudget"] = _numMinBudget,
                    ["MaxBudget"] = _numMaxBudget,
                    ["InquiryDate"] = _dtpInquiryDate,
                    ["Message"] = _txtMessage,
                });
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("saving this buyer inquiry"));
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
        _cmbProperty.Enabled = enabled;
        _cmbPreferredType.Enabled = enabled;
        _txtPreferredLocation.Enabled = enabled;
        _chkMinBudget.Enabled = enabled;
        _numMinBudget.Enabled = enabled && _chkMinBudget.Checked;
        _chkMaxBudget.Enabled = enabled;
        _numMaxBudget.Enabled = enabled && _chkMaxBudget.Checked;
        _dtpInquiryDate.Enabled = enabled;
        _txtMessage.Enabled = enabled;
        _btnSave.Enabled = enabled;
        _btnCancel.Enabled = enabled;
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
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

// ===========================================================================
// 2. Property Submission Editor (Seller Leads only; Agent only; Pending only)
// ===========================================================================
public sealed class PropertySubmissionEditorDialog : Form
{
    private static readonly string[] PropertyTypes = ["Condominium", "House & Lot", "Townhouse", "Commercial", "Lot Only", "Apartment"];

    private readonly LeadsController _controller;
    private readonly int _leadId;
    private readonly PropertySubmissionDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCode;
    private readonly TextBox _txtName;
    private readonly ComboBox _cmbType;
    private readonly NumericUpDown _numAskingPrice;
    private readonly DateTimePicker _dtpSubmittedAt;
    private readonly TextBox _txtAddress;
    private readonly TextBox _txtDescription;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertySubmissionDto? SavedSubmission { get; private set; }

    public PropertySubmissionEditorDialog(CrmApiClient api, int leadId, PropertySubmissionDto? existing = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            leadId,
            existing)
    {
    }

    public PropertySubmissionEditorDialog(LeadsController controller, int leadId, PropertySubmissionDto? existing = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _leadId = leadId;
        _existing = existing;

        string existingCode = string.IsNullOrWhiteSpace(existing?.SubmissionCode)
            ? $"#{existing?.PropertySubmissionId}"
            : existing!.SubmissionCode;

        Text = existing is null ? "Add Property Submission" : $"Edit Submission — {existingCode}";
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
            Text = isCreate ? "Automatically generated by the system." : existingCode,
        };

        _txtName = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PropertyName ?? string.Empty,
        };

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbType.Items.AddRange(PropertyTypes);
        _cmbType.Text = existing?.PropertyType ?? "House & Lot";
        GridStyler.ConfigureAutoDropDownWidth(_cmbType, this);

        _numAskingPrice = new NumericUpDown
        {
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Minimum = 0m,
            Maximum = InputValidation.MaxMoneyDecimal18_2,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Value = existing is not null ? Math.Clamp(existing.AskingPrice, 0m, InputValidation.MaxMoneyDecimal18_2) : 2_500_000m,
        };
        UiAlignment.ApplyNumeric(_numAskingPrice);

        _dtpSubmittedAt = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = existing is not null ? UtcDateHelper.FromUtcToLocal(existing.SubmittedAt) : DateTime.Now,
        };

        _txtAddress = new TextBox
        {
            MaxLength = 300,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Address ?? string.Empty,
        };

        _txtDescription = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Description ?? string.Empty,
        };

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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Submission" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange([_txtCode, _txtName, _cmbType, _numAskingPrice, _dtpSubmittedAt, _txtAddress, _txtDescription, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtName, _cmbType, _numAskingPrice, _dtpSubmittedAt, _txtAddress, _txtDescription);

        if (existing is not null && !PropertySubmissionStatuses.IsPending(existing.Status))
        {
            SetInputsEnabled(false, allowCancel: true);
            _lblError.Text = $"Submissions with status '{existing.Status}' are read-only and cannot be edited.";
            _errorBanner.Visible = true;
        }

        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string existingCodeDisplay = string.IsNullOrWhiteSpace(_existing?.SubmissionCode)
            ? $"#{_existing?.PropertySubmissionId}"
            : _existing!.SubmissionCode;

        TextDraw.Draw(g, _existing is null ? "New Seller Property Submission" : $"Edit Submission {existingCodeDisplay}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string statusNote = _existing is null
            ? "Status: Pending (new submissions always start Pending; finalize via Accept / Reject on the Leads screen)."
            : $"Status: {_existing.Status} (editable only while Pending; finalize via Accept / Reject on the Leads screen).";

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        int statusNoteH = Math.Max(this.Px(18), TextDraw.MeasureWrapped(statusNote, smallFont, width).Height + this.Px(4));
        TextDraw.Draw(
            g,
            statusNote,
            smallFont,
            new Rectangle(pad, this.Px(44), width, statusNoteH),
            Theme.TextSecondary,
            TextDraw.WordWrapLeft);

        TextDraw.Draw(g, "Submission Code", lblFont, new Rectangle(_txtCode.Left, _txtCode.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Property Name *", lblFont, new Rectangle(_txtName.Left, _txtName.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Property Type *", lblFont, new Rectangle(_cmbType.Left, _cmbType.Top - this.Px(19), _cmbType.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Submitted At (not future) *", lblFont, new Rectangle(_dtpSubmittedAt.Left, _dtpSubmittedAt.Top - this.Px(19), _dtpSubmittedAt.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Asking Price (₱ PHP) *", lblFont, new Rectangle(_numAskingPrice.Left, _numAskingPrice.Top - this.Px(19), _numAskingPrice.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Address *", lblFont, new Rectangle(_txtAddress.Left, _txtAddress.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Description (Optional)", lblFont, new Rectangle(_txtDescription.Left, _txtDescription.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 154);
        int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;
                string statusNote = _existing is null
                    ? "Status: Pending (new submissions always start Pending; finalize via Accept / Reject on the Leads screen)."
                    : $"Status: {_existing.Status} (editable only while Pending; finalize via Accept / Reject on the Leads screen).";
                int statusNoteH = Math.Max(this.Px(18), TextDraw.MeasureWrapped(statusNote, Theme.GetFont(ThemeFont.Small, this), width).Height + this.Px(4));

                int y = this.Px(44) + statusNoteH + this.Px(26);
                _txtCode.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _txtName.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _cmbType.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _dtpSubmittedAt.Bounds = new Rectangle(_cmbType.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _numAskingPrice.Bounds = new Rectangle(pad, y, halfW, this.Px(30));

                y += this.Px(56);
                _txtAddress.Bounds = new Rectangle(pad, y, width, this.Px(54));

                y += this.Px(82);
                _txtDescription.Bounds = new Rectangle(pad, y, width, this.Px(74));

                y = _txtDescription.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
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

        if (!_controller.IsAgent)
        {
            ShowError("Only Agents can create or modify property submissions.");
            return;
        }

        if (_existing is not null && !PropertySubmissionStatuses.IsPending(_existing.Status))
        {
            ShowError($"Submissions with status '{_existing.Status}' cannot be edited.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        if (!InputValidation.ValidateRequiredText(_txtName.Text, "Property Name", 200, out string propertyName, out string? nameErr))
        {
            errors.Add($"• {nameErr}");
            _validation.MarkInvalid(_txtName);
        }

        if (!InputValidation.ValidateRequiredText(_cmbType.Text, "Property Type", 50, out string propertyType, out string? typeErr))
        {
            errors.Add($"• {typeErr}");
            _validation.MarkInvalid(_cmbType);
        }

        if (!InputValidation.ValidateRequiredText(_txtAddress.Text, "Address", 300, out string address, out string? addrErr, allowMultiline: true))
        {
            errors.Add($"• {addrErr}");
            _validation.MarkInvalid(_txtAddress);
        }

        if (!FieldValidationFeedback.ValidateNumericUpDownMoney(_numAskingPrice, "Asking Price", out decimal askingPrice, out string? priceErr))
        {
            errors.Add($"• {priceErr}");
            _validation.MarkInvalid(_numAskingPrice);
        }

        if (!InputValidation.ValidateOptionalText(_txtDescription.Text, "Description", 1000, out string? description, out string? descErr, allowMultiline: true))
        {
            errors.Add($"• {descErr}");
            _validation.MarkInvalid(_txtDescription);
        }

        if (!InputValidation.ValidateNonFutureUtc(_dtpSubmittedAt.Value, "Submitted Date", out DateTime submittedAtUtc, out string? dateErr))
        {
            errors.Add($"• {dateErr}");
            _validation.MarkInvalid(_dtpSubmittedAt);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        var dto = new SavePropertySubmissionDto
        {
            PropertyName = propertyName,
            PropertyType = propertyType,
            Address = address,
            AskingPrice = askingPrice,
            Status = PropertySubmissionStatuses.Pending,
            Description = description,
            SubmittedAt = submittedAtUtc,
        };

        _isSaving = true;
        SetInputsEnabled(false, allowCancel: false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedSubmission = _existing is null
                ? await _controller.CreateSubmissionAsync(_leadId, dto, _dialogCts.Token)
                : await _controller.UpdateSubmissionAsync(_leadId, _existing.PropertySubmissionId, dto, _dialogCts.Token);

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
                    ["PropertyName"] = _txtName,
                    ["PropertyType"] = _cmbType,
                    ["AskingPrice"] = _numAskingPrice,
                    ["SubmittedAt"] = _dtpSubmittedAt,
                    ["Address"] = _txtAddress,
                    ["Description"] = _txtDescription,
                });
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("saving this property submission"));
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                bool editable = _existing is null || PropertySubmissionStatuses.IsPending(_existing.Status);
                SetInputsEnabled(editable, allowCancel: true);
            }
        }
    }

    private void SetInputsEnabled(bool enabled, bool allowCancel)
    {
        _txtName.Enabled = enabled;
        _cmbType.Enabled = enabled;
        _numAskingPrice.Enabled = enabled;
        _dtpSubmittedAt.Enabled = enabled;
        _txtAddress.Enabled = enabled;
        _txtDescription.Enabled = enabled;
        _btnSave.Enabled = enabled;
        _btnCancel.Enabled = allowCancel;
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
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

// ===========================================================================
// 3. Customer Interaction Editor (Buyer & Seller Leads; Agent only)
// ===========================================================================
public sealed class CustomerInteractionEditorDialog : Form
{
    private sealed record InteractionTypeChoice(string DisplayLabel, string ApiValue)
    {
        public override string ToString() => DisplayLabel;
    }

    private readonly LeadsController _controller;
    private readonly int _leadId;
    private readonly CustomerInteractionDto? _existing;
    private readonly string _recordedByCaption;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox _cmbType;
    private readonly DateTimePicker _dtpDate;
    private readonly TextBox _txtSubject;
    private readonly TextBox _txtOutcome;
    private readonly TextBox _txtNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerInteractionDto? SavedInteraction { get; private set; }

    public CustomerInteractionEditorDialog(
        CrmApiClient api,
        int leadId,
        CustomerInteractionDto? existing = null,
        string? recordedByDisplayLabel = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            leadId,
            existing,
            recordedByDisplayLabel)
    {
    }

    public CustomerInteractionEditorDialog(
        LeadsController controller,
        int leadId,
        CustomerInteractionDto? existing = null,
        string? recordedByDisplayLabel = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _leadId = leadId;
        _existing = existing;
        _recordedByCaption = existing is null
            ? "Recorded by: Your authenticated Agent account (set automatically by server)."
            : $"Recorded by: {(!string.IsNullOrWhiteSpace(recordedByDisplayLabel) ? recordedByDisplayLabel.Trim() : "Assigned Agent")} (immutable).";

        Text = existing is null ? "Record Customer Interaction" : $"Edit Interaction #{existing.CustomerInteractionId}";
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

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbType, this);
        foreach (string t in InteractionTypes.All)
        {
            _cmbType.Items.Add(new InteractionTypeChoice(InteractionTypes.ToDisplayLabel(t), t));
        }

        string initialType = existing?.InteractionType ?? InteractionTypes.Call;
        int selectedTypeIndex = 0;
        for (int i = 0; i < _cmbType.Items.Count; i++)
        {
            if (_cmbType.Items[i] is InteractionTypeChoice choice &&
                string.Equals(choice.ApiValue, initialType, StringComparison.OrdinalIgnoreCase))
            {
                selectedTypeIndex = i;
                break;
            }
        }
        _cmbType.SelectedIndex = selectedTypeIndex;

        _dtpDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = existing is not null ? UtcDateHelper.FromUtcToLocal(existing.InteractionDate) : DateTime.Now,
        };

        _txtSubject = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Subject ?? string.Empty,
        };

        _txtOutcome = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Outcome ?? string.Empty,
        };

        _txtNotes = new TextBox
        {
            MaxLength = 2000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Notes ?? string.Empty,
        };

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

        _btnSave = new PrimaryButton { Text = existing is null ? "Record Interaction" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange([_cmbType, _dtpDate, _txtSubject, _txtOutcome, _txtNotes, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbType, _dtpDate, _txtSubject, _txtOutcome, _txtNotes);
        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(g, _existing is null ? "Record Customer Interaction" : $"Edit Interaction #{_existing.CustomerInteractionId}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            _recordedByCaption,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(44), width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(g, "Interaction Type *", lblFont, new Rectangle(_cmbType.Left, _cmbType.Top - this.Px(19), _cmbType.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Interaction Date (not future) *", lblFont, new Rectangle(_dtpDate.Left, _dtpDate.Top - this.Px(19), _dtpDate.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Subject (Optional)", lblFont, new Rectangle(_txtSubject.Left, _txtSubject.Top - this.Px(19), _txtSubject.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Outcome (Optional)", lblFont, new Rectangle(_txtOutcome.Left, _txtOutcome.Top - this.Px(19), _txtOutcome.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Interaction Notes *", lblFont, new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 158);
        int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;

                int y = this.Px(88);
                _cmbType.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _dtpDate.Bounds = new Rectangle(_cmbType.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtSubject.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtOutcome.Bounds = new Rectangle(_txtSubject.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(96));

                y = _txtNotes.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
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

        if (!_controller.IsAgent)
        {
            ShowError("Only Agents can create or modify customer interactions.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        string type = (_cmbType.SelectedItem as InteractionTypeChoice)?.ApiValue ?? string.Empty;
        if (string.IsNullOrWhiteSpace(type) ||
            !InteractionTypes.All.Any(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"• Interaction Type must be one of: {string.Join(", ", InteractionTypes.All)}.");
            _validation.MarkInvalid(_cmbType);
        }

        if (!InputValidation.ValidateOptionalText(_txtSubject.Text, "Subject", 200, out string? subject, out string? subjectErr))
        {
            errors.Add($"• {subjectErr}");
            _validation.MarkInvalid(_txtSubject);
        }

        if (!InputValidation.ValidateOptionalText(_txtOutcome.Text, "Outcome", 200, out string? outcome, out string? outcomeErr))
        {
            errors.Add($"• {outcomeErr}");
            _validation.MarkInvalid(_txtOutcome);
        }

        if (!InputValidation.ValidateRequiredText(_txtNotes.Text, "Interaction Notes", 2000, out string notes, out string? notesErr, allowMultiline: true))
        {
            errors.Add($"• {notesErr}");
            _validation.MarkInvalid(_txtNotes);
        }

        if (!InputValidation.ValidateNonFutureUtc(_dtpDate.Value, "Interaction Date", out DateTime interactionDateUtc, out string? dateErr))
        {
            errors.Add($"• {dateErr}");
            _validation.MarkInvalid(_dtpDate);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        _isSaving = true;
        SetInputsEnabled(false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            if (_existing is null)
            {
                SavedInteraction = await _controller.CreateInteractionAsync(_leadId, new CreateCustomerInteractionDto
                {
                    InteractionType = type,
                    InteractionDate = interactionDateUtc,
                    Subject = subject,
                    Outcome = outcome,
                    Notes = notes,
                }, _dialogCts.Token);
            }
            else
            {
                SavedInteraction = await _controller.UpdateInteractionAsync(_leadId, _existing.CustomerInteractionId, new UpdateCustomerInteractionDto
                {
                    InteractionType = type,
                    InteractionDate = interactionDateUtc,
                    Subject = subject,
                    Outcome = outcome,
                    Notes = notes,
                }, _dialogCts.Token);
            }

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
                    ["InteractionType"] = _cmbType,
                    ["InteractionDate"] = _dtpDate,
                    ["Subject"] = _txtSubject,
                    ["Outcome"] = _txtOutcome,
                    ["Notes"] = _txtNotes,
                });
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("saving this customer interaction"));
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
        _cmbType.Enabled = enabled;
        _dtpDate.Enabled = enabled;
        _txtSubject.Enabled = enabled;
        _txtOutcome.Enabled = enabled;
        _txtNotes.Enabled = enabled;
        _btnSave.Enabled = enabled;
        _btnCancel.Enabled = enabled;
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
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

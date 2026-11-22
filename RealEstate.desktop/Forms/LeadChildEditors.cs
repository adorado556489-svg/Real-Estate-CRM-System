using System.ComponentModel;
using RealEstate.desktop.Controls;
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

    private sealed record PropertyChoice(int? PropertyId, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly int _leadId;
    private readonly BuyerInquiryDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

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

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BuyerInquiryDto? SavedInquiry { get; private set; }

    public BuyerInquiryEditorDialog(
        CrmApiClient api,
        int leadId,
        IReadOnlyList<PropertyDto> availableProperties,
        BuyerInquiryDto? existing = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        ArgumentNullException.ThrowIfNull(availableProperties);
        _leadId = leadId;
        _existing = existing;

        Text = existing is null ? "Add Buyer Inquiry" : $"Edit Inquiry #{existing.BuyerInquiryId}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ClientSize = new Size(this.Px(560), this.Px(540));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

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
            int idx = _cmbProperty.Items.Add(new PropertyChoice(orphanId, $"Property #{orphanId} (not currently Approved/Published)"));
            selectedPropIndex = idx;
        }

        _cmbProperty.SelectedIndex = selectedPropIndex;

        _cmbPreferredType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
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
            Maximum = 999_999_999_999m,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Enabled = _chkMinBudget.Checked,
            Value = existing?.MinBudget is decimal min ? Math.Clamp(min, 0m, 999_999_999_999m) : 1_000_000m,
        };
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
            Maximum = 999_999_999_999m,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Enabled = _chkMaxBudget.Checked,
            Value = existing?.MaxBudget is decimal max ? Math.Clamp(max, 0m, 999_999_999_999m) : 5_000_000m,
        };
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

        Controls.AddRange(
        [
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
            _btnCancel,
            _btnSave,
        ]);

        LayoutControls();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(g, _existing is null ? "New Buyer Inquiry" : $"Edit Buyer Inquiry #{_existing.BuyerInquiryId}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), ClientSize.Width - pad * 2, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(g, "Linked Property (Approved/Published)", lblFont, new Rectangle(_cmbProperty.Left, _cmbProperty.Top - this.Px(19), this.Px(260), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Inquiry Date (not future) *", lblFont, new Rectangle(_dtpInquiryDate.Left, _dtpInquiryDate.Top - this.Px(19), this.Px(220), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Preferred Property Type", lblFont, new Rectangle(_cmbPreferredType.Left, _cmbPreferredType.Top - this.Px(19), this.Px(220), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Preferred Location", lblFont, new Rectangle(_txtPreferredLocation.Left, _txtPreferredLocation.Top - this.Px(19), this.Px(220), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Inquiry Message / Requirements", lblFont, new Rectangle(_txtMessage.Left, _txtMessage.Top - this.Px(19), this.Px(280), this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        int gap = this.Px(12);
        int halfW = (width - gap) / 2;
        int halfLastW = width - halfW - gap;

        int y = this.Px(68);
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

        int btnH = this.Px(38);
        _btnSave.Bounds = new Rectangle(pad + width - this.Px(146), y, this.Px(146), btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - this.Px(102), y, this.Px(102), btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_api.Session.IsAgent)
        {
            ShowError("Only Agents can create or modify buyer inquiries.");
            return;
        }

        int? propertyId = (_cmbProperty.SelectedItem as PropertyChoice)?.PropertyId;
        string? preferredType = string.IsNullOrWhiteSpace(_cmbPreferredType.Text) ? null : _cmbPreferredType.Text.Trim();
        string? preferredLocation = string.IsNullOrWhiteSpace(_txtPreferredLocation.Text) ? null : _txtPreferredLocation.Text.Trim();
        decimal? minBudget = _chkMinBudget.Checked ? _numMinBudget.Value : null;
        decimal? maxBudget = _chkMaxBudget.Checked ? _numMaxBudget.Value : null;
        string? message = string.IsNullOrWhiteSpace(_txtMessage.Text) ? null : _txtMessage.Text.Trim();

        var errors = new List<string>();
        if (preferredType is not null && preferredType.Length > 50)
        {
            errors.Add("• PreferredPropertyType cannot exceed 50 characters.");
        }

        if (preferredLocation is not null && preferredLocation.Length > 200)
        {
            errors.Add("• PreferredLocation cannot exceed 200 characters.");
        }

        if (message is not null && message.Length > 1000)
        {
            errors.Add("• Message cannot exceed 1000 characters.");
        }

        bool minValid = true;
        if (minBudget.HasValue && !IsValidPositiveMoney(minBudget.Value, "MinBudget", errors))
        {
            minValid = false;
        }

        bool maxValid = true;
        if (maxBudget.HasValue && !IsValidPositiveMoney(maxBudget.Value, "MaxBudget", errors))
        {
            maxValid = false;
        }

        if (minBudget.HasValue && maxBudget.HasValue && minValid && maxValid && minBudget.Value > maxBudget.Value)
        {
            errors.Add("• MinBudget cannot exceed MaxBudget.");
        }

        if (!propertyId.HasValue &&
            preferredType is null &&
            preferredLocation is null &&
            !minBudget.HasValue &&
            !maxBudget.HasValue &&
            message is null)
        {
            errors.Add("• Provide at least one detail (Linked Property, Preferred Type, Location, Budget, or Message).");
        }

        if (!UtcDateHelper.ValidateNonFutureUtc(_dtpInquiryDate.Value, out var inquiryDateUtc))
        {
            errors.Add("• InquiryDate cannot be in the future.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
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
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedInquiry = _existing is null
                ? await _api.CreateInquiryAsync(_leadId, dto, _dialogCts.Token)
                : await _api.UpdateInquiryAsync(_leadId, _existing.BuyerInquiryId, dto, _dialogCts.Token);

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
                ShowError(ex.Message);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError($"Unexpected error: {ex.Message}");
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _btnSave.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private static bool IsValidPositiveMoney(decimal amount, string fieldName, List<string> errors)
    {
        if (amount <= 0m)
        {
            errors.Add($"• {fieldName} must be greater than zero.");
            return false;
        }

        if (amount >= 10_000_000_000_000_000m)
        {
            errors.Add($"• {fieldName} is too large.");
            return false;
        }

        if (decimal.Round(amount, 2) != amount)
        {
            errors.Add($"• {fieldName} cannot have more than 2 decimal places.");
            return false;
        }

        return true;
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        Invalidate();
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

    private readonly CrmApiClient _api;
    private readonly int _leadId;
    private readonly PropertySubmissionDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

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

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertySubmissionDto? SavedSubmission { get; private set; }

    public PropertySubmissionEditorDialog(CrmApiClient api, int leadId, PropertySubmissionDto? existing = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _leadId = leadId;
        _existing = existing;

        Text = existing is null ? "Add Property Submission" : $"Edit Submission #{existing.PropertySubmissionId}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ClientSize = new Size(this.Px(560), this.Px(530));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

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

        _numAskingPrice = new NumericUpDown
        {
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Minimum = 0m,
            Maximum = 999_999_999_999m,
            Increment = 50_000m,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Value = existing is not null ? Math.Clamp(existing.AskingPrice, 0m, 999_999_999_999m) : 2_500_000m,
        };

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

        Controls.AddRange([_txtName, _cmbType, _numAskingPrice, _dtpSubmittedAt, _txtAddress, _txtDescription, _errorBanner, _btnCancel, _btnSave]);
        LayoutControls();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(g, _existing is null ? "New Seller Property Submission" : $"Edit Submission #{_existing.PropertySubmissionId}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string statusNote = _existing is null
            ? "Status: Pending (new submissions always start Pending; finalize via Accept / Reject on the Leads screen)."
            : $"Status: {_existing.Status} (editable only while Pending; finalize via Accept / Reject on the Leads screen).";

        TextDraw.Draw(
            g,
            statusNote,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(44), width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(g, "Property Name *", lblFont, new Rectangle(_txtName.Left, _txtName.Top - this.Px(19), this.Px(240), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Property Type *", lblFont, new Rectangle(_cmbType.Left, _cmbType.Top - this.Px(19), this.Px(180), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Submitted At (not future) *", lblFont, new Rectangle(_dtpSubmittedAt.Left, _dtpSubmittedAt.Top - this.Px(19), this.Px(220), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Asking Price (₱ PHP) *", lblFont, new Rectangle(_numAskingPrice.Left, _numAskingPrice.Top - this.Px(19), this.Px(200), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Address *", lblFont, new Rectangle(_txtAddress.Left, _txtAddress.Top - this.Px(19), this.Px(200), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Description (Optional)", lblFont, new Rectangle(_txtDescription.Left, _txtDescription.Top - this.Px(19), this.Px(200), this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        int gap = this.Px(12);
        int halfW = (width - gap) / 2;
        int halfLastW = width - halfW - gap;

        int y = this.Px(88);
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

        int btnH = this.Px(38);
        _btnSave.Bounds = new Rectangle(pad + width - this.Px(154), y, this.Px(154), btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - this.Px(102), y, this.Px(102), btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_api.Session.IsAgent)
        {
            ShowError("Only Agents can create or modify property submissions.");
            return;
        }

        if (_existing is not null && !PropertySubmissionStatuses.IsPending(_existing.Status))
        {
            ShowError($"Submissions with status '{_existing.Status}' cannot be edited.");
            return;
        }

        string propertyName = _txtName.Text.Trim();
        string propertyType = _cmbType.Text.Trim();
        string address = _txtAddress.Text.Trim();
        decimal askingPrice = _numAskingPrice.Value;
        string? description = string.IsNullOrWhiteSpace(_txtDescription.Text) ? null : _txtDescription.Text.Trim();

        var errors = new List<string>();
        if (propertyName.Length == 0)
        {
            errors.Add("• PropertyName is required.");
        }
        else if (propertyName.Length > 200)
        {
            errors.Add("• PropertyName cannot exceed 200 characters.");
        }

        if (propertyType.Length == 0)
        {
            errors.Add("• PropertyType is required.");
        }
        else if (propertyType.Length > 50)
        {
            errors.Add("• PropertyType cannot exceed 50 characters.");
        }

        if (address.Length == 0)
        {
            errors.Add("• Address is required.");
        }
        else if (address.Length > 300)
        {
            errors.Add("• Address cannot exceed 300 characters.");
        }

        if (askingPrice <= 0m)
        {
            errors.Add("• AskingPrice must be greater than zero.");
        }
        else if (askingPrice >= 10_000_000_000_000_000m)
        {
            errors.Add("• AskingPrice is too large.");
        }
        else if (decimal.Round(askingPrice, 2) != askingPrice)
        {
            errors.Add("• AskingPrice cannot have more than 2 decimal places.");
        }

        if (description is not null && description.Length > 1000)
        {
            errors.Add("• Description cannot exceed 1000 characters.");
        }

        if (!UtcDateHelper.ValidateNonFutureUtc(_dtpSubmittedAt.Value, out var submittedAtUtc))
        {
            errors.Add("• SubmittedAt cannot be in the future.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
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
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedSubmission = _existing is null
                ? await _api.CreateSubmissionAsync(_leadId, dto, _dialogCts.Token)
                : await _api.UpdateSubmissionAsync(_leadId, _existing.PropertySubmissionId, dto, _dialogCts.Token);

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
                ShowError(ex.Message);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError($"Unexpected error: {ex.Message}");
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _btnSave.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        Invalidate();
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

    private readonly CrmApiClient _api;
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

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerInteractionDto? SavedInteraction { get; private set; }

    public CustomerInteractionEditorDialog(
        CrmApiClient api,
        int leadId,
        CustomerInteractionDto? existing = null,
        string? recordedByDisplayLabel = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(560), this.Px(470));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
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

        Controls.AddRange([_cmbType, _dtpDate, _txtSubject, _txtOutcome, _txtNotes, _errorBanner, _btnCancel, _btnSave]);
        LayoutControls();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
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

        TextDraw.Draw(g, "Interaction Type *", lblFont, new Rectangle(_cmbType.Left, _cmbType.Top - this.Px(19), this.Px(200), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Interaction Date (not future) *", lblFont, new Rectangle(_dtpDate.Left, _dtpDate.Top - this.Px(19), this.Px(240), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Subject (Optional)", lblFont, new Rectangle(_txtSubject.Left, _txtSubject.Top - this.Px(19), this.Px(220), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Outcome (Optional)", lblFont, new Rectangle(_txtOutcome.Left, _txtOutcome.Top - this.Px(19), this.Px(200), this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Interaction Notes *", lblFont, new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(19), this.Px(240), this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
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

        int btnH = this.Px(38);
        _btnSave.Bounds = new Rectangle(pad + width - this.Px(158), y, this.Px(158), btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - this.Px(102), y, this.Px(102), btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_api.Session.IsAgent)
        {
            ShowError("Only Agents can create or modify customer interactions.");
            return;
        }

        string type = (_cmbType.SelectedItem as InteractionTypeChoice)?.ApiValue ?? InteractionTypes.Call;
        string? subject = string.IsNullOrWhiteSpace(_txtSubject.Text) ? null : _txtSubject.Text.Trim();
        string? outcome = string.IsNullOrWhiteSpace(_txtOutcome.Text) ? null : _txtOutcome.Text.Trim();
        string notes = _txtNotes.Text.Trim();

        var errors = new List<string>();
        if (!InteractionTypes.All.Any(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"• InteractionType must be one of: {string.Join(", ", InteractionTypes.All)}.");
        }

        if (notes.Length == 0)
        {
            errors.Add("• Notes are required.");
        }
        else if (notes.Length > 2000)
        {
            errors.Add("• Notes cannot exceed 2000 characters.");
        }

        if (subject is not null && subject.Length > 200)
        {
            errors.Add("• Subject cannot exceed 200 characters.");
        }

        if (outcome is not null && outcome.Length > 200)
        {
            errors.Add("• Outcome cannot exceed 200 characters.");
        }

        if (!UtcDateHelper.ValidateNonFutureUtc(_dtpDate.Value, out var interactionDateUtc))
        {
            errors.Add("• InteractionDate cannot be in the future.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            return;
        }

        _isSaving = true;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            if (_existing is null)
            {
                SavedInteraction = await _api.CreateInteractionAsync(_leadId, new CreateCustomerInteractionDto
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
                SavedInteraction = await _api.UpdateInteractionAsync(_leadId, _existing.CustomerInteractionId, new UpdateCustomerInteractionDto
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
                ShowError(ex.Message);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError($"Unexpected error: {ex.Message}");
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _btnSave.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowError(string msg)
    {
        _lblError.Text = msg;
        _errorBanner.Visible = true;
        LayoutControls();
        Invalidate();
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

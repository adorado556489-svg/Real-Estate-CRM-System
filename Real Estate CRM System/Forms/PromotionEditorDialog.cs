using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin-only modal dialog for creating or editing a <see cref="PromotionDto"/>.
/// </summary>
public sealed class PromotionEditorDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly PromotionDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtTitle;
    private readonly ComboBox _cmbCategory;
    private readonly ComboBox _cmbAudience;
    private readonly CheckBox _chkSilver;
    private readonly CheckBox _chkGold;
    private readonly CheckBox _chkPlatinum;
    private readonly DateTimePicker _dtStartAt;
    private readonly DateTimePicker _dtEndAt;
    private readonly ComboBox _cmbInitialStatus;
    private readonly CheckBox _chkHasGlobalLimit;
    private readonly NumericUpDown _numGlobalLimit;
    private readonly CheckBox _chkHasPerCustomerLimit;
    private readonly NumericUpDown _numPerCustomerLimit;
    private readonly TextBox _txtDescription;
    private readonly TextBox _txtTerms;

    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PromotionDto? SavedPromotion { get; private set; }

    public PromotionEditorDialog(LoyaltyController controller, PromotionDto? existing = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;

        Text = existing is null ? "New Promotion" : $"Edit Promotion — {existing.PromotionCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 660, minClientWidthLogical: 520);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtTitle = new TextBox
        {
            MaxLength = 150,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Title ?? string.Empty,
        };

        _cmbCategory = CreateDropdown(bodyFont);
        foreach (string cat in PromotionCategories.All)
        {
            _cmbCategory.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(cat), cat));
        }
        SelectOption(_cmbCategory, existing?.Category ?? PromotionCategories.ReturnBuyerOffer);
        GridStyler.ConfigureAutoDropDownWidth(_cmbCategory, this);

        _cmbAudience = CreateDropdown(bodyFont);
        foreach (string audience in PromotionTargetAudiences.All)
        {
            _cmbAudience.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(audience), audience));
        }
        SelectOption(_cmbAudience, existing?.TargetAudience ?? PromotionTargetAudiences.AllActiveBuyers);
        _cmbAudience.SelectedIndexChanged += (_, _) => SyncAudienceTierSelection();
        GridStyler.ConfigureAutoDropDownWidth(_cmbAudience, this);

        var allowedSet = new HashSet<string>(existing?.AllowedTierCodes ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _chkSilver = CreateTierCheckBox(bodyFont, "Silver", allowedSet.Contains(LoyaltyTierCodes.Silver));
        _chkGold = CreateTierCheckBox(bodyFont, "Gold", allowedSet.Contains(LoyaltyTierCodes.Gold));
        _chkPlatinum = CreateTierCheckBox(bodyFont, "Platinum", allowedSet.Contains(LoyaltyTierCodes.Platinum));

        _dtStartAt = new DateTimePicker
        {
            Font = bodyFont,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM dd, yyyy HH:mm",
            Value = existing is not null ? NormalizeUtcToLocal(existing.StartAtUtc) : DateTime.Now,
        };

        _dtEndAt = new DateTimePicker
        {
            Font = bodyFont,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM dd, yyyy HH:mm",
            Value = existing is not null ? NormalizeUtcToLocal(existing.EndAtUtc) : DateTime.Now.AddDays(30),
        };

        _cmbInitialStatus = CreateDropdown(bodyFont);
        _cmbInitialStatus.Items.Add(new ComboFilterOption("Draft (configure before launch)", PromotionStatuses.Draft));
        _cmbInitialStatus.Items.Add(new ComboFilterOption("Active (immediately eligible in window)", PromotionStatuses.Active));
        _cmbInitialStatus.SelectedIndex = 0;
        _cmbInitialStatus.Visible = existing is null;
        GridStyler.ConfigureAutoDropDownWidth(_cmbInitialStatus, this);

        _chkHasGlobalLimit = new CheckBox
        {
            AutoSize = false,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "Cap Global Redemptions",
            Checked = existing?.GlobalRedemptionLimit.HasValue == true,
        };
        _chkHasGlobalLimit.CheckedChanged += (_, _) => SyncLimitInputs();

        _numGlobalLimit = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 1,
            Maximum = 100000,
            Value = existing?.GlobalRedemptionLimit is int g && g >= 1 ? Math.Min(100000, g) : 50,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _chkHasPerCustomerLimit = new CheckBox
        {
            AutoSize = false,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "Cap Per Customer",
            Checked = existing?.PerCustomerRedemptionLimit.HasValue == true,
        };
        _chkHasPerCustomerLimit.CheckedChanged += (_, _) => SyncLimitInputs();

        _numPerCustomerLimit = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 1,
            Maximum = 1000,
            Value = existing?.PerCustomerRedemptionLimit is int p && p >= 1 ? Math.Min(1000, p) : 1,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _txtDescription = new TextBox
        {
            MaxLength = 1500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Description ?? string.Empty,
        };

        _txtTerms = new TextBox
        {
            MaxLength = 2000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.TermsAndConditions ?? string.Empty,
            PlaceholderText = "Optional terms, eligibility notes, or campaign conditions...",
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Promotion" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtTitle,
            _cmbCategory,
            _cmbAudience,
            _chkSilver,
            _chkGold,
            _chkPlatinum,
            _dtStartAt,
            _dtEndAt,
            _cmbInitialStatus,
            _chkHasGlobalLimit,
            _numGlobalLimit,
            _chkHasPerCustomerLimit,
            _numPerCustomerLimit,
            _txtDescription,
            _txtTerms,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);

        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtTitle, _cmbCategory, _cmbAudience, _dtStartAt, _dtEndAt, _numGlobalLimit, _numPerCustomerLimit, _txtDescription, _txtTerms);

        SyncAudienceTierSelection();
        SyncLimitInputs();
        LayoutControls();
    }

    private static ComboBox CreateDropdown(Font font) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Font = font,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private static CheckBox CreateTierCheckBox(Font font, string tierCode, bool isChecked) => new()
    {
        AutoSize = false,
        Font = font,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
        Text = tierCode,
        Checked = isChecked,
    };

    private static void SelectOption(ComboBox combo, string value)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboFilterOption opt &&
                string.Equals(opt.Value, value, StringComparison.OrdinalIgnoreCase))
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

    private static string? GetSelectedValue(ComboBox combo) =>
        (combo.SelectedItem as ComboFilterOption)?.Value;

    private static DateTime NormalizeUtcToLocal(DateTime utc)
    {
        DateTime kinded = utc.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(utc, DateTimeKind.Utc)
            : utc.ToUniversalTime();
        return kinded.ToLocalTime();
    }

    private void SyncAudienceTierSelection()
    {
        bool specificTiers = string.Equals(
            GetSelectedValue(_cmbAudience),
            PromotionTargetAudiences.SpecificLoyaltyTiers,
            StringComparison.OrdinalIgnoreCase);

        bool enabled = !_isSaving && specificTiers;
        _chkSilver.Enabled = enabled;
        _chkGold.Enabled = enabled;
        _chkPlatinum.Enabled = enabled;
        if (!specificTiers)
        {
            _chkSilver.Checked = false;
            _chkGold.Checked = false;
            _chkPlatinum.Checked = false;
        }
    }

    private void SyncLimitInputs()
    {
        _numGlobalLimit.Enabled = !_isSaving && _chkHasGlobalLimit.Checked;
        _numPerCustomerLimit.Enabled = !_isSaving && _chkHasPerCustomerLimit.Checked;
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(340), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(
            g,
            _existing is null ? "Create Promotional Campaign" : $"Update Promotion {_existing.PromotionCode} ({_existing.Status})",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            "Campaigns use explicit UTC validity windows, target audiences, and atomic redemption caps.",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(44), width, this.Px(18)),
            Theme.TextSecondary);

        DrawLabel(g, labelFont, "Promotion Title *", _txtTitle.Left, _txtTitle.Top - this.Px(20), _txtTitle.Width);
        DrawLabel(g, labelFont, "Category *", _cmbCategory.Left, _cmbCategory.Top - this.Px(20), _cmbCategory.Width);
        DrawLabel(g, labelFont, "Target Audience *", _cmbAudience.Left, _cmbAudience.Top - this.Px(20), _cmbAudience.Width);
        DrawLabel(g, labelFont, "Allowed Loyalty Tiers (when Target Audience = Specific Loyalty Tiers)", _chkSilver.Left, _chkSilver.Top - this.Px(20), width);
        DrawLabel(g, labelFont, "Campaign Start (Local -> UTC) *", _dtStartAt.Left, _dtStartAt.Top - this.Px(20), _dtStartAt.Width);
        DrawLabel(g, labelFont, "Campaign End (Local -> UTC) *", _dtEndAt.Left, _dtEndAt.Top - this.Px(20), _dtEndAt.Width);
        if (_cmbInitialStatus.Visible)
        {
            DrawLabel(g, labelFont, "Initial Status *", _cmbInitialStatus.Left, _cmbInitialStatus.Top - this.Px(20), _cmbInitialStatus.Width);
        }

        DrawLabel(g, labelFont, "Description *", _txtDescription.Left, _txtDescription.Top - this.Px(20), _txtDescription.Width);
        DrawLabel(g, labelFont, "Terms & Conditions (Optional)", _txtTerms.Left, _txtTerms.Top - this.Px(20), _txtTerms.Width);
    }

    private void DrawLabel(Graphics g, Font font, string text, int x, int y, int width) =>
        TextDraw.Draw(g, text, font, new Rectangle(x, y, Math.Max(this.Px(40), width), this.Px(18)), Theme.TextSecondary);

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(156);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(340), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;
                int tierW = this.Px(110);

                int y = this.Px(90);
                _txtTitle.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _cmbCategory.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _cmbAudience.Bounds = new Rectangle(_cmbCategory.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(54);
                _chkSilver.Bounds = new Rectangle(pad, y, tierW, this.Px(24));
                _chkGold.Bounds = new Rectangle(_chkSilver.Right + gap, y, tierW, this.Px(24));
                _chkPlatinum.Bounds = new Rectangle(_chkGold.Right + gap, y, tierW, this.Px(24));

                y = _chkPlatinum.Bottom + this.Px(30);
                _dtStartAt.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _dtEndAt.Bounds = new Rectangle(_dtStartAt.Right + gap, y, halfLastW, this.Px(30));

                y = _dtEndAt.Bottom + this.Px(16);
                if (_cmbInitialStatus.Visible)
                {
                    y += this.Px(12);
                    _cmbInitialStatus.Bounds = new Rectangle(pad, y, width, this.Px(30));
                    y = _cmbInitialStatus.Bottom + this.Px(14);
                }

                _chkHasGlobalLimit.Bounds = new Rectangle(pad, y + this.Px(4), halfW, this.Px(24));
                _chkHasPerCustomerLimit.Bounds = new Rectangle(_chkHasGlobalLimit.Right + gap, y + this.Px(4), halfLastW, this.Px(24));

                y += this.Px(32);
                _numGlobalLimit.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _numPerCustomerLimit.Bounds = new Rectangle(_numGlobalLimit.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtDescription.Bounds = new Rectangle(pad, y, width, this.Px(74));

                y = _txtDescription.Bottom + this.Px(34);
                _txtTerms.Bounds = new Rectangle(pad, y, width, this.Px(64));

                y = _txtTerms.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(46));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(14);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(340), footerWidth - pad * 2);
                _btnSave.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        if (!_controller.CanManageCatalogs)
        {
            ShowError("Only company Administrators may create or update promotions.");
            return;
        }

        _validation.Clear();

        string title = _txtTitle.Text.Trim();
        string? category = GetSelectedValue(_cmbCategory);
        string? audience = GetSelectedValue(_cmbAudience);
        var allowedTiers = new List<string>();
        if (_chkSilver.Checked) allowedTiers.Add(LoyaltyTierCodes.Silver);
        if (_chkGold.Checked) allowedTiers.Add(LoyaltyTierCodes.Gold);
        if (_chkPlatinum.Checked) allowedTiers.Add(LoyaltyTierCodes.Platinum);

        DateTime startUtc = DateTime.SpecifyKind(_dtStartAt.Value, DateTimeKind.Local).ToUniversalTime();
        DateTime endUtc = DateTime.SpecifyKind(_dtEndAt.Value, DateTimeKind.Local).ToUniversalTime();
        string? initialStatus = _existing is null ? GetSelectedValue(_cmbInitialStatus) : null;
        int? globalLimit = _chkHasGlobalLimit.Checked ? (int)_numGlobalLimit.Value : null;
        int? perCustomerLimit = _chkHasPerCustomerLimit.Checked ? (int)_numPerCustomerLimit.Value : null;
        string description = _txtDescription.Text.Trim();
        string? terms = string.IsNullOrWhiteSpace(_txtTerms.Text) ? null : _txtTerms.Text.Trim();

        var errors = LoyaltyPresentationHelper.ValidatePromotionInput(
            title,
            description,
            category,
            audience,
            allowedTiers,
            startUtc,
            endUtc,
            initialStatus,
            isCreate: _existing is null,
            globalLimit,
            perCustomerLimit,
            terms);

        if (errors.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(title)) _validation.MarkInvalid(_txtTitle);
            if (string.IsNullOrWhiteSpace(description)) _validation.MarkInvalid(_txtDescription);
            if (endUtc <= startUtc) _validation.MarkInvalid(_dtEndAt);
            if (globalLimit.HasValue && perCustomerLimit.HasValue && perCustomerLimit.Value > globalLimit.Value)
            {
                _validation.MarkInvalid(_numPerCustomerLimit);
            }

            ShowError(string.Join(Environment.NewLine, errors.Select(e => $"• {e}")));
            _validation.FocusFirstInvalid();
            return;
        }

        _isSaving = true;
        SetInputsEnabled(false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedPromotion = _existing is null
                ? await _controller.CreatePromotionAsync(
                    new CreatePromotionRequestDto
                    {
                        Title = title,
                        Description = description,
                        Category = category,
                        TargetAudience = audience,
                        AllowedTierCodes = allowedTiers,
                        StartAtUtc = startUtc,
                        EndAtUtc = endUtc,
                        Status = initialStatus,
                        GlobalRedemptionLimit = globalLimit,
                        PerCustomerRedemptionLimit = perCustomerLimit,
                        TermsAndConditions = terms,
                    },
                    _dialogCts.Token)
                : await _controller.UpdatePromotionAsync(
                    _existing.PromotionId,
                    new UpdatePromotionRequestDto
                    {
                        Title = title,
                        Description = description,
                        Category = category,
                        TargetAudience = audience,
                        AllowedTierCodes = allowedTiers,
                        StartAtUtc = startUtc,
                        EndAtUtc = endUtc,
                        GlobalRedemptionLimit = globalLimit,
                        PerCustomerRedemptionLimit = perCustomerLimit,
                        TermsAndConditions = terms,
                        RowVersion = _existing.RowVersion,
                    },
                    _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "saving this promotion"));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError(ex.Message);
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
        _txtTitle.Enabled = enabled;
        _cmbCategory.Enabled = enabled;
        _cmbAudience.Enabled = enabled;
        SyncAudienceTierSelection();
        _dtStartAt.Enabled = enabled;
        _dtEndAt.Enabled = enabled;
        _cmbInitialStatus.Enabled = enabled && _existing is null;
        _chkHasGlobalLimit.Enabled = enabled;
        _chkHasPerCustomerLimit.Enabled = enabled;
        SyncLimitInputs();
        _txtDescription.Enabled = enabled;
        _txtTerms.Enabled = enabled;
        _btnSave.Enabled = enabled;
        _btnCancel.Enabled = enabled;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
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

using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin-only modal dialog for creating or editing a <see cref="LoyaltyTierBenefitDto"/>.
/// </summary>
public sealed class LoyaltyBenefitEditorDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly LoyaltyTierBenefitDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox _cmbTier;
    private readonly ComboBox _cmbCategory;
    private readonly TextBox _txtTitle;
    private readonly TextBox _txtDescription;
    private readonly CheckBox _chkIncludeHigherTiers;
    private readonly ComboBox _cmbLimitType;
    private readonly NumericUpDown _numMaxRedemptions;
    private readonly DateTimePicker _dtValidFrom;
    private readonly DateTimePicker _dtValidUntil;
    private readonly NumericUpDown _numDisplayOrder;
    private readonly CheckBox _chkIsActive;

    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LoyaltyTierBenefitDto? SavedBenefit { get; private set; }

    public LoyaltyBenefitEditorDialog(LoyaltyController controller, LoyaltyTierBenefitDto? existing = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;

        Text = existing is null ? "New Loyalty Benefit" : $"Edit Benefit — {existing.BenefitCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 620, minClientWidthLogical: 500);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbTier = CreateDropdown(bodyFont);
        foreach (string tier in LoyaltyTierCodes.Configurable)
        {
            _cmbTier.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(tier), tier));
        }
        SelectOption(_cmbTier, existing?.TierCode ?? LoyaltyTierCodes.Silver);
        GridStyler.ConfigureAutoDropDownWidth(_cmbTier, this);

        _cmbCategory = CreateDropdown(bodyFont);
        foreach (string category in LoyaltyBenefitCategories.All)
        {
            _cmbCategory.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(category), category));
        }
        SelectOption(_cmbCategory, existing?.Category ?? LoyaltyBenefitCategories.ServicePrivilege);
        GridStyler.ConfigureAutoDropDownWidth(_cmbCategory, this);

        _txtTitle = new TextBox
        {
            MaxLength = 150,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Title ?? string.Empty,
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

        _chkIncludeHigherTiers = new CheckBox
        {
            AutoSize = false,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "Available to higher loyalty tiers (cumulative inheritance)",
            Checked = existing?.IncludeHigherTiers ?? false,
        };

        _cmbLimitType = CreateDropdown(bodyFont);
        foreach (string limit in LoyaltyBenefitRedemptionLimitTypes.All)
        {
            _cmbLimitType.Items.Add(new ComboFilterOption(LoyaltyPresentationHelper.FormatLabel(limit), limit));
        }
        SelectOption(_cmbLimitType, existing?.RedemptionLimitType ?? LoyaltyBenefitRedemptionLimitTypes.OncePerCustomer);
        _cmbLimitType.SelectedIndexChanged += (_, _) => SyncMaxRedemptionsEnabled();
        GridStyler.ConfigureAutoDropDownWidth(_cmbLimitType, this);

        _numMaxRedemptions = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 1,
            Maximum = 1000,
            Value = existing?.MaxRedemptionsPerCustomer is int maxVal && maxVal >= 1 ? Math.Min(1000, maxVal) : 1,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _dtValidFrom = new DateTimePicker
        {
            Font = bodyFont,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM dd, yyyy HH:mm",
            ShowCheckBox = true,
            Checked = existing?.ValidFromUtc.HasValue == true,
            Value = existing?.ValidFromUtc.HasValue == true
                ? NormalizeUtcToLocal(existing.ValidFromUtc.Value)
                : DateTime.Today,
        };

        _dtValidUntil = new DateTimePicker
        {
            Font = bodyFont,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM dd, yyyy HH:mm",
            ShowCheckBox = true,
            Checked = existing?.ValidUntilUtc.HasValue == true,
            Value = existing?.ValidUntilUtc.HasValue == true
                ? NormalizeUtcToLocal(existing.ValidUntilUtc.Value)
                : DateTime.Today.AddMonths(3),
        };

        _numDisplayOrder = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 0,
            Maximum = 9999,
            Value = existing is not null ? Math.Clamp(existing.DisplayOrder, 0, 9999) : 0,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _chkIsActive = new CheckBox
        {
            AutoSize = false,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "Activate benefit immediately after creation",
            Checked = existing?.IsActive ?? true,
            Visible = existing is null,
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Benefit" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _cmbTier,
            _cmbCategory,
            _txtTitle,
            _txtDescription,
            _chkIncludeHigherTiers,
            _cmbLimitType,
            _numMaxRedemptions,
            _dtValidFrom,
            _dtValidUntil,
            _numDisplayOrder,
            _chkIsActive,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);

        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbTier, _cmbCategory, _txtTitle, _txtDescription, _cmbLimitType, _numMaxRedemptions, _numDisplayOrder);

        SyncMaxRedemptionsEnabled();
        LayoutControls();
    }

    private static ComboBox CreateDropdown(Font font) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Font = font,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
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

    private void SyncMaxRedemptionsEnabled()
    {
        bool isMax = string.Equals(
            GetSelectedValue(_cmbLimitType),
            LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer,
            StringComparison.OrdinalIgnoreCase);

        _numMaxRedemptions.Enabled = !_isSaving && isMax;
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(320), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(
            g,
            _existing is null ? "Create Tier Benefit" : $"Update Benefit {_existing.BenefitCode}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            "Configure non-monetary customer service privileges, documentation support, or partner perks.",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(44), width, this.Px(18)),
            Theme.TextSecondary);

        DrawLabel(g, labelFont, "Loyalty Tier *", _cmbTier.Left, _cmbTier.Top - this.Px(20), _cmbTier.Width);
        DrawLabel(g, labelFont, "Category *", _cmbCategory.Left, _cmbCategory.Top - this.Px(20), _cmbCategory.Width);
        DrawLabel(g, labelFont, "Benefit Title *", _txtTitle.Left, _txtTitle.Top - this.Px(20), _txtTitle.Width);
        DrawLabel(g, labelFont, "Description *", _txtDescription.Left, _txtDescription.Top - this.Px(20), _txtDescription.Width);
        DrawLabel(g, labelFont, "Redemption Limit Type *", _cmbLimitType.Left, _cmbLimitType.Top - this.Px(20), _cmbLimitType.Width);
        DrawLabel(g, labelFont, "Max / Customer", _numMaxRedemptions.Left, _numMaxRedemptions.Top - this.Px(20), _numMaxRedemptions.Width);
        DrawLabel(g, labelFont, "Display Order", _numDisplayOrder.Left, _numDisplayOrder.Top - this.Px(20), _numDisplayOrder.Width);
        DrawLabel(g, labelFont, "Valid From (Optional)", _dtValidFrom.Left, _dtValidFrom.Top - this.Px(20), _dtValidFrom.Width);
        DrawLabel(g, labelFont, "Valid Until (Optional)", _dtValidUntil.Left, _dtValidUntil.Top - this.Px(20), _dtValidUntil.Width);
    }

    private void DrawLabel(Graphics g, Font font, string text, int x, int y, int width) =>
        TextDraw.Draw(g, text, font, new Rectangle(x, y, Math.Max(this.Px(40), width), this.Px(18)), Theme.TextSecondary);

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(150);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(320), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;
                int thirdW = (width - gap * 2) / 3;
                int thirdLastW = width - (thirdW + gap) * 2;

                int y = this.Px(90);
                _cmbTier.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _cmbCategory.Bounds = new Rectangle(_cmbTier.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtTitle.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _txtDescription.Bounds = new Rectangle(pad, y, width, this.Px(74));

                y = _txtDescription.Bottom + this.Px(12);
                _chkIncludeHigherTiers.Bounds = new Rectangle(pad, y, width, this.Px(24));

                y = _chkIncludeHigherTiers.Bottom + this.Px(28);
                _cmbLimitType.Bounds = new Rectangle(pad, y, thirdW + this.Px(40), this.Px(30));
                int remW = width - _cmbLimitType.Width - gap * 2;
                int maxW = remW / 2;
                int orderW = remW - maxW;
                _numMaxRedemptions.Bounds = new Rectangle(_cmbLimitType.Right + gap, y, maxW, this.Px(30));
                _numDisplayOrder.Bounds = new Rectangle(_numMaxRedemptions.Right + gap, y, Math.Max(thirdLastW - this.Px(40), orderW), this.Px(30));

                y += this.Px(56);
                _dtValidFrom.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _dtValidUntil.Bounds = new Rectangle(_dtValidFrom.Right + gap, y, halfLastW, this.Px(30));

                y = _dtValidUntil.Bottom + this.Px(12);
                if (_chkIsActive.Visible)
                {
                    _chkIsActive.Bounds = new Rectangle(pad, y, width, this.Px(24));
                    y = _chkIsActive.Bottom + this.Px(12);
                }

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
                int width = Math.Max(this.Px(320), footerWidth - pad * 2);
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
            ShowError("Only company Administrators may create or update loyalty benefits.");
            return;
        }

        _validation.Clear();

        string? tierCode = GetSelectedValue(_cmbTier);
        string? category = GetSelectedValue(_cmbCategory);
        string title = _txtTitle.Text.Trim();
        string description = _txtDescription.Text.Trim();
        string? limitType = GetSelectedValue(_cmbLimitType);
        int? maxRedemptions = string.Equals(limitType, LoyaltyBenefitRedemptionLimitTypes.MaxPerCustomer, StringComparison.OrdinalIgnoreCase)
            ? (int)_numMaxRedemptions.Value
            : null;
        int displayOrder = (int)_numDisplayOrder.Value;
        DateTime? validFromUtc = _dtValidFrom.Checked
            ? DateTime.SpecifyKind(_dtValidFrom.Value, DateTimeKind.Local).ToUniversalTime()
            : null;
        DateTime? validUntilUtc = _dtValidUntil.Checked
            ? DateTime.SpecifyKind(_dtValidUntil.Value, DateTimeKind.Local).ToUniversalTime()
            : null;

        var errors = LoyaltyPresentationHelper.ValidateBenefitInput(
            tierCode,
            title,
            description,
            category,
            limitType,
            maxRedemptions,
            validFromUtc,
            validUntilUtc,
            displayOrder);

        if (errors.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(title)) _validation.MarkInvalid(_txtTitle);
            if (string.IsNullOrWhiteSpace(description)) _validation.MarkInvalid(_txtDescription);
            if (validFromUtc.HasValue && validUntilUtc.HasValue && validUntilUtc.Value <= validFromUtc.Value)
            {
                _validation.MarkInvalid(_dtValidUntil);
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
            SavedBenefit = _existing is null
                ? await _controller.CreateBenefitAsync(
                    new CreateLoyaltyTierBenefitRequestDto
                    {
                        TierCode = tierCode,
                        Title = title,
                        Description = description,
                        Category = category,
                        IncludeHigherTiers = _chkIncludeHigherTiers.Checked,
                        RedemptionLimitType = limitType,
                        MaxRedemptionsPerCustomer = maxRedemptions,
                        ValidFromUtc = validFromUtc,
                        ValidUntilUtc = validUntilUtc,
                        IsActive = _chkIsActive.Checked,
                        DisplayOrder = displayOrder,
                    },
                    _dialogCts.Token)
                : await _controller.UpdateBenefitAsync(
                    _existing.LoyaltyTierBenefitId,
                    new UpdateLoyaltyTierBenefitRequestDto
                    {
                        TierCode = tierCode,
                        Title = title,
                        Description = description,
                        Category = category,
                        IncludeHigherTiers = _chkIncludeHigherTiers.Checked,
                        RedemptionLimitType = limitType,
                        MaxRedemptionsPerCustomer = maxRedemptions,
                        ValidFromUtc = validFromUtc,
                        ValidUntilUtc = validUntilUtc,
                        DisplayOrder = displayOrder,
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "saving this loyalty benefit"));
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
        _cmbTier.Enabled = enabled;
        _cmbCategory.Enabled = enabled;
        _txtTitle.Enabled = enabled;
        _txtDescription.Enabled = enabled;
        _chkIncludeHigherTiers.Enabled = enabled;
        _cmbLimitType.Enabled = enabled;
        SyncMaxRedemptionsEnabled();
        _numDisplayOrder.Enabled = enabled;
        _dtValidFrom.Enabled = enabled;
        _dtValidUntil.Enabled = enabled;
        _chkIsActive.Enabled = enabled && _existing is null;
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

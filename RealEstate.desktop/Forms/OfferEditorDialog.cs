using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Agent modal dialog for creating a new Draft Offer or editing editable fields of an active Draft Offer.
/// </summary>
public sealed class OfferEditorDialog : Form
{
    private static readonly string[] FinancingSuggestions =
    [
        "Cash",
        "Bank Financing",
        "Pag-IBIG",
        "In-House Financing",
    ];

    private readonly CrmApiClient _api;
    private readonly SalesOpportunityDto _parent;
    private readonly OfferDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtAmount;
    private readonly ComboBox _cmbFinancing;
    private readonly CheckBox _chkExpirationDate;
    private readonly DateTimePicker _dtpExpirationDate;
    private readonly CheckBox _chkClosingDate;
    private readonly DateTimePicker _dtpClosingDate;
    private readonly TextBox _txtTerms;

    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OfferDto? SavedOffer { get; private set; }

    public OfferEditorDialog(CrmApiClient api, SalesOpportunityDto parentOpportunity)
        : this(api, parentOpportunity, existing: null, internalInit: true)
    {
    }

    public OfferEditorDialog(CrmApiClient api, SalesOpportunityDto parentOpportunity, OfferDto existing)
        : this(
            api,
            parentOpportunity,
            existing ?? throw new ArgumentNullException(nameof(existing)),
            internalInit: true)
    {
    }

    private OfferEditorDialog(
        CrmApiClient api,
        SalesOpportunityDto parentOpportunity,
        OfferDto? existing,
        bool internalInit)
    {
        _ = internalInit;
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _parent = parentOpportunity ?? throw new ArgumentNullException(nameof(parentOpportunity));
        _existing = existing;

        Text = existing is null
            ? $"New Draft Offer — {parentOpportunity.OpportunityCode}"
            : $"Edit Draft Offer #{existing.OfferId} — {parentOpportunity.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ClientSize = new Size(this.Px(590), this.Px(560));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string amountText = existing is not null
            ? (decimal.Truncate(existing.OfferAmount) == existing.OfferAmount
                ? existing.OfferAmount.ToString("0", CultureInfo.InvariantCulture)
                : existing.OfferAmount.ToString("0.00", CultureInfo.InvariantCulture))
            : string.Empty;

        _txtAmount = new TextBox
        {
            MaxLength = 24,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = amountText,
            PlaceholderText = "Required positive amount (e.g. 4250000)",
        };

        _cmbFinancing = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbFinancing.Items.AddRange(FinancingSuggestions);
        _cmbFinancing.Text = existing?.FinancingType ?? string.Empty;

        _chkExpirationDate = new CheckBox
        {
            Text = "Expiration Date",
            AutoSize = true,
            Font = labelFont,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            Checked = existing?.ExpirationDate.HasValue ?? false,
        };

        _dtpExpirationDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy",
            Font = bodyFont,
            Value = existing?.ExpirationDate.HasValue == true
                ? existing.ExpirationDate.Value.ToDateTime(TimeOnly.MinValue)
                : DateTime.Today.AddDays(7),
            Enabled = existing?.ExpirationDate.HasValue ?? false,
        };
        _chkExpirationDate.CheckedChanged += (_, _) => _dtpExpirationDate.Enabled = _chkExpirationDate.Checked;

        _chkClosingDate = new CheckBox
        {
            Text = "Proposed Closing Date",
            AutoSize = true,
            Font = labelFont,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            Checked = existing?.ProposedClosingDate.HasValue ?? false,
        };

        _dtpClosingDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy",
            Font = bodyFont,
            Value = existing?.ProposedClosingDate.HasValue == true
                ? existing.ProposedClosingDate.Value.ToDateTime(TimeOnly.MinValue)
                : DateTime.Today.AddDays(30),
            Enabled = existing?.ProposedClosingDate.HasValue ?? false,
        };
        _chkClosingDate.CheckedChanged += (_, _) => _dtpClosingDate.Enabled = _chkClosingDate.Checked;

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
            PlaceholderText = "Optional contingencies, earnest money, or payment schedule (up to 2000 characters)...",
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Draft Offer" : "Save Draft Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        Controls.AddRange(
        [
            _txtAmount,
            _cmbFinancing,
            _chkExpirationDate,
            _dtpExpirationDate,
            _chkClosingDate,
            _dtpClosingDate,
            _txtTerms,
            _errorBanner,
            _btnCancel,
            _btnSave,
        ]);

        if (!IsParentAndOfferEditable(out string? blockReason))
        {
            ShowError(blockReason!);
        }

        UpdateControlsEnabledState();
        LayoutControls();
    }

    private bool IsParentAndOfferEditable(out string? reason)
    {
        if (!_parent.IsActive || !SalesOpportunityStages.IsOpen(_parent.Stage))
        {
            reason = !_parent.IsActive
                ? $"Parent opportunity '{_parent.OpportunityCode}' is archived; offers cannot be created or edited."
                : $"Parent opportunity '{_parent.OpportunityCode}' is in terminal stage '{SalesOpportunityStages.ToDisplayLabel(_parent.Stage)}'.";
            return false;
        }

        if (_existing is not null && (!_existing.IsActive || !OfferStatuses.IsDraft(_existing.Status)))
        {
            reason = !_existing.IsActive
                ? $"Offer #{_existing.OfferId} is archived and cannot be edited."
                : $"Offer #{_existing.OfferId} has status '{_existing.Status}'. Only Draft offers can be edited.";
            return false;
        }

        reason = null;
        return true;
    }

    private void UpdateControlsEnabledState()
    {
        bool editable = IsParentAndOfferEditable(out _);
        _txtAmount.Enabled = !_isSaving && editable;
        _cmbFinancing.Enabled = !_isSaving && editable;
        _chkExpirationDate.Enabled = !_isSaving && editable;
        _dtpExpirationDate.Enabled = !_isSaving && editable && _chkExpirationDate.Checked;
        _chkClosingDate.Enabled = !_isSaving && editable;
        _dtpClosingDate.Enabled = !_isSaving && editable && _chkClosingDate.Checked;
        _txtTerms.Enabled = !_isSaving && editable;
        _btnSave.Enabled = !_isSaving && editable;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _existing is null
            ? "Create Draft Offer"
            : $"Update Draft Offer #{_existing.OfferId}";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string propText = string.IsNullOrWhiteSpace(_parent.PropertyCode)
            ? $"Property #{_parent.PropertyId}"
            : $"{_parent.PropertyCode} — {_parent.PropertyName}";
        string leadText = string.IsNullOrWhiteSpace(_parent.LeadName) ? $"Lead #{_parent.LeadId}" : _parent.LeadName;

        TextDraw.Draw(
            g,
            $"Opportunity: {_parent.OpportunityCode} • Buyer: {leadText} • Property: {propText}",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        TextDraw.Draw(g, "Offer Amount *", lblFont,
            new Rectangle(_txtAmount.Left, _txtAmount.Top - this.Px(19), _txtAmount.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Financing Type (Optional)", lblFont,
            new Rectangle(_cmbFinancing.Left, _cmbFinancing.Top - this.Px(19), _cmbFinancing.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Terms & Conditions (Optional)", lblFont,
            new Rectangle(_txtTerms.Left, _txtTerms.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        int gap = this.Px(12);
        int halfW = (width - gap) / 2;
        int halfLastW = width - halfW - gap;

        int y = this.Px(104);
        _txtAmount.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
        _cmbFinancing.Bounds = new Rectangle(_txtAmount.Right + gap, y, halfLastW, this.Px(30));

        y += this.Px(48);
        _chkExpirationDate.Location = new Point(pad, y);
        _chkClosingDate.Location = new Point(pad + halfW + gap, y);

        y += this.Px(22);
        _dtpExpirationDate.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
        _dtpClosingDate.Bounds = new Rectangle(_dtpExpirationDate.Right + gap, y, halfLastW, this.Px(30));

        y += this.Px(54);
        _txtTerms.Bounds = new Rectangle(pad, y, width, this.Px(116));

        y = _txtTerms.Bottom + this.Px(12);
        if (_errorBanner.Visible)
        {
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(40));
            _errorBanner.Bounds = new Rectangle(pad, y, width, bannerH);
            y = _errorBanner.Bottom + this.Px(12);
        }

        int btnH = this.Px(38);
        int saveW = this.Px(176);
        int cancelW = this.Px(102);
        _btnSave.Bounds = new Rectangle(pad + width - saveW, y, saveW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, y, cancelW, btnH);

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
            ShowError("Only Agents can create or modify offers.");
            return;
        }

        if (!IsParentAndOfferEditable(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        var errors = new List<string>();
        if (!SalesOpportunityDetailsDialog.TryParsePositiveAmount(_txtAmount.Text, out var amount, out var amountError))
        {
            errors.Add($"• Offer Amount: {amountError}");
        }

        string? financing = string.IsNullOrWhiteSpace(_cmbFinancing.Text) ? null : _cmbFinancing.Text.Trim();
        if (financing is not null && financing.Length > 50)
        {
            errors.Add("• Financing Type cannot exceed 50 characters.");
        }

        DateOnly? expirationDate = _chkExpirationDate.Checked
            ? DateOnly.FromDateTime(_dtpExpirationDate.Value.Date)
            : null;
        DateOnly? proposedClosingDate = _chkClosingDate.Checked
            ? DateOnly.FromDateTime(_dtpClosingDate.Value.Date)
            : null;

        if (expirationDate.HasValue && proposedClosingDate.HasValue && proposedClosingDate.Value < expirationDate.Value)
        {
            errors.Add("• Proposed Closing Date must be on or after Expiration Date.");
        }

        string? terms = string.IsNullOrWhiteSpace(_txtTerms.Text) ? null : _txtTerms.Text.Trim();
        if (terms is not null && terms.Length > 2000)
        {
            errors.Add("• Terms & Conditions cannot exceed 2000 characters.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            return;
        }

        var dto = new SaveOfferDto
        {
            OfferAmount = amount,
            FinancingType = financing,
            ExpirationDate = expirationDate,
            ProposedClosingDate = proposedClosingDate,
            TermsAndConditions = terms,
        };

        _isSaving = true;
        UpdateControlsEnabledState();
        _btnCancel.Enabled = false;
        HideError();

        try
        {
            SavedOffer = _existing is null
                ? await _api.CreateOfferAsync(_parent.SalesOpportunityId, dto, _dialogCts.Token)
                : await _api.UpdateOfferAsync(_parent.SalesOpportunityId, _existing.OfferId, dto, _dialogCts.Token);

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
                UpdateControlsEnabledState();
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        Invalidate();
    }

    private void HideError()
    {
        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
            Invalidate();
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

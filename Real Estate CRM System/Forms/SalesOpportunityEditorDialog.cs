using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Agent modal dialog for creating a new Sales Opportunity (Prospecting) or editing editable
/// fields on an active Open Sales Opportunity. Lead, Property, Agent, and Stage remain immutable on Edit.
/// </summary>
public sealed class SalesOpportunityEditorDialog : Form
{
    private sealed record LeadChoice(int LeadId, string DisplayText)
    {
        public override string ToString() => DisplayText;
    }

    private sealed record PropertyChoice(int PropertyId, string DisplayText)
    {
        public override string ToString() => DisplayText;
    }

    private readonly SalesController _controller;
    private readonly SalesOpportunityDto? _existing;
    private readonly int? _preselectedLeadId;
    private readonly int? _preselectedPropertyId;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox? _cmbLead;
    private readonly ComboBox? _cmbProperty;
    private readonly TextBox _txtCode;
    private readonly TextBox _txtTitle;
    private readonly TextBox _txtEstimatedValue;
    private readonly CheckBox _chkExpectedClose;
    private readonly DateTimePicker _dtpExpectedClose;
    private readonly TextBox _txtNotes;

    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private IReadOnlyList<LeadDto>? _leads;
    private IReadOnlyList<PropertyDto>? _properties;
    private bool _needsLeadsLoad;
    private bool _needsPropertiesLoad;
    private bool _isLoadingLookups;
    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto? SavedOpportunity { get; private set; }

    public SalesOpportunityEditorDialog(
        CrmApiClient api,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        IReadOnlyList<PropertyDto>? availableProperties = null,
        int? preselectedLeadId = null,
        int? preselectedPropertyId = null)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            assignedLeads,
            availableProperties,
            preselectedLeadId,
            preselectedPropertyId)
    {
    }

    public SalesOpportunityEditorDialog(
        SalesController controller,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        IReadOnlyList<PropertyDto>? availableProperties = null,
        int? preselectedLeadId = null,
        int? preselectedPropertyId = null)
        : this(controller, existing: null, assignedLeads, availableProperties, preselectedLeadId, preselectedPropertyId, internalInit: true)
    {
    }

    public SalesOpportunityEditorDialog(
        CrmApiClient api,
        SalesOpportunityDto existing)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            existing)
    {
    }

    public SalesOpportunityEditorDialog(
        SalesController controller,
        SalesOpportunityDto existing)
        : this(
            controller,
            existing ?? throw new ArgumentNullException(nameof(existing)),
            assignedLeads: null,
            availableProperties: null,
            preselectedLeadId: null,
            preselectedPropertyId: null,
            internalInit: true)
    {
    }

    private SalesOpportunityEditorDialog(
        SalesController controller,
        SalesOpportunityDto? existing,
        IReadOnlyList<LeadDto>? assignedLeads,
        IReadOnlyList<PropertyDto>? availableProperties,
        int? preselectedLeadId,
        int? preselectedPropertyId,
        bool internalInit)
    {
        _ = internalInit;
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;
        _preselectedLeadId = preselectedLeadId;
        _preselectedPropertyId = preselectedPropertyId;
        _leads = assignedLeads;
        _properties = availableProperties;
        _needsLeadsLoad = existing is null && assignedLeads is null;
        _needsPropertiesLoad = existing is null && availableProperties is null;

        Text = existing is null
            ? "New Sales Opportunity"
            : $"Edit Sales Opportunity — {existing.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 610, minClientWidthLogical: 450);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        if (existing is null)
        {
            _cmbLead = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = bodyFont,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            GridStyler.ConfigureAutoDropDownWidth(_cmbLead, this);

            _cmbProperty = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = bodyFont,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
            GridStyler.ConfigureAutoDropDownWidth(_cmbProperty, this);
        }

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
            Text = isCreate ? "Automatically generated by the system." : existing!.OpportunityCode,
        };

        _txtTitle = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Title ?? string.Empty,
            PlaceholderText = "Concise deal title (required)",
        };

        string estimatedText = existing?.EstimatedValue is decimal est
            ? (decimal.Truncate(est) == est ? est.ToString("0", CultureInfo.InvariantCulture) : est.ToString("0.00", CultureInfo.InvariantCulture))
            : string.Empty;

        _txtEstimatedValue = new TextBox
        {
            MaxLength = 30,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = estimatedText,
            PlaceholderText = "Optional positive amount (e.g. 4500000)",
        };
        UiAlignment.ApplyNumeric(_txtEstimatedValue);

        _chkExpectedClose = new CheckBox
        {
            Text = "Expected Close Date",
            AutoSize = true,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            Checked = existing?.ExpectedCloseDate.HasValue ?? false,
        };

        _dtpExpectedClose = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy",
            Font = bodyFont,
            Value = InputValidation.SafeDateTimeForPicker(
                existing?.ExpectedCloseDate.HasValue == true
                    ? existing.ExpectedCloseDate.Value.ToDateTime(TimeOnly.MinValue)
                    : DateTime.Today.AddDays(30)),
            Enabled = existing?.ExpectedCloseDate.HasValue ?? false,
        };
        _chkExpectedClose.CheckedChanged += (_, _) => _dtpExpectedClose.Enabled = _chkExpectedClose.Checked;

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
        _btnRetry.Click += async (_, _) => await LoadMissingLookupsAsync();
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Opportunity" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        if (_cmbLead is not null) _shell.BodyCanvas.Controls.Add(_cmbLead);
        if (_cmbProperty is not null) _shell.BodyCanvas.Controls.Add(_cmbProperty);

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtCode,
            _txtTitle,
            _txtEstimatedValue,
            _chkExpectedClose,
            _dtpExpectedClose,
            _txtNotes,
            _statusBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbLead, _cmbProperty, _txtCode, _txtTitle, _txtEstimatedValue, _chkExpectedClose, _dtpExpectedClose, _txtNotes);

        if (existing is null)
        {
            if (!_needsLeadsLoad) PopulateLeadChoices(_leads!);
            if (!_needsPropertiesLoad) PopulatePropertyChoices(_properties!);
            if (!_needsLeadsLoad && !_needsPropertiesLoad) EvaluateCreateEligibilityBanner();
        }
        else if (!existing.IsActive || !SalesOpportunityStages.IsOpen(existing.Stage))
        {
            string reason = !existing.IsActive
                ? $"Opportunity '{existing.OpportunityCode}' is archived and cannot be edited."
                : $"Opportunity '{existing.OpportunityCode}' is in terminal stage '{SalesOpportunityStages.ToDisplayLabel(existing.Stage)}' and cannot be edited.";
            ShowBanner(reason, isError: true, showRetry: false);
        }

        UpdateControlsEnabledState();
        LayoutControls();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode && (_needsLeadsLoad || _needsPropertiesLoad))
        {
            await LoadMissingLookupsAsync();
        }
    }

    private async Task LoadMissingLookupsAsync()
    {
        if (_isLoadingLookups || IsDisposed)
        {
            return;
        }

        _isLoadingLookups = true;
        UpdateControlsEnabledState();
        _btnRetry.Enabled = false;
        ShowBanner("Loading eligible Buyer leads and Approved/Published properties...", isError: false, showRetry: false);

        try
        {
            var lookups = await _controller.LoadEditorLookupsAsync(_needsLeadsLoad, _needsPropertiesLoad, _dialogCts.Token);

            if (IsDisposed)
            {
                return;
            }

            if (lookups.Leads is not null)
            {
                _leads = lookups.Leads;
                _needsLeadsLoad = false;
                PopulateLeadChoices(_leads);
            }

            if (lookups.Properties is not null)
            {
                _properties = lookups.Properties;
                _needsPropertiesLoad = false;
                PopulatePropertyChoices(_properties);
            }

            EvaluateCreateEligibilityBanner();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while loading lookups.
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
                ShowBanner(InputValidation.FriendlyUnexpectedLoadError("leads or properties"), isError: true, showRetry: true);
            }
        }
        finally
        {
            _isLoadingLookups = false;
            if (!IsDisposed)
            {
                _btnRetry.Enabled = true;
                UpdateControlsEnabledState();
            }
        }
    }

    private void PopulateLeadChoices(IReadOnlyList<LeadDto> leads)
    {
        if (_cmbLead is null)
        {
            return;
        }

        _cmbLead.Items.Clear();
        int selectedIndex = 0;

        foreach (var lead in leads
                     .Where(l => l.IsActive && LeadTypes.IsBuyer(l.LeadType) && !LeadStatuses.IsClosedOrLost(l.Status))
                     .OrderBy(l => l.LeadCode, StringComparer.OrdinalIgnoreCase))
        {
            int idx = _cmbLead.Items.Add(new LeadChoice(
                lead.LeadId,
                $"{lead.LeadCode} — {lead.FullName} ({lead.Status})"));
            if (_preselectedLeadId.HasValue && lead.LeadId == _preselectedLeadId.Value)
            {
                selectedIndex = idx;
            }
        }

        if (_cmbLead.Items.Count > 0)
        {
            _cmbLead.SelectedIndex = selectedIndex;
        }

        UpdateControlsEnabledState();
    }

    private void PopulatePropertyChoices(IReadOnlyList<PropertyDto> properties)
    {
        if (_cmbProperty is null)
        {
            return;
        }

        _cmbProperty.Items.Clear();
        int selectedIndex = 0;

        foreach (var prop in properties
                     .Where(p => p.IsActive && PropertyListingStatuses.IsSchedulable(p.ListingStatus))
                     .OrderBy(p => p.PropertyCode, StringComparer.OrdinalIgnoreCase))
        {
            int idx = _cmbProperty.Items.Add(new PropertyChoice(
                prop.PropertyId,
                $"{prop.PropertyCode} — {prop.PropertyName} ({PropertyListingStatuses.ToDisplayLabel(prop.ListingStatus)})"));
            if (_preselectedPropertyId.HasValue && prop.PropertyId == _preselectedPropertyId.Value)
            {
                selectedIndex = idx;
            }
        }

        if (_cmbProperty.Items.Count > 0)
        {
            _cmbProperty.SelectedIndex = selectedIndex;
        }

        UpdateControlsEnabledState();
    }

    private void EvaluateCreateEligibilityBanner()
    {
        if (_existing is not null)
        {
            return;
        }

        var messages = new List<string>();
        if (_cmbLead is not null && _cmbLead.Items.Count == 0)
        {
            messages.Add("No active, open Buyer leads assigned to you are available.");
        }

        if (_cmbProperty is not null && _cmbProperty.Items.Count == 0)
        {
            messages.Add("No active Approved or Published properties are available.");
        }

        if (messages.Count > 0)
        {
            ShowBanner(string.Join(Environment.NewLine, messages), isError: true, showRetry: true);
        }
        else
        {
            HideBanner();
        }
    }

    private void UpdateControlsEnabledState()
    {
        bool lookupsReady = !_needsLeadsLoad && !_needsPropertiesLoad && !_isLoadingLookups;
        bool editable = _existing is null || (_existing.IsActive && SalesOpportunityStages.IsOpen(_existing.Stage));

        if (_cmbLead is not null)
        {
            _cmbLead.Enabled = !_isSaving && lookupsReady && _cmbLead.Items.Count > 0;
        }

        if (_cmbProperty is not null)
        {
            _cmbProperty.Enabled = !_isSaving && lookupsReady && _cmbProperty.Items.Count > 0;
        }

        _txtCode.Enabled = !_isSaving && editable;
        _txtTitle.Enabled = !_isSaving && editable;
        _txtEstimatedValue.Enabled = !_isSaving && editable;
        _chkExpectedClose.Enabled = !_isSaving && editable;
        _dtpExpectedClose.Enabled = !_isSaving && editable && _chkExpectedClose.Checked;
        _txtNotes.Enabled = !_isSaving && editable;

        bool canCreate = _existing is null
            && lookupsReady
            && _cmbLead is not null && _cmbLead.Items.Count > 0
            && _cmbProperty is not null && _cmbProperty.Items.Count > 0;

        bool canEdit = _existing is not null && editable;
        _btnSave.Enabled = !_isSaving && (canCreate || canEdit);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _existing is null
            ? "Create Sales Opportunity"
            : $"Update Opportunity — {_existing.OpportunityCode}";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subLine = _existing is null
            ? "Starts in Prospecting stage. Ownership is inherited automatically from the selected Buyer Lead and your Agent account."
            : $"Current Stage: {SalesOpportunityStages.ToDisplayLabel(_existing.Stage)}. Lead, Property, Stage, and Agent assignment are immutable here.";

        TextDraw.Draw(
            g,
            subLine,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        if (_cmbLead is not null && _cmbProperty is not null)
        {
            TextDraw.Draw(g, "Buyer Lead (Active Open Assigned Leads) *", lblFont,
                new Rectangle(_cmbLead.Left, _cmbLead.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
            TextDraw.Draw(g, "Property (Approved / Published) *", lblFont,
                new Rectangle(_cmbProperty.Left, _cmbProperty.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        }
        else if (_existing is not null)
        {
            string leadText = string.IsNullOrWhiteSpace(_existing.LeadName) ? $"Lead #{_existing.LeadId}" : _existing.LeadName;
            string propText = string.IsNullOrWhiteSpace(_existing.PropertyCode)
                ? $"Property #{_existing.PropertyId}"
                : $"{_existing.PropertyCode} — {_existing.PropertyName}";

            TextDraw.Draw(
                g,
                $"Buyer Lead: {leadText}",
                Theme.GetFont(ThemeFont.BodySemibold, this),
                new Rectangle(pad, this.Px(84), width, this.Px(22)),
                Theme.TextPrimary);

            TextDraw.Draw(
                g,
                $"Property: {propText}",
                Theme.GetFont(ThemeFont.SmallSemibold, this),
                new Rectangle(pad, this.Px(108), width, this.Px(20)),
                Theme.TextSecondary);
        }

        TextDraw.Draw(g, "Opportunity Code", lblFont,
            new Rectangle(_txtCode.Left, _txtCode.Top - this.Px(19), _txtCode.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Estimated Value (Optional)", lblFont,
            new Rectangle(_txtEstimatedValue.Left, _txtEstimatedValue.Top - this.Px(19), _txtEstimatedValue.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Opportunity Title *", lblFont,
            new Rectangle(_txtTitle.Left, _txtTitle.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Notes (Optional)", lblFont,
            new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int gap = this.Px(12);
                int halfW = (width - gap) / 2;
                int halfLastW = width - halfW - gap;

                int y = this.Px(104);
                if (_cmbLead is not null && _cmbProperty is not null)
                {
                    _cmbLead.Bounds = new Rectangle(pad, y, width, this.Px(30));
                    y += this.Px(54);
                    _cmbProperty.Bounds = new Rectangle(pad, y, width, this.Px(30));
                    y += this.Px(54);
                }
                else
                {
                    y = this.Px(154);
                }

                _txtCode.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _txtEstimatedValue.Bounds = new Rectangle(_txtCode.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(54);
                _txtTitle.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(44);
                _chkExpectedClose.Location = new Point(pad, y + this.Px(4));
                int dtpLeft = Math.Max(_chkExpectedClose.Right + this.Px(12), pad + this.Px(170));
                _dtpExpectedClose.Bounds = new Rectangle(dtpLeft, y, Math.Max(this.Px(140), pad + width - dtpLeft), this.Px(30));

                y += this.Px(54);
                _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(88));

                y = _txtNotes.Bottom + this.Px(14);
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

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int saveW = this.Px(172);
                int cancelW = this.Px(102);
                _btnSave.Bounds = new Rectangle(pad + width - saveW, footerPadY, saveW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _isLoadingLookups)
        {
            return;
        }

        if (!_controller.IsAgent)
        {
            ShowBanner("Only Agents can create or modify sales opportunities.", isError: true, showRetry: false);
            return;
        }

        if (_existing is not null && (!_existing.IsActive || !SalesOpportunityStages.IsOpen(_existing.Stage)))
        {
            ShowBanner("Only active Open sales opportunities can be edited.", isError: true, showRetry: false);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        if (_existing is null)
        {
            if (_cmbLead?.SelectedItem is not LeadChoice)
            {
                errors.Add("• Select an active open Buyer Lead.");
                _validation.MarkInvalid(_cmbLead);
            }

            if (_cmbProperty?.SelectedItem is not PropertyChoice)
            {
                errors.Add("• Select an active Approved or Published Property.");
                _validation.MarkInvalid(_cmbProperty);
            }
        }

        if (!InputValidation.ValidateRequiredText(_txtTitle.Text, "Opportunity Title", 200, out string title, out string? titleError))
        {
            errors.Add($"• {titleError}");
            _validation.MarkInvalid(_txtTitle);
        }

        if (!InputValidation.TryParsePositiveMoney(_txtEstimatedValue.Text, "Estimated Value", required: false, out decimal? estimatedValue, out string? estError))
        {
            errors.Add($"• {estError}");
            _validation.MarkInvalid(_txtEstimatedValue);
        }

        if (!InputValidation.ValidateOptionalText(_txtNotes.Text, "Notes", 1000, out string? notes, out string? notesError, allowMultiline: true))
        {
            errors.Add($"• {notesError}");
            _validation.MarkInvalid(_txtNotes);
        }

        if (errors.Count > 0)
        {
            ShowBanner(string.Join(Environment.NewLine, errors), isError: true, showRetry: false);
            _validation.FocusFirstInvalid();
            return;
        }

        DateOnly? expectedCloseDate = _chkExpectedClose.Checked
            ? DateOnly.FromDateTime(_dtpExpectedClose.Value.Date)
            : null;

        _isSaving = true;
        UpdateControlsEnabledState();
        _btnCancel.Enabled = false;
        HideBanner();

        try
        {
            if (_existing is null)
            {
                var dto = new CreateSalesOpportunityDto
                {
                    Title = title,
                    LeadId = ((LeadChoice)_cmbLead!.SelectedItem!).LeadId,
                    PropertyId = ((PropertyChoice)_cmbProperty!.SelectedItem!).PropertyId,
                    EstimatedValue = estimatedValue,
                    ExpectedCloseDate = expectedCloseDate,
                    Notes = notes,
                };
                SavedOpportunity = await _controller.CreateOpportunityAsync(dto, _dialogCts.Token);
            }
            else
            {
                var dto = new UpdateSalesOpportunityDto
                {
                    OpportunityCode = _existing.OpportunityCode,
                    Title = title,
                    EstimatedValue = estimatedValue,
                    ExpectedCloseDate = expectedCloseDate,
                    Notes = notes,
                };
                SavedOpportunity = await _controller.UpdateOpportunityAsync(_existing.SalesOpportunityId, dto, _dialogCts.Token);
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
                var fieldMap = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["OpportunityCode"] = _txtCode,
                    ["Code"] = _txtCode,
                    ["Title"] = _txtTitle,
                    ["EstimatedValue"] = _txtEstimatedValue,
                    ["ExpectedCloseDate"] = _dtpExpectedClose,
                    ["Notes"] = _txtNotes,
                };
                if (_cmbLead is not null) fieldMap["LeadId"] = _cmbLead;
                if (_cmbProperty is not null) fieldMap["PropertyId"] = _cmbProperty;

                _validation.ApplyApiFieldErrors(ex, fieldMap);
                ShowBanner(ex.Message, isError: true, showRetry: false);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedSaveError("saving the sales opportunity"), isError: true, showRetry: false);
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
        if (isError)
        {
            _shell.ScrollControlIntoView(_statusBanner);
        }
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

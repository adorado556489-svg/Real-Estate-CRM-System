using System.ComponentModel;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Agent modal dialog for scheduling or updating a Viewing Appointment.
/// AssignedAgentUserId and workflow status transitions are controlled strictly by RealEstate.api.
/// </summary>
public sealed class AppointmentEditorDialog : Form
{
    private sealed record LeadChoice(int LeadId, string DisplayText, bool IsEligible)
    {
        public override string ToString() => DisplayText;
    }

    private sealed record PropertyChoice(int PropertyId, string DisplayText, bool IsEligible)
    {
        public override string ToString() => DisplayText;
    }

    private readonly CrmApiClient _api;
    private readonly ViewingAppointmentDto? _existing;
    private readonly int? _preselectedLeadId;
    private readonly int? _preselectedPropertyId;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox _cmbLead;
    private readonly ComboBox _cmbProperty;
    private readonly DateTimePicker _dtpStart;
    private readonly DateTimePicker _dtpEnd;
    private readonly TextBox _txtNotes;
    private readonly TextBox _txtOutcomeNotes;

    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;

    private IReadOnlyList<LeadDto>? _leads;
    private IReadOnlyList<PropertyDto>? _properties;
    private bool _needsLeadsLoad;
    private bool _needsPropertiesLoad;
    private bool _isLoadingLookups;
    private bool _isSaving;
    private bool _isUpdatingPickers;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ViewingAppointmentDto? SavedAppointment { get; private set; }

    public AppointmentEditorDialog(
        CrmApiClient api,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        IReadOnlyList<PropertyDto>? availableProperties = null,
        int? preselectedLeadId = null,
        int? preselectedPropertyId = null)
        : this(api, existing: null, assignedLeads, availableProperties, preselectedLeadId, preselectedPropertyId, internalInit: true)
    {
    }

    public AppointmentEditorDialog(
        CrmApiClient api,
        ViewingAppointmentDto existing,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        IReadOnlyList<PropertyDto>? availableProperties = null)
        : this(
            api,
            existing ?? throw new ArgumentNullException(nameof(existing)),
            assignedLeads,
            availableProperties,
            preselectedLeadId: existing.LeadId,
            preselectedPropertyId: existing.PropertyId,
            internalInit: true)
    {
    }

    private AppointmentEditorDialog(
        CrmApiClient api,
        ViewingAppointmentDto? existing,
        IReadOnlyList<LeadDto>? assignedLeads,
        IReadOnlyList<PropertyDto>? availableProperties,
        int? preselectedLeadId,
        int? preselectedPropertyId,
        bool internalInit)
    {
        _ = internalInit;
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _existing = existing;
        _preselectedLeadId = preselectedLeadId;
        _preselectedPropertyId = preselectedPropertyId;
        _leads = assignedLeads;
        _properties = availableProperties;
        _needsLeadsLoad = assignedLeads is null;
        _needsPropertiesLoad = availableProperties is null;

        Text = existing is null
            ? "Schedule Viewing Appointment"
            : $"Edit Viewing Appointment #{existing.ViewingAppointmentId}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ClientSize = new Size(this.Px(600), this.Px(590));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbLead = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _cmbProperty = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        DateTime initialStartLocal;
        DateTime initialEndLocal;
        if (existing is not null)
        {
            initialStartLocal = UtcDateHelper.FromUtcToLocal(existing.ScheduledStartAt);
            initialEndLocal = UtcDateHelper.FromUtcToLocal(existing.ScheduledEndAt);
        }
        else
        {
            DateTime nextHour = DateTime.Now.AddHours(1);
            initialStartLocal = new DateTime(nextHour.Year, nextHour.Month, nextHour.Day, nextHour.Hour, 0, 0, DateTimeKind.Local);
            initialEndLocal = initialStartLocal.AddHours(1);
        }

        _dtpStart = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = initialStartLocal,
        };
        _dtpStart.ValueChanged += OnStartPickerChanged;

        _dtpEnd = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = initialEndLocal,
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

        _txtOutcomeNotes = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.OutcomeNotes ?? string.Empty,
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Schedule Appointment" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        Controls.AddRange(
        [
            _cmbLead,
            _cmbProperty,
            _dtpStart,
            _dtpEnd,
            _txtNotes,
            _txtOutcomeNotes,
            _statusBanner,
            _btnCancel,
            _btnSave,
        ]);

        if (_needsLeadsLoad || _needsPropertiesLoad)
        {
            _cmbLead.Enabled = !_needsLeadsLoad;
            _cmbProperty.Enabled = !_needsPropertiesLoad;
            _btnSave.Enabled = false;
        }

        if (!_needsLeadsLoad)
        {
            PopulateLeadChoices(_leads!);
        }

        if (!_needsPropertiesLoad)
        {
            PopulatePropertyChoices(_properties!);
        }

        if (!_needsLeadsLoad && !_needsPropertiesLoad)
        {
            EvaluateInitialEligibilityBanner();
        }

        if (existing is not null && !ViewingAppointmentStatuses.IsActiveSchedulingStatus(existing.Status))
        {
            _btnSave.Enabled = false;
            ShowBanner(
                $"Appointment #{existing.ViewingAppointmentId} has status '{ViewingAppointmentStatuses.ToDisplayLabel(existing.Status)}' and can no longer be edited.",
                isError: true,
                showRetry: false);
        }

        LayoutControls();
    }

    private void OnStartPickerChanged(object? sender, EventArgs e)
    {
        if (_isUpdatingPickers || _existing is not null)
        {
            return;
        }

        DateTime startLocal = UtcDateHelper.StripSeconds(_dtpStart.Value);
        DateTime endLocal = UtcDateHelper.StripSeconds(_dtpEnd.Value);
        if (endLocal <= startLocal)
        {
            _isUpdatingPickers = true;
            try
            {
                _dtpEnd.Value = startLocal.AddHours(1);
            }
            finally
            {
                _isUpdatingPickers = false;
            }
        }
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
        _cmbLead.Enabled = false;
        _cmbProperty.Enabled = false;
        _btnSave.Enabled = false;
        _btnRetry.Enabled = false;
        ShowBanner("Loading eligible Buyer leads and schedulable properties...", isError: false, showRetry: false);

        try
        {
            Task<List<LeadDto>>? leadsTask = _needsLeadsLoad ? _api.GetLeadsAsync(_dialogCts.Token) : null;
            Task<List<PropertyDto>>? propertiesTask = _needsPropertiesLoad ? _api.GetPropertiesAsync(cancellationToken: _dialogCts.Token) : null;

            if (leadsTask is not null && propertiesTask is not null)
            {
                await Task.WhenAll(leadsTask, propertiesTask);
            }
            else if (leadsTask is not null)
            {
                await leadsTask;
            }
            else if (propertiesTask is not null)
            {
                await propertiesTask;
            }

            if (IsDisposed)
            {
                return;
            }

            if (leadsTask is not null)
            {
                _leads = leadsTask.Result;
                _needsLeadsLoad = false;
                PopulateLeadChoices(_leads);
            }

            if (propertiesTask is not null)
            {
                _properties = propertiesTask.Result;
                _needsPropertiesLoad = false;
                PopulatePropertyChoices(_properties);
            }

            EvaluateInitialEligibilityBanner();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while loading lookups.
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
                ShowBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unable to load leads or properties: {ex.Message}", isError: true, showRetry: true);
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
        _cmbLead.Items.Clear();

        var eligible = leads
            .Where(l => l.IsActive && LeadTypes.IsBuyer(l.LeadType) && !LeadStatuses.IsClosedOrLost(l.Status))
            .OrderBy(l => l.LeadCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int selectedIndex = 0;

        if (_existing is not null && eligible.All(l => l.LeadId != _existing.LeadId))
        {
            var matched = leads.FirstOrDefault(l => l.LeadId == _existing.LeadId);
            string reasonLabel = matched is not null
                ? $"{matched.LeadCode} — {matched.FullName} ({matched.LeadType}, {matched.Status}) [Ineligible]"
                : $"Lead #{_existing.LeadId} [Reassigned or Archived — Select Eligible Buyer Lead]";
            _cmbLead.Items.Add(new LeadChoice(_existing.LeadId, reasonLabel, IsEligible: false));
            selectedIndex = 0;
        }

        foreach (var lead in eligible)
        {
            int idx = _cmbLead.Items.Add(new LeadChoice(
                lead.LeadId,
                $"{lead.LeadCode} — {lead.FullName} ({lead.Status})",
                IsEligible: true));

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
        _cmbProperty.Items.Clear();

        var schedulable = properties
            .Where(p => p.IsActive && PropertyListingStatuses.IsSchedulable(p.ListingStatus))
            .OrderBy(p => p.PropertyCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int selectedIndex = 0;

        if (_existing is not null && schedulable.All(p => p.PropertyId != _existing.PropertyId))
        {
            var matched = properties.FirstOrDefault(p => p.PropertyId == _existing.PropertyId);
            string reasonLabel = matched is not null
                ? $"{matched.PropertyCode} — {matched.PropertyName} ({PropertyListingStatuses.ToDisplayLabel(matched.ListingStatus)}) [Unavailable]"
                : $"Property #{_existing.PropertyId} [Unavailable / Unpublished — Select Schedulable Property]";
            _cmbProperty.Items.Add(new PropertyChoice(_existing.PropertyId, reasonLabel, IsEligible: false));
            selectedIndex = 0;
        }

        foreach (var prop in schedulable)
        {
            int idx = _cmbProperty.Items.Add(new PropertyChoice(
                prop.PropertyId,
                $"{prop.PropertyCode} — {prop.PropertyName} ({PropertyListingStatuses.ToDisplayLabel(prop.ListingStatus)})",
                IsEligible: true));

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

    private void EvaluateInitialEligibilityBanner()
    {
        if (_existing is not null && !ViewingAppointmentStatuses.IsActiveSchedulingStatus(_existing.Status))
        {
            return;
        }

        bool hasEligibleLead = _cmbLead.Items.Cast<LeadChoice>().Any(c => c.IsEligible);
        bool hasEligibleProperty = _cmbProperty.Items.Cast<PropertyChoice>().Any(c => c.IsEligible);

        var warnings = new List<string>();
        if (!hasEligibleLead)
        {
            warnings.Add("No active, open Buyer leads assigned to you are available for viewing appointments.");
        }
        else if (_cmbLead.SelectedItem is LeadChoice selectedLead && !selectedLead.IsEligible)
        {
            warnings.Add("The current Lead on this appointment is no longer an active open Buyer lead assigned to you. Select an eligible Buyer lead to reschedule, or close and Cancel the appointment.");
        }

        if (!hasEligibleProperty)
        {
            warnings.Add("No Approved or Published active properties are available to schedule.");
        }
        else if (_cmbProperty.SelectedItem is PropertyChoice selectedProp && !selectedProp.IsEligible)
        {
            warnings.Add("The current Property is no longer Approved or Published. Select a schedulable property to update.");
        }

        if (warnings.Count > 0)
        {
            ShowBanner(string.Join(Environment.NewLine, warnings), isError: true, showRetry: _needsLeadsLoad || _needsPropertiesLoad || !hasEligibleLead || !hasEligibleProperty);
        }
        else
        {
            HideBanner();
        }
    }

    private void UpdateControlsEnabledState()
    {
        bool lookupsReady = !_needsLeadsLoad && !_needsPropertiesLoad && !_isLoadingLookups;
        bool hasAnyLead = _cmbLead.Items.Count > 0;
        bool hasAnyProperty = _cmbProperty.Items.Count > 0;
        bool hasEligibleLead = _cmbLead.Items.Cast<LeadChoice>().Any(c => c.IsEligible);
        bool hasEligibleProperty = _cmbProperty.Items.Cast<PropertyChoice>().Any(c => c.IsEligible);
        bool activeStatus = _existing is null || ViewingAppointmentStatuses.IsActiveSchedulingStatus(_existing.Status);

        _cmbLead.Enabled = !_isSaving && lookupsReady && hasAnyLead && activeStatus;
        _cmbProperty.Enabled = !_isSaving && lookupsReady && hasAnyProperty && activeStatus;
        _dtpStart.Enabled = !_isSaving && activeStatus;
        _dtpEnd.Enabled = !_isSaving && activeStatus;
        _txtNotes.Enabled = !_isSaving && activeStatus;
        _txtOutcomeNotes.Enabled = !_isSaving && activeStatus;
        _btnSave.Enabled = !_isSaving && lookupsReady && activeStatus && hasEligibleLead && hasEligibleProperty;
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
            ? "Schedule Viewing Appointment"
            : $"Update Viewing Appointment #{_existing.ViewingAppointmentId}";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subLine = _existing is null
            ? "Starts in Scheduled status and is assigned automatically to your Agent account. Times use your local timezone and are saved in UTC."
            : $"Current Status: {ViewingAppointmentStatuses.ToDisplayLabel(_existing.Status)}. Times use your local timezone and are validated against overlapping Property/Agent bookings.";

        TextDraw.Draw(
            g,
            subLine,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        TextDraw.Draw(g, "Buyer Lead (Active Open Assigned Leads) *", lblFont,
            new Rectangle(_cmbLead.Left, _cmbLead.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Property (Approved / Published) *", lblFont,
            new Rectangle(_cmbProperty.Left, _cmbProperty.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Start Date & Time (Local) *", lblFont,
            new Rectangle(_dtpStart.Left, _dtpStart.Top - this.Px(19), _dtpStart.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "End Date & Time (Local) *", lblFont,
            new Rectangle(_dtpEnd.Left, _dtpEnd.Top - this.Px(19), _dtpEnd.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Notes (Optional)", lblFont,
            new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Outcome Notes (Optional)", lblFont,
            new Rectangle(_txtOutcomeNotes.Left, _txtOutcomeNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
        int gap = this.Px(12);
        int halfW = (width - gap) / 2;
        int halfLastW = width - halfW - gap;

        int y = this.Px(104);
        _cmbLead.Bounds = new Rectangle(pad, y, width, this.Px(30));

        y += this.Px(54);
        _cmbProperty.Bounds = new Rectangle(pad, y, width, this.Px(30));

        y += this.Px(54);
        _dtpStart.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
        _dtpEnd.Bounds = new Rectangle(_dtpStart.Right + gap, y, halfLastW, this.Px(30));

        y += this.Px(54);
        _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(74));

        y += this.Px(98);
        _txtOutcomeNotes.Bounds = new Rectangle(pad, y, width, this.Px(68));

        y = _txtOutcomeNotes.Bottom + this.Px(14);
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

        int btnH = this.Px(38);
        int saveW = this.Px(176);
        int cancelW = this.Px(102);
        _btnSave.Bounds = new Rectangle(pad + width - saveW, y, saveW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, y, cancelW, btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _isLoadingLookups)
        {
            return;
        }

        if (!_api.Session.IsAgent)
        {
            ShowBanner("Only Agents can schedule or modify viewing appointments.", isError: true, showRetry: false);
            return;
        }

        if (_existing is not null && !ViewingAppointmentStatuses.IsActiveSchedulingStatus(_existing.Status))
        {
            ShowBanner($"Cannot update appointment #{_existing.ViewingAppointmentId} while status is '{_existing.Status}'.", isError: true, showRetry: false);
            return;
        }

        var errors = new List<string>();

        if (_cmbLead.SelectedItem is not LeadChoice selectedLead || !selectedLead.IsEligible)
        {
            errors.Add("• Select an eligible active, open Buyer Lead assigned to you.");
        }

        if (_cmbProperty.SelectedItem is not PropertyChoice selectedProp || !selectedProp.IsEligible)
        {
            errors.Add("• Select an active Property with Approved or Published listing status.");
        }

        DateTime startLocal = UtcDateHelper.StripSeconds(_dtpStart.Value);
        DateTime endLocal = UtcDateHelper.StripSeconds(_dtpEnd.Value);
        DateTimeOffset startUtc = UtcDateHelper.ToUtcOffset(startLocal);
        DateTimeOffset endUtc = UtcDateHelper.ToUtcOffset(endLocal);

        if (endUtc <= startUtc)
        {
            errors.Add("• End date & time must be later than Start date & time.");
        }

        string? notes = string.IsNullOrWhiteSpace(_txtNotes.Text) ? null : _txtNotes.Text.Trim();
        if (notes is not null && notes.Length > 1000)
        {
            errors.Add("• Notes cannot exceed 1000 characters.");
        }

        string? outcomeNotes = string.IsNullOrWhiteSpace(_txtOutcomeNotes.Text) ? null : _txtOutcomeNotes.Text.Trim();
        if (outcomeNotes is not null && outcomeNotes.Length > 1000)
        {
            errors.Add("• Outcome Notes cannot exceed 1000 characters.");
        }

        if (errors.Count > 0)
        {
            ShowBanner(string.Join(Environment.NewLine, errors), isError: true, showRetry: false);
            return;
        }

        var dto = new SaveViewingAppointmentDto
        {
            LeadId = ((LeadChoice)_cmbLead.SelectedItem!).LeadId,
            PropertyId = ((PropertyChoice)_cmbProperty.SelectedItem!).PropertyId,
            ScheduledStartAt = startUtc,
            ScheduledEndAt = endUtc,
            Notes = notes,
            OutcomeNotes = outcomeNotes,
        };

        _isSaving = true;
        UpdateControlsEnabledState();
        _btnCancel.Enabled = false;
        HideBanner();

        try
        {
            SavedAppointment = _existing is null
                ? await _api.CreateViewingAppointmentAsync(dto, _dialogCts.Token)
                : await _api.UpdateViewingAppointmentAsync(_existing.ViewingAppointmentId, dto, _dialogCts.Token);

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
                ShowBanner(ex.Message, isError: true, showRetry: false);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unexpected error: {ex.Message}", isError: true, showRetry: false);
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
        _btnRetry.Visible = showRetry;
        _statusBanner.Visible = true;
        LayoutControls();
        Invalidate();
    }

    private void HideBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            _btnRetry.Visible = false;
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

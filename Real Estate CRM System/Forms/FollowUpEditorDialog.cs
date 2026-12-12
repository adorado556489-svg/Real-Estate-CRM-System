using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Agent modal dialog for creating or editing a Follow-Up Activity.
/// AssignedAgentUserId and CompletedAt are derived/managed strictly by RealEstate.api.
/// </summary>
public sealed class FollowUpEditorDialog : Form
{
    private sealed record LeadChoice(int LeadId, string DisplayText)
    {
        public override string ToString() => DisplayText;
    }

    private readonly FollowUpsController _controller;
    private readonly FollowUpAgendaItemDto? _existing;
    private readonly int? _preselectedLeadId;
    private readonly bool _needsLeadsLoad;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox? _cmbLead;
    private readonly TextBox _txtTitle;
    private readonly DateTimePicker _dtpDueDate;
    private readonly ComboBox _cmbStatus;
    private readonly TextBox _txtDescription;

    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isLoadingLeads;
    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FollowUpActivityDto? SavedFollowUp { get; private set; }

    public FollowUpEditorDialog(
        CrmApiClient api,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        int? preselectedLeadId = null)
        : this(
            new FollowUpsController(api ?? throw new ArgumentNullException(nameof(api))),
            assignedLeads,
            preselectedLeadId)
    {
    }

    public FollowUpEditorDialog(
        FollowUpsController controller,
        IReadOnlyList<LeadDto>? assignedLeads = null,
        int? preselectedLeadId = null)
        : this(controller, existing: null, isInternal: true)
    {
        _preselectedLeadId = preselectedLeadId;

        _cmbLead = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = Theme.GetFont(ThemeFont.Body, this),
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbLead, this);
        _shell.BodyCanvas.Controls.Add(_cmbLead);
        _validation.AttachAutoClear(_cmbLead);

        if (assignedLeads is not null)
        {
            PopulateLeadChoices(assignedLeads);
            _needsLeadsLoad = false;
        }
        else
        {
            _cmbLead.Enabled = false;
            _btnSave.Enabled = false;
            _needsLeadsLoad = true;
        }

        LayoutControls();
    }

    public FollowUpEditorDialog(CrmApiClient api, FollowUpAgendaItemDto existing)
        : this(
            new FollowUpsController(api ?? throw new ArgumentNullException(nameof(api))),
            existing)
    {
    }

    public FollowUpEditorDialog(FollowUpsController controller, FollowUpAgendaItemDto existing)
        : this(controller, (FollowUpAgendaItemDto?)existing ?? throw new ArgumentNullException(nameof(existing)), isInternal: true)
    {
        LayoutControls();
    }

    private FollowUpEditorDialog(FollowUpsController controller, FollowUpAgendaItemDto? existing, bool isInternal = true)
    {
        _ = isInternal;
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _existing = existing;

        Text = existing is null ? "Schedule Follow-Up Activity" : $"Edit Follow-Up #{existing.FollowUpActivityId}";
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

        _txtTitle = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Title ?? string.Empty,
        };

        _dtpDueDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "MMM d, yyyy h:mm tt",
            Font = bodyFont,
            Value = existing is not null
                ? UtcDateHelper.FromUtcToLocal(existing.DueDate)
                : DateTime.Now.AddDays(1),
        };

        _cmbStatus = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbStatus, this);
        _cmbStatus.Items.AddRange(FollowUpStatuses.All);
        SelectMatchingStatus(existing?.Status ?? FollowUpStatuses.Pending);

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
        _btnRetry.Click += async (_, _) => await LoadEligibleLeadsAsync();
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Follow-Up" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtTitle,
            _dtpDueDate,
            _cmbStatus,
            _txtDescription,
            _statusBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtTitle, _dtpDueDate, _cmbStatus, _txtDescription);

        if (existing is not null && LeadStatuses.IsClosedOrLost(existing.LeadStatus))
        {
            SetEditableFieldsEnabled(false);
            _btnSave.Enabled = false;
            ShowBanner($"Lead '{existing.LeadCode}' has status '{existing.LeadStatus}'. Follow-ups under Closed or Lost leads are read-only.", isError: true, showRetry: false);
        }
    }

    private void SelectMatchingStatus(string status)
    {
        for (int i = 0; i < _cmbStatus.Items.Count; i++)
        {
            if (string.Equals(_cmbStatus.Items[i]?.ToString(), status, StringComparison.OrdinalIgnoreCase))
            {
                _cmbStatus.SelectedIndex = i;
                return;
            }
        }

        if (_cmbStatus.Items.Count > 0)
        {
            _cmbStatus.SelectedIndex = 0;
        }
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode && _needsLeadsLoad)
        {
            await LoadEligibleLeadsAsync();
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

        foreach (var lead in leads.Where(l => l.IsActive && !LeadStatuses.IsClosedOrLost(l.Status)))
        {
            int idx = _cmbLead.Items.Add(new LeadChoice(
                lead.LeadId,
                $"{lead.LeadCode} — {lead.FullName} ({lead.LeadType}, {lead.Status})"));
            if (_preselectedLeadId.HasValue && lead.LeadId == _preselectedLeadId.Value)
            {
                selectedIndex = idx;
            }
        }

        bool hasEligible = _cmbLead.Items.Count > 0;
        _cmbLead.Enabled = hasEligible;
        _btnSave.Enabled = hasEligible;

        if (hasEligible)
        {
            _cmbLead.SelectedIndex = selectedIndex;
            HideBanner();
        }
        else
        {
            ShowBanner("No active open leads are assigned to you. Create or reopen a lead before scheduling a follow-up.", isError: true, showRetry: true);
        }
    }

    private async Task LoadEligibleLeadsAsync()
    {
        if (_cmbLead is null || _isLoadingLeads || IsDisposed)
        {
            return;
        }

        _isLoadingLeads = true;
        _cmbLead.Enabled = false;
        _btnSave.Enabled = false;
        _btnRetry.Enabled = false;
        ShowBanner("Loading your assigned active leads...", isError: false, showRetry: false);

        try
        {
            var result = await _controller.LoadLeadsForEditorAsync(_dialogCts.Token);
            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded)
            {
                ShowBanner(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedLoadError("assigned leads"), isError: true, showRetry: true);
                return;
            }

            PopulateLeadChoices(result.Leads);
        }
        finally
        {
            _isLoadingLeads = false;
            if (!IsDisposed)
            {
                _btnRetry.Enabled = true;
                bool hasEligible = _cmbLead.Items.Count > 0 && !_isSaving;
                _cmbLead.Enabled = hasEligible;
                _btnSave.Enabled = hasEligible;
            }
        }
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _existing is null
            ? "Schedule Follow-Up Activity"
            : $"Update Follow-Up #{_existing.FollowUpActivityId}";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subLine = "Assigned automatically to your Agent account. Due date uses your local timezone (stored in UTC); CompletedAt is server-managed.";
        var subFont = Theme.GetFont(ThemeFont.Small, this);
        int subH = Math.Max(this.Px(24), TextDraw.MeasureWrapped(subLine, subFont, width).Height + this.Px(4));
        TextDraw.Draw(
            g,
            subLine,
            subFont,
            new Rectangle(pad, this.Px(44), width, subH),
            Theme.TextSecondary,
            TextDraw.WordWrapLeft);

        if (_cmbLead is not null)
        {
            TextDraw.Draw(g, "Related Lead (Open Active Leads) *", lblFont,
                new Rectangle(_cmbLead.Left, _cmbLead.Top - this.Px(19), width, this.Px(18)),
                Theme.TextSecondary);
        }
        else if (_existing is not null)
        {
            TextDraw.Draw(
                g,
                $"Lead: {_existing.LeadCode} — {_existing.LeadFullName} ({_existing.LeadType} • {_existing.LeadStatus})",
                Theme.GetFont(ThemeFont.BodySemibold, this),
                new Rectangle(pad, this.Px(44) + subH + this.Px(6), width, this.Px(22)),
                Theme.TextPrimary);
        }

        TextDraw.Draw(g, "Title *", lblFont, new Rectangle(_txtTitle.Left, _txtTitle.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Due Date & Time (Local) *", lblFont, new Rectangle(_dtpDueDate.Left, _dtpDueDate.Top - this.Px(19), _dtpDueDate.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Status *", lblFont, new Rectangle(_cmbStatus.Left, _cmbStatus.Top - this.Px(19), _cmbStatus.Width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Description (Optional)", lblFont, new Rectangle(_txtDescription.Left, _txtDescription.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 152);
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

                string subLine = "Assigned automatically to your Agent account. Due date uses your local timezone (stored in UTC); CompletedAt is server-managed.";
                int subH = Math.Max(this.Px(24), TextDraw.MeasureWrapped(subLine, Theme.GetFont(ThemeFont.Small, this), width).Height + this.Px(4));
                int y = this.Px(44) + subH + this.Px(24);
                if (_cmbLead is not null)
                {
                    _cmbLead.Bounds = new Rectangle(pad, y, width, this.Px(30));
                    y += this.Px(54);
                }
                else
                {
                    y += this.Px(28);
                }

                _txtTitle.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _dtpDueDate.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
                _cmbStatus.Bounds = new Rectangle(_dtpDueDate.Right + gap, y, halfLastW, this.Px(30));

                y += this.Px(56);
                _txtDescription.Bounds = new Rectangle(pad, y, width, this.Px(86));

                y = _txtDescription.Bottom + this.Px(14);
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

    private async Task SaveAsync()
    {
        if (_isSaving || _isLoadingLeads)
        {
            return;
        }

        if (!_controller.IsAgent)
        {
            ShowBanner("Only Agents can create or modify follow-up activities.", isError: true, showRetry: false);
            return;
        }

        if (_existing is not null && LeadStatuses.IsClosedOrLost(_existing.LeadStatus))
        {
            ShowBanner($"Cannot modify follow-ups for Lead '{_existing.LeadCode}' because its status is '{_existing.LeadStatus}'.", isError: true, showRetry: false);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        int leadId = 0;
        if (_existing is not null)
        {
            leadId = _existing.LeadId;
        }
        else if (_cmbLead?.SelectedItem is LeadChoice selectedLead && selectedLead.LeadId > 0)
        {
            leadId = selectedLead.LeadId;
        }
        else
        {
            errors.Add("• Select an active open Lead.");
            _validation.MarkInvalid(_cmbLead);
        }

        if (!InputValidation.ValidateRequiredText(_txtTitle.Text, "Title", 200, out string title, out string? titleErr))
        {
            errors.Add($"• {titleErr}");
            _validation.MarkInvalid(_txtTitle);
        }

        if (_dtpDueDate.Value.Year < 1900)
        {
            errors.Add("• Due Date cannot be earlier than year 1900.");
            _validation.MarkInvalid(_dtpDueDate);
        }

        string status = _cmbStatus.SelectedItem?.ToString() ?? string.Empty;
        if (!FollowUpStatuses.All.Any(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"• Status must be one of: {string.Join(", ", FollowUpStatuses.All)}.");
            _validation.MarkInvalid(_cmbStatus);
        }

        if (!InputValidation.ValidateOptionalText(_txtDescription.Text, "Description", 1000, out string? description, out string? descErr, allowMultiline: true))
        {
            errors.Add($"• {descErr}");
            _validation.MarkInvalid(_txtDescription);
        }

        if (errors.Count > 0)
        {
            ShowBanner(string.Join(Environment.NewLine, errors), isError: true, showRetry: false);
            _validation.FocusFirstInvalid();
            return;
        }

        DateTime dueLocal = UtcDateHelper.StripSeconds(_dtpDueDate.Value);
        var dto = new SaveFollowUpActivityDto
        {
            Title = title,
            Description = description,
            DueDate = UtcDateHelper.ToUtc(dueLocal),
            Status = status,
        };

        _isSaving = true;
        if (_cmbLead is not null)
        {
            _cmbLead.Enabled = false;
        }
        SetEditableFieldsEnabled(false);

        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        HideBanner();

        try
        {
            var result = await _controller.SaveFollowUpAsync(
                leadId,
                _existing?.FollowUpActivityId,
                dto,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded)
            {
                if (result.ApiError is not null)
                {
                    _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Title"] = _txtTitle,
                        ["DueDate"] = _dtpDueDate,
                        ["Status"] = _cmbStatus,
                        ["Description"] = _txtDescription,
                    });
                }

                ShowBanner(
                    result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("saving this follow-up activity"),
                    isError: true,
                    showRetry: false);
                return;
            }

            SavedFollowUp = result.FollowUp;
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                bool allowSave = _existing is not null
                    ? !LeadStatuses.IsClosedOrLost(_existing.LeadStatus)
                    : (_cmbLead is not null && _cmbLead.Items.Count > 0);

                if (_cmbLead is not null)
                {
                    _cmbLead.Enabled = _cmbLead.Items.Count > 0;
                }

                SetEditableFieldsEnabled(_existing is null || !LeadStatuses.IsClosedOrLost(_existing.LeadStatus));
                _btnSave.Enabled = allowSave;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void SetEditableFieldsEnabled(bool enabled)
    {
        _txtTitle.Enabled = enabled;
        _dtpDueDate.Enabled = enabled;
        _cmbStatus.Enabled = enabled;
        _txtDescription.Enabled = enabled;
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

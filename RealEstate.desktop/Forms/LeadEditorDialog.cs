using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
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

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(owner.Px(120), width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        return Math.Max(minHeight, measured.Height + owner.Px(verticalPadding));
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

    private readonly CrmApiClient _api;
    private readonly LeadDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCode;
    private readonly ComboBox _cmbType;
    private readonly ComboBox _cmbStatus;
    private readonly TextBox _txtFirstName;
    private readonly TextBox _txtLastName;
    private readonly TextBox _txtEmail;
    private readonly TextBox _txtPhone;
    private readonly ComboBox _cmbSource;
    private readonly TextBox _txtNotes;

    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LeadDto? SavedLead { get; private set; }

    public LeadEditorDialog(CrmApiClient api, LeadDto? existing = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(580), this.Px(560));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtCode = new TextBox
        {
            MaxLength = 50,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.LeadCode ?? string.Empty,
        };

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbType.Items.AddRange(LeadTypes.All);
        SelectMatchingItem(_cmbType, existing?.LeadType ?? LeadTypes.Buyer);

        _cmbStatus = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbStatus.Items.AddRange(LeadStatuses.All);
        SelectMatchingItem(_cmbStatus, existing?.Status ?? LeadStatuses.New);

        _txtFirstName = new TextBox
        {
            MaxLength = 100,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.FirstName ?? string.Empty,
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
            Text = "Note: Changing Lead Type is blocked if incompatible child records exist. Setting Status to Closed or Lost makes child records read-only and is blocked while open sales opportunities or submitted offers exist.",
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

        Controls.AddRange(
        [
            _txtCode,
            _cmbType,
            _cmbStatus,
            _txtFirstName,
            _txtLastName,
            _txtEmail,
            _txtPhone,
            _cmbSource,
            _txtNotes,
            _infoBanner,
            _errorBanner,
            _btnCancel,
            _btnSave,
        ]);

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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = ClientSize.Width - pad * 2;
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

        DrawLabel(g, labelFont, "Lead Code *", _txtCode.Left, _txtCode.Top - this.Px(20), _txtCode.Width);
        DrawLabel(g, labelFont, "Lead Type *", _cmbType.Left, _cmbType.Top - this.Px(20), _cmbType.Width);
        DrawLabel(g, labelFont, "Status *", _cmbStatus.Left, _cmbStatus.Top - this.Px(20), _cmbStatus.Width);
        DrawLabel(g, labelFont, "First Name *", _txtFirstName.Left, _txtFirstName.Top - this.Px(20), _txtFirstName.Width);
        DrawLabel(g, labelFont, "Last Name *", _txtLastName.Left, _txtLastName.Top - this.Px(20), _txtLastName.Width);
        DrawLabel(g, labelFont, "Email (Email or Phone req.)", _txtEmail.Left, _txtEmail.Top - this.Px(20), _txtEmail.Width);
        DrawLabel(g, labelFont, "Phone Number", _txtPhone.Left, _txtPhone.Top - this.Px(20), _txtPhone.Width);
        DrawLabel(g, labelFont, "Source (Optional)", _cmbSource.Left, _cmbSource.Top - this.Px(20), _cmbSource.Width);
        DrawLabel(g, labelFont, "Notes (Optional)", _txtNotes.Left, _txtNotes.Top - this.Px(20), _txtNotes.Width);
    }

    private void DrawLabel(Graphics g, Font font, string text, int x, int y, int width) =>
        TextDraw.Draw(g, text, font, new Rectangle(x, y, Math.Max(width, this.Px(140)), this.Px(18)), Theme.TextSecondary);

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int width = ClientSize.Width - pad * 2;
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
        _txtFirstName.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
        _txtLastName.Bounds = new Rectangle(_txtFirstName.Right + gap, y, halfLastW, this.Px(30));

        y += this.Px(56);
        _txtEmail.Bounds = new Rectangle(pad, y, halfW, this.Px(30));
        _txtPhone.Bounds = new Rectangle(_txtEmail.Right + gap, y, halfLastW, this.Px(30));

        y += this.Px(56);
        _cmbSource.Bounds = new Rectangle(pad, y, width, this.Px(30));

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

        int btnW = this.Px(146);
        int btnH = this.Px(38);
        _btnSave.Bounds = new Rectangle(pad + width - btnW, y, btnW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - this.Px(104), y, this.Px(104), btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(22));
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

        if (!_api.Session.IsAgent)
        {
            ShowError("Only Agents can create or update leads.");
            return;
        }

        string leadCode = _txtCode.Text.Trim();
        string leadType = _cmbType.SelectedItem?.ToString() ?? string.Empty;
        string status = _cmbStatus.SelectedItem?.ToString() ?? string.Empty;
        string firstName = _txtFirstName.Text.Trim();
        string lastName = _txtLastName.Text.Trim();
        string? email = NullIfBlank(_txtEmail.Text);
        string? phone = NullIfBlank(_txtPhone.Text);
        string? source = NullIfBlank(_cmbSource.Text);
        string? notes = NullIfBlank(_txtNotes.Text);

        var clientErrors = new List<string>();
        if (leadCode.Length == 0)
        {
            clientErrors.Add("• LeadCode is required.");
        }
        else if (leadCode.Length > 50)
        {
            clientErrors.Add("• LeadCode cannot exceed 50 characters.");
        }

        if (!LeadTypes.All.Any(t => string.Equals(t, leadType, StringComparison.OrdinalIgnoreCase)))
        {
            clientErrors.Add($"• LeadType must be one of: {string.Join(", ", LeadTypes.All)}.");
        }

        if (!LeadStatuses.All.Any(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase)))
        {
            clientErrors.Add($"• Status must be one of: {string.Join(", ", LeadStatuses.All)}.");
        }

        if (firstName.Length == 0)
        {
            clientErrors.Add("• FirstName is required.");
        }
        else if (firstName.Length > 100)
        {
            clientErrors.Add("• FirstName cannot exceed 100 characters.");
        }

        if (lastName.Length == 0)
        {
            clientErrors.Add("• LastName is required.");
        }
        else if (lastName.Length > 100)
        {
            clientErrors.Add("• LastName cannot exceed 100 characters.");
        }

        if (email is null && phone is null)
        {
            clientErrors.Add("• At least one of Email or PhoneNumber must be provided.");
        }

        if (email is not null)
        {
            if (email.Length > 256)
            {
                clientErrors.Add("• Email cannot exceed 256 characters.");
            }
            else if (!new EmailAddressAttribute().IsValid(email))
            {
                clientErrors.Add("• Email is not a valid email address.");
            }
        }

        if (phone is not null && phone.Length > 30)
        {
            clientErrors.Add("• PhoneNumber cannot exceed 30 characters.");
        }

        if (source is not null && source.Length > 50)
        {
            clientErrors.Add("• Source cannot exceed 50 characters.");
        }

        if (notes is not null && notes.Length > 1000)
        {
            clientErrors.Add("• Notes cannot exceed 1000 characters.");
        }

        if (clientErrors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, clientErrors));
            return;
        }

        var dto = new SaveLeadDto
        {
            LeadCode = leadCode,
            LeadType = leadType,
            Status = status,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            PhoneNumber = phone,
            Source = source,
            Notes = notes,
        };

        _isSaving = true;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedLead = _existing is null
                ? await _api.CreateLeadAsync(dto, _dialogCts.Token)
                : await _api.UpdateLeadAsync(_existing.LeadId, dto, _dialogCts.Token);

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

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        Invalidate();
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

    private readonly CrmApiClient _api;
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
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(520), this.Px(320));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbAgent = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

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

        Controls.AddRange(
        [
            _cmbAgent,
            _lblHint,
            _statusBanner,
            _btnCancel,
            _btnSave,
        ]);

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
            var agents = await _api.GetAgentsAsync(includeInactive: false, search: null, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            var active = agents
                .Where(a => a.IsActive && !string.IsNullOrWhiteSpace(a.Id))
                .ToList();

            PopulateAgentChoices(active);
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while loading agents.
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
                ShowBanner($"Unable to load company agents: {ex.Message}", isError: true, showRetry: true);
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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);
        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;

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
        int width = ClientSize.Width - pad * 2;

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

        int btnH = this.Px(38);
        int saveW = this.Px(134);
        int cancelW = this.Px(100);
        _btnSave.Bounds = new Rectangle(pad + width - saveW, y, saveW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, y, cancelW, btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task ApplyAsync()
    {
        if (_isSaving || _isLoadingAgents)
        {
            return;
        }

        if (!_api.Session.IsAdmin)
        {
            ShowBanner("Only Administrators can assign or reassign leads.", isError: true, showRetry: false);
            return;
        }

        if (_cmbAgent.SelectedItem is not AgentChoice selectedAgent || string.IsNullOrWhiteSpace(selectedAgent.UserId))
        {
            ShowBanner("Please select an active company Agent.", isError: true, showRetry: false);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_lead.AssignedAgentUserId) &&
            string.Equals(selectedAgent.UserId, _lead.AssignedAgentUserId, StringComparison.Ordinal))
        {
            ShowBanner("This lead is already assigned to the selected agent.", isError: true, showRetry: false);
            return;
        }

        _isSaving = true;
        _cmbAgent.Enabled = false;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        HideBanner();

        try
        {
            UpdatedLead = await _api.AssignLeadAsync(_lead.LeadId, selectedAgent.UserId, _dialogCts.Token);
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

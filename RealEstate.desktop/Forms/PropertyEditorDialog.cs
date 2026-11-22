using System.ComponentModel;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin modal dialog for creating or editing a Property listing via RealEstate.api.
/// Derives all tenant and role context from <see cref="UserSession"/> and never exposes editable identity IDs.
/// </summary>
public sealed class PropertyEditorDialog : Form
{
    private static readonly string[] PropertyTypeSuggestions =
    [
        "Condominium",
        "House & Lot",
        "Townhouse",
        "Commercial",
        "Lot Only",
        "Apartment",
    ];

    private sealed record AgentOption(string DisplayText, string? UserId, bool IsInactiveCurrent = false)
    {
        public override string ToString() => DisplayText;
    }

    private readonly CrmApiClient _api;
    private readonly PropertyDto? _existing;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtCode;
    private readonly TextBox _txtName;
    private readonly ComboBox _cmbType;
    private readonly TextBox _txtAddress;
    private readonly NumericUpDown _numPrice;
    private readonly ComboBox _cmbAssignedAgent;
    private readonly TextBox _txtDescription;

    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertyDto? SavedProperty { get; private set; }

    public PropertyEditorDialog(
        CrmApiClient api,
        PropertyDto? existing = null,
        IReadOnlyList<AgentDirectoryItemDto>? eligibleAgents = null,
        string? currentAssignedAgentLabel = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _existing = existing;

        Text = existing is null ? "Add Property" : $"Edit Property — {existing.PropertyCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ClientSize = new Size(this.Px(560), this.Px(580));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtCode = new TextBox
        {
            MaxLength = 50,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PropertyCode ?? string.Empty,
        };

        _cmbType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            MaxLength = 50,
            Font = bodyFont,
            FlatStyle = FlatStyle.Standard,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbType.Items.AddRange(PropertyTypeSuggestions);
        _cmbType.Text = existing?.PropertyType ?? "Condominium";

        _txtName = new TextBox
        {
            MaxLength = 200,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.PropertyName ?? string.Empty,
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

        decimal initialPrice = existing is not null
            ? Math.Clamp(existing.Price, 0m, 999_999_999_999m)
            : 1_500_000m;

        _numPrice = new NumericUpDown
        {
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Minimum = 0m,
            Maximum = 999_999_999_999m,
            Increment = 50_000m,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Value = initialPrice,
        };

        _cmbAssignedAgent = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            FlatStyle = FlatStyle.Standard,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        PopulateAssignedAgentOptions(existing, eligibleAgents, currentAssignedAgentLabel);

        _txtDescription = new TextBox
        {
            MaxLength = 2000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = existing?.Description ?? string.Empty,
        };

        bool showsResetNotice = existing is not null && PropertyListingStatuses.ResetsToDraftOnEdit(existing.ListingStatus);
        _infoBanner = new Panel
        {
            Visible = showsResetNotice,
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
            ForeColor = Theme.TextPrimary,
            Text = "Note: Saving changes to an Approved or Unpublished listing resets its status to Draft and clears prior review and publication details.",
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

        _btnSave = new PrimaryButton { Text = existing is null ? "Create Property" : "Save Changes" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        Controls.AddRange(
        [
            _txtCode,
            _cmbType,
            _txtName,
            _txtAddress,
            _numPrice,
            _cmbAssignedAgent,
            _txtDescription,
            _infoBanner,
            _errorBanner,
            _btnCancel,
            _btnSave,
        ]);

        LayoutControls();
    }

    private void PopulateAssignedAgentOptions(
        PropertyDto? existing,
        IReadOnlyList<AgentDirectoryItemDto>? eligibleAgents,
        string? currentAssignedAgentLabel)
    {
        _cmbAssignedAgent.Items.Clear();
        _cmbAssignedAgent.Items.Add(new AgentOption("(Unassigned)", null));

        int selectedIndex = 0;
        string? existingAgentId = existing?.AssignedAgentUserId?.Trim();
        bool foundExistingInActiveList = false;

        if (eligibleAgents is not null)
        {
            foreach (var agent in eligibleAgents.Where(a => a.IsActive && !string.IsNullOrWhiteSpace(a.Id)))
            {
                string displayName = string.IsNullOrWhiteSpace(agent.FullName)
                    ? agent.Email
                    : string.IsNullOrWhiteSpace(agent.Email)
                        ? agent.FullName
                        : $"{agent.FullName} ({agent.Email})";

                int index = _cmbAssignedAgent.Items.Add(new AgentOption(displayName, agent.Id));
                if (!string.IsNullOrWhiteSpace(existingAgentId) &&
                    string.Equals(agent.Id, existingAgentId, StringComparison.Ordinal))
                {
                    selectedIndex = index;
                    foundExistingInActiveList = true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(existingAgentId) && !foundExistingInActiveList)
        {
            string preservedLabel = !string.IsNullOrWhiteSpace(currentAssignedAgentLabel)
                ? currentAssignedAgentLabel
                : "Current assigned agent (inactive — select an active agent or Unassigned to change)";

            var preserved = new AgentOption(preservedLabel, existingAgentId, IsInactiveCurrent: true);
            _cmbAssignedAgent.Items.Insert(1, preserved);
            selectedIndex = 1;
        }

        _cmbAssignedAgent.SelectedIndex = selectedIndex;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string headerText = _existing is null
            ? "New Property Record"
            : $"Update Property #{_existing.PropertyId} ({PropertyListingStatuses.ToDisplayLabel(_existing.ListingStatus)})";

        TextDraw.Draw(g, headerText,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), ClientSize.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        DrawFieldLabel(g, labelFont, "Property Code *", pad, _txtCode.Top - this.Px(20), _txtCode.Width);
        DrawFieldLabel(g, labelFont, "Property Type *", _cmbType.Left, _cmbType.Top - this.Px(20), _cmbType.Width);
        DrawFieldLabel(g, labelFont, "Property Name *", pad, _txtName.Top - this.Px(20), _txtName.Width);
        DrawFieldLabel(g, labelFont, "Address *", pad, _txtAddress.Top - this.Px(20), _txtAddress.Width);
        DrawFieldLabel(g, labelFont, "Price (₱ PHP) *", pad, _numPrice.Top - this.Px(20), _numPrice.Width);
        DrawFieldLabel(g, labelFont, "Assigned Agent (Optional)", _cmbAssignedAgent.Left, _cmbAssignedAgent.Top - this.Px(20), _cmbAssignedAgent.Width);
        DrawFieldLabel(g, labelFont, "Description (Optional)", pad, _txtDescription.Top - this.Px(20), _txtDescription.Width);
    }

    private void DrawFieldLabel(Graphics g, Font font, string text, int x, int y, int width) =>
        TextDraw.Draw(g, text, font, new Rectangle(x, y, Math.Max(width, this.Px(160)), this.Px(18)), Theme.TextSecondary);

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int width = ClientSize.Width - pad * 2;
        int halfGap = this.Px(14);
        int col1W = (width - halfGap) / 2;
        int col2W = width - halfGap - col1W;

        int y = this.Px(74);
        _txtCode.Bounds = new Rectangle(pad, y, col1W, this.Px(30));
        _cmbType.Bounds = new Rectangle(pad + col1W + halfGap, y, col2W, this.Px(30));

        y += this.Px(58);
        _txtName.Bounds = new Rectangle(pad, y, width, this.Px(30));

        y += this.Px(58);
        _txtAddress.Bounds = new Rectangle(pad, y, width, this.Px(58));

        y += this.Px(86);
        _numPrice.Bounds = new Rectangle(pad, y, col1W, this.Px(30));
        _cmbAssignedAgent.Bounds = new Rectangle(pad + col1W + halfGap, y, col2W, this.Px(30));

        y += this.Px(58);
        _txtDescription.Bounds = new Rectangle(pad, y, width, this.Px(82));
        y = _txtDescription.Bottom + this.Px(14);

        if (_infoBanner.Visible)
        {
            int infoH = MeasureBannerHeight(_lblInfo.Text, _lblInfo.Font, width - this.Px(20), this.Px(46));
            _infoBanner.Bounds = new Rectangle(pad, y, width, infoH);
            y = _infoBanner.Bottom + this.Px(12);
        }

        if (_errorBanner.Visible)
        {
            int errH = MeasureBannerHeight(_lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
            _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
            y = _errorBanner.Bottom + this.Px(14);
        }

        int btnW = this.Px(150);
        int btnH = this.Px(38);
        _btnSave.Bounds = new Rectangle(pad + width - btnW, y, btnW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - this.Px(104), y, this.Px(104), btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(22));
    }

    private int MeasureBannerHeight(string text, Font font, int textWidth, int minHeight)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return minHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(this.Px(180), textWidth), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        return Math.Max(minHeight, measured.Height + this.Px(18));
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

        if (!_api.Session.IsAdmin)
        {
            ShowError("Only Administrators can create or modify property listings.");
            return;
        }

        string code = _txtCode.Text.Trim();
        string name = _txtName.Text.Trim();
        string type = _cmbType.Text.Trim();
        string address = _txtAddress.Text.Trim();
        decimal price = _numPrice.Value;
        string? description = string.IsNullOrWhiteSpace(_txtDescription.Text) ? null : _txtDescription.Text.Trim();
        string? assignedAgentUserId = (_cmbAssignedAgent.SelectedItem as AgentOption)?.UserId;

        var clientErrors = new List<string>();
        if (string.IsNullOrWhiteSpace(code))
        {
            clientErrors.Add("• PropertyCode is required.");
        }
        else if (code.Length > 50)
        {
            clientErrors.Add("• PropertyCode cannot exceed 50 characters.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            clientErrors.Add("• PropertyName is required.");
        }
        else if (name.Length > 200)
        {
            clientErrors.Add("• PropertyName cannot exceed 200 characters.");
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            clientErrors.Add("• PropertyType is required.");
        }
        else if (type.Length > 50)
        {
            clientErrors.Add("• PropertyType cannot exceed 50 characters.");
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            clientErrors.Add("• Address is required.");
        }
        else if (address.Length > 300)
        {
            clientErrors.Add("• Address cannot exceed 300 characters.");
        }

        if (price <= 0m)
        {
            clientErrors.Add("• Price must be greater than zero.");
        }
        else if (price >= 10_000_000_000_000_000m)
        {
            clientErrors.Add("• Price is too large.");
        }
        else if (decimal.Round(price, 2) != price)
        {
            clientErrors.Add("• Price cannot have more than 2 decimal places.");
        }

        if (description is not null && description.Length > 2000)
        {
            clientErrors.Add("• Description cannot exceed 2000 characters.");
        }

        if (clientErrors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, clientErrors));
            return;
        }

        var dto = new SavePropertyDto
        {
            PropertyCode = code,
            PropertyName = name,
            PropertyType = type,
            Address = address,
            Price = price,
            Description = description,
            AssignedAgentUserId = assignedAgentUserId,
        };

        _isSaving = true;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            SavedProperty = _existing is null
                ? await _api.CreatePropertyAsync(dto, _dialogCts.Token)
                : await _api.UpdatePropertyAsync(_existing.PropertyId, dto, _dialogCts.Token);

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

using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Confirmation dialog allowing an Agent to convert an active, Qualified,
/// unconverted Lead assigned to them into a Customer record.
/// </summary>
public sealed class ConvertLeadDialog : Form
{
    private readonly LeadsController _controller;
    private readonly LeadDto _lead;
    private readonly IReadOnlyDictionary<string, AgentDirectoryItemDto>? _agentLookup;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly CardPanel _summaryCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];
    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnConvert;
    private readonly ResponsiveDialogShell _shell;

    private bool _isConverting;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerDto? ConvertedCustomer { get; private set; }

    public ConvertLeadDialog(
        CrmApiClient api,
        LeadDto lead,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
        : this(
            new LeadsController(api ?? throw new ArgumentNullException(nameof(api))),
            lead,
            agentLookup)
    {
    }

    public ConvertLeadDialog(
        LeadsController controller,
        LeadDto lead,
        IReadOnlyDictionary<string, AgentDirectoryItemDto>? agentLookup = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _lead = lead ?? throw new ArgumentNullException(nameof(lead));
        _agentLookup = agentLookup ?? controller.AgentLookup;

        Text = $"Convert Lead to Customer — {lead.LeadCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 590, minClientWidthLogical: 440);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _summaryCard = new CardPanel
        {
            Title = "Lead & Conversion Summary",
            Subtitle = "Review client information and classification before creating the Customer record.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildSummaryRows();

        _infoBanner = new Panel
        {
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            Text = "Converting this Qualified lead creates a 1-to-1 Customer record with an auto-generated Customer Code while preserving all Lead inquiries, submissions, interactions, appointments, sales opportunities, and offers. The Lead remains Qualified, Buyer/Seller classification will be locked, and this Lead cannot be archived or converted again.",
        };
        _infoBanner.Controls.Add(_lblInfo);

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "I confirm converting this Qualified lead into a Customer record.",
            Checked = false,
        };
        _chkConfirm.CheckedChanged += (_, _) => UpdateActionState();

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblError = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
        };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isConverting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnConvert = new PrimaryButton
        {
            Text = "Confirm Conversion",
            Glyph = Glyphs.Convert,
            Enabled = false,
        };
        _btnConvert.Click += async (_, _) => await ConvertAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _summaryCard,
            _infoBanner,
            _chkConfirm,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnConvert]);

        if (!IsLeadEligibleForConversion(out string? eligibilityError))
        {
            _chkConfirm.Enabled = false;
            _btnConvert.Enabled = false;
            _lblError.Text = eligibilityError!;
            _errorBanner.Visible = true;
        }

        LayoutControls();
    }

    private bool IsLeadEligibleForConversion(out string? reason) =>
        _controller.CanConvertLead(_lead, out reason);

    private void BuildSummaryRows()
    {
        AddRow("Client Name", string.IsNullOrWhiteSpace(_lead.FullName) ? _lead.LeadCode : _lead.FullName);
        AddRow("Classification", $"{_lead.LeadType} Lead -> {_lead.LeadType} Customer");
        AddRow("Email", string.IsNullOrWhiteSpace(_lead.Email) ? "—" : _lead.Email!);
        AddRow("Phone Number", string.IsNullOrWhiteSpace(_lead.PhoneNumber) ? "—" : _lead.PhoneNumber!);
        AddRow("Assigned Agent", LeadDialogHelper.ResolveAgentDisplay(_lead.AssignedAgentUserId, _agentLookup, _controller.CurrentUser));
        AddRow("Originating Status", $"{_lead.Status} (preserved after conversion)");
    }

    private void AddRow(string caption, string value)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            Text = caption,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };

        var valueLabel = new Label
        {
            AutoSize = false,
            Text = value,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };

        _summaryCard.Controls.Add(keyLabel);
        _summaryCard.Controls.Add(valueLabel);
        _rows.Add((keyLabel, valueLabel));
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            _lead.Status,
            _headerCard.Width - rightPad,
            badgeY + this.Px(10),
            alignRight: true);

        var typeRect = Badge.Draw(
            g,
            _headerCard,
            _lead.LeadType,
            statusRect.Left - this.Px(8),
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            string.IsNullOrWhiteSpace(_lead.FullName) ? _lead.LeadCode : _lead.FullName,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        int codeW = Math.Max(this.Px(120), typeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"Lead Code: {_lead.LeadCode}",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, codeW, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        if (_disposed)
        {
            return;
        }

        int pad = this.Px(22);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
                int y = _headerCard.Bottom + this.Px(12);

                int inset = this.Px(Theme.Metrics.CardInset);
                int rowY = this.Px(Theme.Metrics.CardHeader);
                int keyColW = this.Px(148);
                int colGap = this.Px(12);
                int innerW = Math.Max(this.Px(200), width - inset * 2);
                int valColW = Math.Max(this.Px(120), innerW - keyColW - colGap);
                var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                var valFont = Theme.GetFont(ThemeFont.Body, this);
                int rowGap = this.Px(8);

                foreach (var (keyLabel, valueLabel) in _rows)
                {
                    keyLabel.Font = keyFont;
                    valueLabel.Font = valFont;
                    int rowH = LeadDialogHelper.MeasureHeight(this, valueLabel.Text, valFont, valColW, this.Px(20), verticalPadding: 2);
                    keyLabel.Bounds = new Rectangle(inset, rowY + this.Px(1), keyColW, this.Px(20));
                    valueLabel.Bounds = new Rectangle(inset + keyColW + colGap, rowY, valColW, rowH);
                    rowY += rowH + rowGap;
                }

                int cardH = rowY - rowGap + this.Px(Theme.Metrics.CardBottomInset);
                _summaryCard.Bounds = new Rectangle(pad, y, width, cardH);
                y = _summaryCard.Bottom + this.Px(12);

                _lblInfo.Font = Theme.GetFont(ThemeFont.Small, this);
                int infoH = LeadDialogHelper.MeasureHeight(this, _lblInfo.Text, _lblInfo.Font, width - this.Px(28), this.Px(58), verticalPadding: 28);
                _infoBanner.Bounds = new Rectangle(pad, y, width, infoH);
                y = _infoBanner.Bottom + this.Px(12);

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(26), verticalPadding: 6);
                _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    _lblError.Font = Theme.GetFont(ThemeFont.Small, this);
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(28), this.Px(46), verticalPadding: 22);
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int convertW = GridStyler.MeasureButtonWidth(this, _btnConvert, 178);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);

                _btnConvert.Bounds = new Rectangle(pad + width - convertW, footerPadY, convertW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnConvert.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private void UpdateActionState()
    {
        bool eligible = IsLeadEligibleForConversion(out _);
        _btnConvert.Enabled = !_isConverting && eligible && _chkConfirm.Checked;
        _btnCancel.Enabled = !_isConverting;
        _chkConfirm.Enabled = !_isConverting && eligible;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private async Task ConvertAsync()
    {
        if (_isConverting || !_chkConfirm.Checked)
        {
            return;
        }

        if (!IsLeadEligibleForConversion(out string? eligibilityError))
        {
            ShowError(eligibilityError!);
            return;
        }

        _isConverting = true;
        _errorBanner.Visible = false;
        UpdateActionState();
        LayoutControls();

        try
        {
            var customer = await _controller.ConvertLeadAsync(_lead, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            ConvertedCustomer = customer;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed while converting.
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
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("converting this lead to a customer"));
            }
        }
        finally
        {
            _isConverting = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isConverting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_disposed)
        {
            _dialogCts.Cancel();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

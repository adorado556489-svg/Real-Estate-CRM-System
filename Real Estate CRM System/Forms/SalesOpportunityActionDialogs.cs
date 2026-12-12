using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal dialog for transitioning an active Open Sales Opportunity between Open pipeline stages
/// (Prospecting, Qualified, Viewing, Negotiation, OnHold) via PATCH .../stage.
/// </summary>
public sealed class OpportunityStageDialog : Form
{
    private sealed record StageChoice(string Label, string ApiValue)
    {
        public override string ToString() => Label;
    }

    private readonly SalesController _controller;
    private readonly SalesOpportunityDto _opportunity;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly ComboBox _cmbStage;
    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnApply;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto? UpdatedOpportunity { get; private set; }

    public OpportunityStageDialog(CrmApiClient api, SalesOpportunityDto opportunity)
        : this(new SalesController(api ?? throw new ArgumentNullException(nameof(api))), opportunity)
    {
    }

    public OpportunityStageDialog(SalesController controller, SalesOpportunityDto opportunity)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _opportunity = opportunity ?? throw new ArgumentNullException(nameof(opportunity));

        Text = $"Move Pipeline Stage — {opportunity.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 540, minClientWidthLogical: 420);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _cmbStage = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = Theme.GetFont(ThemeFont.Body, this),
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbStage, this);

        foreach (string stage in SalesOpportunityStages.Open)
        {
            if (!string.Equals(stage, opportunity.Stage, StringComparison.OrdinalIgnoreCase))
            {
                _cmbStage.Items.Add(new StageChoice(SalesOpportunityStages.ToDisplayLabel(stage), stage));
            }
        }

        _cmbStage.SelectedIndexChanged += (_, _) => UpdateStageGuidance();

        _infoBanner = new Panel
        {
            Visible = true,
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        _lblInfo = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.Small, this),
        };
        _infoBanner.Controls.Add(_lblInfo);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnApply = new PrimaryButton { Text = "Update Stage" };
        _btnApply.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange([_summaryCard, _cmbStage, _infoBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnApply]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbStage);

        if (_cmbStage.Items.Count > 0)
        {
            _cmbStage.SelectedIndex = 0;
        }

        UpdateStageGuidance();
        if (!IsStageTransitionEligible(out string? ineligibleReason))
        {
            _cmbStage.Enabled = false;
            _btnApply.Enabled = false;
            ShowBanner(ineligibleReason!, isError: true);
        }

        LayoutControls();
    }

    private void OnPaintSummaryCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _summaryCard, Theme.Border);

        int pad = this.Px(14);
        string currentLabel = SalesOpportunityStages.ToDisplayLabel(_opportunity.Stage);
        var badgeRect = Badge.Draw(g, _summaryCard, currentLabel, _summaryCard.Width - pad, pad + this.Px(11), alignRight: true);

        TextDraw.Draw(
            g,
            $"{_opportunity.OpportunityCode} — {_opportunity.Title}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, pad, Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(8)), this.Px(22)),
            Theme.TextPrimary);

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        string leadText = string.IsNullOrWhiteSpace(_opportunity.LeadName) ? $"Lead #{_opportunity.LeadId}" : _opportunity.LeadName;
        string propText = string.IsNullOrWhiteSpace(_opportunity.PropertyCode)
            ? $"Property #{_opportunity.PropertyId}"
            : $"{_opportunity.PropertyCode} — {_opportunity.PropertyName}";

        TextDraw.Draw(g, $"Buyer Lead: {leadText}", smallFont,
            new Rectangle(pad, pad + this.Px(26), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Property: {propText}", smallFont,
            new Rectangle(pad, pad + this.Px(46), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(
            g,
            "Move Sales Opportunity Stage",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            "Select an Open target stage. Terminal Won (Accept Offer), Lost (Mark Lost), and Cancelled (Cancel) use dedicated outcome actions.",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        TextDraw.Draw(
            g,
            "Target Open Stage *",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(_cmbStage.Left, _cmbStage.Top - this.Px(19), width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void UpdateStageGuidance()
    {
        if (!_opportunity.IsActive || !SalesOpportunityStages.IsOpen(_opportunity.Stage))
        {
            ShowBanner($"Opportunity '{_opportunity.OpportunityCode}' cannot change stage from its current state.", isError: true);
            _btnApply.Enabled = false;
            return;
        }

        if (_cmbStage.SelectedItem is StageChoice choice &&
            (string.Equals(choice.ApiValue, SalesOpportunityStages.Viewing, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(choice.ApiValue, SalesOpportunityStages.Negotiation, StringComparison.OrdinalIgnoreCase)))
        {
            ShowBanner(
                $"Moving to '{choice.Label}' re-validates on the server that the Buyer Lead is still active/open/assigned to you, the Property is Approved or Published, and no competing Won opportunity exists on the Property.",
                isError: false);
        }
        else
        {
            ShowBanner("Moves the opportunity to the selected Open pipeline stage and updates StageChangedAt.", isError: false);
        }
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int applyW = this.Px(150);
        int cancelW = this.Px(96);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                int y = this.Px(84);
                _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(78));

                y = _summaryCard.Bottom + this.Px(32);
                _cmbStage.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y = _cmbStage.Bottom + this.Px(14);
                int bannerH = LeadDialogHelper.MeasureHeight(this, _lblInfo.Text, _lblInfo.Font, width - this.Px(20), this.Px(42));
                _infoBanner.Bounds = new Rectangle(pad, y, width, bannerH);

                return _infoBanner.Bottom + this.Px(14);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnApply.Bounds = new Rectangle(pad + width - applyW, footerPadY, applyW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnApply.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private bool IsStageTransitionEligible(out string? reason)
    {
        if (!_controller.IsAgent)
        {
            reason = "Only Agents can change the opportunity pipeline stage.";
            return false;
        }

        if (!_opportunity.IsActive)
        {
            reason = $"Opportunity '{_opportunity.OpportunityCode}' is archived and cannot change stage.";
            return false;
        }

        if (!SalesOpportunityStages.IsOpen(_opportunity.Stage))
        {
            reason = $"Opportunity '{_opportunity.OpportunityCode}' is in terminal stage '{SalesOpportunityStages.ToDisplayLabel(_opportunity.Stage)}'.";
            return false;
        }

        if (_cmbStage.Items.Count == 0)
        {
            reason = "No other Open pipeline stages are available.";
            return false;
        }

        reason = null;
        return true;
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!IsStageTransitionEligible(out string? ineligibleReason))
        {
            ShowBanner(ineligibleReason!, isError: true);
            return;
        }

        _validation.Clear();
        if (_cmbStage.SelectedItem is not StageChoice choice)
        {
            _validation.MarkInvalid(_cmbStage);
            ShowBanner("Select a target Open stage.", isError: true);
            _validation.FocusFirstInvalid();
            return;
        }

        _isSubmitting = true;
        _cmbStage.Enabled = false;
        _btnCancel.Enabled = false;
        _btnApply.Enabled = false;

        try
        {
            UpdatedOpportunity = await _controller.ChangeOpportunityStageAsync(
                _opportunity.SalesOpportunityId,
                choice.ApiValue,
                _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed during request.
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
                _validation.ApplyApiFieldErrors(ex, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Stage"] = _cmbStage,
                    ["TargetStage"] = _cmbStage,
                });
                ShowBanner(ex.Message, isError: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedSaveError("updating the pipeline stage"), isError: true);
            }
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                bool eligible = IsStageTransitionEligible(out _);
                _cmbStage.Enabled = eligible;
                _btnCancel.Enabled = true;
                _btnApply.Enabled = eligible;
            }
        }
    }

    private void ShowBanner(string message, bool isError)
    {
        _lblInfo.Text = message;
        _lblInfo.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _infoBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        if (isError)
        {
            _shell.ScrollControlIntoView(_infoBanner);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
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

public enum OpportunityOutcomeKind
{
    Lose,
    Cancel,
}

/// <summary>
/// Confirmation and reason modal for marking an Open Sales Opportunity as Lost or Cancelled.
/// </summary>
public sealed class OpportunityOutcomeDialog : Form
{
    private readonly SalesController _controller;
    private readonly SalesOpportunityDto _opportunity;
    private readonly OpportunityOutcomeKind _kind;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly Panel _warningBanner;
    private readonly Label _lblWarning;
    private readonly TextBox _txtReason;
    private readonly TextBox? _txtOutcomeNotes;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnBack;
    private readonly SecondaryButton _btnConfirm;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto? UpdatedOpportunity { get; private set; }

    public OpportunityOutcomeDialog(
        CrmApiClient api,
        SalesOpportunityDto opportunity,
        OpportunityOutcomeKind kind)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            opportunity,
            kind)
    {
    }

    public OpportunityOutcomeDialog(
        SalesController controller,
        SalesOpportunityDto opportunity,
        OpportunityOutcomeKind kind)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _opportunity = opportunity ?? throw new ArgumentNullException(nameof(opportunity));
        _kind = kind;

        Text = kind == OpportunityOutcomeKind.Lose
            ? $"Mark Opportunity Lost — {opportunity.OpportunityCode}"
            : $"Cancel Opportunity — {opportunity.OpportunityCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 570, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _warningBanner = new Panel
        {
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f),
            Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
        };
        _lblWarning = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            Text = kind == OpportunityOutcomeKind.Lose
                ? "Irreversible action: Marking this Sales Opportunity as Lost cannot be undone and permanently withdraws any associated active Draft offers. Blocked while an active Submitted offer is pending decision."
                : "Irreversible action: Cancelling this Sales Opportunity cannot be undone and permanently withdraws any associated unsubmitted Draft offers. Blocked if any offer has been formally submitted.",
        };
        _warningBanner.Controls.Add(_lblWarning);

        _txtReason = new TextBox
        {
            MaxLength = 500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = kind == OpportunityOutcomeKind.Lose
                ? "Required — enter why the deal was lost (up to 500 characters)..."
                : "Required — enter why the opportunity is being cancelled (up to 500 characters)...",
        };
        _txtReason.TextChanged += (_, _) => UpdateActionState();

        if (kind == OpportunityOutcomeKind.Lose)
        {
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
                PlaceholderText = "Optional final outcome notes (up to 1000 characters)...",
            };
        }

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = kind == OpportunityOutcomeKind.Lose
                ? "I confirm permanently marking this opportunity as Lost and withdrawing any associated Draft offers."
                : "I confirm permanently cancelling this opportunity and withdrawing any associated Draft offers.",
            Checked = false,
        };
        _chkConfirm.CheckedChanged += (_, _) =>
        {
            _confirmState.SetConfirmed(_chkConfirm.Checked);
            UpdateActionState();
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

        _btnBack = new SecondaryButton { Text = "Back" };
        _btnBack.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnConfirm = new SecondaryButton
        {
            Text = kind == OpportunityOutcomeKind.Lose ? "Confirm Mark Lost" : "Confirm Cancel",
            Danger = true,
            Enabled = false,
        };
        _btnConfirm.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.Add(_summaryCard);
        _shell.BodyCanvas.Controls.Add(_warningBanner);
        _shell.BodyCanvas.Controls.Add(_txtReason);
        if (_txtOutcomeNotes is not null) _shell.BodyCanvas.Controls.Add(_txtOutcomeNotes);
        _shell.BodyCanvas.Controls.Add(_chkConfirm);
        _shell.BodyCanvas.Controls.Add(_errorBanner);
        _shell.FooterPanel.Controls.AddRange([_btnBack, _btnConfirm]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtReason, _txtOutcomeNotes, _chkConfirm);

        if (!IsOutcomeEligible(out string? blockReason))
        {
            ShowError(blockReason!);
        }

        _confirmState.Reset();
        UpdateActionState();
        LayoutControls();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        _confirmState.Reset();
        _chkConfirm.Checked = false;
        UpdateActionState();
    }

    private void OnPaintSummaryCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _summaryCard, Theme.Border);

        int pad = this.Px(14);
        string stageLabel = SalesOpportunityStages.ToDisplayLabel(_opportunity.Stage);
        var badgeRect = Badge.Draw(g, _summaryCard, stageLabel, _summaryCard.Width - pad, pad + this.Px(11), alignRight: true);

        TextDraw.Draw(
            g,
            $"{_opportunity.OpportunityCode} — {_opportunity.Title}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, pad, Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(8)), this.Px(22)),
            Theme.TextPrimary);

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        string leadText = string.IsNullOrWhiteSpace(_opportunity.LeadName) ? $"Lead #{_opportunity.LeadId}" : _opportunity.LeadName;
        string propText = string.IsNullOrWhiteSpace(_opportunity.PropertyCode)
            ? $"Property #{_opportunity.PropertyId}"
            : $"{_opportunity.PropertyCode} — {_opportunity.PropertyName}";

        TextDraw.Draw(g, $"Buyer Lead: {leadText}", smallFont,
            new Rectangle(pad, pad + this.Px(26), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Property: {propText}", smallFont,
            new Rectangle(pad, pad + this.Px(46), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
        string valueText = _opportunity.EstimatedValue.HasValue
            ? Formatters.CurrencyExact(_opportunity.EstimatedValue.Value)
            : "—";
        TextDraw.Draw(g, $"Estimated Value: {valueText}", smallFont,
            new Rectangle(pad, pad + this.Px(66), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _kind == OpportunityOutcomeKind.Lose
            ? "Mark Sales Opportunity as Lost"
            : "Cancel Sales Opportunity";

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subtitle = _kind == OpportunityOutcomeKind.Lose
            ? "Terminal transition: automatically withdraws remaining active Draft offers. Blocked while an active Submitted offer is pending decision."
            : "Terminal transition: automatically withdraws unsubmitted Draft offers. Blocked if any offer has been formally submitted.";

        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        string reasonLabel = _kind == OpportunityOutcomeKind.Lose ? "Loss Reason *" : "Cancellation Reason *";
        TextDraw.Draw(g, reasonLabel, lblFont,
            new Rectangle(_txtReason.Left, _txtReason.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);

        if (_txtOutcomeNotes is not null)
        {
            TextDraw.Draw(g, "Outcome Notes (Optional)", lblFont,
                new Rectangle(_txtOutcomeNotes.Left, _txtOutcomeNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        }
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int confirmW = this.Px(168);
        int backW = this.Px(96);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                int y = this.Px(84);
                _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(98));
                y = _summaryCard.Bottom + this.Px(12);

                _lblWarning.Font = Theme.GetFont(ThemeFont.Small, this);
                int warnH = LeadDialogHelper.MeasureHeight(this, _lblWarning.Text, _lblWarning.Font, width - this.Px(28), this.Px(48), verticalPadding: 20);
                _warningBanner.Bounds = new Rectangle(pad, y, width, warnH);

                y = _warningBanner.Bottom + this.Px(32);
                _txtReason.Bounds = new Rectangle(pad, y, width, this.Px(90));
                y = _txtReason.Bottom;

                if (_txtOutcomeNotes is not null)
                {
                    y += this.Px(32);
                    _txtOutcomeNotes.Bounds = new Rectangle(pad, y, width, this.Px(78));
                    y = _txtOutcomeNotes.Bottom;
                }

                y += this.Px(12);
                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(28), verticalPadding: 8);
                _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    int bannerH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(40));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, bannerH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(6);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnConfirm.Bounds = new Rectangle(pad + width - confirmW, footerPadY, confirmW, btnH);
                _btnBack.Bounds = new Rectangle(_btnConfirm.Left - this.Px(10) - backW, footerPadY, backW, btnH);
            });
        _shell.BodyCanvas.Invalidate();
    }

    private void UpdateActionState()
    {
        bool eligible = IsOutcomeEligible(out _);
        bool hasReason = !string.IsNullOrWhiteSpace(_txtReason.Text);
        _txtReason.Enabled = !_isSubmitting && eligible;
        if (_txtOutcomeNotes is not null) _txtOutcomeNotes.Enabled = !_isSubmitting && eligible;
        _chkConfirm.Enabled = !_isSubmitting && eligible;
        _btnBack.Enabled = !_isSubmitting;
        _btnConfirm.Enabled = _confirmState.CanProceed(
            eligible,
            _isSubmitting,
            requiresConfirmation: true,
            hasRequiredInputs: hasReason);
    }

    private bool IsOutcomeEligible(out string? reason)
    {
        if (!_controller.IsAgent)
        {
            reason = "Only Agents can update the outcome of a sales opportunity.";
            return false;
        }

        if (!_opportunity.IsActive)
        {
            reason = $"Opportunity '{_opportunity.OpportunityCode}' is archived and cannot be updated.";
            return false;
        }

        if (!SalesOpportunityStages.IsOpen(_opportunity.Stage))
        {
            reason = $"Opportunity '{_opportunity.OpportunityCode}' is already in terminal stage '{SalesOpportunityStages.ToDisplayLabel(_opportunity.Stage)}'.";
            return false;
        }

        reason = null;
        return true;
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!IsOutcomeEligible(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();
        string fieldLabel = _kind == OpportunityOutcomeKind.Lose ? "Loss Reason" : "Cancellation Reason";
        if (!InputValidation.ValidateRequiredText(_txtReason.Text, fieldLabel, 500, out string reason, out string? reasonError, allowMultiline: true))
        {
            errors.Add($"• {reasonError}");
            _validation.MarkInvalid(_txtReason);
        }

        string? notes = null;
        if (_txtOutcomeNotes is not null
            && !InputValidation.ValidateOptionalText(_txtOutcomeNotes.Text, "Outcome Notes", 1000, out notes, out string? notesError, allowMultiline: true))
        {
            errors.Add($"• {notesError}");
            _validation.MarkInvalid(_txtOutcomeNotes);
        }

        if (!_chkConfirm.Checked)
        {
            errors.Add("• Confirm the irreversible outcome checkbox before continuing.");
            _validation.MarkInvalid(_chkConfirm);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        _isSubmitting = true;
        UpdateActionState();
        HideError();

        try
        {
            UpdatedOpportunity = _kind == OpportunityOutcomeKind.Lose
                ? await _controller.LoseOpportunityAsync(
                    _opportunity.SalesOpportunityId,
                    new LoseSalesOpportunityDto { LossReason = reason, OutcomeNotes = notes },
                    _dialogCts.Token)
                : await _controller.CancelOpportunityAsync(
                    _opportunity.SalesOpportunityId,
                    new CancelSalesOpportunityDto { CancellationReason = reason },
                    _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Dialog closed during submission.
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
                    ["LossReason"] = _txtReason,
                    ["CancellationReason"] = _txtReason,
                    ["Reason"] = _txtReason,
                };
                if (_txtOutcomeNotes is not null)
                {
                    fieldMap["OutcomeNotes"] = _txtOutcomeNotes;
                }

                _validation.ApplyApiFieldErrors(ex, fieldMap);
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("updating the opportunity outcome"));
            }
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.BodyCanvas.Invalidate();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private void HideError()
    {
        if (_errorBanner.Visible)
        {
            _errorBanner.Visible = false;
            LayoutControls();
            _shell.BodyCanvas.Invalidate();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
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

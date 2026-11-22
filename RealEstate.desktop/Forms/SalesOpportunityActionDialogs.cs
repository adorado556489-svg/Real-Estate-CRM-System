using System.ComponentModel;
using RealEstate.desktop.Controls;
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

    private readonly CrmApiClient _api;
    private readonly SalesOpportunityDto _opportunity;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly ComboBox _cmbStage;
    private readonly Panel _infoBanner;
    private readonly Label _lblInfo;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnApply;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto? UpdatedOpportunity { get; private set; }

    public OpportunityStageDialog(CrmApiClient api, SalesOpportunityDto opportunity)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(540), this.Px(370));

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _cmbStage = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = Theme.GetFont(ThemeFont.Body, this),
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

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

        Controls.AddRange([_summaryCard, _cmbStage, _infoBanner, _btnCancel, _btnApply]);

        if (_cmbStage.Items.Count > 0)
        {
            _cmbStage.SelectedIndex = 0;
        }
        else
        {
            _btnApply.Enabled = false;
        }

        UpdateStageGuidance();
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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;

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
        int width = ClientSize.Width - pad * 2;

        int y = this.Px(84);
        _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(78));

        y = _summaryCard.Bottom + this.Px(32);
        _cmbStage.Bounds = new Rectangle(pad, y, width, this.Px(30));

        y = _cmbStage.Bottom + this.Px(14);
        int bannerH = LeadDialogHelper.MeasureHeight(this, _lblInfo.Text, _lblInfo.Font, width - this.Px(20), this.Px(42));
        _infoBanner.Bounds = new Rectangle(pad, y, width, bannerH);

        y = _infoBanner.Bottom + this.Px(14);
        int btnH = this.Px(38);
        int applyW = this.Px(150);
        int cancelW = this.Px(96);
        _btnApply.Bounds = new Rectangle(pad + width - applyW, y, applyW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnApply.Left - this.Px(10) - cancelW, y, cancelW, btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (_cmbStage.SelectedItem is not StageChoice choice)
        {
            ShowBanner("Select a target Open stage.", isError: true);
            return;
        }

        _isSubmitting = true;
        _cmbStage.Enabled = false;
        _btnCancel.Enabled = false;
        _btnApply.Enabled = false;

        try
        {
            UpdatedOpportunity = await _api.ChangeSalesOpportunityStageAsync(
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
                ShowBanner(ex.Message, isError: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unexpected error: {ex.Message}", isError: true);
            }
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                _cmbStage.Enabled = true;
                _btnCancel.Enabled = true;
                _btnApply.Enabled = _cmbStage.Items.Count > 0;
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
        Invalidate();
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
    private readonly CrmApiClient _api;
    private readonly SalesOpportunityDto _opportunity;
    private readonly OpportunityOutcomeKind _kind;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly TextBox _txtReason;
    private readonly TextBox? _txtOutcomeNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnBack;
    private readonly SecondaryButton _btnConfirm;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SalesOpportunityDto? UpdatedOpportunity { get; private set; }

    public OpportunityOutcomeDialog(
        CrmApiClient api,
        SalesOpportunityDto opportunity,
        OpportunityOutcomeKind kind)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(570), this.Px(kind == OpportunityOutcomeKind.Lose ? 520 : 420));

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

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
        };
        _btnConfirm.Click += async (_, _) => await SubmitAsync();

        Controls.Add(_summaryCard);
        Controls.Add(_txtReason);
        if (_txtOutcomeNotes is not null) Controls.Add(_txtOutcomeNotes);
        Controls.AddRange([_errorBanner, _btnBack, _btnConfirm]);

        LayoutControls();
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
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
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
        int width = ClientSize.Width - pad * 2;

        int y = this.Px(84);
        _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(78));

        y = _summaryCard.Bottom + this.Px(32);
        _txtReason.Bounds = new Rectangle(pad, y, width, this.Px(90));
        y = _txtReason.Bottom;

        if (_txtOutcomeNotes is not null)
        {
            y += this.Px(32);
            _txtOutcomeNotes.Bounds = new Rectangle(pad, y, width, this.Px(78));
            y = _txtOutcomeNotes.Bottom;
        }

        y += this.Px(12);
        if (_errorBanner.Visible)
        {
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(40));
            _errorBanner.Bounds = new Rectangle(pad, y, width, bannerH);
            y = _errorBanner.Bottom + this.Px(12);
        }

        int btnH = this.Px(38);
        int confirmW = this.Px(168);
        int backW = this.Px(96);
        _btnConfirm.Bounds = new Rectangle(pad + width - confirmW, y, confirmW, btnH);
        _btnBack.Bounds = new Rectangle(_btnConfirm.Left - this.Px(10) - backW, y, backW, btnH);

        ClientSize = new Size(ClientSize.Width, y + btnH + this.Px(20));
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        string? reason = string.IsNullOrWhiteSpace(_txtReason.Text) ? null : _txtReason.Text.Trim();
        string? notes = _txtOutcomeNotes is null || string.IsNullOrWhiteSpace(_txtOutcomeNotes.Text)
            ? null
            : _txtOutcomeNotes.Text.Trim();

        var errors = new List<string>();
        string fieldLabel = _kind == OpportunityOutcomeKind.Lose ? "Loss Reason" : "Cancellation Reason";
        if (reason is null)
        {
            errors.Add($"• {fieldLabel} is required.");
        }
        else if (reason.Length > 500)
        {
            errors.Add($"• {fieldLabel} cannot exceed 500 characters.");
        }

        if (notes is not null && notes.Length > 1000)
        {
            errors.Add("• Outcome Notes cannot exceed 1000 characters.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            return;
        }

        _isSubmitting = true;
        _txtReason.Enabled = false;
        if (_txtOutcomeNotes is not null) _txtOutcomeNotes.Enabled = false;
        _btnBack.Enabled = false;
        _btnConfirm.Enabled = false;
        HideError();

        try
        {
            UpdatedOpportunity = _kind == OpportunityOutcomeKind.Lose
                ? await _api.LoseSalesOpportunityAsync(
                    _opportunity.SalesOpportunityId,
                    new LoseSalesOpportunityDto { LossReason = reason, OutcomeNotes = notes },
                    _dialogCts.Token)
                : await _api.CancelSalesOpportunityAsync(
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
            _isSubmitting = false;
            if (!IsDisposed)
            {
                _txtReason.Enabled = true;
                if (_txtOutcomeNotes is not null) _txtOutcomeNotes.Enabled = true;
                _btnBack.Enabled = true;
                _btnConfirm.Enabled = true;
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

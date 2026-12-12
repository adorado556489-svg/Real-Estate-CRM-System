using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public enum OfferTransitionKind
{
    Accept,
    Reject,
    Withdraw,
    Expire,
}

/// <summary>
/// Confirmation and notes modal for transitioning an Offer (Accept, Reject, Withdraw, or Expire).
/// </summary>
public sealed class OfferTransitionDialog : Form
{
    private readonly SalesController _controller;
    private readonly SalesOpportunityDto _parent;
    private readonly OfferDto _offer;
    private readonly OfferTransitionKind _kind;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly Panel? _impactBanner;
    private readonly Label? _lblImpact;
    private readonly TextBox _txtPrimary;
    private readonly TextBox? _txtOutcomeNotes;
    private readonly CheckBox? _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnBack;
    private readonly Control _btnConfirm;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OfferDto? UpdatedOffer { get; private set; }

    public OfferTransitionDialog(
        CrmApiClient api,
        SalesOpportunityDto parentOpportunity,
        OfferDto offer,
        OfferTransitionKind kind)
        : this(
            new SalesController(api ?? throw new ArgumentNullException(nameof(api))),
            parentOpportunity,
            offer,
            kind)
    {
    }

    public OfferTransitionDialog(
        SalesController controller,
        SalesOpportunityDto parentOpportunity,
        OfferDto offer,
        OfferTransitionKind kind)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _parent = parentOpportunity ?? throw new ArgumentNullException(nameof(parentOpportunity));
        _offer = offer ?? throw new ArgumentNullException(nameof(offer));
        _kind = kind;

        Text = kind switch
        {
            OfferTransitionKind.Accept => $"Accept Offer #{offer.OfferId} — {parentOpportunity.OpportunityCode}",
            OfferTransitionKind.Reject => $"Reject Offer #{offer.OfferId} — {parentOpportunity.OpportunityCode}",
            OfferTransitionKind.Withdraw => $"Withdraw Offer #{offer.OfferId} — {parentOpportunity.OpportunityCode}",
            _ => $"Expire Offer #{offer.OfferId} — {parentOpportunity.OpportunityCode}",
        };
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 590, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _txtPrimary = new TextBox
        {
            MaxLength = kind == OfferTransitionKind.Withdraw ? 500 : 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = kind switch
            {
                OfferTransitionKind.Accept => "Optional decision notes for this accepted offer (up to 1000 characters)...",
                OfferTransitionKind.Reject => "Required — explain why this submitted offer was rejected (up to 1000 characters)...",
                OfferTransitionKind.Withdraw => "Required — enter withdrawal reason (up to 500 characters)...",
                _ => "Optional expiration notes (up to 1000 characters)...",
            },
        };

        if (kind == OfferTransitionKind.Accept)
        {
            _impactBanner = new Panel
            {
                BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
                Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
            };
            _lblImpact = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                ForeColor = Theme.TextPrimary,
                Text = $"Irreversible deal closure: Accepting Offer #{offer.OfferId} ({SalesOpportunityDetailsDialog.FormatCurrencyExact(offer.OfferAmount)}) permanently marks Opportunity '{parentOpportunity.OpportunityCode}' as Won, sets ClosedAmount to {SalesOpportunityDetailsDialog.FormatCurrencyExact(offer.OfferAmount)}, permanently withdraws all other active Draft offers on this opportunity, and unlocks payment and commission workflows. This action cannot be undone.",
            };
            _impactBanner.Controls.Add(_lblImpact);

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
                PlaceholderText = "Optional final deal outcome notes saved on the parent Won opportunity (up to 1000 characters)...",
            };

            _chkConfirm = new CheckBox
            {
                AutoSize = false,
                BackColor = Theme.Ivory,
                ForeColor = Theme.TextPrimary,
                Text = "I confirm accepting this offer — this permanently marks the opportunity Won, sets ClosedAmount, withdraws other Draft offers, and unlocks payment and commission workflows.",
                Checked = false,
            };
            _chkConfirm.CheckedChanged += (_, _) =>
            {
                _confirmState.SetConfirmed(_chkConfirm.Checked);
                UpdateActionState();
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

        if (kind == OfferTransitionKind.Accept)
        {
            var primary = new PrimaryButton { Text = "Accept & Mark Won" };
            primary.Click += async (_, _) => await SubmitAsync();
            _btnConfirm = primary;
        }
        else
        {
            var dangerBtn = new SecondaryButton
            {
                Text = kind switch
                {
                    OfferTransitionKind.Reject => "Confirm Reject",
                    OfferTransitionKind.Withdraw => "Confirm Withdraw",
                    _ => "Confirm Expire",
                },
                Danger = true,
            };
            dangerBtn.Click += async (_, _) => await SubmitAsync();
            _btnConfirm = dangerBtn;
        }

        _shell.BodyCanvas.Controls.Add(_summaryCard);
        if (_impactBanner is not null) _shell.BodyCanvas.Controls.Add(_impactBanner);
        _shell.BodyCanvas.Controls.Add(_txtPrimary);
        if (_txtOutcomeNotes is not null) _shell.BodyCanvas.Controls.Add(_txtOutcomeNotes);
        if (_chkConfirm is not null) _shell.BodyCanvas.Controls.Add(_chkConfirm);
        _shell.BodyCanvas.Controls.Add(_errorBanner);
        _shell.FooterPanel.Controls.AddRange([_btnBack, _btnConfirm]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtPrimary, _txtOutcomeNotes, _chkConfirm);

        if (!IsTransitionEligible(out string? blockReason))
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
        if (_chkConfirm is not null)
        {
            _chkConfirm.Checked = false;
        }

        UpdateActionState();
    }

    private void OnPaintSummaryCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _summaryCard, Theme.Border);

        int pad = this.Px(14);
        var badgeRect = Badge.Draw(g, _summaryCard, _offer.Status, _summaryCard.Width - pad, pad + this.Px(11), alignRight: true);

        TextDraw.Draw(
            g,
            $"Offer #{_offer.OfferId} — {SalesOpportunityDetailsDialog.FormatCurrencyExact(_offer.OfferAmount)}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, pad, Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(8)), this.Px(22)),
            Theme.TextPrimary);

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        string leadText = string.IsNullOrWhiteSpace(_parent.LeadName) ? $"Lead #{_parent.LeadId}" : _parent.LeadName;
        string propText = string.IsNullOrWhiteSpace(_parent.PropertyCode)
            ? $"Property #{_parent.PropertyId}"
            : $"{_parent.PropertyCode} — {_parent.PropertyName}";
        string expText = SalesOpportunityDetailsDialog.FormatDateOnly(_offer.ExpirationDate);

        TextDraw.Draw(g, $"Opportunity: {_parent.OpportunityCode} ({SalesOpportunityStages.ToDisplayLabel(_parent.Stage)})", smallFont,
            new Rectangle(pad, pad + this.Px(26), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Buyer: {leadText} • Property: {propText}", smallFont,
            new Rectangle(pad, pad + this.Px(46), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Expiration Date (UTC Date): {expText}", smallFont,
            new Rectangle(pad, pad + this.Px(66), _summaryCard.Width - pad * 2, this.Px(18)), Theme.TextSecondary);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        var lblFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        string heading = _kind switch
        {
            OfferTransitionKind.Accept => "Accept Offer & Close Opportunity Won",
            OfferTransitionKind.Reject => "Reject Submitted Offer",
            OfferTransitionKind.Withdraw => "Withdraw Offer",
            _ => "Mark Submitted Offer as Expired",
        };

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subtitle = _kind switch
        {
            OfferTransitionKind.Accept => $"Accepting marks Opportunity '{_parent.OpportunityCode}' as Won (ClosedAmount = {SalesOpportunityDetailsDialog.FormatCurrencyExact(_offer.OfferAmount)}) and withdraws remaining Draft offers.",
            OfferTransitionKind.Reject => "Marks the Submitted offer Rejected while keeping the parent Sales Opportunity Open for new offers.",
            OfferTransitionKind.Withdraw => "Withdraws the Draft or Submitted offer while keeping the parent Sales Opportunity Open.",
            _ => "Marks a Submitted offer Expired once its UTC Expiration Date has passed (or when Expiration Date is unset).",
        };

        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        string primaryLabel = _kind switch
        {
            OfferTransitionKind.Accept => "Decision Notes (Optional)",
            OfferTransitionKind.Reject => "Decision Notes *",
            OfferTransitionKind.Withdraw => "Withdrawal Reason *",
            _ => "Decision Notes (Optional)",
        };

        TextDraw.Draw(g, primaryLabel, lblFont,
            new Rectangle(_txtPrimary.Left, _txtPrimary.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);

        if (_txtOutcomeNotes is not null)
        {
            TextDraw.Draw(g, "Opportunity Outcome Notes (Optional)", lblFont,
                new Rectangle(_txtOutcomeNotes.Left, _txtOutcomeNotes.Top - this.Px(19), width, this.Px(18)), Theme.TextSecondary);
        }
    }

    private void LayoutControls()
    {
        int pad = this.Px(22);
        int btnH = this.Px(38);
        int confirmW = this.Px(_kind == OfferTransitionKind.Accept ? 186 : 162);
        int backW = this.Px(96);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                int y = this.Px(84);
                _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(98));
                y = _summaryCard.Bottom;

                if (_impactBanner is not null && _lblImpact is not null)
                {
                    y += this.Px(12);
                    _lblImpact.Font = Theme.GetFont(ThemeFont.Small, this);
                    int impactH = LeadDialogHelper.MeasureHeight(this, _lblImpact.Text, _lblImpact.Font, width - this.Px(28), this.Px(56), verticalPadding: 22);
                    _impactBanner.Bounds = new Rectangle(pad, y, width, impactH);
                    y = _impactBanner.Bottom;
                }

                y += this.Px(32);
                _txtPrimary.Bounds = new Rectangle(pad, y, width, this.Px(90));
                y = _txtPrimary.Bottom;

                if (_txtOutcomeNotes is not null)
                {
                    y += this.Px(32);
                    _txtOutcomeNotes.Bounds = new Rectangle(pad, y, width, this.Px(78));
                    y = _txtOutcomeNotes.Bottom;
                }

                if (_chkConfirm is not null)
                {
                    y += this.Px(12);
                    _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                    int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(28), verticalPadding: 8);
                    _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                    y = _chkConfirm.Bottom;
                }

                y += this.Px(12);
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
        bool eligible = IsTransitionEligible(out _);
        _txtPrimary.Enabled = !_isSubmitting && eligible;
        if (_txtOutcomeNotes is not null) _txtOutcomeNotes.Enabled = !_isSubmitting && eligible;
        if (_chkConfirm is not null) _chkConfirm.Enabled = !_isSubmitting && eligible;
        _btnBack.Enabled = !_isSubmitting;
        bool requiresConfirm = _kind == OfferTransitionKind.Accept;
        _btnConfirm.Enabled = _confirmState.CanProceed(eligible, _isSubmitting, requiresConfirm);
    }

    private bool IsTransitionEligible(out string? reason)
    {
        if (!_controller.IsAgent)
        {
            reason = "Only Agents can change offer statuses.";
            return false;
        }

        if (!_parent.IsActive || !SalesOpportunityStages.IsOpen(_parent.Stage))
        {
            reason = !_parent.IsActive
                ? $"Parent opportunity '{_parent.OpportunityCode}' is archived; offer transitions are disabled."
                : $"Parent opportunity '{_parent.OpportunityCode}' is in terminal stage '{SalesOpportunityStages.ToDisplayLabel(_parent.Stage)}'.";
            return false;
        }

        if (!_offer.IsActive)
        {
            reason = $"Offer #{_offer.OfferId} is archived and cannot be transitioned.";
            return false;
        }

        bool validStatus = _kind == OfferTransitionKind.Withdraw
            ? OfferStatuses.IsDraft(_offer.Status) || OfferStatuses.IsSubmitted(_offer.Status)
            : OfferStatuses.IsSubmitted(_offer.Status);
        if (!validStatus)
        {
            reason = _kind == OfferTransitionKind.Withdraw
                ? $"Offer #{_offer.OfferId} has status '{_offer.Status}'. Only Draft or Submitted offers can be withdrawn."
                : $"Offer #{_offer.OfferId} has status '{_offer.Status}'. Only Submitted offers can use this action.";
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

        if (!IsTransitionEligible(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();
        string? primary = null;
        switch (_kind)
        {
            case OfferTransitionKind.Reject:
                if (!InputValidation.ValidateRequiredText(_txtPrimary.Text, "Decision Notes", 1000, out string rejectNotes, out string? rejectError, allowMultiline: true))
                {
                    errors.Add($"• {rejectError}");
                    _validation.MarkInvalid(_txtPrimary);
                }
                else
                {
                    primary = rejectNotes;
                }
                break;
            case OfferTransitionKind.Withdraw:
                if (!InputValidation.ValidateRequiredText(_txtPrimary.Text, "Withdrawal Reason", 500, out string withdrawReason, out string? withdrawError, allowMultiline: true))
                {
                    errors.Add($"• {withdrawError}");
                    _validation.MarkInvalid(_txtPrimary);
                }
                else
                {
                    primary = withdrawReason;
                }
                break;
            default:
                if (!InputValidation.ValidateOptionalText(_txtPrimary.Text, "Decision Notes", 1000, out primary, out string? optError, allowMultiline: true))
                {
                    errors.Add($"• {optError}");
                    _validation.MarkInvalid(_txtPrimary);
                }
                break;
        }

        string? outcome = null;
        if (_txtOutcomeNotes is not null
            && !InputValidation.ValidateOptionalText(_txtOutcomeNotes.Text, "Opportunity Outcome Notes", 1000, out outcome, out string? outcomeError, allowMultiline: true))
        {
            errors.Add($"• {outcomeError}");
            _validation.MarkInvalid(_txtOutcomeNotes);
        }

        if (_chkConfirm is not null && !_chkConfirm.Checked)
        {
            errors.Add("• Confirm the offer acceptance checkbox before closing this opportunity as Won.");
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
            UpdatedOffer = _kind switch
            {
                OfferTransitionKind.Accept => await _controller.AcceptOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new AcceptOfferDto { DecisionNotes = primary, OutcomeNotes = outcome },
                    _dialogCts.Token),
                OfferTransitionKind.Reject => await _controller.RejectOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new RejectOfferDto { DecisionNotes = primary },
                    _dialogCts.Token),
                OfferTransitionKind.Withdraw => await _controller.WithdrawOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new WithdrawOfferDto { WithdrawalReason = primary },
                    _dialogCts.Token),
                _ => await _controller.ExpireOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new ExpireOfferDto { DecisionNotes = primary },
                    _dialogCts.Token),
            };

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
                    ["DecisionNotes"] = _txtPrimary,
                    ["WithdrawalReason"] = _txtPrimary,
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
                ShowError(InputValidation.FriendlyUnexpectedSaveError("updating the offer status"));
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

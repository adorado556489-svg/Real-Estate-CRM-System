using System.ComponentModel;
using RealEstate.desktop.Controls;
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
    private readonly CrmApiClient _api;
    private readonly SalesOpportunityDto _parent;
    private readonly OfferDto _offer;
    private readonly OfferTransitionKind _kind;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly TextBox _txtPrimary;
    private readonly TextBox? _txtOutcomeNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnBack;
    private readonly Control _btnConfirm;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OfferDto? UpdatedOffer { get; private set; }

    public OfferTransitionDialog(
        CrmApiClient api,
        SalesOpportunityDto parentOpportunity,
        OfferDto offer,
        OfferTransitionKind kind)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(590), this.Px(kind == OfferTransitionKind.Accept ? 545 : 435));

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

        Controls.Add(_summaryCard);
        Controls.Add(_txtPrimary);
        if (_txtOutcomeNotes is not null) Controls.Add(_txtOutcomeNotes);
        Controls.AddRange([_errorBanner, _btnBack, _btnConfirm]);

        LayoutControls();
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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = ClientSize.Width - pad * 2;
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
        int width = ClientSize.Width - pad * 2;

        int y = this.Px(84);
        _summaryCard.Bounds = new Rectangle(pad, y, width, this.Px(98));

        y = _summaryCard.Bottom + this.Px(32);
        _txtPrimary.Bounds = new Rectangle(pad, y, width, this.Px(90));
        y = _txtPrimary.Bottom;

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
        int confirmW = this.Px(_kind == OfferTransitionKind.Accept ? 186 : 162);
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

        string? primary = string.IsNullOrWhiteSpace(_txtPrimary.Text) ? null : _txtPrimary.Text.Trim();
        string? outcome = _txtOutcomeNotes is null || string.IsNullOrWhiteSpace(_txtOutcomeNotes.Text)
            ? null
            : _txtOutcomeNotes.Text.Trim();

        var errors = new List<string>();
        switch (_kind)
        {
            case OfferTransitionKind.Reject:
                if (primary is null) errors.Add("• Decision Notes are required when rejecting an offer.");
                else if (primary.Length > 1000) errors.Add("• Decision Notes cannot exceed 1000 characters.");
                break;
            case OfferTransitionKind.Withdraw:
                if (primary is null) errors.Add("• Withdrawal Reason is required when withdrawing an offer.");
                else if (primary.Length > 500) errors.Add("• Withdrawal Reason cannot exceed 500 characters.");
                break;
            default:
                if (primary is not null && primary.Length > 1000) errors.Add("• Decision Notes cannot exceed 1000 characters.");
                break;
        }

        if (outcome is not null && outcome.Length > 1000)
        {
            errors.Add("• Outcome Notes cannot exceed 1000 characters.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            return;
        }

        _isSubmitting = true;
        _txtPrimary.Enabled = false;
        if (_txtOutcomeNotes is not null) _txtOutcomeNotes.Enabled = false;
        _btnBack.Enabled = false;
        _btnConfirm.Enabled = false;
        HideError();

        try
        {
            UpdatedOffer = _kind switch
            {
                OfferTransitionKind.Accept => await _api.AcceptOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new AcceptOfferDto { DecisionNotes = primary, OutcomeNotes = outcome },
                    _dialogCts.Token),
                OfferTransitionKind.Reject => await _api.RejectOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new RejectOfferDto { DecisionNotes = primary },
                    _dialogCts.Token),
                OfferTransitionKind.Withdraw => await _api.WithdrawOfferAsync(
                    _parent.SalesOpportunityId,
                    _offer.OfferId,
                    new WithdrawOfferDto { WithdrawalReason = primary },
                    _dialogCts.Token),
                _ => await _api.ExpireOfferAsync(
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
                _txtPrimary.Enabled = true;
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

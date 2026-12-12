using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public enum PaymentReversalKind
{
    Void,
    Refund,
}

/// <summary>
/// Admin-only confirmation modal for voiding or refunding a Completed Customer Payment
/// with an explicit mandatory audit reason.
/// </summary>
public sealed class ReversePaymentDialog : Form
{
    private readonly PaymentsController _controller;
    private readonly CustomerPaymentDto _payment;
    private readonly PaymentReversalKind _kind;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly CardPanel _summaryCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];
    private readonly Panel _warningBanner;
    private readonly Label _lblWarning;
    private readonly Label _lblReason;
    private readonly TextBox _txtReason;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private bool _isSubmitting;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerPaymentDto? UpdatedPayment { get; private set; }

    public ReversePaymentDialog(CrmApiClient api, CustomerPaymentDto payment, PaymentReversalKind kind)
        : this(new PaymentsController(api ?? throw new ArgumentNullException(nameof(api))), payment, kind)
    {
    }

    public ReversePaymentDialog(PaymentsController controller, CustomerPaymentDto payment, PaymentReversalKind kind)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _payment = payment ?? throw new ArgumentNullException(nameof(payment));
        _kind = kind;

        bool isVoid = _kind == PaymentReversalKind.Void;
        string actionTitle = isVoid ? "Void Payment" : "Refund Payment";

        Text = $"{actionTitle} — {payment.PaymentCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 580, minClientWidthLogical: 440);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _summaryCard = new CardPanel
        {
            Title = "Payment to Reverse",
            Subtitle = "Verify payment details before recording an immutable reversal audit trail.",
            ContentInset = Theme.Metrics.CardInset,
        };
        AddRow("Payment Code", _payment.PaymentCode);
        AddRow("Customer", $"{_payment.CustomerCode} — {_payment.CustomerFullName}");
        AddRow("Deal / Offer", $"{_payment.OpportunityCode} (Offer #{_payment.OfferId})");
        AddRow("Amount", Formatters.CurrencyExact(_payment.Amount), UiValueKind.Numeric);
        AddRow("Method / Reference",
            string.IsNullOrWhiteSpace(_payment.ReferenceNumber)
                ? CustomerPaymentMethods.ToDisplayLabel(_payment.PaymentMethod)
                : $"{CustomerPaymentMethods.ToDisplayLabel(_payment.PaymentMethod)} • {_payment.ReferenceNumber}");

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
            Text = isVoid
                ? "Voiding permanently marks this payment as Voided, preserves it in Payment History, excludes it from deal paid totals, and frees its amount in the remaining balance. This action cannot be undone."
                : "Refunding permanently marks this payment as Refunded, preserves it in Payment History, excludes it from deal paid totals, and frees its amount in the remaining balance. This action cannot be undone.",
        };
        _warningBanner.Controls.Add(_lblWarning);

        _lblReason = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = isVoid ? "Void Reason (Required)" : "Refund Reason (Required)",
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _txtReason = new TextBox
        {
            MaxLength = 500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = isVoid
                ? "e.g. Returned check NSF, duplicate receipt, or entry error..."
                : "e.g. Client cancellation refund approved via escrow...",
        };
        _txtReason.TextChanged += (_, _) => UpdateActionState();

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = isVoid
                ? "I confirm permanently voiding this payment record."
                : "I confirm permanently marking this payment record as Refunded.",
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
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSubmit = new PrimaryButton
        {
            Text = isVoid ? "Confirm Void" : "Confirm Refund",
            Glyph = Glyphs.Reverse,
            Enabled = false,
        };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _summaryCard,
            _warningBanner,
            _lblReason,
            _txtReason,
            _chkConfirm,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtReason, _chkConfirm);

        if (!IsPaymentReversalEligible(out string? blockReason))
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
        if (IsPaymentReversalEligible(out _))
        {
            _txtReason.Focus();
        }
        else
        {
            _btnCancel.Focus();
        }
    }

    private void AddRow(string caption, string value, UiValueKind valueKind = UiValueKind.Text)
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
        };
        UiAlignment.Apply(valueLabel, valueKind);

        _summaryCard.Controls.Add(keyLabel);
        _summaryCard.Controls.Add(valueLabel);
        _rows.Add((keyLabel, valueLabel));
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.NegativeDelta);

        int pad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            _payment.Status,
            _headerCard.Width - pad,
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            _kind == PaymentReversalKind.Void ? "Void Customer Payment" : "Refund Customer Payment",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), statusRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"{_payment.PaymentCode}  •  {Formatters.CurrencyExact(_payment.Amount)}",
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, subW, this.Px(22)),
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

                _summaryCard.Bounds = new Rectangle(pad, y, width, rowY - rowGap + this.Px(Theme.Metrics.CardBottomInset));
                y = _summaryCard.Bottom + this.Px(12);

                _lblWarning.Font = Theme.GetFont(ThemeFont.Small, this);
                int warnH = LeadDialogHelper.MeasureHeight(this, _lblWarning.Text, _lblWarning.Font, width - this.Px(28), this.Px(52), verticalPadding: 24);
                _warningBanner.Bounds = new Rectangle(pad, y, width, warnH);
                y = _warningBanner.Bottom + this.Px(12);

                _lblReason.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _lblReason.Bounds = new Rectangle(pad, y, width, this.Px(22));
                y = _lblReason.Bottom + this.Px(4);

                _txtReason.Font = valFont;
                _txtReason.Bounds = new Rectangle(pad, y, width, this.Px(74));
                y = _txtReason.Bottom + this.Px(12);

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(26), verticalPadding: 6);
                _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                if (_errorBanner.Visible)
                {
                    _lblError.Font = Theme.GetFont(ThemeFont.Small, this);
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(28), this.Px(44), verticalPadding: 20);
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int submitW = GridStyler.MeasureButtonWidth(this, _btnSubmit, 152);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);

                _btnSubmit.Bounds = new Rectangle(pad + width - submitW, footerPadY, submitW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private bool IsPaymentReversalEligible(out string? reason) =>
        _controller.IsReversalEligible(_payment, _kind == PaymentReversalKind.Void, out reason);

    private void UpdateActionState()
    {
        bool eligible = IsPaymentReversalEligible(out _);
        bool hasReason = !string.IsNullOrWhiteSpace(_txtReason.Text);
        _btnSubmit.Enabled = _confirmState.CanProceed(
            eligible,
            _isSubmitting,
            requiresConfirmation: true,
            hasRequiredInputs: hasReason);
        _btnCancel.Enabled = !_isSubmitting;
        _txtReason.Enabled = !_isSubmitting && eligible;
        _chkConfirm.Enabled = !_isSubmitting && eligible;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!IsPaymentReversalEligible(out string? blockReason))
        {
            ShowError(blockReason!);
            return;
        }

        _validation.Clear();
        var errors = new List<string>();
        string reasonLabel = _kind == PaymentReversalKind.Void ? "Void Reason" : "Refund Reason";
        if (!InputValidation.ValidateRequiredText(_txtReason.Text, reasonLabel, 500, out string reason, out string? reasonError, allowMultiline: true))
        {
            errors.Add($"• {reasonError}");
            _validation.MarkInvalid(_txtReason);
        }

        if (!_chkConfirm.Checked)
        {
            errors.Add("• Confirm the permanent reversal checkbox before continuing.");
            _validation.MarkInvalid(_chkConfirm);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        _isSubmitting = true;
        _errorBanner.Visible = false;
        UpdateActionState();
        LayoutControls();

        try
        {
            var updated = _kind == PaymentReversalKind.Void
                ? await _controller.VoidPaymentAsync(_payment, reason, _dialogCts.Token)
                : await _controller.RefundPaymentAsync(_payment, reason, _dialogCts.Token);

            if (IsDisposed)
            {
                return;
            }

            UpdatedPayment = updated;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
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
                    ["Reason"] = _txtReason,
                    ["VoidReason"] = _txtReason,
                    ["RefundReason"] = _txtReason,
                    ["AuditReason"] = _txtReason,
                });
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("updating the payment"));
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

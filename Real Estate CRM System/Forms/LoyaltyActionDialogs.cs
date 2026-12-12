using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal dialog for recording a benefit or promotion redemption with client-generated
/// <c>IdempotencyKey</c> reuse across retries and double-submit protection.
/// </summary>
public sealed class RecordRedemptionDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly int _customerId;
    private readonly int? _benefitId;
    private readonly int? _promotionId;
    private readonly string _idempotencyKey;
    private readonly string _customerLabel;
    private readonly string _offerTitle;
    private readonly string _offerSubtitle;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtSalesOpportunityId;
    private readonly TextBox _txtNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RecordCustomerRedemptionResponseDto? RecordedResponse { get; private set; }

    public RecordRedemptionDialog(
        LoyaltyController controller,
        int customerId,
        string customerLabel,
        int? benefitId,
        int? promotionId,
        string offerTitle,
        string offerSubtitle)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _customerId = customerId;
        _customerLabel = customerLabel;
        _benefitId = benefitId;
        _promotionId = promotionId;
        _offerTitle = offerTitle;
        _offerSubtitle = offerSubtitle;
        _idempotencyKey = Guid.NewGuid().ToString("N");

        Text = benefitId.HasValue ? "Redeem Loyalty Benefit" : "Redeem Promotion";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 560, minClientWidthLogical: 460);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtSalesOpportunityId = new TextBox
        {
            MaxLength = 12,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Optional Sales Opportunity ID",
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
            PlaceholderText = "Optional redemption notes (e.g., partner voucher ref, scheduling context)...",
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

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSubmit = new PrimaryButton { Text = "Confirm Redemption" };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange([_txtSalesOpportunityId, _txtNotes, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);
        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(280), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        TextDraw.Draw(g, _offerTitle, Theme.GetFont(ThemeFont.CardTitle, this), new Rectangle(pad, this.Px(14), width, this.Px(28)), Theme.TextPrimary);
        TextDraw.Draw(g, $"Customer: {_customerLabel}", bodyFont, new Rectangle(pad, this.Px(46), width, this.Px(20)), Theme.TextSecondary);
        TextDraw.Draw(g, _offerSubtitle, Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(68), width, this.Px(20)), Theme.TextSecondary);

        TextDraw.Draw(g, "Sales Opportunity ID (Optional)", labelFont, new Rectangle(_txtSalesOpportunityId.Left, _txtSalesOpportunityId.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Notes (Optional)", labelFont, new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(168);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(280), canvasWidth - pad * 2);
                int y = this.Px(118);
                _txtSalesOpportunityId.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(80));

                y = _txtNotes.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(280), footerWidth - pad * 2);
                _btnSubmit.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SubmitAsync()
    {
        if (_isSaving)
        {
            return;
        }

        int? opportunityId = null;
        string oppRaw = _txtSalesOpportunityId.Text.Trim();
        if (!string.IsNullOrEmpty(oppRaw))
        {
            if (!int.TryParse(oppRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed <= 0)
            {
                ShowError("Sales Opportunity ID must be a positive whole number when provided.");
                return;
            }

            opportunityId = parsed;
        }

        _isSaving = true;
        SetInputsEnabled(false);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            RecordedResponse = await _controller.RecordRedemptionAsync(
                _customerId,
                new RecordCustomerRedemptionRequestDto
                {
                    LoyaltyTierBenefitId = _benefitId,
                    PromotionId = _promotionId,
                    SalesOpportunityId = opportunityId,
                    IdempotencyKey = _idempotencyKey,
                    Notes = string.IsNullOrWhiteSpace(_txtNotes.Text) ? null : _txtNotes.Text.Trim(),
                },
                _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "recording this redemption"));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError(ex.Message);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                SetInputsEnabled(true);
            }
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        _txtSalesOpportunityId.Enabled = enabled;
        _txtNotes.Enabled = enabled;
        _btnSubmit.Enabled = enabled;
        _btnCancel.Enabled = enabled;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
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

/// <summary>
/// Modal dialog for fulfilling a <c>Recorded</c> customer benefit/promotion redemption.
/// </summary>
public sealed class FulfillRedemptionDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly CustomerBenefitRedemptionDto _redemption;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnFulfill;
    private readonly ResponsiveDialogShell _shell;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerBenefitRedemptionDto? UpdatedRedemption { get; private set; }

    public FulfillRedemptionDialog(LoyaltyController controller, CustomerBenefitRedemptionDto redemption)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _redemption = redemption ?? throw new ArgumentNullException(nameof(redemption));

        Text = $"Fulfill Redemption — {redemption.RedemptionCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 520, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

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
            Text = redemption.Notes ?? string.Empty,
            PlaceholderText = "Optional fulfillment remarks...",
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

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnFulfill = new PrimaryButton { Text = "Mark Fulfilled" };
        _btnFulfill.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange([_txtNotes, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnFulfill]);
        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(260), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(g, _redemption.BenefitOrPromotionTitleSnapshot, Theme.GetFont(ThemeFont.CardTitle, this), new Rectangle(pad, this.Px(14), width, this.Px(28)), Theme.TextPrimary);
        TextDraw.Draw(g, $"Redemption: {_redemption.RedemptionCode}  •  Status: {_redemption.Status}", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(46), width, this.Px(20)), Theme.TextSecondary);
        TextDraw.Draw(g, "Fulfilled redemptions cannot be voided afterward.", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(66), width, this.Px(20)), Theme.TextSecondary);
        TextDraw.Draw(g, "Fulfillment Notes (Optional)", Theme.GetFont(ThemeFont.SmallSemibold, this), new Rectangle(_txtNotes.Left, _txtNotes.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(146);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(260), canvasWidth - pad * 2);
                int y = this.Px(116);
                _txtNotes.Bounds = new Rectangle(pad, y, width, this.Px(84));

                y = _txtNotes.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(260), footerWidth - pad * 2);
                _btnFulfill.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnFulfill.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SubmitAsync()
    {
        if (_isSaving)
        {
            return;
        }

        _isSaving = true;
        _txtNotes.Enabled = false;
        _btnFulfill.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            UpdatedRedemption = await _controller.FulfillRedemptionAsync(
                _redemption,
                _txtNotes.Text,
                _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "fulfilling this redemption"));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError(ex.Message);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _txtNotes.Enabled = true;
                _btnFulfill.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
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

/// <summary>
/// Admin-only modal dialog for voiding a <c>Recorded</c> redemption with a mandatory reason.
/// </summary>
public sealed class VoidRedemptionDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly CustomerBenefitRedemptionDto _redemption;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtReason;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly SecondaryButton _btnVoid;
    private readonly ResponsiveDialogShell _shell;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerBenefitRedemptionDto? UpdatedRedemption { get; private set; }

    public VoidRedemptionDialog(LoyaltyController controller, CustomerBenefitRedemptionDto redemption)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _redemption = redemption ?? throw new ArgumentNullException(nameof(redemption));

        Text = $"Void Redemption — {redemption.RedemptionCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 520, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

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
            PlaceholderText = "Enter mandatory reason for voiding (minimum 5 characters)...",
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

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnVoid = new SecondaryButton { Text = "Void Redemption", Danger = true };
        _btnVoid.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange([_txtReason, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnVoid]);
        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(260), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(g, _redemption.BenefitOrPromotionTitleSnapshot, Theme.GetFont(ThemeFont.CardTitle, this), new Rectangle(pad, this.Px(14), width, this.Px(28)), Theme.TextPrimary);
        TextDraw.Draw(g, $"Redemption: {_redemption.RedemptionCode}  •  Status: {_redemption.Status}", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(46), width, this.Px(20)), Theme.TextSecondary);
        TextDraw.Draw(g, "Voiding reverses usage counters for this redemption and writes an audit record.", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(66), width, this.Px(20)), Theme.NegativeDelta);
        TextDraw.Draw(g, "Void Reason * (min 5 characters)", Theme.GetFont(ThemeFont.SmallSemibold, this), new Rectangle(_txtReason.Left, _txtReason.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(156);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(260), canvasWidth - pad * 2);
                int y = this.Px(116);
                _txtReason.Bounds = new Rectangle(pad, y, width, this.Px(88));

                y = _txtReason.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(260), footerWidth - pad * 2);
                _btnVoid.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnVoid.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SubmitAsync()
    {
        if (_isSaving)
        {
            return;
        }

        string? validationError = LoyaltyPresentationHelper.ValidateVoidReason(_txtReason.Text);
        if (validationError is not null)
        {
            ShowError(validationError);
            return;
        }

        _isSaving = true;
        _txtReason.Enabled = false;
        _btnVoid.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            UpdatedRedemption = await _controller.VoidRedemptionAsync(
                _redemption,
                _txtReason.Text,
                _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "voiding this redemption"));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError(ex.Message);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _txtReason.Enabled = true;
                _btnVoid.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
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

/// <summary>
/// Admin-only modal dialog for updating a <see cref="LoyaltyTierConfigDto"/> threshold rule.
/// </summary>
public sealed class LoyaltyTierConfigEditorDialog : Form
{
    private readonly LoyaltyController _controller;
    private readonly LoyaltyTierConfigDto _tier;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtTierName;
    private readonly NumericUpDown _numMinPurchases;
    private readonly NumericUpDown _numMinValue;
    private readonly CheckBox _chkIsActive;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;

    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public UpdateLoyaltyTierConfigResponseDto? UpdateResult { get; private set; }

    public LoyaltyTierConfigEditorDialog(LoyaltyController controller, LoyaltyTierConfigDto tier)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _tier = tier ?? throw new ArgumentNullException(nameof(tier));

        Text = $"Edit Tier — {tier.TierCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 500, minClientWidthLogical: 420);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _txtTierName = new TextBox
        {
            MaxLength = 60,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = tier.TierName,
        };

        _numMinPurchases = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 1,
            Maximum = 1000,
            Value = Math.Clamp(tier.MinimumCompletedPurchases, 1, 1000),
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _numMinValue = new NumericUpDown
        {
            Font = bodyFont,
            Minimum = 0,
            Maximum = 1000000000m,
            DecimalPlaces = 2,
            ThousandsSeparator = true,
            Increment = 500000m,
            Value = Math.Clamp(tier.MinimumVerifiedTransactionValue, 0m, 1000000000m),
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };

        _chkIsActive = new CheckBox
        {
            AutoSize = false,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "Tier is active for customer qualification",
            Checked = tier.IsActive,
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

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton { Text = "Save Tier" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange([_txtTierName, _numMinPurchases, _numMinValue, _chkIsActive, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(260), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(g, $"Tier Code: {_tier.TierCode} (Rank {_tier.TierRank})", Theme.GetFont(ThemeFont.CardTitle, this), new Rectangle(pad, this.Px(14), width, this.Px(28)), Theme.TextPrimary);
        TextDraw.Draw(g, "Both minimum completed purchases AND verified transaction value must be satisfied (AND).", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(44), width, this.Px(18)), Theme.TextSecondary);

        TextDraw.Draw(g, "Tier Display Name *", labelFont, new Rectangle(_txtTierName.Left, _txtTierName.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Minimum Completed Purchases *", labelFont, new Rectangle(_numMinPurchases.Left, _numMinPurchases.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Minimum Verified Transaction Value (₱) *", labelFont, new Rectangle(_numMinValue.Left, _numMinValue.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(136);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(260), canvasWidth - pad * 2);
                int y = this.Px(90);
                _txtTierName.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _numMinPurchases.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _numMinValue.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(44);
                _chkIsActive.Bounds = new Rectangle(pad, y, width, this.Px(24));

                y = _chkIsActive.Bottom + this.Px(12);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(260), footerWidth - pad * 2);
                _btnSave.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        string name = _txtTierName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("Tier display name is required.");
            return;
        }

        _isSaving = true;
        _txtTierName.Enabled = false;
        _numMinPurchases.Enabled = false;
        _numMinValue.Enabled = false;
        _chkIsActive.Enabled = false;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            UpdateResult = await _controller.UpdateTierAsync(
                _tier.TierCode,
                new UpdateLoyaltyTierConfigRequestDto
                {
                    TierName = name,
                    MinimumCompletedPurchases = (int)_numMinPurchases.Value,
                    MinimumVerifiedTransactionValue = _numMinValue.Value,
                    IsActive = _chkIsActive.Checked,
                },
                _dialogCts.Token);

            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                ShowError(LoyaltyPresentationHelper.FormatApiError(ex, "updating this loyalty tier"));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError(ex.Message);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _txtTierName.Enabled = true;
                _numMinPurchases.Enabled = true;
                _numMinValue.Enabled = true;
                _chkIsActive.Enabled = true;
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

/// <summary>
/// Modal dialog for updating Lead referral attribution via <c>PATCH /leads/{leadId}/referral</c>.
/// Agents pick only their assigned active Buyer customers; Admins pick any company active Buyer customer.
/// </summary>
public sealed class LeadReferralEditorDialog : Form
{
    private readonly LeadsController _controller;
    private readonly LeadDto _lead;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly ComboBox _cmbReferrer;
    private readonly TextBox _txtReferralNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;

    private bool _isLoadingOptions;
    private bool _isSaving;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LeadDto? UpdatedLead { get; private set; }

    public LeadReferralEditorDialog(LeadsController controller, LeadDto lead)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _lead = lead ?? throw new ArgumentNullException(nameof(lead));

        Text = $"Edit Lead Referral — {lead.LeadCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 540, minClientWidthLogical: 450);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        _cmbReferrer = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto { CustomerId = null, DisplayText = "(None — No Referrer)" });
        if (lead.ReferredByCustomerId.HasValue)
        {
            _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto
            {
                CustomerId = lead.ReferredByCustomerId.Value,
                CustomerCode = lead.ReferredByCustomerCode ?? string.Empty,
                DisplayText = !string.IsNullOrWhiteSpace(lead.ReferredByCustomerCode)
                    ? $"{lead.ReferredByCustomerCode} (Current)"
                    : $"Customer #{lead.ReferredByCustomerId.Value} (Current)",
            });
            _cmbReferrer.SelectedIndex = 1;
        }
        else
        {
            _cmbReferrer.SelectedIndex = 0;
        }

        _cmbReferrer.SelectedIndexChanged += (_, _) => SyncNotesEnabled();
        GridStyler.ConfigureAutoDropDownWidth(_cmbReferrer, this);

        _txtReferralNotes = new TextBox
        {
            MaxLength = 500,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = lead.ReferralNotes ?? string.Empty,
            PlaceholderText = "Optional referral context (available when a referrer is selected)...",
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

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton { Text = "Save Referral" };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange([_cmbReferrer, _txtReferralNotes, _errorBanner]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);

        SyncNotesEnabled();
        LayoutControls();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await LoadReferrersAsync();
    }

    private async Task LoadReferrersAsync()
    {
        if (_isLoadingOptions || IsDisposed)
        {
            return;
        }

        _isLoadingOptions = true;
        _cmbReferrer.Enabled = false;
        try
        {
            var options = await _controller.GetReferrerCustomerOptionsAsync(_lead.LeadId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            int? currentId = _lead.ReferredByCustomerId;
            _cmbReferrer.Items.Clear();
            _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto { CustomerId = null, DisplayText = "(None — No Referrer)" });

            int selectedIndex = 0;
            foreach (var opt in options)
            {
                int idx = _cmbReferrer.Items.Add(opt);
                if (currentId.HasValue && opt.CustomerId == currentId.Value)
                {
                    selectedIndex = idx;
                }
            }

            if (currentId.HasValue && selectedIndex == 0)
            {
                int fallbackIdx = _cmbReferrer.Items.Add(new ReferrerCustomerOptionDto
                {
                    CustomerId = currentId.Value,
                    CustomerCode = _lead.ReferredByCustomerCode ?? string.Empty,
                    DisplayText = !string.IsNullOrWhiteSpace(_lead.ReferredByCustomerCode)
                        ? $"{_lead.ReferredByCustomerCode} (Current)"
                        : $"Customer #{currentId.Value} (Current)",
                });
                selectedIndex = fallbackIdx;
            }

            _cmbReferrer.SelectedIndex = selectedIndex;
            GridStyler.ConfigureAutoDropDownWidth(_cmbReferrer, this);
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowError($"Unable to load eligible Buyer referrers: {ex.Message}");
            }
        }
        finally
        {
            _isLoadingOptions = false;
            if (!IsDisposed)
            {
                _cmbReferrer.Enabled = !_isSaving;
                SyncNotesEnabled();
            }
        }
    }

    private void SyncNotesEnabled()
    {
        int? selectedId = (_cmbReferrer.SelectedItem as ReferrerCustomerOptionDto)?.CustomerId;
        bool hasReferrer = selectedId.HasValue;
        _txtReferralNotes.Enabled = !_isSaving && hasReferrer;
        if (!hasReferrer)
        {
            _txtReferralNotes.Clear();
        }
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(280), _shell.BodyCanvas.Width - pad * 2);
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        TextDraw.Draw(g, $"Referral Attribution — {_lead.FullName}", Theme.GetFont(ThemeFont.CardTitle, this), new Rectangle(pad, this.Px(14), width, this.Px(28)), Theme.TextPrimary);
        TextDraw.Draw(g, "Only active Buyer customers (excluding Sellers, inactive records, and self-referral) are selectable.", Theme.GetFont(ThemeFont.Small, this), new Rectangle(pad, this.Px(44), width, this.Px(20)), Theme.TextSecondary);

        TextDraw.Draw(g, "Referred By Customer", labelFont, new Rectangle(_cmbReferrer.Left, _cmbReferrer.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, "Referral Notes (Optional)", labelFont, new Rectangle(_txtReferralNotes.Left, _txtReferralNotes.Top - this.Px(20), width, this.Px(18)), Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = this.Px(146);
        int cancelW = this.Px(104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(280), canvasWidth - pad * 2);
                int y = this.Px(96);
                _cmbReferrer.Bounds = new Rectangle(pad, y, width, this.Px(30));

                y += this.Px(56);
                _txtReferralNotes.Bounds = new Rectangle(pad, y, width, this.Px(82));

                y = _txtReferralNotes.Bottom + this.Px(14);
                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(280), footerWidth - pad * 2);
                _btnSave.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _isLoadingOptions)
        {
            return;
        }

        int? referrerId = (_cmbReferrer.SelectedItem as ReferrerCustomerOptionDto)?.CustomerId;
        string? notes = referrerId.HasValue && !string.IsNullOrWhiteSpace(_txtReferralNotes.Text)
            ? _txtReferralNotes.Text.Trim()
            : null;

        _isSaving = true;
        _cmbReferrer.Enabled = false;
        _txtReferralNotes.Enabled = false;
        _btnSave.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            var result = await _controller.UpdateLeadReferralAsync(_lead.LeadId, referrerId, notes, _dialogCts.Token);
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

            if (!result.Succeeded || result.Data is null)
            {
                ShowError(result.ErrorMessage ?? "Unable to update lead referral.");
                return;
            }

            UpdatedLead = result.Data;
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                _cmbReferrer.Enabled = true;
                SyncNotesEnabled();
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

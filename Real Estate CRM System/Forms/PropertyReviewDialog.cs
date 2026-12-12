using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public enum PropertyReviewMode
{
    Approve,
    Reject,
}

/// <summary>
/// Admin modal dialog for approving or rejecting a PendingReview property listing.
/// Reviewer identity is derived strictly from the authenticated JWT session by RealEstate.api.
/// </summary>
public sealed class PropertyReviewDialog : Form
{
    private readonly PropertiesController _controller;
    private readonly PropertyDto _property;
    private readonly PropertyReviewMode _mode;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox? _txtRejectionReason;
    private readonly TextBox _txtReviewNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly Control _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertyDto? UpdatedProperty { get; private set; }

    public PropertyReviewDialog(PropertiesController controller, PropertyDto property, PropertyReviewMode mode)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _property = property ?? throw new ArgumentNullException(nameof(property));
        _mode = mode;

        bool isReject = _mode == PropertyReviewMode.Reject;

        Text = isReject
            ? $"Reject Property — {property.PropertyCode}"
            : $"Approve Property — {property.PropertyCode}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 520, minClientWidthLogical: 420);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);

        if (isReject)
        {
            _txtRejectionReason = new TextBox
            {
                MaxLength = 1000,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true,
                Font = bodyFont,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
            };
        }

        _txtReviewNotes = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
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
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        if (isReject)
        {
            var rejectBtn = new SecondaryButton
            {
                Text = "Reject Listing",
                Danger = true,
            };
            rejectBtn.Click += async (_, _) => await SubmitAsync();
            _btnSubmit = rejectBtn;
        }
        else
        {
            var approveBtn = new PrimaryButton
            {
                Text = "Approve Listing",
            };
            approveBtn.Click += async (_, _) => await SubmitAsync();
            _btnSubmit = approveBtn;
        }

        if (_txtRejectionReason is not null)
        {
            _shell.BodyCanvas.Controls.Add(_txtRejectionReason);
        }

        _shell.BodyCanvas.Controls.AddRange(
        [
            _txtReviewNotes,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtRejectionReason, _txtReviewNotes);

        LayoutControls();
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
        bool isReject = _mode == PropertyReviewMode.Reject;

        string heading = isReject ? "Reject Property Listing" : "Approve Property Listing";
        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), width, this.Px(28)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            $"{_property.PropertyCode} — {_property.PropertyName}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, this.Px(46), width, this.Px(20)),
            Theme.TextPrimary);

        string reviewerSummary = _controller.CurrentUser is { FullName.Length: > 0 } user
            ? $"Reviewer recorded automatically from your session ({user.FullName})."
            : "Reviewer is recorded automatically from your authenticated Administrator session.";

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        int summaryH = Math.Max(this.Px(18), TextDraw.MeasureWrapped(reviewerSummary, smallFont, width).Height + this.Px(4));
        TextDraw.Draw(
            g,
            reviewerSummary,
            smallFont,
            new Rectangle(pad, this.Px(68), width, summaryH),
            Theme.TextSecondary,
            TextDraw.WordWrapLeft);

        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        if (_txtRejectionReason is not null)
        {
            TextDraw.Draw(
                g,
                "Rejection Reason *",
                labelFont,
                new Rectangle(pad, _txtRejectionReason.Top - this.Px(20), width, this.Px(18)),
                Theme.TextSecondary);
        }

        TextDraw.Draw(
            g,
            "Review Notes (Optional)",
            labelFont,
            new Rectangle(pad, _txtReviewNotes.Top - this.Px(20), width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int btnW = GridStyler.MeasureButtonWidth(this, _btnSubmit, 150);
        int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 104);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                string reviewerSummary = _controller.CurrentUser is { FullName.Length: > 0 } user
                    ? $"Reviewer recorded automatically from your session ({user.FullName})."
                    : "Reviewer is recorded automatically from your authenticated Administrator session.";
                int summaryH = Math.Max(this.Px(18), TextDraw.MeasureWrapped(reviewerSummary, Theme.GetFont(ThemeFont.Small, this), width).Height + this.Px(4));
                int y = this.Px(68) + summaryH + this.Px(26);

                if (_txtRejectionReason is not null)
                {
                    _txtRejectionReason.Bounds = new Rectangle(pad, y, width, this.Px(82));
                    y = _txtRejectionReason.Bottom + this.Px(34);
                }

                _txtReviewNotes.Bounds = new Rectangle(pad, y, width, this.Px(82));
                y = _txtReviewNotes.Bottom + this.Px(14);

                if (_errorBanner.Visible)
                {
                    int errH = MeasureBannerHeight(_lblError.Text, _lblError.Font, width - this.Px(20), this.Px(48));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(14);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnSubmit.Bounds = new Rectangle(pad + width - btnW, footerPadY, btnW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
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

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!_controller.IsAdmin)
        {
            ShowError("Only Administrators can approve or reject property listings.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();
        string? rejectionReason = null;

        if (_mode == PropertyReviewMode.Reject)
        {
            if (!InputValidation.ValidateRequiredText(_txtRejectionReason?.Text, "Rejection Reason", 1000, out string trimmedReason, out string? reasonErr, allowMultiline: true))
            {
                errors.Add($"• {reasonErr}");
                _validation.MarkInvalid(_txtRejectionReason);
            }
            else
            {
                rejectionReason = trimmedReason;
            }
        }

        if (!InputValidation.ValidateOptionalText(_txtReviewNotes.Text, "Review Notes", 1000, out string? reviewNotes, out string? notesErr, allowMultiline: true))
        {
            errors.Add($"• {notesErr}");
            _validation.MarkInvalid(_txtReviewNotes);
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        _isSubmitting = true;
        if (_txtRejectionReason is not null) _txtRejectionReason.Enabled = false;
        _txtReviewNotes.Enabled = false;
        _btnSubmit.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            UpdatedProperty = _mode == PropertyReviewMode.Approve
                ? await _controller.ApprovePropertyAsync(
                    _property.PropertyId,
                    new ApprovePropertyDto { ReviewNotes = reviewNotes },
                    _dialogCts.Token)
                : await _controller.RejectPropertyAsync(
                    _property.PropertyId,
                    new RejectPropertyDto
                    {
                        RejectionReason = rejectionReason!,
                        ReviewNotes = reviewNotes,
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
            // Dialog closed while submitting; ignore cancellation.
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
                    ["ReviewNotes"] = _txtReviewNotes,
                };
                if (_txtRejectionReason is not null) fieldMap["RejectionReason"] = _txtRejectionReason;
                _validation.ApplyApiFieldErrors(ex, fieldMap);
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("submitting this property review"));
            }
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                if (_txtRejectionReason is not null) _txtRejectionReason.Enabled = true;
                _txtReviewNotes.Enabled = true;
                _btnSubmit.Enabled = true;
                _btnCancel.Enabled = true;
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

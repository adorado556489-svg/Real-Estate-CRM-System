using System.ComponentModel;
using RealEstate.desktop.Controls;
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
    private readonly CrmApiClient _api;
    private readonly PropertyDto _property;
    private readonly PropertyReviewMode _mode;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox? _txtRejectionReason;
    private readonly TextBox _txtReviewNotes;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly Control _btnSubmit;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PropertyDto? UpdatedProperty { get; private set; }

    public PropertyReviewDialog(CrmApiClient api, PropertyDto property, PropertyReviewMode mode)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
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
        ClientSize = new Size(this.Px(520), this.Px(isReject ? 430 : 310));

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
            Controls.Add(_txtRejectionReason);
        }

        Controls.AddRange(
        [
            _txtReviewNotes,
            _errorBanner,
            _btnCancel,
            _btnSubmit,
        ]);

        LayoutControls();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = ClientSize.Width - pad * 2;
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

        string reviewerSummary = _api.Session.User is { FullName.Length: > 0 } user
            ? $"Reviewer recorded automatically from your session ({user.FullName})."
            : "Reviewer is recorded automatically from your authenticated Administrator session.";

        TextDraw.Draw(
            g,
            reviewerSummary,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(68), width, this.Px(18)),
            Theme.TextSecondary);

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
        int width = ClientSize.Width - pad * 2;
        int y = this.Px(118);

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

        int btnW = this.Px(150);
        int btnH = this.Px(38);
        _btnSubmit.Bounds = new Rectangle(pad + width - btnW, y, btnW, btnH);
        _btnCancel.Bounds = new Rectangle(_btnSubmit.Left - this.Px(10) - this.Px(104), y, this.Px(104), btnH);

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

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!_api.Session.IsAdmin)
        {
            ShowError("Only Administrators can approve or reject property listings.");
            return;
        }

        string? reviewNotes = string.IsNullOrWhiteSpace(_txtReviewNotes.Text)
            ? null
            : _txtReviewNotes.Text.Trim();

        string? rejectionReason = _txtRejectionReason is null || string.IsNullOrWhiteSpace(_txtRejectionReason.Text)
            ? null
            : _txtRejectionReason.Text.Trim();

        var errors = new List<string>();
        if (_mode == PropertyReviewMode.Reject)
        {
            if (rejectionReason is null)
            {
                errors.Add("• RejectionReason is required when rejecting a property listing.");
            }
            else if (rejectionReason.Length > 1000)
            {
                errors.Add("• RejectionReason cannot exceed 1000 characters.");
            }
        }

        if (reviewNotes is not null && reviewNotes.Length > 1000)
        {
            errors.Add("• ReviewNotes cannot exceed 1000 characters.");
        }

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            return;
        }

        _isSubmitting = true;
        _btnSubmit.Enabled = false;
        _btnCancel.Enabled = false;
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            UpdatedProperty = _mode == PropertyReviewMode.Approve
                ? await _api.ApprovePropertyAsync(
                    _property.PropertyId,
                    new ApprovePropertyDto { ReviewNotes = reviewNotes },
                    _dialogCts.Token)
                : await _api.RejectPropertyAsync(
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

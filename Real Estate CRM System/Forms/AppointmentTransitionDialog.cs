using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public enum AppointmentTransitionKind
{
    Complete,
    Cancel,
    NoShow,
}

/// <summary>
/// Confirmation and notes modal for transitioning a Scheduled or Confirmed Viewing Appointment
/// to Completed, Cancelled, or NoShow via RealEstate.api.
/// </summary>
public sealed class AppointmentTransitionDialog : Form
{
    private readonly AppointmentsController _controller;
    private readonly ViewingAppointmentDto _appointment;
    private readonly AppointmentTransitionKind _kind;
    private readonly string _leadDisplay;
    private readonly string _propertyDisplay;
    private readonly string _scheduleDisplay;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _summaryCard;
    private readonly TextBox _txtInput;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnBack;
    private readonly Control _btnConfirm;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ViewingAppointmentDto? UpdatedAppointment { get; private set; }

    public AppointmentTransitionDialog(
        CrmApiClient api,
        ViewingAppointmentDto appointment,
        AppointmentTransitionKind kind,
        string leadDisplay,
        string propertyDisplay,
        string scheduleDisplay)
        : this(
            new AppointmentsController(api ?? throw new ArgumentNullException(nameof(api))),
            appointment,
            kind,
            leadDisplay,
            propertyDisplay,
            scheduleDisplay)
    {
    }

    public AppointmentTransitionDialog(
        AppointmentsController controller,
        ViewingAppointmentDto appointment,
        AppointmentTransitionKind kind,
        string leadDisplay,
        string propertyDisplay,
        string scheduleDisplay)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _appointment = appointment ?? throw new ArgumentNullException(nameof(appointment));
        _kind = kind;
        _leadDisplay = string.IsNullOrWhiteSpace(leadDisplay) ? $"Lead #{appointment.LeadId}" : leadDisplay;
        _propertyDisplay = string.IsNullOrWhiteSpace(propertyDisplay) ? $"Property #{appointment.PropertyId}" : propertyDisplay;
        _scheduleDisplay = scheduleDisplay ?? string.Empty;

        Text = kind switch
        {
            AppointmentTransitionKind.Complete => $"Complete Appointment #{appointment.ViewingAppointmentId}",
            AppointmentTransitionKind.Cancel => $"Cancel Appointment #{appointment.ViewingAppointmentId}",
            _ => $"Mark No-Show — Appointment #{appointment.ViewingAppointmentId}",
        };
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 560, minClientWidthLogical: 440);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        _summaryCard = new BufferedPanel { BackColor = Theme.Ivory };
        _summaryCard.Paint += OnPaintSummaryCard;

        _txtInput = new TextBox
        {
            MaxLength = kind == AppointmentTransitionKind.Cancel ? 500 : 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = Theme.GetFont(ThemeFont.Body, this),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = kind == AppointmentTransitionKind.Cancel
                ? "Enter the reason this appointment is being cancelled (required, up to 500 characters)..."
                : "Optional — enter outcome notes, or leave blank to keep any existing outcome notes...",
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

        if (kind == AppointmentTransitionKind.Complete)
        {
            var primary = new PrimaryButton { Text = "Confirm Complete" };
            primary.Click += async (_, _) => await SubmitAsync();
            _btnConfirm = primary;
        }
        else
        {
            var dangerBtn = new SecondaryButton
            {
                Text = kind == AppointmentTransitionKind.Cancel ? "Confirm Cancel" : "Confirm No-Show",
                Danger = true,
            };
            dangerBtn.Click += async (_, _) => await SubmitAsync();
            _btnConfirm = dangerBtn;
        }

        _shell.BodyCanvas.Controls.AddRange(
        [
            _summaryCard,
            _txtInput,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnBack, _btnConfirm]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtInput);

        if (!ViewingAppointmentStatuses.IsActiveSchedulingStatus(_appointment.Status))
        {
            _txtInput.Enabled = false;
            _btnConfirm.Enabled = false;
            _lblError.Text = $"Appointment #{_appointment.ViewingAppointmentId} is already '{ViewingAppointmentStatuses.ToDisplayLabel(_appointment.Status)}' and cannot be transitioned.";
            _errorBanner.Visible = true;
        }

        LayoutControls();
    }

    private void OnPaintSummaryCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _summaryCard, Theme.Border);

        int pad = this.Px(14);
        int innerW = Math.Max(this.Px(120), _summaryCard.Width - pad * 2);

        string badgeLabel = ViewingAppointmentStatuses.ToDisplayLabel(_appointment.Status);
        var badgeRect = Badge.Draw(g, _summaryCard, badgeLabel, _summaryCard.Width - pad, pad + this.Px(11), alignRight: true);

        TextDraw.Draw(
            g,
            $"Appointment #{_appointment.ViewingAppointmentId}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, pad, Math.Max(this.Px(100), badgeRect.Left - pad - this.Px(8)), this.Px(22)),
            Theme.TextPrimary);

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        TextDraw.Draw(g, $"When: {_scheduleDisplay}", smallFont,
            new Rectangle(pad, pad + this.Px(26), innerW, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Lead: {_leadDisplay}", smallFont,
            new Rectangle(pad, pad + this.Px(46), innerW, this.Px(18)), Theme.TextSecondary);
        TextDraw.Draw(g, $"Property: {_propertyDisplay}", smallFont,
            new Rectangle(pad, pad + this.Px(66), innerW, this.Px(18)), Theme.TextSecondary);
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(22);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);

        string heading = _kind switch
        {
            AppointmentTransitionKind.Complete => "Complete Viewing Appointment",
            AppointmentTransitionKind.Cancel => "Cancel Viewing Appointment",
            _ => "Mark Viewing Appointment as No-Show",
        };

        TextDraw.Draw(
            g,
            heading,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(14), width, this.Px(26)),
            Theme.TextPrimary);

        string subtitle = _kind switch
        {
            AppointmentTransitionKind.Complete => "Records completion timestamp (Completed) and finalizes this appointment. Completed appointments cannot be reopened.",
            AppointmentTransitionKind.Cancel => "Cancels this viewing appointment and frees the time slot. Cancelled appointments cannot be reopened.",
            _ => "Records client No-Show outcome and frees the time slot. No-Show appointments cannot be reopened.",
        };

        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, this.Px(42), width, this.Px(34)),
            Theme.TextSecondary,
            TextFormatFlags.WordBreak | TextFormatFlags.Left);

        string fieldLabel = _kind == AppointmentTransitionKind.Cancel
            ? "Cancellation Reason *"
            : "Outcome Notes (Optional)";

        TextDraw.Draw(
            g,
            fieldLabel,
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(_txtInput.Left, _txtInput.Top - this.Px(19), width, this.Px(18)),
            Theme.TextSecondary);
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

                y = _summaryCard.Bottom + this.Px(32);
                _txtInput.Bounds = new Rectangle(pad, y, width, this.Px(104));

                y = _txtInput.Bottom + this.Px(12);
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
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        if (!_controller.IsAgent)
        {
            ShowError("Only Agents can transition viewing appointment statuses.");
            return;
        }

        if (!ViewingAppointmentStatuses.IsActiveSchedulingStatus(_appointment.Status))
        {
            ShowError($"Appointment #{_appointment.ViewingAppointmentId} is already '{ViewingAppointmentStatuses.ToDisplayLabel(_appointment.Status)}' and cannot be transitioned.");
            return;
        }

        _validation.Clear();
        string? text;
        if (_kind == AppointmentTransitionKind.Cancel)
        {
            if (!InputValidation.ValidateRequiredText(_txtInput.Text, "Cancellation Reason", 500, out string trimmedReason, out string? reasonErr, allowMultiline: true))
            {
                _validation.MarkInvalid(_txtInput);
                ShowError($"• {reasonErr}");
                _validation.FocusFirstInvalid();
                return;
            }

            text = trimmedReason;
        }
        else
        {
            if (!InputValidation.ValidateOptionalText(_txtInput.Text, "Outcome Notes", 1000, out text, out string? notesErr, allowMultiline: true))
            {
                _validation.MarkInvalid(_txtInput);
                ShowError($"• {notesErr}");
                _validation.FocusFirstInvalid();
                return;
            }
        }

        _isSubmitting = true;
        _txtInput.Enabled = false;
        _btnBack.Enabled = false;
        _btnConfirm.Enabled = false;
        HideError();

        try
        {
            UpdatedAppointment = _kind switch
            {
                AppointmentTransitionKind.Complete => await _controller.CompleteAppointmentAsync(
                    _appointment.ViewingAppointmentId,
                    text,
                    _dialogCts.Token),
                AppointmentTransitionKind.Cancel => await _controller.CancelAppointmentAsync(
                    _appointment.ViewingAppointmentId,
                    text!,
                    _dialogCts.Token),
                _ => await _controller.MarkNoShowAsync(
                    _appointment.ViewingAppointmentId,
                    text,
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
                _validation.ApplyApiFieldErrors(ex, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["CancellationReason"] = _txtInput,
                    ["OutcomeNotes"] = _txtInput,
                });
                ShowError(ex.Message);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowError(InputValidation.FriendlyUnexpectedSaveError("updating this appointment status"));
            }
        }
        finally
        {
            _isSubmitting = false;
            if (!IsDisposed)
            {
                bool editable = ViewingAppointmentStatuses.IsActiveSchedulingStatus(_appointment.Status);
                _txtInput.Enabled = editable;
                _btnBack.Enabled = true;
                _btnConfirm.Enabled = editable;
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

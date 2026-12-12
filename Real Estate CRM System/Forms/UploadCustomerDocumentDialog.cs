using System.ComponentModel;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal dialog for an assigned Agent to upload an initial verification document
/// or upload a replacement version for a Rejected / ReplacementRequired document.
/// </summary>
public sealed class UploadCustomerDocumentDialog : Form
{
    private readonly CustomerDocumentsController _controller;
    private readonly int _leadId;
    private readonly string _leadDisplayName;
    private readonly CustomerDocumentChecklistItemDto _item;
    private readonly bool _isReplacement;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly TextBox _txtSelectedFile;
    private readonly SecondaryButton _btnBrowseFile;
    private readonly CheckBox _chkHasExpiration;
    private readonly DateTimePicker _dtpExpiration;
    private readonly TextBox _txtSubmissionNotes;
    private readonly Panel _feedbackBanner;
    private readonly Label _lblFeedbackBanner;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSubmit;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private string? _selectedFilePath;
    private long? _selectedFileSizeBytes;
    private bool _isSubmitting;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerDocumentDetailResponseDto? SavedDetail { get; private set; }

    public UploadCustomerDocumentDialog(
        CustomerDocumentsController controller,
        int leadId,
        string leadDisplayName,
        CustomerDocumentChecklistItemDto item)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _leadId = leadId;
        _leadDisplayName = string.IsNullOrWhiteSpace(leadDisplayName) ? $"Lead #{leadId}" : leadDisplayName.Trim();
        _item = item ?? throw new ArgumentNullException(nameof(item));
        _isReplacement = item.HasSubmission &&
                         item.Document is not null &&
                         CustomerDocumentStatuses.CanAgentReplace(item.Document);

        Text = _isReplacement
            ? $"Replace Document — {_item.DocumentTypeLabel}"
            : $"Upload Document — {_item.DocumentTypeLabel}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 590, minClientWidthLogical: 460);
        _shell.BodyCanvas.Paint += OnPaintBodyCanvas;

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);

        var feedbackColors = Theme.GetBadgeColors("Replacement Required");
        _feedbackBanner = new Panel
        {
            Visible = _isReplacement && !string.IsNullOrWhiteSpace(CustomerDocumentDisplayFormatter.FormatFeedback(_item.Document).Replace("—", string.Empty)),
            BackColor = Theme.Blend(feedbackColors.Back, Theme.White, 0.35f),
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };
        string feedbackText = _item.Document is not null
            ? $"Previous Version v{_item.Document.CurrentVersionNumber} Feedback: {CustomerDocumentDisplayFormatter.FormatFeedback(_item.Document)}"
            : string.Empty;
        _lblFeedbackBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            ForeColor = feedbackColors.Fore,
            Text = feedbackText,
        };
        _feedbackBanner.Controls.Add(_lblFeedbackBanner);

        _txtSelectedFile = new TextBox
        {
            ReadOnly = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Choose a PDF, JPG, JPEG, or PNG file (max 10 MB)...",
        };

        _btnBrowseFile = new SecondaryButton { Text = "Choose File..." };
        _btnBrowseFile.Click += (_, _) => BrowseForDocumentFile();

        _chkHasExpiration = new CheckBox
        {
            Text = _item.SupportsExpiration
                ? "Document has an expiration date (recommended for IDs / permits)"
                : "Document has an expiration date (optional)",
            AutoSize = false,
            Font = smallFont,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.Ivory,
            Checked = _item.Document?.ExpirationDate.HasValue ?? false,
        };
        _chkHasExpiration.CheckedChanged += (_, _) => UpdateExpirationState();

        var existingExp = _item.Document?.ExpirationDate;
        DateTime defaultExp = existingExp.HasValue && existingExp.Value >= DateOnly.FromDateTime(DateTime.Today)
            ? existingExp.Value.ToDateTime(TimeOnly.MinValue)
            : DateTime.Today.AddYears(1);

        _dtpExpiration = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = bodyFont,
            MinDate = DateTime.Today,
            MaxDate = DateTime.Today.AddYears(50),
            Value = defaultExp,
            Enabled = _chkHasExpiration.Checked,
        };

        _txtSubmissionNotes = new TextBox
        {
            MaxLength = CustomerDocumentsController.MaxNotesLength,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Optional submission context for Admin verification...",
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
            Font = smallFont,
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
            Text = _isReplacement ? "Replace & Resubmit" : "Upload & Submit",
        };
        _btnSubmit.Click += async (_, _) => await SubmitAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _feedbackBanner,
            _txtSelectedFile,
            _btnBrowseFile,
            _chkHasExpiration,
            _dtpExpiration,
            _txtSubmissionNotes,
            _errorBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSubmit]);

        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_txtSelectedFile, _dtpExpiration, _txtSubmissionNotes);

        LayoutControls();
    }

    private void BrowseForDocumentFile()
    {
        if (_isSubmitting || IsDisposed)
        {
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Title = _isReplacement ? "Select Replacement Document File" : "Select Document File to Upload",
            Filter = "Supported Documents (*.pdf;*.jpg;*.jpeg;*.png)|*.pdf;*.jpg;*.jpeg;*.png",
            Multiselect = false,
            CheckFileExists = true,
            RestoreDirectory = true,
        };

        if (ofd.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string path = ofd.FileName;
        long? length = File.Exists(path) ? new FileInfo(path).Length : null;
        string? fileError = CustomerDocumentsController.ValidateUploadFile(path, length);

        _validation.Clear();
        if (fileError is not null)
        {
            _selectedFilePath = null;
            _selectedFileSizeBytes = null;
            _txtSelectedFile.Text = string.Empty;
            _validation.MarkInvalid(_txtSelectedFile);
            ShowError(fileError);
            return;
        }

        _selectedFilePath = path;
        _selectedFileSizeBytes = length;
        _txtSelectedFile.Text = $"{Path.GetFileName(path)} ({CustomerDocumentDisplayFormatter.FormatFileSize(length ?? 0)})";
        _errorBanner.Visible = false;
        LayoutControls();
    }

    private void UpdateExpirationState()
    {
        _dtpExpiration.Enabled = _chkHasExpiration.Checked && !_isSubmitting;
    }

    private void OnPaintBodyCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int pad = this.Px(24);
        int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);

        TextDraw.Draw(
            g,
            _isReplacement ? "Replace Customer Verification Document" : "Upload Customer Verification Document",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, this.Px(16), width, this.Px(28)),
            Theme.TextPrimary);

        string scopeLabel = CustomerDocumentDisplayFormatter.FormatPropertyScope(
            _item.IsPropertyScoped,
            _item.PropertyId,
            _item.PropertyCode,
            _item.PropertyName);

        TextDraw.Draw(
            g,
            $"{_leadDisplayName}  •  {_item.DocumentTypeLabel}",
            Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(pad, this.Px(46), width, this.Px(22)),
            Theme.TextPrimary);

        string subtitle = $"Scope: {scopeLabel}  •  Requirement: {_item.RequirementLevel} — {_item.RequirementReason}";
        var subtitleFont = Theme.GetFont(ThemeFont.Small, this);
        int subtitleH = Math.Max(this.Px(24), TextDraw.MeasureWrapped(subtitle, subtitleFont, width).Height + this.Px(4));
        TextDraw.Draw(
            g,
            subtitle,
            subtitleFont,
            new Rectangle(pad, this.Px(70), width, subtitleH),
            Theme.TextSecondary,
            TextDraw.WordWrapLeft);

        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        TextDraw.Draw(
            g,
            "Document File (PDF, JPG, PNG — Max 10 MB) *",
            labelFont,
            new Rectangle(pad, _txtSelectedFile.Top - this.Px(20), width, this.Px(18)),
            Theme.TextSecondary);

        TextDraw.Draw(
            g,
            "Submission Notes (Optional)",
            labelFont,
            new Rectangle(pad, _txtSubmissionNotes.Top - this.Px(20), width, this.Px(18)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        int pad = this.Px(24);
        int submitW = GridStyler.MeasureButtonWidth(this, _btnSubmit, 160);
        int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 96);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);
                string scopeLabel = CustomerDocumentDisplayFormatter.FormatPropertyScope(
                    _item.IsPropertyScoped,
                    _item.PropertyId,
                    _item.PropertyCode,
                    _item.PropertyName);
                string subtitle = $"Scope: {scopeLabel}  •  Requirement: {_item.RequirementLevel} — {_item.RequirementReason}";
                int subtitleH = Math.Max(this.Px(24), TextDraw.MeasureWrapped(subtitle, Theme.GetFont(ThemeFont.Small, this), width).Height + this.Px(4));
                int y = this.Px(70) + subtitleH + this.Px(14);

                if (_feedbackBanner.Visible)
                {
                    int fbH = MeasureBannerHeight(_lblFeedbackBanner.Text, _lblFeedbackBanner.Font, width - this.Px(20), this.Px(44));
                    _feedbackBanner.Bounds = new Rectangle(pad, y, width, fbH);
                    y = _feedbackBanner.Bottom + this.Px(22);
                }
                else
                {
                    y += this.Px(16);
                }

                int browseW = GridStyler.MeasureButtonWidth(this, _btnBrowseFile, 128);
                int rowH = this.Px(32);
                _txtSelectedFile.Bounds = new Rectangle(pad, y, Math.Max(this.Px(160), width - browseW - this.Px(8)), rowH);
                _btnBrowseFile.Bounds = new Rectangle(_txtSelectedFile.Right + this.Px(8), y - this.Px(1), browseW, rowH + this.Px(2));
                y = _txtSelectedFile.Bottom + this.Px(14);

                _chkHasExpiration.Bounds = new Rectangle(pad, y, width, this.Px(22));
                y = _chkHasExpiration.Bottom + this.Px(6);

                _dtpExpiration.Bounds = new Rectangle(pad, y, Math.Min(this.Px(220), width), this.Px(30));
                y = _dtpExpiration.Bottom + this.Px(30);

                _txtSubmissionNotes.Bounds = new Rectangle(pad, y, width, this.Px(82));
                y = _txtSubmissionNotes.Bottom + this.Px(14);

                if (_errorBanner.Visible)
                {
                    int errH = MeasureBannerHeight(_lblError.Text, _lblError.Font, width - this.Px(20), this.Px(44));
                    _errorBanner.Bounds = new Rectangle(pad, y, width, errH);
                    y = _errorBanner.Bottom + this.Px(12);
                }

                return y + this.Px(8);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                _btnSubmit.Bounds = new Rectangle(pad + width - submitW, footerPadY, submitW, btnH);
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
        if (_isSubmitting || IsDisposed)
        {
            return;
        }

        if (!_controller.IsAgent)
        {
            ShowError("Only assigned Agents may upload or replace customer verification documents.");
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        if (CustomerDocumentsController.ValidateUploadFile(_selectedFilePath, _selectedFileSizeBytes) is string fileErr)
        {
            errors.Add($"• {fileErr}");
            _validation.MarkInvalid(_txtSelectedFile);
        }

        if (CustomerDocumentsController.ValidateSubmissionNotes(_txtSubmissionNotes.Text, out string? normalizedNotes) is string notesErr)
        {
            errors.Add($"• {notesErr}");
            _validation.MarkInvalid(_txtSubmissionNotes);
        }

        DateOnly? expirationDate = _chkHasExpiration.Checked
            ? DateOnly.FromDateTime(_dtpExpiration.Value.Date)
            : null;

        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            _validation.FocusFirstInvalid();
            return;
        }

        SetSubmitting(true);
        _errorBanner.Visible = false;
        LayoutControls();

        try
        {
            var result = _isReplacement && _item.Document is not null
                ? await _controller.ReplaceLeadDocumentAsync(
                    _leadId,
                    _item.Document.CustomerDocumentId,
                    new CustomerDocumentReplaceInput(_selectedFilePath!, expirationDate, normalizedNotes),
                    _dialogCts.Token)
                : await _controller.UploadLeadDocumentAsync(
                    _leadId,
                    new CustomerDocumentUploadInput(
                        _selectedFilePath!,
                        _item.DocumentType,
                        _item.PropertyId,
                        expirationDate,
                        normalizedNotes),
                    _dialogCts.Token);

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
                if (result.FieldErrors is not null)
                {
                    var fieldMap = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["file"] = _txtSelectedFile,
                        ["ExpirationDate"] = _dtpExpiration,
                        ["SubmissionNotes"] = _txtSubmissionNotes,
                    };
                    foreach (var key in result.FieldErrors.Keys)
                    {
                        if (fieldMap.TryGetValue(key, out var ctrl))
                        {
                            _validation.MarkInvalid(ctrl);
                        }
                    }
                }

                ShowError(result.ErrorMessage ?? "Unable to submit document.");
                return;
            }

            SavedDetail = result.Data;
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            if (!IsDisposed)
            {
                SetSubmitting(false);
            }
        }
    }

    private void SetSubmitting(bool submitting)
    {
        _isSubmitting = submitting;
        _btnBrowseFile.Enabled = !submitting;
        _chkHasExpiration.Enabled = !submitting;
        _dtpExpiration.Enabled = !submitting && _chkHasExpiration.Checked;
        _txtSubmissionNotes.Enabled = !submitting;
        _btnSubmit.Enabled = !submitting;
        _btnCancel.Enabled = !submitting;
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

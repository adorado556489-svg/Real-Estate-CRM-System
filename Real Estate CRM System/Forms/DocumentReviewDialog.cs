using System.ComponentModel;
using System.Diagnostics;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin-only modal dialog to inspect submitted document details, review version-pinned history,
/// preview or save eligible documents, and record Approve, Reject, or Request Replacement decisions.
/// </summary>
public sealed class DocumentReviewDialog : Form
{
    private static readonly GridColumnSpec[] HistoryColumnSpecs =
    [
        new("Version", 76, 56f),
        new("Action", 148, 118f),
        new("Transition", 168, 134f),
        new("Actor", 150, 126f),
        new("Timestamp", 162, 134f),
        new("ReasonNotes", 210, 180f),
    ];

    private readonly CustomerDocumentsController _controller;
    private readonly int _documentId;
    private readonly CancellationTokenSource _dialogCts = new();
    private readonly TemporaryPreviewFileManager _previewFiles = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;

    private readonly CardPanel _metaCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _metaRows = [];
    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);

    private readonly CardPanel _previewCard;
    private readonly SecondaryButton _btnOpenPdfPreview;
    private readonly SecondaryButton _btnDownloadCopy;
    private readonly PictureBox _picturePreview;
    private readonly Label _lblPreviewMessage;

    private readonly CardPanel _historyCard;
    private readonly DataGridView _historyGrid;

    private readonly CardPanel _decisionCard;
    private readonly Label _lblDecisionHint;
    private readonly Label _lblReasonCaption;
    private readonly TextBox _txtReason;
    private readonly Label _lblNotesCaption;
    private readonly TextBox _txtReviewNotes;
    private readonly FieldValidationFeedback _validation;

    private readonly SecondaryButton _btnRefresh;
    private readonly SecondaryButton _btnClose;
    private readonly SecondaryButton _btnReject;
    private readonly SecondaryButton _btnRequestReplacement;
    private readonly PrimaryButton _btnApprove;

    private CustomerDocumentDetailResponseDto? _detail;
    private bool _isLoading;
    private bool _isMutating;
    private bool _isPdfDocument;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasDecisionChanges { get; private set; }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerDocumentDetailResponseDto? UpdatedDetail { get; private set; }

    public DocumentReviewDialog(CustomerDocumentsController controller, int documentId)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _documentId = documentId;

        Text = $"Review Customer Document — #{documentId}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ResponsiveDialogLayout.AttachResponsiveSizing(
            this,
            preferredLogicalWidth: 900,
            preferredLogicalHeight: 760,
            minLogicalWidth: 680,
            minLogicalHeight: 540);

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var captionFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _statusBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblStatus = new Label
        {
            AutoSize = false,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnRetry = new SecondaryButton { Text = "Retry", Visible = false };
        _btnRetry.Click += async (_, _) => await LoadDetailAndPreviewAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _metaCard = new CardPanel
        {
            Title = "Submission & Ownership Details",
            Subtitle = "Verify customer identity, property scope, agent attribution, and expiration before approving.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildMetaRows();

        _previewCard = new CardPanel
        {
            Title = "Secure Document Preview",
            Subtitle = "Encrypted payloads are decrypted transiently only after passing static screening and retention checks.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _btnOpenPdfPreview = new SecondaryButton { Text = "Open PDF Preview", Visible = false, Enabled = false };
        _btnOpenPdfPreview.Click += async (_, _) => await FetchDocumentCopyAsync(downloadCopy: false);

        _btnDownloadCopy = new SecondaryButton { Text = "Download Copy", Enabled = false };
        _btnDownloadCopy.Click += async (_, _) => await FetchDocumentCopyAsync(downloadCopy: true);

        _picturePreview = new PictureBox
        {
            Visible = false,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.SurfaceSubtle,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _lblPreviewMessage = new Label
        {
            AutoSize = false,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextSecondary,
            Font = bodyFont,
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Text = "Loading preview...",
        };
        _previewCard.Controls.AddRange([_btnOpenPdfPreview, _btnDownloadCopy, _picturePreview, _lblPreviewMessage]);

        _historyCard = new CardPanel
        {
            Title = "Version & Review History",
            Subtitle = "Immutable timeline for this verification record.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _historyGrid = new DataGridView();
        GridStyler.Apply(_historyGrid, this);
        BuildHistoryColumns();
        _historyCard.Controls.Add(_historyGrid);

        _decisionCard = new CardPanel
        {
            Title = "Administrator Verification Decision",
            Subtitle = "Approvals, rejections, and replacement requests are pinned to the exact current document version.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _lblDecisionHint = new Label
        {
            AutoSize = false,
            Font = captionFont,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            Text = "Loading review controls...",
        };
        _lblReasonCaption = new Label
        {
            AutoSize = false,
            Font = captionFont,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            Text = "Rejection / Replacement Reason (Required for Reject or Request Replacement) *",
        };
        _txtReason = new TextBox
        {
            MaxLength = CustomerDocumentsController.MaxReasonLength,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _lblNotesCaption = new Label
        {
            AutoSize = false,
            Font = captionFont,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            Text = "Review Notes (Optional)",
        };
        _txtReviewNotes = new TextBox
        {
            MaxLength = CustomerDocumentsController.MaxNotesLength,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = bodyFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _decisionCard.Controls.AddRange([_lblDecisionHint, _lblReasonCaption, _txtReason, _lblNotesCaption, _txtReviewNotes]);

        _scrollHost.Controls.AddRange([_metaCard, _previewCard, _historyCard, _decisionCard]);

        _validation = new FieldValidationFeedback();
        _validation.AttachAutoClear(_txtReason, _txtReviewNotes);

        _btnClose = new SecondaryButton { Text = "Close" };
        _btnClose.Click += (_, _) =>
        {
            if (!_isMutating)
            {
                DialogResult = HasDecisionChanges ? DialogResult.OK : DialogResult.Cancel;
                Close();
            }
        };

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await LoadDetailAndPreviewAsync();

        _btnReject = new SecondaryButton { Text = "Reject", Danger = true, Enabled = false };
        _btnReject.Click += async (_, _) => await SubmitDecisionAsync(ReviewDecisionKind.Reject);

        _btnRequestReplacement = new SecondaryButton { Text = "Request Replacement", Enabled = false };
        _btnRequestReplacement.Click += async (_, _) => await SubmitDecisionAsync(ReviewDecisionKind.RequestReplacement);

        _btnApprove = new PrimaryButton { Text = "Approve", Enabled = false };
        _btnApprove.Click += async (_, _) => await SubmitDecisionAsync(ReviewDecisionKind.Approve);

        Controls.AddRange(
        [
            _headerCard,
            _statusBanner,
            _scrollHost,
            _btnClose,
            _btnRefresh,
            _btnReject,
            _btnRequestReplacement,
            _btnApprove,
        ]);

        Resize += (_, _) => LayoutDialog();
        LayoutDialog();
    }

    private enum ReviewDecisionKind
    {
        Approve,
        Reject,
        RequestReplacement,
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadDetailAndPreviewAsync();
        }
    }

    private void BuildMetaRows()
    {
        AddMetaRow("CustomerOrLead", "Customer / Lead");
        AddMetaRow("Scope", "Property / Scope");
        AddMetaRow("Requirement", "Requirement Level");
        AddMetaRow("FileMeta", "Uploaded File & Version");
        AddMetaRow("SubmittedBy", "Submitted By");
        AddMetaRow("AssignedAgent", "Assigned Agent");
        AddMetaRow("Expiration", "Expiration Date");
        AddMetaRow("PreviousReview", "Latest Review Status");
        AddMetaRow("SubmissionNotes", "Agent Submission Notes");
    }

    private void AddMetaRow(string key, string caption)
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
            Text = "—",
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };
        _metaCard.Controls.Add(keyLabel);
        _metaCard.Controls.Add(valueLabel);
        _metaRows.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
    }

    private void BuildHistoryColumns()
    {
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Ver." });
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action" });
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Transition", HeaderText = "Status Transition" });
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actor", HeaderText = "Actor" });
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Timestamp", HeaderText = "Date & Time" });
        _historyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReasonNotes", HeaderText = "Reason / Notes" });
    }

    private async Task LoadDetailAndPreviewAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateActionButtons();
        ShowBanner("Loading customer document details...", isError: false, showRetry: false);

        try
        {
            var result = await _controller.LoadDocumentDetailAsync(_documentId, _dialogCts.Token);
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

            if (!result.Succeeded || result.Detail is null)
            {
                ShowBanner(result.ErrorMessage ?? "Unable to load document details.", isError: true, showRetry: true);
                return;
            }

            _detail = result.Detail;
            HideBanner();
            BindDetail(_detail);
            UpdateActionButtons();
            LayoutDialog();
            _headerCard.Invalidate();

            await LoadInlinePreviewAsync(_detail.Document);
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                UpdateActionButtons();
            }
        }
    }

    private void BindDetail(CustomerDocumentDetailResponseDto detail)
    {
        var doc = detail.Document;
        Text = $"Review Document — {doc.DocumentCode} (v{doc.CurrentVersionNumber})";

        string customerTag = !string.IsNullOrWhiteSpace(doc.CustomerCode)
            ? $" • Customer {doc.CustomerCode}"
            : string.Empty;

        _valueLabels["CustomerOrLead"].Text = $"{doc.CustomerOrLeadName} ({doc.LeadCode} • {doc.LeadType}{customerTag})";
        _valueLabels["Scope"].Text = CustomerDocumentDisplayFormatter.FormatPropertyScope(
            doc.IsPropertyScoped,
            doc.PropertyId,
            doc.PropertyCode,
            doc.PropertyName);
        _valueLabels["Requirement"].Text = CustomerDocumentRequirementLevels.ToDisplayLabel(doc.RequirementLevel);
        _valueLabels["FileMeta"].Text =
            $"{doc.OriginalFileName}  •  v{doc.CurrentVersionNumber}  •  {CustomerDocumentDisplayFormatter.FormatFileSize(doc.FileSizeBytes)}  •  Scan: {doc.SecurityScanStatus}";
        _valueLabels["SubmittedBy"].Text =
            $"{doc.UploadedByDisplayName} on {LeadDialogHelper.FormatTimestamp(doc.UploadedAtUtc)}";
        _valueLabels["AssignedAgent"].Text = string.IsNullOrWhiteSpace(doc.AssignedAgentDisplayName)
            ? "Unassigned"
            : doc.AssignedAgentDisplayName!;
        _valueLabels["Expiration"].Text = CustomerDocumentDisplayFormatter.FormatExpirationDate(doc.ExpirationDate, doc.IsExpired);
        _valueLabels["PreviousReview"].Text = doc.ReviewedAtUtc.HasValue
            ? $"{CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc)} by {doc.ReviewedByDisplayName ?? "Administrator"} ({LeadDialogHelper.FormatTimestamp(doc.ReviewedAtUtc.Value)})"
            : CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc);
        _valueLabels["SubmissionNotes"].Text = string.IsNullOrWhiteSpace(doc.SubmissionNotes)
            ? "None provided."
            : doc.SubmissionNotes!;

        _historyGrid.Rows.Clear();
        foreach (var h in detail.ReviewHistory.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.HistoryId))
        {
            string transition = string.IsNullOrWhiteSpace(h.FromStatus)
                ? CustomerDocumentStatuses.ToDisplayLabel(h.ToStatus)
                : $"{CustomerDocumentStatuses.ToDisplayLabel(h.FromStatus)} → {CustomerDocumentStatuses.ToDisplayLabel(h.ToStatus)}";

            string details = (h.Reason, h.Notes) switch
            {
                ({ Length: > 0 } r, { Length: > 0 } n) => $"{r} — Notes: {n}",
                ({ Length: > 0 } r, _) => r,
                (_, { Length: > 0 } n) => n,
                _ => "—",
            };

            _historyGrid.Rows.Add(
                $"v{h.VersionNumber}",
                CustomerDocumentDisplayFormatter.FormatHistoryAction(h.Action),
                transition,
                $"{h.ActorDisplayName} ({h.ActorRole})",
                LeadDialogHelper.FormatTimestamp(h.CreatedAtUtc),
                details);
        }
    }

    private async Task LoadInlinePreviewAsync(CustomerDocumentSummaryDto doc)
    {
        ClearPreviewImage();
        _isPdfDocument = doc.ContentType.Contains("pdf", StringComparison.OrdinalIgnoreCase);

        if (doc.IsDisposed)
        {
            _picturePreview.Visible = false;
            _lblPreviewMessage.Visible = true;
            _lblPreviewMessage.Text = "This document has reached its retention limit and has been disposed.";
            _btnOpenPdfPreview.Visible = false;
            LayoutDialog();
            return;
        }

        if (!string.Equals(doc.SecurityScanStatus, "Passed", StringComparison.OrdinalIgnoreCase))
        {
            _picturePreview.Visible = false;
            _lblPreviewMessage.Visible = true;
            _lblPreviewMessage.Text = "Preview is blocked because static security screening did not pass.";
            _btnOpenPdfPreview.Visible = false;
            LayoutDialog();
            return;
        }

        if (_isPdfDocument)
        {
            _picturePreview.Visible = false;
            _lblPreviewMessage.Visible = true;
            _lblPreviewMessage.Text =
                $"PDF Document Ready ({doc.OriginalFileName} • {CustomerDocumentDisplayFormatter.FormatFileSize(doc.FileSizeBytes)}).\nUse 'Open PDF Preview' to view securely (temp file is auto-deleted on dialog close) or 'Download Copy'.";
            _btnOpenPdfPreview.Visible = true;
            LayoutDialog();
            return;
        }

        _btnOpenPdfPreview.Visible = false;
        _picturePreview.Visible = false;
        _lblPreviewMessage.Visible = true;
        _lblPreviewMessage.Text = "Loading encrypted image preview...";
        LayoutDialog();

        var download = await _controller.DownloadDocumentContentAsync(
            doc.CustomerDocumentId,
            download: false,
            doc.CurrentVersionNumber,
            _dialogCts.Token);

        if (IsDisposed || download.WasCanceled)
        {
            return;
        }

        if (download.SessionExpired)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }

        if (!download.Succeeded || download.File is null)
        {
            _picturePreview.Visible = false;
            _lblPreviewMessage.Visible = true;
            _lblPreviewMessage.Text = download.ErrorMessage ?? "Preview unavailable for this document version.";
            LayoutDialog();
            return;
        }

        try
        {
            using var ms = new MemoryStream(download.File.Content, writable: false);
            using var decoded = Image.FromStream(ms);
            _picturePreview.Image = new Bitmap(decoded);
            _lblPreviewMessage.Visible = false;
            _picturePreview.Visible = true;
            LayoutDialog();
        }
        catch
        {
            ClearPreviewImage();
            _picturePreview.Visible = false;
            _lblPreviewMessage.Visible = true;
            _lblPreviewMessage.Text = "Image preview could not be rendered; try 'Download Copy' instead.";
            LayoutDialog();
        }
    }

    private async Task FetchDocumentCopyAsync(bool downloadCopy)
    {
        if (_detail is null || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        var doc = _detail.Document;
        SetBusy(true);
        try
        {
            var result = await _controller.DownloadDocumentContentAsync(
                doc.CustomerDocumentId,
                downloadCopy,
                doc.CurrentVersionNumber,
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

            if (!result.Succeeded || result.File is null)
            {
                ShowBanner(result.ErrorMessage ?? "Unable to retrieve document content.", isError: true, showRetry: false);
                return;
            }

            HideBanner();

            if (downloadCopy)
            {
                using var sfd = new SaveFileDialog
                {
                    Title = "Save Document Copy",
                    FileName = result.File.FileName,
                    Filter = "All Files (*.*)|*.*",
                    RestoreDirectory = true,
                };

                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    await File.WriteAllBytesAsync(sfd.FileName, result.File.Content, _dialogCts.Token);
                    ShowBanner("Document copy saved successfully.", isError: false, showRetry: false);
                }

                return;
            }

            string tempPath = await _previewFiles.WritePreviewFileAsync(
                result.File.Content,
                result.File.FileName,
                result.File.ContentType,
                _dialogCts.Token);

            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!IsDisposed)
            {
                ShowBanner($"Unable to open preview: {ex.Message}", isError: true, showRetry: false);
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private async Task SubmitDecisionAsync(ReviewDecisionKind kind)
    {
        if (_detail is null || _isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        _validation.Clear();
        bool requireReason = kind is ReviewDecisionKind.Reject or ReviewDecisionKind.RequestReplacement;
        int versionNumber = _detail.Document.CurrentVersionNumber;

        string? validationErr = CustomerDocumentsController.ValidateReviewDecision(
            requireReason,
            versionNumber,
            _txtReason.Text,
            _txtReviewNotes.Text,
            out var normalizedReason,
            out var normalizedNotes);

        if (validationErr is not null)
        {
            if (requireReason && string.IsNullOrWhiteSpace(normalizedReason))
            {
                _validation.MarkInvalid(_txtReason);
            }

            ShowBanner(validationErr, isError: true, showRetry: false);
            return;
        }

        var doc = _detail.Document;
        string scopeText = CustomerDocumentDisplayFormatter.FormatPropertyScope(
            doc.IsPropertyScoped,
            doc.PropertyId,
            doc.PropertyCode,
            doc.PropertyName);

        (string windowTitle, string headerTitle, string actionWord, string confirmText, string impact, bool danger) = kind switch
        {
            ReviewDecisionKind.Approve => (
                $"Approve Document — {doc.DocumentCode}",
                "Approve Customer Document",
                "Approve",
                "Yes, Approve",
                $"This permanently approves exact version v{versionNumber} of '{doc.DocumentTypeLabel}' for {doc.CustomerOrLeadName}.",
                false),
            ReviewDecisionKind.Reject => (
                $"Reject Document — {doc.DocumentCode}",
                "Reject Customer Document",
                "Reject",
                "Yes, Reject",
                $"This rejects version v{versionNumber} with your feedback so the assigned Agent must upload a replacement.",
                true),
            _ => (
                $"Request Replacement — {doc.DocumentCode}",
                "Request Document Replacement",
                "Request Replacement",
                "Yes, Request Replacement",
                $"This marks version v{versionNumber} as Replacement Required so the assigned Agent can upload an updated file.",
                false),
        };

        var rows = new List<(string Caption, string Value, UiValueKind Kind)>
        {
            ("Document", $"{doc.DocumentCode} — {doc.DocumentTypeLabel}", UiValueKind.Text),
            ("Customer / Lead", $"{doc.CustomerOrLeadName} ({doc.LeadCode})", UiValueKind.Text),
            ("Property / Scope", scopeText, UiValueKind.Text),
            ("Reviewed Version", $"v{versionNumber} ({doc.OriginalFileName})", UiValueKind.Text),
        };
        if (!string.IsNullOrWhiteSpace(normalizedReason))
        {
            rows.Add(("Reason", normalizedReason!, UiValueKind.Text));
        }

        bool confirmed = WorkflowConfirmationDialog.Confirm(this, new WorkflowConfirmationRequest
        {
            WindowTitle = windowTitle,
            HeaderTitle = headerTitle,
            HeaderSubtitle = $"{doc.DocumentCode}  •  Version v{versionNumber}",
            BadgeText = actionWord,
            SummaryTitle = "Version-Pinned Review Confirmation",
            SummarySubtitle = "Confirm that your decision applies to this exact submitted version.",
            Rows = rows,
            ImpactMessage = impact,
            ConfirmButtonText = confirmText,
            CancelButtonText = "No",
            Severity = danger ? WorkflowConfirmationSeverity.Warning : WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = danger,
        });

        if (!confirmed || IsDisposed)
        {
            return;
        }

        SetBusy(true);
        ShowBanner("Submitting Administrator review decision...", isError: false, showRetry: false);

        try
        {
            var result = kind switch
            {
                ReviewDecisionKind.Approve => await _controller.ApproveDocumentAsync(
                    doc.CustomerDocumentId,
                    versionNumber,
                    normalizedNotes,
                    _dialogCts.Token),
                ReviewDecisionKind.Reject => await _controller.RejectDocumentAsync(
                    doc.CustomerDocumentId,
                    versionNumber,
                    normalizedReason!,
                    normalizedNotes,
                    _dialogCts.Token),
                _ => await _controller.RequestReplacementAsync(
                    doc.CustomerDocumentId,
                    versionNumber,
                    normalizedReason!,
                    normalizedNotes,
                    _dialogCts.Token),
            };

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
                    if (result.FieldErrors.ContainsKey("Reason"))
                    {
                        _validation.MarkInvalid(_txtReason);
                    }
                    if (result.FieldErrors.ContainsKey("ReviewNotes"))
                    {
                        _validation.MarkInvalid(_txtReviewNotes);
                    }
                }

                ShowBanner(result.ErrorMessage ?? "Unable to save review decision.", isError: true, showRetry: false);
                if (result.IsConflict)
                {
                    await LoadDetailAndPreviewAsync();
                }

                return;
            }

            HasDecisionChanges = true;
            UpdatedDetail = result.Data;
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        _isMutating = busy;
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        bool busy = _isLoading || _isMutating;
        var state = _controller.EvaluateReviewDialogActionState(_detail, busy);

        _btnRefresh.Enabled = !busy;
        _btnRetry.Enabled = !busy;
        _btnClose.Enabled = !_isMutating;

        _btnOpenPdfPreview.Enabled = state.CanPreview && _isPdfDocument;
        _btnDownloadCopy.Enabled = state.CanPreview;

        _btnApprove.Enabled = state.CanApprove;
        _btnReject.Enabled = state.CanReject;
        _btnRequestReplacement.Enabled = state.CanRequestReplacement;

        _txtReason.Enabled = !busy && (state.CanReject || state.CanRequestReplacement);
        _txtReviewNotes.Enabled = !busy && (state.CanApprove || state.CanReject || state.CanRequestReplacement);
        _lblDecisionHint.Text = state.StatusHint;
    }

    private void ClearPreviewImage()
    {
        var old = _picturePreview.Image;
        _picturePreview.Image = null;
        old?.Dispose();
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int rightPad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var doc = _detail?.Document;
        string statusText = doc is not null
            ? CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc)
            : "Loading...";
        string title = doc is not null
            ? $"{doc.DocumentTypeLabel} ({doc.DocumentCode})"
            : "Customer Document Review";
        string subtitle = doc is not null
            ? $"{doc.CustomerOrLeadName}  •  {CustomerDocumentDisplayFormatter.FormatPropertyScope(doc.IsPropertyScoped, doc.PropertyId, doc.PropertyCode, doc.PropertyName)}  •  Version v{doc.CurrentVersionNumber}"
            : $"Document #{_documentId}";

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            statusText,
            _headerCard.Width - rightPad,
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            title,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad - rightPad, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), statusRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            subtitle,
            Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(pad, badgeY, subW, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutDialog()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int width = Math.Max(this.Px(400), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(84));
        int nextY = _headerCard.Bottom + this.Px(12);

        if (_statusBanner.Visible)
        {
            var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            _lblStatus.Font = bannerFont;
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int textW = width - this.Px(24) - (retryW > 0 ? retryW + this.Px(10) : 0);
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, bannerFont, textW, this.Px(40));

            _statusBanner.Bounds = new Rectangle(pad, nextY, width, bannerH);
            if (_btnRetry.Visible)
            {
                int retryH = this.Px(28);
                _btnRetry.Bounds = new Rectangle(_statusBanner.Width - this.Px(10) - retryW, (_statusBanner.Height - retryH) / 2, retryW, retryH);
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), textW, _statusBanner.Height - this.Px(8));
            }
            else
            {
                _lblStatus.Bounds = new Rectangle(this.Px(12), this.Px(4), _statusBanner.Width - this.Px(24), _statusBanner.Height - this.Px(8));
            }

            nextY = _statusBanner.Bottom + this.Px(10);
        }

        int footerH = GridStyler.LayoutDialogFooter(
            this,
            [_btnClose, _btnRefresh],
            [_btnReject, _btnRequestReplacement, _btnApprove],
            pad,
            ClientSize.Height - pad,
            width,
            buttonLogicalHeight: 38,
            buttonGapLogical: 8,
            minLogicalWidth: 88);
        int footerTop = ClientSize.Height - pad - footerH;

        int scrollH = Math.Max(this.Px(200), footerTop - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
    }

    private void LayoutScrollCards()
    {
        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(340), _scrollHost.ClientSize.Width);

        int ComputeAll(int w, out int mH, out int pH, out int hH, out int dH)
        {
            mH = LayoutMetaRows(w);
            pH = LayoutPreviewCard(w);
            hH = LayoutHistoryCard(w);
            dH = LayoutDecisionCard(w);
            return mH + cardGap + pH + cardGap + hH + cardGap + dH;
        }

        int totalH = ComputeAll(cardWidth, out int metaH, out int prevH, out int histH, out int decH);
        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(340), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = ComputeAll(cardWidth, out metaH, out prevH, out histH, out decH);
            }
        }

        _metaCard.Bounds = new Rectangle(0, 0, cardWidth, metaH);
        _previewCard.Bounds = new Rectangle(0, _metaCard.Bottom + cardGap, cardWidth, prevH);
        _historyCard.Bounds = new Rectangle(0, _previewCard.Bottom + cardGap, cardWidth, histH);
        _decisionCard.Bounds = new Rectangle(0, _historyCard.Bottom + cardGap, cardWidth, decH);

        LayoutHistoryCard(cardWidth);
        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(8));
    }

    private int LayoutMetaRows(int cardWidth) =>
        GridStyler.LayoutKeyValueRows(this, _metaRows, cardWidth, keyColLogicalWidth: 170, rowGapLogical: 8);

    private int LayoutPreviewCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), cardWidth - inset * 2);

        int btnH = this.Px(34);
        int gap = this.Px(8);
        int dlW = GridStyler.MeasureButtonWidth(this, _btnDownloadCopy, 132);
        int x = inset;
        if (_btnOpenPdfPreview.Visible)
        {
            int pdfW = GridStyler.MeasureButtonWidth(this, _btnOpenPdfPreview, 152);
            _btnOpenPdfPreview.Bounds = new Rectangle(x, y, pdfW, btnH);
            x += pdfW + gap;
        }

        _btnDownloadCopy.Bounds = new Rectangle(x, y, dlW, btnH);
        y += btnH + this.Px(10);

        int previewH = _picturePreview.Visible ? this.Px(250) : this.Px(88);
        _picturePreview.Bounds = new Rectangle(inset, y, innerW, previewH);
        _lblPreviewMessage.Bounds = new Rectangle(inset, y, innerW, previewH);

        return y + previewH + bottomPad;
    }

    private int LayoutHistoryCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int top = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), cardWidth - inset * 2);

        GridStyler.Apply(_historyGrid, this);
        int rowCount = Math.Clamp(_historyGrid.Rows.Count, 2, 5);
        int gridH = _historyGrid.ColumnHeadersHeight + rowCount * _historyGrid.RowTemplate.Height + this.Px(14);
        _historyGrid.Bounds = new Rectangle(inset, top, innerW, Math.Max(this.Px(116), gridH));
        GridStyler.ApplyResponsiveColumns(_historyGrid, this, HistoryColumnSpecs);

        return _historyGrid.Bottom + bottomPad;
    }

    private int LayoutDecisionCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), cardWidth - inset * 2);

        int hintH = LeadDialogHelper.MeasureHeight(this, _lblDecisionHint.Text, _lblDecisionHint.Font, innerW, this.Px(20), verticalPadding: 4);
        _lblDecisionHint.Bounds = new Rectangle(inset, y, innerW, hintH);
        y = _lblDecisionHint.Bottom + this.Px(10);

        _lblReasonCaption.Bounds = new Rectangle(inset, y, innerW, this.Px(20));
        y = _lblReasonCaption.Bottom + this.Px(4);

        _txtReason.Bounds = new Rectangle(inset, y, innerW, this.Px(68));
        y = _txtReason.Bottom + this.Px(12);

        _lblNotesCaption.Bounds = new Rectangle(inset, y, innerW, this.Px(20));
        y = _lblNotesCaption.Bottom + this.Px(4);

        _txtReviewNotes.Bounds = new Rectangle(inset, y, innerW, this.Px(60));
        return _txtReviewNotes.Bottom + bottomPad;
    }

    private void ShowBanner(string message, bool isError, bool showRetry)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        _btnRetry.Visible = showRetry && isError;
        _statusBanner.Visible = true;
        LayoutDialog();
    }

    private void HideBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            _btnRetry.Visible = false;
            LayoutDialog();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isMutating)
        {
            DialogResult = HasDecisionChanges ? DialogResult.OK : DialogResult.Cancel;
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
            ClearPreviewImage();
            _previewFiles.CleanupAll();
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
            ClearPreviewImage();
            _previewFiles.Dispose();
        }

        base.Dispose(disposing);
    }
}

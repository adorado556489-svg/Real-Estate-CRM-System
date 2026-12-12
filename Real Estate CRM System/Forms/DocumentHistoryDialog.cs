using System.Diagnostics;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Displays document metadata, all submitted versions, and immutable review history,
/// with authorized preview/download and reliable temporary preview cleanup.
/// </summary>
public sealed class DocumentHistoryDialog : Form
{
    private static readonly GridColumnSpec[] VersionColumnSpecs =
    [
        new("Version", 78, 58f),
        new("FileName", 190, 154f),
        new("Size", 90, 74f),
        new("UploadedBy", 142, 122f),
        new("UploadedAt", 162, 134f),
        new("Expiration", 118, 98f),
        new("State", 136, 112f),
    ];

    private static readonly GridColumnSpec[] HistoryColumnSpecs =
    [
        new("Version", 76, 56f),
        new("Action", 148, 118f),
        new("Transition", 168, 134f),
        new("Actor", 150, 126f),
        new("Timestamp", 162, 134f),
        new("ReasonNotes", 215, 180f),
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

    private readonly CardPanel _versionsCard;
    private readonly DataGridView _versionsGrid;

    private readonly CardPanel _historyCard;
    private readonly DataGridView _historyGrid;

    private readonly SecondaryButton _btnPreviewVersion;
    private readonly SecondaryButton _btnDownloadVersion;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private CustomerDocumentDetailResponseDto? _detail;
    private bool _isLoading;
    private bool _isDownloading;
    private bool _disposed;

    public DocumentHistoryDialog(
        CustomerDocumentsController controller,
        int documentId,
        string? titleHint = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _documentId = documentId;

        Text = string.IsNullOrWhiteSpace(titleHint)
            ? $"Document History — #{documentId}"
            : $"Document History — {titleHint.Trim()}";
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
            preferredLogicalWidth: 860,
            preferredLogicalHeight: 700,
            minLogicalWidth: 640,
            minLogicalHeight: 520);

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
        _btnRetry.Click += async (_, _) => await LoadDetailAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _metaCard = new CardPanel
        {
            Title = "Document Verification Summary",
            Subtitle = "Current submission metadata, scope, expiration, and review status.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildMetaRows();

        _versionsCard = new CardPanel
        {
            Title = "Submitted Versions",
            Subtitle = "Select any retained version below to preview or download a copy.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _versionsGrid = new DataGridView();
        GridStyler.Apply(_versionsGrid, this);
        BuildVersionColumns();
        _versionsGrid.SelectionChanged += (_, _) => UpdateActionButtons();
        _versionsCard.Controls.Add(_versionsGrid);

        _historyCard = new CardPanel
        {
            Title = "Review & Submission Audit History",
            Subtitle = "Immutable chronological trail of uploads, replacements, and Admin verification decisions.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _historyGrid = new DataGridView();
        GridStyler.Apply(_historyGrid, this);
        BuildHistoryColumns();
        _historyCard.Controls.Add(_historyGrid);

        _scrollHost.Controls.AddRange([_metaCard, _versionsCard, _historyCard]);

        _btnPreviewVersion = new SecondaryButton { Text = "Preview Selected Version", Enabled = false };
        _btnPreviewVersion.Click += async (_, _) => await OpenSelectedVersionAsync(download: false);

        _btnDownloadVersion = new SecondaryButton { Text = "Download Copy", Enabled = false };
        _btnDownloadVersion.Click += async (_, _) => await OpenSelectedVersionAsync(download: true);

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await LoadDetailAsync();

        _btnClose = new PrimaryButton { Text = "Close" };
        _btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.AddRange(
        [
            _headerCard,
            _statusBanner,
            _scrollHost,
            _btnPreviewVersion,
            _btnDownloadVersion,
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
        LayoutDialog();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadDetailAsync();
        }
    }

    private void BuildMetaRows()
    {
        AddMetaRow("DocumentCode", "Document Code");
        AddMetaRow("CustomerOrLead", "Customer / Lead");
        AddMetaRow("Scope", "Property / Scope");
        AddMetaRow("Requirement", "Requirement Level");
        AddMetaRow("Status", "Verification Status");
        AddMetaRow("UploadedBy", "Latest Upload");
        AddMetaRow("ReviewedBy", "Latest Review");
        AddMetaRow("Expiration", "Expiration");
        AddMetaRow("Feedback", "Admin Feedback / Notes");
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

    private void BuildVersionColumns()
    {
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Version" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "File Name" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Size", HeaderText = "Size" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UploadedBy", HeaderText = "Uploaded By" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UploadedAt", HeaderText = "Uploaded At" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expiration", HeaderText = "Expires" });
        _versionsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = "Version State" });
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

    private async Task LoadDetailAsync()
    {
        if (_isLoading || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateActionButtons();
        ShowBanner("Loading document details and review history...", isError: false, showRetry: false);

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
                ShowBanner(result.ErrorMessage ?? "Unable to load document history.", isError: true, showRetry: true);
                return;
            }

            _detail = result.Detail;
            HideBanner();
            BindDetail(_detail);
            LayoutDialog();
            _headerCard.Invalidate();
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
        Text = $"Document History — {doc.DocumentCode} ({doc.DocumentTypeLabel})";

        string customerTag = !string.IsNullOrWhiteSpace(doc.CustomerCode)
            ? $" • Customer {doc.CustomerCode}"
            : string.Empty;

        _valueLabels["DocumentCode"].Text = $"{doc.DocumentCode} (v{doc.CurrentVersionNumber})";
        _valueLabels["CustomerOrLead"].Text = $"{doc.CustomerOrLeadName} ({doc.LeadCode} • {doc.LeadType}{customerTag})";
        _valueLabels["Scope"].Text = CustomerDocumentDisplayFormatter.FormatPropertyScope(
            doc.IsPropertyScoped,
            doc.PropertyId,
            doc.PropertyCode,
            doc.PropertyName);
        _valueLabels["Requirement"].Text = CustomerDocumentRequirementLevels.ToDisplayLabel(doc.RequirementLevel);
        _valueLabels["Status"].Text = CustomerDocumentStatuses.ResolveEffectiveDisplayLabel(doc);
        _valueLabels["UploadedBy"].Text =
            $"{doc.UploadedByDisplayName} on {LeadDialogHelper.FormatTimestamp(doc.UploadedAtUtc)} ({doc.OriginalFileName}, {CustomerDocumentDisplayFormatter.FormatFileSize(doc.FileSizeBytes)})";
        _valueLabels["ReviewedBy"].Text = doc.ReviewedAtUtc.HasValue
            ? $"{(string.IsNullOrWhiteSpace(doc.ReviewedByDisplayName) ? "Administrator" : doc.ReviewedByDisplayName)} on {LeadDialogHelper.FormatTimestamp(doc.ReviewedAtUtc.Value)}"
            : "Pending Administrator review";
        _valueLabels["Expiration"].Text = CustomerDocumentDisplayFormatter.FormatExpirationDate(doc.ExpirationDate, doc.IsExpired);
        _valueLabels["Feedback"].Text = CustomerDocumentDisplayFormatter.FormatFeedback(doc);

        _versionsGrid.Rows.Clear();
        foreach (var v in detail.Versions.OrderByDescending(x => x.VersionNumber))
        {
            string state = v.IsDisposed
                ? "Disposed"
                : v.RetentionExpiresAtUtc <= DateTime.UtcNow
                    ? "Retention Expired"
                    : v.IsCurrent
                        ? "Current"
                        : "Superseded";

            int idx = _versionsGrid.Rows.Add(
                $"v{v.VersionNumber}",
                v.OriginalFileName,
                CustomerDocumentDisplayFormatter.FormatFileSize(v.FileSizeBytes),
                v.UploadedByDisplayName,
                LeadDialogHelper.FormatTimestamp(v.UploadedAtUtc),
                v.ExpirationDate?.ToString("MMM d, yyyy") ?? "—",
                state);
            _versionsGrid.Rows[idx].Tag = v;
        }

        if (_versionsGrid.Rows.Count > 0)
        {
            _versionsGrid.Rows[0].Selected = true;
        }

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

    private CustomerDocumentVersionDto? GetSelectedVersion() =>
        _versionsGrid.SelectedRows.Count > 0 ? _versionsGrid.SelectedRows[0].Tag as CustomerDocumentVersionDto : null;

    private void UpdateActionButtons()
    {
        var ver = GetSelectedVersion();
        bool canFetch = !_isLoading &&
                        !_isDownloading &&
                        _detail is not null &&
                        ver is { IsDisposed: false } &&
                        ver.RetentionExpiresAtUtc > DateTime.UtcNow &&
                        string.Equals(ver.SecurityScanStatus, "Passed", StringComparison.OrdinalIgnoreCase);

        _btnRefresh.Enabled = !_isLoading && !_isDownloading;
        _btnRetry.Enabled = !_isLoading && !_isDownloading;
        _btnPreviewVersion.Enabled = canFetch;
        _btnDownloadVersion.Enabled = canFetch;
    }

    private async Task OpenSelectedVersionAsync(bool download)
    {
        var ver = GetSelectedVersion();
        if (_detail is null || ver is null || _isDownloading || IsDisposed)
        {
            return;
        }

        _isDownloading = true;
        UpdateActionButtons();
        ShowBanner(download ? "Downloading document copy..." : "Decrypting and preparing preview...", isError: false, showRetry: false);

        try
        {
            var result = await _controller.DownloadDocumentContentAsync(
                _detail.Document.CustomerDocumentId,
                download,
                ver.VersionNumber,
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
                ShowBanner(result.ErrorMessage ?? "Unable to access this document version.", isError: true, showRetry: false);
                return;
            }

            HideBanner();

            if (download)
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

            if (result.File.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                using var ms = new MemoryStream(result.File.Content, writable: false);
                using var img = Image.FromStream(ms);
                ShowInlineImageModal(img, $"{_detail.Document.DocumentTypeLabel} (v{ver.VersionNumber})");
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
            _isDownloading = false;
            if (!IsDisposed)
            {
                UpdateActionButtons();
            }
        }
    }

    private void ShowInlineImageModal(Image image, string caption)
    {
        using var previewForm = new Form
        {
            Text = caption,
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(this.Px(720), this.Px(540)),
            BackColor = Theme.Ivory,
            ShowInTaskbar = false,
            KeyPreview = true,
        };

        var picture = new PictureBox
        {
            Dock = DockStyle.Fill,
            Image = new Bitmap(image),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.White,
        };
        previewForm.KeyDown += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Escape)
            {
                previewForm.Close();
            }
        };
        previewForm.FormClosed += (_, _) =>
        {
            var old = picture.Image;
            picture.Image = null;
            old?.Dispose();
        };
        previewForm.Controls.Add(picture);
        previewForm.ShowDialog(this);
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
            : "Customer Document History";
        string subtitle = doc is not null
            ? $"{doc.CustomerOrLeadName}  •  {CustomerDocumentDisplayFormatter.FormatPropertyScope(doc.IsPropertyScoped, doc.PropertyId, doc.PropertyCode, doc.PropertyName)}  •  v{doc.CurrentVersionNumber}"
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
        int width = Math.Max(this.Px(360), ClientSize.Width - pad * 2);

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
            [_btnPreviewVersion, _btnDownloadVersion],
            [_btnRefresh, _btnClose],
            pad,
            ClientSize.Height - pad,
            width,
            buttonLogicalHeight: 38,
            buttonGapLogical: 8,
            minLogicalWidth: 96);
        int footerTop = ClientSize.Height - pad - footerH;

        int scrollH = Math.Max(this.Px(180), footerTop - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
    }

    private void LayoutScrollCards()
    {
        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(320), _scrollHost.ClientSize.Width);

        int ComputeAll(int w, out int mH, out int vH, out int hH)
        {
            mH = LayoutMetaRows(w);
            vH = LayoutGridCard(_versionsGrid, VersionColumnSpecs, w, minRows: 2, maxRows: 4);
            hH = LayoutGridCard(_historyGrid, HistoryColumnSpecs, w, minRows: 3, maxRows: 6);
            return mH + cardGap + vH + cardGap + hH;
        }

        int totalH = ComputeAll(cardWidth, out int metaH, out int verH, out int histH);
        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(320), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = ComputeAll(cardWidth, out metaH, out verH, out histH);
            }
        }

        _metaCard.Bounds = new Rectangle(0, 0, cardWidth, metaH);
        _versionsCard.Bounds = new Rectangle(0, _metaCard.Bottom + cardGap, cardWidth, verH);
        _historyCard.Bounds = new Rectangle(0, _versionsCard.Bottom + cardGap, cardWidth, histH);

        LayoutGridCard(_versionsGrid, VersionColumnSpecs, cardWidth, minRows: 2, maxRows: 4);
        LayoutGridCard(_historyGrid, HistoryColumnSpecs, cardWidth, minRows: 3, maxRows: 6);
        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutMetaRows(int cardWidth) =>
        GridStyler.LayoutKeyValueRows(this, _metaRows, cardWidth, keyColLogicalWidth: 165, rowGapLogical: 8);

    private int LayoutGridCard(DataGridView grid, GridColumnSpec[] specs, int cardWidth, int minRows, int maxRows)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int top = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerW = Math.Max(this.Px(200), cardWidth - inset * 2);

        GridStyler.Apply(grid, this);
        int rowCount = Math.Clamp(grid.Rows.Count, minRows, maxRows);
        int gridH = grid.ColumnHeadersHeight + rowCount * grid.RowTemplate.Height + this.Px(14);
        grid.Bounds = new Rectangle(inset, top, innerW, Math.Max(this.Px(120), gridH));
        GridStyler.ApplyResponsiveColumns(grid, this, specs);

        return grid.Bottom + bottomPad;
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
        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.OK;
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
            _previewFiles.Dispose();
        }

        base.Dispose(disposing);
    }
}

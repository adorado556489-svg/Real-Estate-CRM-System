using RealEstate.desktop.Models;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Dedicated permanent-deletion confirmation modal exclusively for the four CRM modules
/// that support hard deletion: Buyer Inquiries, Pending Seller Submissions,
/// Customer Interactions, and Follow-ups.
/// </summary>
public sealed class PermanentDeleteConfirmationDialog : Form
{
    private readonly string _headerTitle;
    private readonly string _headerSubtitle;
    private readonly string _badgeText;
    private readonly ActionConfirmationState _confirmState = new();

    private readonly BufferedPanel _headerCard;
    private readonly CardPanel _summaryCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];
    private readonly Panel _warningBanner;
    private readonly Label _lblWarning;
    private readonly CheckBox _chkConfirm;
    private readonly SecondaryButton _btnCancel;
    private readonly SecondaryButton _btnDelete;
    private readonly ResponsiveDialogShell _shell;

    private bool _disposed;

    private PermanentDeleteConfirmationDialog(
        string windowTitle,
        string headerTitle,
        string headerSubtitle,
        string badgeText,
        string summarySubtitle,
        IReadOnlyList<(string Caption, string Value, UiValueKind Kind)> rows,
        string warningText,
        string confirmCheckboxText)
    {
        _headerTitle = headerTitle;
        _headerSubtitle = headerSubtitle;
        _badgeText = badgeText;

        Text = windowTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 560, minClientWidthLogical: 440);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _summaryCard = new CardPanel
        {
            Title = "Record to Permanently Delete",
            Subtitle = summarySubtitle,
            ContentInset = Theme.Metrics.CardInset,
        };
        foreach (var (caption, value, kind) in rows)
        {
            AddRow(caption, value, kind);
        }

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
            Text = warningText,
        };
        _warningBanner.Controls.Add(_lblWarning);

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = confirmCheckboxText,
            Checked = false,
        };
        _chkConfirm.CheckedChanged += (_, _) =>
        {
            _confirmState.SetConfirmed(_chkConfirm.Checked);
            UpdateActionState();
        };

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnDelete = new SecondaryButton
        {
            Text = "Permanently Delete",
            Danger = true,
            Glyph = Glyphs.Delete,
            Enabled = false,
        };
        _btnDelete.Click += (_, _) =>
        {
            if (!_chkConfirm.Checked)
            {
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        };

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _summaryCard,
            _warningBanner,
            _chkConfirm,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnDelete]);

        _confirmState.Reset();
        UpdateActionState();
        LayoutControls();
    }

    public static PermanentDeleteConfirmationDialog ForBuyerInquiry(LeadDto lead, BuyerInquiryDto inquiry)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(inquiry);

        string code = string.IsNullOrWhiteSpace(inquiry.InquiryCode)
            ? $"Inquiry #{inquiry.BuyerInquiryId}"
            : inquiry.InquiryCode;

        string budgetText = (inquiry.MinBudget, inquiry.MaxBudget) switch
        {
            (decimal min, decimal max) => $"{Formatters.CurrencyExact(min)} – {Formatters.CurrencyExact(max)}",
            (decimal min, null) => $"From {Formatters.CurrencyExact(min)}",
            (null, decimal max) => $"Up to {Formatters.CurrencyExact(max)}",
            _ => "—",
        };

        var rows = new List<(string, string, UiValueKind)>
        {
            ("Inquiry", $"{code} (ID #{inquiry.BuyerInquiryId})", UiValueKind.Text),
            ("Buyer Lead", FormatLeadDisplay(lead.LeadCode, lead.FullName), UiValueKind.Text),
            ("Preferred Type", string.IsNullOrWhiteSpace(inquiry.PreferredPropertyType) ? "—" : inquiry.PreferredPropertyType!, UiValueKind.Text),
            ("Preferred Location", string.IsNullOrWhiteSpace(inquiry.PreferredLocation) ? "—" : inquiry.PreferredLocation!, UiValueKind.Text),
            ("Budget Range", budgetText, UiValueKind.Numeric),
            ("Inquiry Date (UTC)", inquiry.InquiryDate.ToString("yyyy-MM-dd HH:mm"), UiValueKind.Text),
        };

        return new PermanentDeleteConfirmationDialog(
            windowTitle: $"Delete Buyer Inquiry — {code}",
            headerTitle: "Permanently Delete Buyer Inquiry",
            headerSubtitle: $"{code}  •  {FormatLeadDisplay(lead.LeadCode, lead.FullName)}",
            badgeText: "Permanent Delete",
            summarySubtitle: "Verify the Buyer Inquiry details before removing this record permanently.",
            rows: rows,
            warningText: "Permanent database removal: this Buyer Inquiry will be erased permanently and cannot be recovered from Archived Records.",
            confirmCheckboxText: "I understand this Buyer Inquiry will be permanently deleted and cannot be restored.");
    }

    public static PermanentDeleteConfirmationDialog ForSellerSubmission(LeadDto lead, PropertySubmissionDto submission)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(submission);

        string code = string.IsNullOrWhiteSpace(submission.SubmissionCode)
            ? $"Submission #{submission.PropertySubmissionId}"
            : submission.SubmissionCode;

        var rows = new List<(string, string, UiValueKind)>
        {
            ("Submission", $"{code} (ID #{submission.PropertySubmissionId})", UiValueKind.Text),
            ("Seller Lead", FormatLeadDisplay(lead.LeadCode, lead.FullName), UiValueKind.Text),
            ("Property", $"{submission.PropertyName} ({submission.PropertyType})", UiValueKind.Text),
            ("Address", string.IsNullOrWhiteSpace(submission.Address) ? "—" : submission.Address, UiValueKind.Text),
            ("Asking Price", Formatters.CurrencyExact(submission.AskingPrice), UiValueKind.Numeric),
            ("Status", submission.Status, UiValueKind.Text),
            ("Submitted (UTC)", submission.SubmittedAt.ToString("yyyy-MM-dd HH:mm"), UiValueKind.Text),
        };

        return new PermanentDeleteConfirmationDialog(
            windowTitle: $"Delete Seller Submission — {code}",
            headerTitle: "Permanently Delete Seller Submission",
            headerSubtitle: $"{code}  •  {Formatters.CurrencyExact(submission.AskingPrice)}",
            badgeText: submission.Status,
            summarySubtitle: "Verify the Pending Seller Submission details before removing this record permanently.",
            rows: rows,
            warningText: "Permanent database removal: only Pending seller submissions may be deleted. Once deleted, this submission and its asking price record cannot be restored from Archived Records.",
            confirmCheckboxText: "I understand this Pending Seller Submission will be permanently deleted and cannot be restored.");
    }

    public static PermanentDeleteConfirmationDialog ForCustomerInteraction(LeadDto lead, CustomerInteractionDto interaction)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(interaction);

        string typeLabel = InteractionTypes.ToDisplayLabel(interaction.InteractionType);
        var rows = new List<(string, string, UiValueKind)>
        {
            ("Interaction ID", $"#{interaction.CustomerInteractionId}", UiValueKind.Text),
            ("Lead", FormatLeadDisplay(lead.LeadCode, lead.FullName), UiValueKind.Text),
            ("Type", typeLabel, UiValueKind.Text),
            ("Interaction Date (UTC)", interaction.InteractionDate.ToString("yyyy-MM-dd HH:mm"), UiValueKind.Text),
            ("Subject", string.IsNullOrWhiteSpace(interaction.Subject) ? "—" : interaction.Subject!, UiValueKind.Text),
            ("Notes Preview", TruncatePreview(interaction.Notes, 140), UiValueKind.Text),
        };

        return new PermanentDeleteConfirmationDialog(
            windowTitle: $"Delete Customer Interaction — #{interaction.CustomerInteractionId}",
            headerTitle: "Permanently Delete Customer Interaction",
            headerSubtitle: $"#{interaction.CustomerInteractionId} ({typeLabel})  •  {FormatLeadDisplay(lead.LeadCode, lead.FullName)}",
            badgeText: "Permanent Delete",
            summarySubtitle: "Verify the Customer Interaction details before removing this record permanently.",
            rows: rows,
            warningText: "Permanent database removal: this interaction log will be erased permanently from lead history and cannot be restored from Archived Records.",
            confirmCheckboxText: "I understand this Customer Interaction will be permanently deleted and cannot be restored.");
    }

    public static PermanentDeleteConfirmationDialog ForFollowUp(FollowUpAgendaItemDto followUp)
    {
        ArgumentNullException.ThrowIfNull(followUp);

        var rows = new List<(string, string, UiValueKind)>
        {
            ("Follow-Up", $"#{followUp.FollowUpActivityId} — {followUp.Title}", UiValueKind.Text),
            ("Lead", FormatLeadDisplay(followUp.LeadCode, followUp.LeadFullName), UiValueKind.Text),
            ("Status", followUp.Status, UiValueKind.Text),
            ("Due Date (UTC)", followUp.DueDate.ToString("yyyy-MM-dd HH:mm"), UiValueKind.Text),
            ("Description", TruncatePreview(followUp.Description, 140), UiValueKind.Text),
        };

        return new PermanentDeleteConfirmationDialog(
            windowTitle: $"Delete Follow-Up — #{followUp.FollowUpActivityId}",
            headerTitle: "Permanently Delete Follow-Up",
            headerSubtitle: $"#{followUp.FollowUpActivityId} — {followUp.Title}",
            badgeText: followUp.Status,
            summarySubtitle: "Verify the Follow-Up details before removing this record permanently.",
            rows: rows,
            warningText: "Permanent database removal: this follow-up activity will be erased permanently and cannot be restored from Archived Records. Use Cancel instead if you want to keep an activity audit trail.",
            confirmCheckboxText: "I understand this Follow-Up activity will be permanently deleted and cannot be restored.");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        _confirmState.Reset();
        _chkConfirm.Checked = false;
        UpdateActionState();
        _btnCancel.Focus();
    }

    private void AddRow(string caption, string value, UiValueKind valueKind)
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

    private void UpdateActionState()
    {
        _btnDelete.Enabled = _confirmState.CanProceed(
            isEligible: true,
            isBusy: false,
            requiresConfirmation: true);
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.NegativeDelta);

        int pad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var badgeRect = Badge.Draw(
            g,
            _headerCard,
            _badgeText,
            _headerCard.Width - pad,
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            _headerTitle,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            _headerSubtitle,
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
                int keyColW = this.Px(150);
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

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(28), verticalPadding: 8);
                _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                y = _chkConfirm.Bottom + this.Px(12);

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int deleteW = GridStyler.MeasureButtonWidth(this, _btnDelete, 178);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);

                _btnDelete.Bounds = new Rectangle(pad + width - deleteW, footerPadY, deleteW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnDelete.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private static string FormatLeadDisplay(string? leadCode, string? fullName)
    {
        if (string.IsNullOrWhiteSpace(leadCode))
        {
            return string.IsNullOrWhiteSpace(fullName) ? "—" : fullName;
        }

        return string.IsNullOrWhiteSpace(fullName) ? leadCode : $"{leadCode} — {fullName}";
    }

    private static string TruncatePreview(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "—";
        }

        string singleLine = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return singleLine.Length <= maxLength
            ? singleLine
            : $"{singleLine[..(maxLength - 1)]}…";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
        }

        base.Dispose(disposing);
    }
}

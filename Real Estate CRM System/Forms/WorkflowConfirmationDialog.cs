using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

internal enum WorkflowConfirmationSeverity
{
    Standard,
    Warning,
}

internal sealed class WorkflowConfirmationRequest
{
    public required string WindowTitle { get; init; }

    public required string HeaderTitle { get; init; }

    public required string HeaderSubtitle { get; init; }

    public required string BadgeText { get; init; }

    public required string SummaryTitle { get; init; }

    public required string SummarySubtitle { get; init; }

    public required IReadOnlyList<(string Caption, string Value, UiValueKind Kind)> Rows { get; init; }

    public required string ImpactMessage { get; init; }

    public string ConfirmButtonText { get; init; } = "Yes, Confirm";

    public string CancelButtonText { get; init; } = "No";

    public WorkflowConfirmationSeverity Severity { get; init; } = WorkflowConfirmationSeverity.Standard;

    public bool DangerConfirmButton { get; init; }
}

/// <summary>
/// Standardized Tier-2 workflow confirmation modal displaying record details and side effects
/// with safe default focus on No / Cancel and Escape cancellation.
/// </summary>
internal sealed class WorkflowConfirmationDialog : Form
{
    private readonly WorkflowConfirmationRequest _request;

    private readonly BufferedPanel _headerCard;
    private readonly CardPanel _summaryCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];
    private readonly Panel _impactBanner;
    private readonly Label _lblImpact;
    private readonly SecondaryButton _btnCancel;
    private readonly Control _btnConfirm;
    private readonly ResponsiveDialogShell _shell;

    private bool _disposed;

    public WorkflowConfirmationDialog(WorkflowConfirmationRequest request)
    {
        _request = request ?? throw new ArgumentNullException(nameof(request));

        bool isWarning = request.Severity == WorkflowConfirmationSeverity.Warning;

        Text = request.WindowTitle;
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
            Title = request.SummaryTitle,
            Subtitle = request.SummarySubtitle,
            ContentInset = Theme.Metrics.CardInset,
        };
        foreach (var (caption, value, kind) in request.Rows)
        {
            AddRow(caption, value, kind);
        }

        _impactBanner = new Panel
        {
            BackColor = isWarning
                ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.08f)
                : Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
        };
        _lblImpact = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
            Text = request.ImpactMessage,
        };
        _impactBanner.Controls.Add(_lblImpact);

        _btnCancel = new SecondaryButton { Text = request.CancelButtonText };
        _btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        if (request.DangerConfirmButton)
        {
            var dangerBtn = new SecondaryButton
            {
                Text = request.ConfirmButtonText,
                Danger = true,
            };
            dangerBtn.Click += (_, _) =>
            {
                DialogResult = DialogResult.OK;
                Close();
            };
            _btnConfirm = dangerBtn;
        }
        else
        {
            var primaryBtn = new PrimaryButton { Text = request.ConfirmButtonText };
            primaryBtn.Click += (_, _) =>
            {
                DialogResult = DialogResult.OK;
                Close();
            };
            _btnConfirm = primaryBtn;
        }

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _summaryCard,
            _impactBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnConfirm]);

        LayoutControls();
    }

    public static bool Confirm(IWin32Window? owner, WorkflowConfirmationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var dialog = new WorkflowConfirmationDialog(request);
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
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

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Color accentColor = _request.Severity == WorkflowConfirmationSeverity.Warning
            ? Theme.NegativeDelta
            : Theme.BrandBlue;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: accentColor);

        int pad = this.Px(20);
        int topPad = this.Px(16);
        int badgeY = topPad + this.Px(34);

        var badgeRect = Badge.Draw(
            g,
            _headerCard,
            _request.BadgeText,
            _headerCard.Width - pad,
            badgeY + this.Px(10),
            alignRight: true);

        TextDraw.Draw(
            g,
            _request.HeaderTitle,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(28)),
            Theme.TextPrimary);

        int subW = Math.Max(this.Px(120), badgeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            _request.HeaderSubtitle,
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

                _lblImpact.Font = Theme.GetFont(ThemeFont.Small, this);
                int impactH = LeadDialogHelper.MeasureHeight(this, _lblImpact.Text, _lblImpact.Font, width - this.Px(28), this.Px(52), verticalPadding: 24);
                _impactBanner.Bounds = new Rectangle(pad, y, width, impactH);
                y = _impactBanner.Bottom + this.Px(12);

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int confirmW = GridStyler.MeasureButtonWidth(this, _btnConfirm, 152);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);

                _btnConfirm.Bounds = new Rectangle(pad + width - confirmW, footerPadY, confirmW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnConfirm.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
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

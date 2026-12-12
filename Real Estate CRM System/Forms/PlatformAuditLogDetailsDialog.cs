using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only SuperAdmin modal displaying full platform audit context, parsed before/after
/// changes, and sanitized pretty-printed OldValues / NewValues JSON snapshots.
/// </summary>
public sealed class PlatformAuditLogDetailsDialog : Form
{
    private static readonly GridColumnSpec[] ChangeColumnSpecs =
    [
        new("Field", 175, 28f),
        new("Before", 220, 36f),
        new("After", 220, 36f),
    ];

    private readonly long _auditLogId;
    private readonly string _actionLabel;
    private readonly string _subline;
    private readonly IReadOnlyList<AuditLogFieldChangeModel> _fieldChanges;

    private readonly BufferedPanel _headerCard;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _overviewCard;
    private readonly CardPanel _changesCard;
    private readonly CardPanel _jsonCard;

    private readonly List<(Label KeyLabel, Label ValueLabel)> _overviewRows = [];
    private readonly DataGridView _changesGrid;
    private readonly Label _lblNoChanges;
    private readonly Label _lblOldJsonCaption;
    private readonly TextBox _txtOldValues;
    private readonly Label _lblNewJsonCaption;
    private readonly TextBox _txtNewValues;
    private readonly PrimaryButton _btnClose;

    public PlatformAuditLogDetailsDialog(PlatformAuditLogListItemDto item)
        : this(
            auditLogId: (item ?? throw new ArgumentNullException(nameof(item))).PlatformAuditLogId,
            actionCode: item.Action,
            entityType: item.EntityType,
            entityId: item.EntityId,
            companyText: FormatCompanyText(item.TargetCompanyId, item.CompanyCode, item.CompanyName),
            entityLabel: item.EntityDisplayLabel,
            actorText: PlatformCompaniesController.FormatActorDisplay(item.ActorDisplayName, item.ActorEmail),
            actorRole: item.ActorRole,
            timestampText: PlatformCompaniesController.FormatUtcToLocalTimestamp(item.CreatedAtUtc),
            description: item.Description,
            oldValuesJson: item.OldValues,
            newValuesJson: item.NewValues)
    {
    }

    public PlatformAuditLogDetailsDialog(
        PlatformCompanyAuditEntryDto entry,
        string? companyText = null,
        string? entityType = null)
        : this(
            auditLogId: (entry ?? throw new ArgumentNullException(nameof(entry))).PlatformAuditLogId,
            actionCode: entry.Action,
            entityType: InferEntityType(entry.Action, entityType),
            entityId: entry.TargetCompanyId?.ToString() ?? "—",
            companyText: string.IsNullOrWhiteSpace(companyText)
                ? (entry.TargetCompanyId.HasValue ? $"Company #{entry.TargetCompanyId.Value}" : "Platform")
                : companyText.Trim(),
            entityLabel: entry.EntityDisplayLabel,
            actorText: PlatformCompaniesController.FormatActorDisplay(entry.ActorDisplayName, entry.ActorEmail),
            actorRole: AppRoles.SuperAdmin,
            timestampText: PlatformCompaniesController.FormatUtcToLocalTimestamp(entry.CreatedAtUtc),
            description: entry.Description,
            oldValuesJson: entry.OldValues,
            newValuesJson: entry.NewValues)
    {
    }

    private PlatformAuditLogDetailsDialog(
        long auditLogId,
        string actionCode,
        string? entityType,
        string entityId,
        string companyText,
        string? entityLabel,
        string actorText,
        string actorRole,
        string timestampText,
        string description,
        string? oldValuesJson,
        string? newValuesJson)
    {
        _auditLogId = auditLogId;
        _actionLabel = PlatformCompaniesController.FormatAuditActionLabel(actionCode);
        string entityTypeLabel = PlatformCompaniesController.FormatAuditEntityTypeLabel(entityType);
        _subline = $"{entityTypeLabel}  ·  {companyText}  ·  {timestampText}";
        _fieldChanges = PlatformCompaniesController.BuildAuditSnapshotFieldChanges(oldValuesJson, newValuesJson);

        Text = $"Platform Audit Event #{auditLogId} — {_actionLabel}";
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
            preferredLogicalWidth: 780,
            preferredLogicalHeight: 720,
            minLogicalWidth: 640,
            minLogicalHeight: 560);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _overviewCard = new CardPanel
        {
            Title = "Platform Event Overview",
            Subtitle = "Immutable MasterCRM SuperAdmin audit log entry.",
            ContentInset = Theme.Metrics.CardInset,
        };

        AddOverviewRow("Timestamp (Local)", timestampText);
        AddOverviewRow("Action", $"{_actionLabel} ({actionCode})");
        AddOverviewRow("Entity Type", entityTypeLabel);
        AddOverviewRow("Entity ID", string.IsNullOrWhiteSpace(entityId) ? "—" : entityId.Trim());
        AddOverviewRow("Company", companyText);
        AddOverviewRow("Entity Label", string.IsNullOrWhiteSpace(entityLabel) ? "—" : entityLabel.Trim());
        AddOverviewRow("Actor", $"{actorText} [{actorRole}]");
        AddOverviewRow("Description", string.IsNullOrWhiteSpace(description) ? "—" : description.Trim());

        _changesCard = new CardPanel
        {
            Title = "Before / After Field Changes",
            Subtitle = "Sanitized comparison parsed from OldValues and NewValues snapshots.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _changesGrid = new DataGridView { Dock = DockStyle.None };
        GridStyler.Apply(_changesGrid, this);
        _changesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Field", HeaderText = "Field" });
        _changesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Before", HeaderText = "Before" });
        _changesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "After", HeaderText = "After" });

        _lblNoChanges = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.Body, this),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No before/after field values were recorded for this event.",
        };

        if (_fieldChanges.Count > 0)
        {
            foreach (var change in _fieldChanges)
            {
                _changesGrid.Rows.Add(change.FieldLabel, change.BeforeValue, change.AfterValue);
            }

            _changesGrid.Visible = true;
            _lblNoChanges.Visible = false;
        }
        else
        {
            _changesGrid.Visible = false;
            _lblNoChanges.Visible = true;
        }

        _changesCard.Controls.Add(_changesGrid);
        _changesCard.Controls.Add(_lblNoChanges);

        _jsonCard = new CardPanel
        {
            Title = "Formatted Snapshot Payloads",
            Subtitle = "Sanitized read-only JSON snapshots (secrets and credentials never included).",
            ContentInset = Theme.Metrics.CardInset,
        };

        _lblOldJsonCaption = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            Text = "Old Values (Before)",
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _txtOldValues = CreateReadOnlyJsonBox(PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay(oldValuesJson));

        _lblNewJsonCaption = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            Text = "New Values (After)",
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _txtNewValues = CreateReadOnlyJsonBox(PlatformCompaniesController.FormatAuditSnapshotJsonForDisplay(newValuesJson));

        _jsonCard.Controls.Add(_lblOldJsonCaption);
        _jsonCard.Controls.Add(_txtOldValues);
        _jsonCard.Controls.Add(_lblNewJsonCaption);
        _jsonCard.Controls.Add(_txtNewValues);

        _scrollHost.Controls.Add(_overviewCard);
        _scrollHost.Controls.Add(_changesCard);
        _scrollHost.Controls.Add(_jsonCard);

        _btnClose = new PrimaryButton { Text = "Close" };
        _btnClose.Click += (_, _) => Close();
        AcceptButton = null;
        CancelButton = null;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        };

        Controls.Add(_headerCard);
        Controls.Add(_scrollHost);
        Controls.Add(_btnClose);

        Resize += (_, _) => LayoutDialog();
        LayoutDialog();
    }

    private TextBox CreateReadOnlyJsonBox(string formattedText) =>
        new()
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
            Font = new Font("Consolas", 9.5f, FontStyle.Regular),
            Text = formattedText,
            TabStop = true,
        };

    private void AddOverviewRow(string caption, string value)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            Text = caption,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        var valueLabel = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Font = Theme.GetFont(ThemeFont.Body, this),
            Text = value,
            TextAlign = ContentAlignment.TopLeft,
        };

        _overviewRows.Add((keyLabel, valueLabel));
        _overviewCard.Controls.Add(keyLabel);
        _overviewCard.Controls.Add(valueLabel);
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        var bounds = new Rectangle(0, 0, _headerCard.Width - 1, _headerCard.Height - 1);
        using var fill = new SolidBrush(Theme.White);
        using var border = new Pen(Theme.Border, 1f);
        g.FillRectangle(fill, bounds);
        g.DrawRectangle(border, bounds);

        int padX = this.Px(16);
        int padY = this.Px(12);
        TextDraw.Draw(
            g,
            $"{_actionLabel}  (#{_auditLogId})",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(padX, padY, Math.Max(100, _headerCard.Width - padX * 2), this.Px(26)),
            Theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        TextDraw.Draw(
            g,
            _subline,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(padX, padY + this.Px(28), Math.Max(100, _headerCard.Width - padX * 2), this.Px(20)),
            Theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LayoutDialog()
    {
        if (IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int gap = this.Px(12);
        int btnH = this.Px(36);
        int footerY = ClientSize.Height - pad - btnH;
        int contentWidth = Math.Max(this.Px(320), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, contentWidth, this.Px(74));
        int scrollTop = _headerCard.Bottom + gap;
        int scrollHeight = Math.Max(this.Px(180), footerY - gap - scrollTop);
        _scrollHost.Bounds = new Rectangle(pad, scrollTop, contentWidth, scrollHeight);

        int closeW = this.Px(104);
        _btnClose.Bounds = new Rectangle(pad + contentWidth - closeW, footerY, closeW, btnH);

        int cardWidth = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));

        int ovH = LayoutOverviewRows(cardWidth);
        int chH = LayoutChangesCard(cardWidth);
        int jsH = LayoutJsonCard(cardWidth);

        _overviewCard.Bounds = new Rectangle(0, 0, cardWidth, ovH);
        _changesCard.Bounds = new Rectangle(0, _overviewCard.Bottom + gap, cardWidth, chH);
        _jsonCard.Bounds = new Rectangle(0, _changesCard.Bottom + gap, cardWidth, jsH);

        if (_changesGrid.Visible)
        {
            GridStyler.Apply(_changesGrid, this);
            GridStyler.ApplyResponsiveColumns(_changesGrid, this, ChangeColumnSpecs);
        }

        _scrollHost.AutoScrollMinSize = new Size(0, _jsonCard.Bottom + this.Px(8));
    }

    private int LayoutOverviewRows(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader) + this.Px(4);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        int keyW = this.Px(150);
        int gap = this.Px(12);
        int valW = Math.Max(this.Px(120), innerWidth - keyW - gap);
        var valFont = Theme.GetFont(ThemeFont.Body, this);

        foreach (var (keyLabel, valueLabel) in _overviewRows)
        {
            var measured = TextRenderer.MeasureText(
                valueLabel.Text,
                valFont,
                new Size(valW, int.MaxValue),
                TextFormatFlags.WordBreak);
            int rowH = Math.Max(this.Px(24), measured.Height + this.Px(6));

            keyLabel.Bounds = new Rectangle(inset, y, keyW, this.Px(22));
            valueLabel.Bounds = new Rectangle(inset + keyW + gap, y + this.Px(2), valW, rowH);
            y += rowH + this.Px(6);
        }

        return y + bottomPad;
    }

    private int LayoutChangesCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader) + this.Px(4);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        if (_fieldChanges.Count == 0)
        {
            int msgH = this.Px(64);
            _lblNoChanges.Bounds = new Rectangle(inset, y, innerWidth, msgH);
            _changesGrid.Bounds = Rectangle.Empty;
            return y + msgH + bottomPad;
        }

        int gridH = Math.Clamp(
            this.Px(GridStyler.HeaderHeight) + (_fieldChanges.Count * this.Px(GridStyler.RowHeight)) + this.Px(10),
            this.Px(120),
            this.Px(240));
        _changesGrid.Bounds = new Rectangle(inset, y, innerWidth, gridH);
        _lblNoChanges.Bounds = Rectangle.Empty;
        return y + gridH + bottomPad;
    }

    private int LayoutJsonCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader) + this.Px(4);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);
        int captionH = this.Px(20);
        int boxH = this.Px(110);
        int colGap = this.Px(12);
        int colW = Math.Max(this.Px(140), (innerWidth - colGap) / 2);

        _lblOldJsonCaption.Bounds = new Rectangle(inset, y, colW, captionH);
        _lblNewJsonCaption.Bounds = new Rectangle(inset + colW + colGap, y, colW, captionH);

        y += captionH + this.Px(4);
        _txtOldValues.Bounds = new Rectangle(inset, y, colW, boxH);
        _txtNewValues.Bounds = new Rectangle(inset + colW + colGap, y, colW, boxH);

        return y + boxH + bottomPad;
    }

    private static string FormatCompanyText(int? companyId, string? companyCode, string? companyName)
    {
        if (!string.IsNullOrWhiteSpace(companyCode) && !string.IsNullOrWhiteSpace(companyName))
        {
            return $"{companyCode.Trim()} — {companyName.Trim()}";
        }

        if (!string.IsNullOrWhiteSpace(companyCode))
        {
            return companyCode.Trim();
        }

        return companyId.HasValue ? $"Company #{companyId.Value}" : "Platform";
    }

    private static string InferEntityType(string actionCode, string? explicitType)
    {
        if (!string.IsNullOrWhiteSpace(explicitType))
        {
            return explicitType.Trim();
        }

        return actionCode.StartsWith("CompanyDatabase", StringComparison.OrdinalIgnoreCase)
            ? "CompanyDatabase"
            : "Company";
    }
}

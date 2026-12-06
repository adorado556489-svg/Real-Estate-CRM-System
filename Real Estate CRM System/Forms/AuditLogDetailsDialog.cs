using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Read-only Admin modal displaying full activity context and formatted before/after
/// field changes for a selected audit log entry.
/// </summary>
public sealed class AuditLogDetailsDialog : Form
{
    private static readonly GridColumnSpec[] ChangeColumnSpecs =
    [
        new("Field", 150, 26f),
        new("Before", 200, 37f),
        new("After", 200, 37f),
    ];

    private readonly AuditLogsController _controller;
    private readonly long _auditLogId;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _overviewCard;
    private readonly CardPanel _changesCard;

    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _overviewRows = [];
    private readonly DataGridView _changesGrid;
    private readonly Label _lblNoChanges;

    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private AuditLogDetailModel _detail;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AuditLogDetailModel CurrentDetail => _detail;

    public AuditLogDetailsDialog(
        AuditLogsController controller,
        AuditLogSummaryModel summary)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        ArgumentNullException.ThrowIfNull(summary);

        _auditLogId = summary.AuditLogId;
        _detail = new AuditLogDetailModel
        {
            AuditLogId = summary.AuditLogId,
            CreatedAtUtc = summary.CreatedAtUtc,
            TimestampDisplay = summary.TimestampDisplay,
            ActorDisplay = summary.ActorDisplay,
            ActorEmail = summary.ActorEmail,
            ActorRole = summary.ActorRole,
            ActionCode = summary.ActionCode,
            ActionLabel = summary.ActionLabel,
            ModuleCode = summary.ModuleCode,
            ModuleLabel = summary.ModuleLabel,
            EntityId = summary.EntityId,
            TargetDisplay = summary.TargetDisplay,
            Description = summary.Description,
            FieldChanges = Array.Empty<AuditLogFieldChangeModel>(),
        };

        Text = $"Audit Log Details — {summary.ActionLabel}";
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
            preferredLogicalWidth: 740,
            preferredLogicalHeight: 680,
            minLogicalWidth: 620,
            minLogicalHeight: 540);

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
        _btnRetry.Click += async (_, _) => await RefreshDetailsAsync();
        _statusBanner.Controls.Add(_lblStatus);
        _statusBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _overviewCard = new CardPanel
        {
            Title = "Activity Overview",
            Subtitle = "Who performed the operation, when it occurred, and what record was affected.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _changesCard = new CardPanel
        {
            Title = "Field Changes",
            Subtitle = "Formatted before and after values recorded for changed fields.",
            ContentInset = Theme.Metrics.CardInset,
        };

        BuildOverviewRows();

        _changesGrid = new DataGridView();
        GridStyler.Apply(_changesGrid, this);
        GridStyler.EnableScrollForwarding(_changesGrid);
        BuildChangesColumns();

        _lblNoChanges = new Label
        {
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No field-level before/after changes were recorded for this activity.",
        };

        _changesCard.Controls.Add(_changesGrid);
        _changesCard.Controls.Add(_lblNoChanges);

        _scrollHost.Controls.Add(_overviewCard);
        _scrollHost.Controls.Add(_changesCard);

        _btnRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnRefresh.Click += async (_, _) => await RefreshDetailsAsync();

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
            _btnRefresh,
            _btnClose,
        ]);

        Resize += (_, _) => LayoutDialog();
        ApplyDetailData();
        LayoutDialog();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await RefreshDetailsAsync();
        }
    }

    private void BuildOverviewRows()
    {
        AddRow(_overviewCard, _overviewRows, "Action", "Action");
        AddRow(_overviewCard, _overviewRows, "Module", "Module");
        AddRow(_overviewCard, _overviewRows, "Target", "Record / Target");
        AddRow(_overviewCard, _overviewRows, "Actor", "Performed By");
        AddRow(_overviewCard, _overviewRows, "ActorEmail", "Actor Email");
        AddRow(_overviewCard, _overviewRows, "Timestamp", "Timestamp");
        AddRow(_overviewCard, _overviewRows, "Description", "Summary");
    }

    private void AddRow(
        CardPanel card,
        List<(Label KeyLabel, Label ValueLabel)> bucket,
        string key,
        string caption)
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

        card.Controls.Add(keyLabel);
        card.Controls.Add(valueLabel);
        bucket.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
    }

    private void BuildChangesColumns()
    {
        _changesGrid.Columns.Clear();

        var colField = new DataGridViewTextBoxColumn { Name = "Field", HeaderText = "Field", SortMode = DataGridViewColumnSortMode.NotSortable };
        var colBefore = new DataGridViewTextBoxColumn { Name = "Before", HeaderText = "Before", SortMode = DataGridViewColumnSortMode.NotSortable };
        var colAfter = new DataGridViewTextBoxColumn { Name = "After", HeaderText = "After", SortMode = DataGridViewColumnSortMode.NotSortable };

        colBefore.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        colAfter.DefaultCellStyle.WrapMode = DataGridViewTriState.True;

        _changesGrid.Columns.AddRange(colField, colBefore, colAfter);
        foreach (DataGridViewColumn col in _changesGrid.Columns)
        {
            GridStyler.ApplyColumnAlignment(col, UiValueKind.Text);
        }

        _changesGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
    }

    private async Task RefreshDetailsAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        ShowStatusBanner("Loading full audit log entry...", isError: false, showRetry: false);
        _btnRefresh.Enabled = false;

        try
        {
            var fresh = await _controller.LoadDetailAsync(_auditLogId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _detail = fresh;
            HideStatusBanner();
            ApplyDetailData();
            LayoutDialog();
            _headerCard.Invalidate();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
        }
        catch (ApiClientException ex)
        {
            if (!IsDisposed)
            {
                ShowStatusBanner(ex.Message, isError: true, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowStatusBanner($"Unexpected error while loading audit details: {ex.Message}", isError: true, showRetry: true);
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
            }
        }
    }

    private void ApplyDetailData()
    {
        _valueLabels["Action"].Text = _detail.ActionLabel;
        _valueLabels["Module"].Text = _detail.ModuleLabel;
        _valueLabels["Target"].Text = _detail.TargetDisplay;
        _valueLabels["Actor"].Text = _detail.ActorDisplay;
        _valueLabels["ActorEmail"].Text = string.IsNullOrWhiteSpace(_detail.ActorEmail) ? "—" : _detail.ActorEmail!;
        _valueLabels["Timestamp"].Text = _detail.TimestampDisplay;
        _valueLabels["Description"].Text = string.IsNullOrWhiteSpace(_detail.Description) ? "—" : _detail.Description;

        _changesGrid.Rows.Clear();
        bool hasChanges = _detail.FieldChanges.Count > 0;
        _changesGrid.Visible = hasChanges;
        _lblNoChanges.Visible = !hasChanges;

        foreach (AuditLogFieldChangeModel change in _detail.FieldChanges)
        {
            int idx = _changesGrid.Rows.Add(change.FieldLabel, change.BeforeValue, change.AfterValue);
            if (idx >= 0)
            {
                _changesGrid.Rows[idx].Cells[0].ToolTipText = change.FieldLabel;
                _changesGrid.Rows[idx].Cells[1].ToolTipText = change.BeforeValue;
                _changesGrid.Rows[idx].Cells[2].ToolTipText = change.AfterValue;
            }
        }

        if (hasChanges)
        {
            _changesGrid.ClearSelection();
        }
    }

    private void LayoutDialog()
    {
        if (IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int width = Math.Max(this.Px(360), ClientSize.Width - pad * 2);

        _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(68));
        int nextY = _headerCard.Bottom + this.Px(12);

        if (_statusBanner.Visible)
        {
            int retryW = _btnRetry.Visible ? this.Px(84) : 0;
            int gap = this.Px(10);
            int textW = Math.Max(this.Px(160), width - this.Px(24) - (retryW > 0 ? retryW + gap : 0));
            _lblStatus.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
            int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, _lblStatus.Font, textW, this.Px(38), verticalPadding: 14);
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

        int footerH = this.Px(38);
        int footerY = ClientSize.Height - pad - footerH;
        int closeW = GridStyler.MeasureButtonWidth(this, _btnClose, 108);
        int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefresh, 104);
        _btnClose.Bounds = new Rectangle(pad + width - closeW, footerY, closeW, footerH);
        _btnRefresh.Bounds = new Rectangle(_btnClose.Left - this.Px(10) - refreshW, footerY, refreshW, footerH);

        int scrollH = Math.Max(this.Px(180), footerY - this.Px(14) - nextY);
        _scrollHost.Bounds = new Rectangle(pad, nextY, width, scrollH);

        LayoutScrollCards();
    }

    private void LayoutScrollCards()
    {
        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(320), _scrollHost.ClientSize.Width);

        int ComputeTotal(int w, out int overviewH, out int changesH)
        {
            overviewH = LayoutCardRows(_overviewRows, w);
            changesH = LayoutChangesCard(w);
            return overviewH + cardGap + changesH;
        }

        int totalH = ComputeTotal(cardWidth, out int ovH, out int chH);
        if (totalH > _scrollHost.ClientSize.Height)
        {
            int adjustedW = Math.Max(this.Px(320), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjustedW != cardWidth)
            {
                cardWidth = adjustedW;
                totalH = ComputeTotal(cardWidth, out ovH, out chH);
            }
        }

        _overviewCard.Bounds = new Rectangle(0, 0, cardWidth, ovH);
        _changesCard.Bounds = new Rectangle(0, _overviewCard.Bottom + cardGap, cardWidth, chH);

        if (_changesGrid.Visible)
        {
            GridStyler.Apply(_changesGrid, this);
            GridStyler.ApplyResponsiveColumns(_changesGrid, this, ChangeColumnSpecs);
        }

        _scrollHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutCardRows(List<(Label KeyLabel, Label ValueLabel)> rows, int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(200), cardWidth - inset * 2);

        int keyColW = this.Px(148);
        int colGap = this.Px(14);
        int valueColW = Math.Max(this.Px(120), innerWidth - keyColW - colGap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valFont = Theme.GetFont(ThemeFont.Body, this);
        int rowGap = this.Px(10);

        foreach (var (keyLabel, valueLabel) in rows)
        {
            keyLabel.Font = keyFont;
            valueLabel.Font = valFont;

            int rowH = LeadDialogHelper.MeasureHeight(this, valueLabel.Text, valFont, valueColW, this.Px(22), verticalPadding: 4);
            keyLabel.Bounds = new Rectangle(inset, y + this.Px(2), keyColW, this.Px(20));
            valueLabel.Bounds = new Rectangle(inset + keyColW + colGap, y, valueColW, rowH);
            y += rowH + rowGap;
        }

        return y - rowGap + bottomPad;
    }

    private int LayoutChangesCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int y = this.Px(Theme.Metrics.CardHeader);
        int bottomPad = this.Px(Theme.Metrics.CardBottomInset);
        int innerWidth = Math.Max(this.Px(220), cardWidth - inset * 2);

        _lblNoChanges.Font = Theme.GetFont(ThemeFont.Body, this);

        if (_detail.FieldChanges.Count == 0)
        {
            int msgH = this.Px(76);
            _lblNoChanges.Bounds = new Rectangle(inset, y, innerWidth, msgH);
            _changesGrid.Bounds = Rectangle.Empty;
            return y + msgH + bottomPad;
        }

        int gridH = Math.Clamp(
            this.Px(GridStyler.HeaderHeight) + (_detail.FieldChanges.Count * this.Px(GridStyler.RowHeight)) + this.Px(12),
            this.Px(130),
            this.Px(260));
        _changesGrid.Bounds = new Rectangle(inset, y, innerWidth, gridH);
        _lblNoChanges.Bounds = Rectangle.Empty;
        return y + gridH + bottomPad;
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
            _detail.ActionLabel,
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(padX, padY, _headerCard.Width - padX * 2, this.Px(26)),
            Theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        string subline = $"{_detail.ModuleLabel}  ·  {_detail.TargetDisplay}  ·  {_detail.TimestampDisplay}";
        TextDraw.Draw(
            g,
            subline,
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(padX, padY + this.Px(26), _headerCard.Width - padX * 2, this.Px(20)),
            Theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void ShowStatusBanner(string message, bool isError, bool showRetry)
    {
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Accent, Theme.White, 0.08f);
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextPrimary;
        _lblStatus.Text = message;
        _btnRetry.Visible = showRetry;
        _statusBanner.Visible = true;
        LayoutDialog();
    }

    private void HideStatusBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            LayoutDialog();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}

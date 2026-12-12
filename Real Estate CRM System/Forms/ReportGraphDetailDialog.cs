using RealEstate.desktop.Services;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Reusable modal dialog displaying a compact header, enlarged visualization,
/// full supporting data table with verified CRM origin, and CSV export.
/// </summary>
internal sealed class ReportGraphDetailDialog : Form
{
    private readonly ReportGraphAnalysisResult _analysis;
    private readonly ResponsiveDialogShell _shell;

    private readonly Label _lblHeaderTitle = new();
    private readonly Label _lblHeaderSubtitle = new();
    private readonly Label _lblHeaderMeta = new();

    private readonly CardPanel _chartCard;
    private readonly SalesBarChart _salesChart = new();
    private readonly HorizontalBarChart _horizontalChart = new();
    private readonly DoughnutChart _doughnutChart = new();

    private readonly CardPanel _tableCard;
    private readonly Label _lblDataSource = new();
    private readonly LinkLabel _lnkHowCounted = new();
    private readonly Panel _howCountedPanel = new();
    private readonly Label _lblHowCountedText = new();
    private readonly DataGridView _grid = new();
    private readonly Label _lblTableEmpty = new();
    private GridColumnSpec[] _columnSpecs = [];

    private readonly Label _lblExportStatus = new();
    private readonly SecondaryButton _btnExportCsv;
    private readonly PrimaryButton _btnClose;

    public ReportGraphDetailDialog(ReportGraphAnalysisResult analysis)
    {
        _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));

        Text = analysis.Title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 880, minClientWidthLogical: 600);
        var canvas = _shell.BodyCanvas;

        ConfigureTransparentLabel(_lblHeaderTitle, Theme.BrandNavy);
        _lblHeaderTitle.Text = analysis.Title;

        ConfigureTransparentLabel(_lblHeaderSubtitle, Theme.TextSecondary);
        _lblHeaderSubtitle.Text = analysis.Subtitle;

        string filtersText = !string.IsNullOrWhiteSpace(analysis.CompactFiltersSummary)
            ? analysis.CompactFiltersSummary
            : (string.IsNullOrWhiteSpace(analysis.DateRangeSummary) ? "All Time" : analysis.DateRangeSummary);
        string updatedText = !string.IsNullOrWhiteSpace(analysis.CompactTimestampSummary)
            ? analysis.CompactTimestampSummary
            : "Current snapshot";

        ConfigureTransparentLabel(_lblHeaderMeta, Theme.TextMuted);
        _lblHeaderMeta.Text = $"Filters: {filtersText}   \u2022   Updated {updatedText}";

        _chartCard = new CardPanel
        {
            Title = "Enlarged Visualization",
            Subtitle = analysis.SelectedIndex.HasValue
                ? "Highlighted selection shown in context across the full dataset."
                : "Full view for the active report filters and role scope.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _salesChart.Interactive = false;
        _horizontalChart.Interactive = false;
        _doughnutChart.Interactive = false;
        BindEnlargedChart();
        _chartCard.Controls.AddRange([_salesChart, _horizontalChart, _doughnutChart]);

        _tableCard = new CardPanel
        {
            Title = "Complete Supporting Data",
            Subtitle = analysis.Rows.Count > 0
                ? $"Showing {analysis.Rows.Count} data row(s){(analysis.TotalsRow is not null ? " plus Totals" : string.Empty)}."
                : "Supporting breakdown rows for this visualization.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _lblDataSource.AutoSize = false;
        _lblDataSource.BackColor = Theme.White;
        _lblDataSource.ForeColor = Theme.BrandNavy;
        _lblDataSource.Text = analysis.DataSourceSummary;
        _lblDataSource.Visible = !string.IsNullOrWhiteSpace(analysis.DataSourceSummary);

        _lnkHowCounted.AutoSize = false;
        _lnkHowCounted.BackColor = Theme.White;
        _lnkHowCounted.LinkColor = Theme.BrandBlue;
        _lnkHowCounted.ActiveLinkColor = Theme.BrandNavy;
        _lnkHowCounted.VisitedLinkColor = Theme.BrandBlue;
        _lnkHowCounted.LinkBehavior = LinkBehavior.HoverUnderline;
        _lnkHowCounted.Text = "How is this data counted?";
        _lnkHowCounted.TextAlign = ContentAlignment.MiddleRight;
        _lnkHowCounted.Visible = !string.IsNullOrWhiteSpace(analysis.HowCountedSummary);
        _lnkHowCounted.TabStop = _lnkHowCounted.Visible;
        _lnkHowCounted.LinkClicked += (_, _) =>
        {
            _howCountedPanel.Visible = !_howCountedPanel.Visible;
            _lnkHowCounted.Text = _howCountedPanel.Visible
                ? "Hide calculation note"
                : "How is this data counted?";
            Relayout();
        };

        _howCountedPanel.BackColor = Theme.SurfaceSubtle;
        _howCountedPanel.Visible = false;
        _howCountedPanel.Paint += (_, e) =>
        {
            if (_howCountedPanel.Width <= 2 || _howCountedPanel.Height <= 2)
            {
                return;
            }

            using var borderPen = new Pen(Theme.Divider);
            e.Graphics.DrawRectangle(borderPen, 0, 0, _howCountedPanel.Width - 1, _howCountedPanel.Height - 1);
            using var accentBrush = new SolidBrush(Theme.BrandBlue);
            e.Graphics.FillRectangle(accentBrush, 0, 0, this.Px(3), _howCountedPanel.Height);
        };

        _lblHowCountedText.AutoSize = false;
        _lblHowCountedText.BackColor = Theme.SurfaceSubtle;
        _lblHowCountedText.ForeColor = Theme.TextSecondary;
        _lblHowCountedText.Text = analysis.HowCountedSummary;
        _howCountedPanel.Controls.Add(_lblHowCountedText);

        _grid.ReadOnly = true;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.ScrollBars = ScrollBars.Both;
        _lblTableEmpty.AutoSize = false;
        _lblTableEmpty.TextAlign = ContentAlignment.MiddleCenter;
        _lblTableEmpty.ForeColor = Theme.TextSecondary;
        _lblTableEmpty.BackColor = Theme.White;

        _tableCard.Controls.AddRange([_lblDataSource, _lnkHowCounted, _howCountedPanel, _grid, _lblTableEmpty]);
        BindSupportingTable();

        canvas.Controls.AddRange([_lblHeaderTitle, _lblHeaderSubtitle, _lblHeaderMeta, _chartCard, _tableCard]);

        _lblExportStatus.AutoSize = false;
        _lblExportStatus.AutoEllipsis = true;
        _lblExportStatus.UseMnemonic = false;
        _lblExportStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblExportStatus.ForeColor = Theme.TextSecondary;
        _lblExportStatus.Font = Theme.GetFont(ThemeFont.Small, this);
        _lblExportStatus.Visible = false;

        _btnExportCsv = new SecondaryButton
        {
            Text = "Export Graph CSV",
            TabIndex = 0,
            Enabled = analysis.IsDataAvailable && analysis.Rows.Count > 0,
        };
        _btnExportCsv.Click += OnExportCsvClicked;

        _btnClose = new PrimaryButton
        {
            Text = "Close",
            TabIndex = 1,
        };
        _btnClose.Click += (_, _) => Close();

        _shell.FooterPanel.Controls.AddRange([_lblExportStatus, _btnExportCsv, _btnClose]);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        Relayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (!IsDisposed)
        {
            GridStyler.Apply(_grid, this);
            Relayout();
        }
    }

    private void BindEnlargedChart()
    {
        if (_analysis.ChartKind == ReportChartKind.MonthlyWonBar)
        {
            _salesChart.Visible = true;
            _horizontalChart.Visible = false;
            _doughnutChart.Visible = false;
            var monthly = _analysis.MonthlyBars
                .Select(m => new MonthlySales(m.MonthStart, m.Amount, m.IsMonthToDate))
                .ToList();
            List<int>? dealCounts = _analysis.MonthlyBars.Any(m => m.DealCount.HasValue)
                ? _analysis.MonthlyBars.Select(m => m.DealCount ?? 0).ToList()
                : null;
            _salesChart.SetData(monthly, dealCounts);
            _salesChart.SelectedIndex = _analysis.SelectedIndex ?? -1;
        }
        else if (_analysis.ChartKind == ReportChartKind.Doughnut)
        {
            _salesChart.Visible = false;
            _horizontalChart.Visible = false;
            _doughnutChart.Visible = true;
            var slices = _analysis.HorizontalBars
                .Select(b => new DoughnutSliceItem(
                    b.Label,
                    b.Value,
                    b.ValueText,
                    ReportChartPalette.ResolveColor(b.Accent),
                    b.TooltipText))
                .ToList();
            _doughnutChart.SetData(slices, _analysis.EmptyMessage, "Appointments");
            _doughnutChart.SelectedIndex = _analysis.SelectedIndex ?? -1;
        }
        else
        {
            _salesChart.Visible = false;
            _horizontalChart.Visible = true;
            _doughnutChart.Visible = false;
            var bars = _analysis.HorizontalBars
                .Select(b => new HorizontalBarItem(
                    b.Label,
                    b.Value,
                    b.ValueText,
                    ReportChartPalette.ResolveColor(b.Accent),
                    b.SecondaryText,
                    b.TooltipText,
                    b.GroupLabel,
                    b.Rank))
                .ToList();
            _horizontalChart.SetData(bars, _analysis.EmptyMessage);
            _horizontalChart.SelectedIndex = _analysis.SelectedIndex ?? -1;
        }
    }

    private void BindSupportingTable()
    {
        GridStyler.Apply(_grid, this);
        _grid.Columns.Clear();
        _grid.Rows.Clear();

        float dpiScale = (DeviceDpi > 0 ? DeviceDpi : 96) / 96f;
        var headerFont = _grid.ColumnHeadersDefaultCellStyle.Font ?? Theme.GetFont(ThemeFont.SmallSemibold, this);

        var specs = new List<GridColumnSpec>(_analysis.Columns.Count);
        foreach (var colDef in _analysis.Columns)
        {
            var col = new DataGridViewTextBoxColumn
            {
                Name = colDef.Key,
                HeaderText = colDef.Header,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            };

            if (colDef.RightAlign)
            {
                GridStyler.AlignRight(col);
            }

            _grid.Columns.Add(col);
            int measuredHeaderPx = TextRenderer.MeasureText(
                colDef.Header,
                headerFont,
                Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            int headerLogicalMin = (int)Math.Ceiling(measuredHeaderPx / dpiScale) + 26;
            int minLogicalWidth = Math.Max(colDef.RightAlign ? 96 : 132, headerLogicalMin);
            specs.Add(new GridColumnSpec(colDef.Key, minLogicalWidth, colDef.RightAlign ? 100f : 150f));
        }

        _columnSpecs = specs.ToArray();

        foreach (var row in _analysis.Rows)
        {
            _grid.Rows.Add(row.Cast<object>().ToArray());
        }

        if (_analysis.TotalsRow is not null && _analysis.Rows.Count > 0)
        {
            int totalsRowIdx = _grid.Rows.Add(_analysis.TotalsRow.Cast<object>().ToArray());
            var totalsRow = _grid.Rows[totalsRowIdx];
            totalsRow.DefaultCellStyle.BackColor = Theme.GridHeaderBg;
            totalsRow.DefaultCellStyle.Font = Theme.GetFont(ThemeFont.TableSemibold, this);
            totalsRow.DefaultCellStyle.ForeColor = Theme.BrandNavy;
        }

        if (_grid.Rows.Count == 0)
        {
            _lblTableEmpty.Font = Theme.GetFont(ThemeFont.Body, this);
            _lblTableEmpty.Text = _analysis.EmptyMessage;
            _lblTableEmpty.Visible = true;
            _grid.Visible = false;
        }
        else
        {
            _lblTableEmpty.Visible = false;
            _grid.Visible = true;
            GridStyler.ApplyResponsiveColumns(_grid, this, _columnSpecs);

            if (_analysis.SelectedIndex is int idx && idx >= 0 && idx < _analysis.Rows.Count)
            {
                _grid.ClearSelection();
                _grid.Rows[idx].Selected = true;
                try
                {
                    _grid.FirstDisplayedScrollingRowIndex = idx;
                }
                catch (InvalidOperationException)
                {
                }
            }
            else
            {
                _grid.ClearSelection();
            }
        }
    }

    private void Relayout()
    {
        int footerH = this.Px(58);
        _shell.ApplyLayout(
            canvasWidth => LayoutBodyAtWidth(canvasWidth),
            footerH,
            footerWidth => LayoutFooterAtWidth(footerWidth, footerH));
    }

    private int LayoutBodyAtWidth(int canvasWidth)
    {
        int outerPad = this.Px(18);
        int gap = this.Px(14);
        int cardW = Math.Max(this.Px(320), canvasWidth - outerPad * 2);
        int y = outerPad;

        // 1. Compact Graph Header (Title, concise subtitle, compact filter + updated context)
        _lblHeaderTitle.Font = Theme.GetFont(ThemeFont.PageTitle, this);
        int titleH = MeasureWrappedHeight(_lblHeaderTitle.Text, _lblHeaderTitle.Font, cardW);
        _lblHeaderTitle.SetBounds(outerPad, y, cardW, titleH);
        y += titleH + this.Px(2);

        if (!string.IsNullOrWhiteSpace(_lblHeaderSubtitle.Text))
        {
            _lblHeaderSubtitle.Visible = true;
            _lblHeaderSubtitle.Font = Theme.GetFont(ThemeFont.Body, this);
            int subH = MeasureWrappedHeight(_lblHeaderSubtitle.Text, _lblHeaderSubtitle.Font, cardW);
            _lblHeaderSubtitle.SetBounds(outerPad, y, cardW, subH);
            y += subH + this.Px(4);
        }
        else
        {
            _lblHeaderSubtitle.Visible = false;
        }

        _lblHeaderMeta.Font = Theme.GetFont(ThemeFont.Small, this);
        int metaH = MeasureWrappedHeight(_lblHeaderMeta.Text, _lblHeaderMeta.Font, cardW);
        _lblHeaderMeta.SetBounds(outerPad, y, cardW, metaH);
        y += metaH + gap;

        // 2. Enlarged chart card
        int chartHeaderH = this.Px(Theme.Metrics.CardHeader);
        int chartContentH = _analysis.ChartKind switch
        {
            ReportChartKind.MonthlyWonBar => this.Px(310),
            ReportChartKind.Doughnut => Math.Max(this.Px(260), _doughnutChart.NaturalHeight + this.Px(16)),
            _ => Math.Max(this.Px(220), _horizontalChart.NaturalHeight + this.Px(8)),
        };
        int chartCardH = chartHeaderH + chartContentH + this.Px(Theme.Metrics.CardBottomInset);
        _chartCard.SetBounds(outerPad, y, cardW, chartCardH);
        var chartRect = _chartCard.DisplayRectangle;
        _salesChart.Bounds = chartRect;
        _horizontalChart.Bounds = chartRect;
        _doughnutChart.Bounds = chartRect;
        y += chartCardH + gap;

        // 3. Full Supporting Data table card (with CRM Source + optional collapsible note)
        int tableInset = this.Px(Theme.Metrics.CardInset);
        int tableHeaderTop = this.Px(Theme.Metrics.CardHeader);
        int tableInnerW = Math.Max(this.Px(220), cardW - tableInset * 2);
        int tableY = tableHeaderTop;

        bool hasSource = _lblDataSource.Visible;
        bool hasHowToggle = _lnkHowCounted.Visible;

        if (hasSource || hasHowToggle)
        {
            var sourceFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
            var linkFont = Theme.GetFont(ThemeFont.Small, this);
            _lblDataSource.Font = sourceFont;
            _lnkHowCounted.Font = linkFont;

            int sourceSingleW = hasSource
                ? TextRenderer.MeasureText(
                    _lblDataSource.Text,
                    sourceFont,
                    Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width
                : 0;
            int linkSingleW = hasHowToggle
                ? TextRenderer.MeasureText(
                    _lnkHowCounted.Text,
                    linkFont,
                    Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + this.Px(6)
                : 0;

            if (hasSource && hasHowToggle && sourceSingleW + this.Px(12) + linkSingleW <= tableInnerW)
            {
                int rowH = Math.Max(
                    MeasureWrappedHeight(_lblDataSource.Text, sourceFont, tableInnerW),
                    this.Px(20));
                _lblDataSource.SetBounds(tableInset, tableY, tableInnerW - linkSingleW - this.Px(12), rowH);
                _lnkHowCounted.TextAlign = ContentAlignment.MiddleRight;
                _lnkHowCounted.SetBounds(tableInset + tableInnerW - linkSingleW, tableY, linkSingleW, rowH);
                tableY += rowH + this.Px(6);
            }
            else
            {
                if (hasSource)
                {
                    int srcH = MeasureWrappedHeight(_lblDataSource.Text, sourceFont, tableInnerW);
                    _lblDataSource.SetBounds(tableInset, tableY, tableInnerW, srcH);
                    tableY += srcH + this.Px(4);
                }

                if (hasHowToggle)
                {
                    int linkW = Math.Min(tableInnerW, linkSingleW);
                    int linkH = this.Px(20);
                    _lnkHowCounted.TextAlign = ContentAlignment.MiddleLeft;
                    _lnkHowCounted.SetBounds(tableInset, tableY, linkW, linkH);
                    tableY += linkH + this.Px(6);
                }
            }
        }

        if (_howCountedPanel.Visible && hasHowToggle)
        {
            var noteFont = Theme.GetFont(ThemeFont.Small, this);
            _lblHowCountedText.Font = noteFont;
            int padLeft = this.Px(12);
            int padRight = this.Px(10);
            int padY = this.Px(8);
            int noteTextW = Math.Max(this.Px(160), tableInnerW - padLeft - padRight);
            int noteH = MeasureWrappedHeight(_lblHowCountedText.Text, noteFont, noteTextW);
            _lblHowCountedText.SetBounds(padLeft, padY, noteTextW, noteH);

            int panelH = noteH + padY * 2;
            _howCountedPanel.SetBounds(tableInset, tableY, tableInnerW, panelH);
            tableY += panelH + this.Px(8);
        }

        if (hasSource || hasHowToggle)
        {
            tableY += this.Px(2);
        }

        int gridContentH;
        if (_grid.Rows.Count == 0)
        {
            gridContentH = this.Px(120);
        }
        else
        {
            int rawTableH = this.Px(GridStyler.HeaderHeight) + (_grid.Rows.Count * this.Px(GridStyler.RowHeight)) + this.Px(22);
            gridContentH = Math.Clamp(rawTableH, this.Px(160), this.Px(380));
        }

        int tableCardH = tableY + gridContentH + this.Px(Theme.Metrics.CardBottomInset);
        _tableCard.SetBounds(outerPad, y, cardW, tableCardH);
        _grid.SetBounds(tableInset, tableY, tableInnerW, gridContentH);
        _lblTableEmpty.SetBounds(tableInset, tableY, tableInnerW, gridContentH);
        if (_grid.Visible && _columnSpecs.Length > 0)
        {
            GridStyler.ApplyResponsiveColumns(_grid, this, _columnSpecs);
        }

        y += tableCardH + outerPad;
        return y;
    }

    private void LayoutFooterAtWidth(int footerWidth, int footerHeight)
    {
        int padX = this.Px(18);
        int btnH = this.Px(36);
        int btnY = (footerHeight - btnH) / 2;
        int gap = this.Px(10);

        int closeW = GridStyler.MeasureButtonWidth(this, _btnClose, 104);
        int exportW = GridStyler.MeasureButtonWidth(this, _btnExportCsv, 168);

        _btnClose.SetBounds(footerWidth - padX - closeW, btnY, closeW, btnH);
        _btnExportCsv.SetBounds(_btnClose.Left - gap - exportW, btnY, exportW, btnH);

        int statusW = Math.Max(0, _btnExportCsv.Left - padX - gap);
        _lblExportStatus.SetBounds(padX, btnY, statusW, btnH);
    }

    private void OnExportCsvClicked(object? sender, EventArgs e)
    {
        if (!_analysis.IsDataAvailable || _analysis.Rows.Count == 0)
        {
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = "csv",
            FileName = $"{Path.GetFileNameWithoutExtension(_analysis.DefaultCsvFileName)}_{DateTime.Now:yyyyMMdd_HHmm}.csv",
            Title = $"Export {_analysis.Title} CSV",
        };

        if (sfd.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            string csv = ReportGraphAnalytics.BuildCsv(_analysis, DateTime.UtcNow);
            File.WriteAllText(sfd.FileName, csv, CsvExportWriter.Utf8BomEncoding);
            _lblExportStatus.ForeColor = Theme.PositiveDelta;
            _lblExportStatus.Text = $"Exported {_analysis.Rows.Count} data row(s) to CSV.";
            _lblExportStatus.Visible = true;
        }
        catch (Exception)
        {
            _lblExportStatus.ForeColor = Theme.NegativeDelta;
            _lblExportStatus.Text = "Unable to export the graph CSV to the selected file location.";
            _lblExportStatus.Visible = true;
        }
    }

    private static void ConfigureTransparentLabel(Label label, Color foreColor)
    {
        label.AutoSize = false;
        label.BackColor = Color.Transparent;
        label.ForeColor = foreColor;
    }

    private int MeasureWrappedHeight(string text, Font font, int width)
    {
        if (string.IsNullOrEmpty(text))
        {
            return this.Px(18);
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(this.Px(100), width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        return Math.Max(this.Px(18), measured.Height + this.Px(2));
    }
}

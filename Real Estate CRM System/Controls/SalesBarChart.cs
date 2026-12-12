using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Self-painted vertical column chart for monthly Won revenue (6–12 months).
/// Features clean Y-axis Philippine Peso scale ticks, highlighted current month (MTD),
/// smart non-overlapping labels, and hover callouts with exact currency &amp; deal counts.
/// </summary>
public sealed class SalesBarChart : Control
{
    private readonly List<Rectangle> _hitAreas = [];
    private IReadOnlyList<MonthlySales> _data = [];
    private IReadOnlyList<int>? _dealCounts;
    private int _hoverIndex = -1;
    private bool _interactive;
    private int _selectedIndex = -1;

    public event EventHandler<int?>? ChartClicked;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Interactive
    {
        get => _interactive;
        set
        {
            if (_interactive == value)
            {
                return;
            }

            _interactive = value;
            TabStop = value;
            Cursor = value ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value)
            {
                return;
            }

            _selectedIndex = value;
            Invalidate();
        }
    }

    public SalesBarChart()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.Chart;
        UpdateAccessibility();
    }

    public void SetData(IReadOnlyList<MonthlySales>? data) => SetData(data, null);

    public void SetData(IReadOnlyList<MonthlySales>? data, IReadOnlyList<int>? dealCounts)
    {
        _data = data ?? [];
        _dealCounts = dealCounts;
        _hoverIndex = -1;
        if (_selectedIndex >= _data.Count)
        {
            _selectedIndex = -1;
        }

        UpdateAccessibility();
        Invalidate();
    }

    private void UpdateAccessibility()
    {
        if (_data.Count == 0)
        {
            AccessibleName = "Monthly won revenue chart, no data";
            AccessibleDescription = null;
            return;
        }

        var highest = _data.MaxBy(d => d.Amount)!;
        AccessibleName =
            $"Closed won revenue across {_data.Count} months, {Formatters.MonthLong(highest.Month)} highest at {Formatters.CompactCurrency(highest.Amount)}";
        AccessibleDescription = string.Join(", ", _data.Select(d =>
            $"{Formatters.MonthLong(d.Month)}{(d.IsMonthToDate ? " (month-to-date)" : string.Empty)}: {Formatters.Currency(d.Amount)}"));
    }

    protected override bool IsInputKey(Keys keyData) =>
        _interactive && (keyData == Keys.Enter || keyData == Keys.Space)
            ? true
            : base.IsInputKey(keyData);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = _hitAreas.FindIndex(r => r.Contains(e.Location));
        if (index != _hoverIndex)
        {
            _hoverIndex = index;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!_interactive || e.Button != MouseButtons.Left)
        {
            return;
        }

        int index = _hitAreas.FindIndex(r => r.Contains(e.Location));
        ChartClicked?.Invoke(this, index >= 0 ? index : null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_interactive && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            int? activeIndex = _selectedIndex >= 0 && _selectedIndex < _data.Count
                ? _selectedIndex
                : (_hoverIndex >= 0 && _hoverIndex < _data.Count ? _hoverIndex : null);
            ChartClicked?.Invoke(this, activeIndex);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_interactive) Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        if (_interactive) Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        GraphicsQuality.Apply(g);
        _hitAreas.Clear();

        var small = Theme.GetFont(ThemeFont.Small, this);
        var smallSemibold = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var micro = Theme.GetFont(ThemeFont.Micro, this);

        if (_data.Count == 0)
        {
            TextDraw.Draw(g, "No sales data available", small, ClientRectangle, Theme.TextSecondary, TextDraw.CenterMiddle);
            if (_interactive && Focused)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
            }
            return;
        }

        // Top summary row: total revenue + month-over-month delta
        decimal total = _data.Sum(d => d.Amount);
        string totalHeadline = Formatters.Currency(total);
        if (TextDraw.Measure(g, totalHeadline, Theme.GetFont(ThemeFont.ChartHeadline, this)).Width > Width * 0.65f)
        {
            totalHeadline = Formatters.CompactCurrency(total);
        }

        TextDraw.Draw(
            g,
            totalHeadline,
            Theme.GetFont(ThemeFont.ChartHeadline, this),
            new Rectangle(0, 0, Width, this.Px(32)),
            Theme.TextPrimary,
            UiAlignment.GetTextDrawFlags(UiValueKind.Numeric));

        if (_data.Count > 1 && _data[^2].Amount > 0)
        {
            decimal change = (_data[^1].Amount - _data[^2].Amount) / _data[^2].Amount;
            bool up = change >= 0;
            Color color = up ? Theme.PositiveDelta : Theme.NegativeDelta;
            int lineTop = this.Px(34);
            int lineHeight = this.Px(18);

            string arrow = up ? "\u25B2" : "\u25BC";
            var arrowFont = Theme.GetFont(ThemeFont.DeltaSymbol, this);
            var arrowSize = TextDraw.Measure(g, arrow, arrowFont);
            string percent = Formatters.Percent(Math.Abs(change));
            var percentSize = TextDraw.Measure(g, percent, smallSemibold);
            var suffixSize = TextDraw.Measure(g, "vs last month", small);

            int totalDeltaWidth = arrowSize.Width + this.Px(4) + percentSize.Width + this.Px(5) + suffixSize.Width;
            int dx = Math.Max(0, Width - totalDeltaWidth);

            TextDraw.Draw(g, arrow, arrowFont, new Rectangle(dx, lineTop, arrowSize.Width, lineHeight), color);
            dx += arrowSize.Width + this.Px(4);

            TextDraw.Draw(g, percent, smallSemibold, new Rectangle(dx, lineTop, percentSize.Width, lineHeight), color);
            dx += percentSize.Width + this.Px(5);

            TextDraw.Draw(g, "vs last month", small, new Rectangle(dx, lineTop, Math.Max(0, Width - dx), lineHeight), Theme.TextSecondary);
        }

        var current = _data[^1];
        string? note = current.IsMonthToDate ? $"{Formatters.MonthShort(current.Month)} {current.Month.Year} is month-to-date (MTD)" : null;
        int noteHeight = note is null ? 0 : this.Px(20);
        int labelHeight = this.Px(24);
        int top = this.Px(74);
        int bottom = Height - noteHeight - labelHeight - this.Px(4);

        if (note is not null)
        {
            TextDraw.Draw(g, note, small, new Rectangle(0, Height - noteHeight, Width, noteHeight), Theme.TextSecondary);
        }

        if (bottom - top < this.Px(48))
        {
            if (_interactive && Focused)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
            }
            return;
        }

        decimal rawMax = _data.Max(d => d.Amount);
        decimal scaleMax = rawMax > 0m ? rawMax * 1.15m : 100m;

        // Measure left Y-axis tick width
        string topTick = rawMax > 0m ? Formatters.CompactCurrency(scaleMax) : Formatters.Currency(0m);
        string midTick = rawMax > 0m ? Formatters.CompactCurrency(scaleMax * 0.5m) : string.Empty;
        string zeroTick = Formatters.Currency(0m);
        int topTickW = TextDraw.Measure(g, topTick, micro).Width;
        int midTickW = string.IsNullOrEmpty(midTick) ? 0 : TextDraw.Measure(g, midTick, micro).Width;
        int zeroTickW = TextDraw.Measure(g, zeroTick, micro).Width;
        int yAxisW = Math.Max(
            this.Px(46),
            Math.Max(topTickW, Math.Max(midTickW, zeroTickW)) + this.Px(10));

        int plotLeft = yAxisW + this.Px(4);
        int plotRight = Width - this.Px(2);
        int plotWidth = Math.Max(this.Px(60), plotRight - plotLeft);
        int plotHeight = bottom - top;

        using (var gridPen = new Pen(Theme.Divider) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
        using (var basePen = new Pen(Theme.Border))
        {
            // Grid lines + Y-axis labels at 100%, 50%, 0%
            g.DrawLine(gridPen, plotLeft, top, plotRight, top);
            TextDraw.Draw(g, topTick, micro, new Rectangle(0, top - this.Px(8), yAxisW, this.Px(16)), Theme.TextMuted, TextDraw.RightMiddle);

            int midY = top + plotHeight / 2;
            g.DrawLine(gridPen, plotLeft, midY, plotRight, midY);
            if (!string.IsNullOrEmpty(midTick))
            {
                TextDraw.Draw(g, midTick, micro, new Rectangle(0, midY - this.Px(8), yAxisW, this.Px(16)), Theme.TextMuted, TextDraw.RightMiddle);
            }

            g.DrawLine(basePen, plotLeft, bottom, plotRight, bottom);
            TextDraw.Draw(g, zeroTick, micro, new Rectangle(0, bottom - this.Px(8), yAxisW, this.Px(16)), Theme.TextMuted, TextDraw.RightMiddle);
        }

        float slot = plotWidth / (float)_data.Count;
        int barWidth = Math.Max(this.Px(10), Math.Min(this.Px(34), (int)(slot * 0.54f)));
        float radius = this.PxF(4);
        var barTops = new int[_data.Count];

        int peakIndex = -1;
        if (rawMax > 0m)
        {
            for (int i = 0; i < _data.Count; i++)
            {
                if (_data[i].Amount == rawMax)
                {
                    peakIndex = i;
                }
            }
        }

        bool denseLabels = _data.Count > 8 || slot < this.Px(46);
        int lastTopValRight = int.MinValue;
        int lastXLabelRight = int.MinValue;

        for (int i = 0; i < _data.Count; i++)
        {
            var point = _data[i];
            bool isCurrent = i == _data.Count - 1;
            bool hovered = i == _hoverIndex;
            bool selected = i == _selectedIndex;
            int slotLeft = plotLeft + (int)Math.Round(slot * i);
            int slotRight = plotLeft + (int)Math.Round(slot * (i + 1));
            int slotWidth = Math.Max(1, slotRight - slotLeft);
            int barHeight = rawMax <= 0m ? 0 : (int)Math.Round(plotHeight * (double)(point.Amount / scaleMax));
            if (point.Amount > 0m && barHeight < this.Px(3))
            {
                barHeight = this.Px(3);
            }

            float barLeft = slotLeft + (slotWidth - barWidth) / 2f;
            barTops[i] = bottom - barHeight;

            var hitArea = new Rectangle(slotLeft, top - this.Px(18), slotWidth, plotHeight + this.Px(18) + labelHeight);
            _hitAreas.Add(hitArea);

            if (selected)
            {
                var selectBg = new RectangleF(slotLeft + this.Px(2), top - this.Px(2), Math.Max(4f, slotWidth - this.Px(4)), plotHeight + this.Px(2));
                Shapes.FillRounded(g, selectBg, this.PxF(Theme.Radius.Small), Theme.SkyTint);
            }
            else if (_interactive && hovered)
            {
                var hoverBg = new RectangleF(slotLeft + this.Px(2), top - this.Px(2), Math.Max(4f, slotWidth - this.Px(4)), plotHeight + this.Px(2));
                Shapes.FillRounded(g, hoverBg, this.PxF(Theme.Radius.Small), Theme.SurfaceSubtle);
            }

            if (barHeight > 0)
            {
                Color fill = isCurrent || selected
                    ? (hovered ? Theme.AccentBarHover : Theme.BrandBlue)
                    : (hovered ? Theme.SidebarAccentBar : Theme.ChartBar);
                using var brush = new SolidBrush(fill);
                using var path = Shapes.RoundedRect(new RectangleF(barLeft, bottom - barHeight, barWidth, barHeight), radius);
                g.FillPath(brush, path);
                float square = Math.Min(radius, barHeight);
                g.FillRectangle(brush, barLeft, bottom - square, barWidth, square);

                if (selected)
                {
                    using var outlinePen = new Pen(Theme.BrandNavy, this.PxF(1.5f));
                    g.DrawPath(outlinePen, path);
                }
            }

            bool priorityTopValue = isCurrent || selected || hovered || i == peakIndex;
            bool showTopValue = !denseLabels || priorityTopValue;
            if (showTopValue)
            {
                string barValText = Formatters.CompactCurrency(point.Amount);
                var valFont = isCurrent || selected ? smallSemibold : micro;
                int valW = Math.Min(plotWidth, Math.Max(slotWidth + this.Px(8), TextDraw.Measure(g, barValText, valFont).Width + this.Px(6)));
                int valX = Math.Clamp(slotLeft + (slotWidth - valW) / 2, plotLeft, Math.Max(plotLeft, plotRight - valW));
                if (priorityTopValue || valX >= lastTopValRight + this.Px(4))
                {
                    int valY = Math.Max(top - this.Px(20), bottom - barHeight - this.Px(19));
                    TextDraw.Draw(
                        g,
                        barValText,
                        valFont,
                        new Rectangle(valX, valY, valW, this.Px(16)),
                        isCurrent || selected ? Theme.BrandNavy : Theme.TextSecondary,
                        TextDraw.CenterMiddleEllipsis);
                    lastTopValRight = valX + valW;
                }
            }

            string xLabel = isCurrent && point.IsMonthToDate && slotWidth >= this.Px(64)
                ? $"{Formatters.MonthShort(point.Month)} (MTD)"
                : Formatters.MonthShort(point.Month);
            var labelFont = isCurrent || selected ? smallSemibold : small;
            int labelWidth = Math.Min(plotWidth, TextDraw.Measure(g, xLabel, labelFont).Width + this.Px(4));
            int labelLeft = Math.Clamp(slotLeft + (slotWidth - labelWidth) / 2, plotLeft, Math.Max(plotLeft, Width - labelWidth));
            if (isCurrent || labelLeft >= lastXLabelRight + this.Px(4))
            {
                TextDraw.Draw(
                    g,
                    xLabel,
                    labelFont,
                    new Rectangle(labelLeft, bottom + this.Px(5), labelWidth, this.Px(18)),
                    isCurrent || selected ? Theme.BrandNavy : Theme.TextSecondary,
                    TextDraw.CenterMiddleEllipsis);
                lastXLabelRight = labelLeft + labelWidth;
            }
        }

        if (_hoverIndex >= 0 && _hoverIndex < _data.Count)
        {
            PaintCallout(g, _data[_hoverIndex], _hoverIndex, plotLeft, slot, barTops[_hoverIndex], smallSemibold);
        }

        if (_interactive && Focused)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
        }
    }

    private void PaintCallout(Graphics g, MonthlySales point, int index, int plotLeft, float slot, int barTop, Font font)
    {
        int? dealCount = _dealCounts is not null && index >= 0 && index < _dealCounts.Count
            ? _dealCounts[index]
            : null;
        string dealSuffix = dealCount.HasValue
            ? $"  •  {dealCount.Value:N0} {(dealCount.Value == 1 ? "deal" : "deals")}"
            : string.Empty;

        string text = $"{Formatters.MonthLong(point.Month)} {point.Month.Year}" +
                      $"{(point.IsMonthToDate ? " (MTD)" : string.Empty)}: {Formatters.Currency(point.Amount)}{dealSuffix}";
        var size = TextDraw.Measure(g, text, font);
        int width = Math.Min(Width - this.Px(8), size.Width + this.Px(20));
        int height = this.Px(28);
        int centerX = plotLeft + (int)(slot * index + slot / 2);
        int x = Math.Clamp(centerX - width / 2, this.Px(2), Math.Max(this.Px(2), Width - width - this.Px(2)));
        int y = Math.Max(this.Px(2), barTop - this.Px(26) - height);
        var bounds = new Rectangle(x, y, width, height);

        float radius = this.PxF(Theme.Radius.Control);
        Shapes.FillRounded(g, bounds, radius, Theme.White);
        using (var path = Shapes.RoundedRect(new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1f, bounds.Height - 1f), radius))
        using (var pen = new Pen(Theme.Border))
        {
            g.DrawPath(pen, path);
        }

        TextDraw.Draw(g, text, font, bounds, Theme.TextPrimary, TextDraw.CenterMiddleEllipsis);
    }
}

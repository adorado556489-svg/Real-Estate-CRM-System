using System.ComponentModel;
using System.Drawing.Drawing2D;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Data slice for <see cref="DoughnutChart"/>.
/// </summary>
internal sealed record DoughnutSliceItem(
    string Label,
    decimal Value,
    string ValueText,
    Color SliceColor,
    string? TooltipText = null);

/// <summary>
/// Self-painted responsive GDI+ doughnut chart with centered total metric,
/// synchronized status legend (names, counts, and percentage shares), and hover callout.
/// </summary>
internal sealed class DoughnutChart : Control
{
    private readonly List<Rectangle> _legendHitAreas = [];
    private readonly List<(float StartDeg, float SweepDeg)> _sliceAngles = [];
    private RectangleF _ringBounds;
    private float _innerRadius;
    private float _outerRadius;

    private List<DoughnutSliceItem> _items = [];
    private string _emptyText = "No data available for the selected filters.";
    private string _centerCaption = "Total";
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

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string CenterCaption
    {
        get => _centerCaption;
        set
        {
            string next = string.IsNullOrWhiteSpace(value) ? "Total" : value.Trim();
            if (string.Equals(_centerCaption, next, StringComparison.Ordinal))
            {
                return;
            }

            _centerCaption = next;
            Invalidate();
        }
    }

    public DoughnutChart()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.Chart;
    }

    public int NaturalHeight
    {
        get
        {
            if (_items.Count == 0)
            {
                return this.Px(180);
            }

            int legendH = _items.Count * this.Px(28) + this.Px(16);
            return Math.Max(this.Px(210), Math.Min(this.Px(270), legendH + this.Px(16)));
        }
    }

    public void SetData(IEnumerable<DoughnutSliceItem>? items, string? emptyText = null, string? centerCaption = null)
    {
        _items = items?.ToList() ?? [];
        if (!string.IsNullOrWhiteSpace(emptyText))
        {
            _emptyText = emptyText.Trim();
        }

        if (!string.IsNullOrWhiteSpace(centerCaption))
        {
            _centerCaption = centerCaption.Trim();
        }

        _hoverIndex = -1;
        if (_selectedIndex >= _items.Count)
        {
            _selectedIndex = -1;
        }

        AccessibleName = _items.Count == 0
            ? $"Doughnut chart, {_emptyText}"
            : string.Join(", ", _items.Select(i => $"{i.Label}: {i.ValueText}"));
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        _interactive && (keyData == Keys.Enter || keyData == Keys.Space)
            ? true
            : base.IsInputKey(keyData);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitTest(e.Location);
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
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

        int idx = HitTest(e.Location);
        ChartClicked?.Invoke(this, idx >= 0 ? idx : null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_interactive && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            int? activeIndex = _selectedIndex >= 0 && _selectedIndex < _items.Count
                ? _selectedIndex
                : (_hoverIndex >= 0 && _hoverIndex < _items.Count ? _hoverIndex : null);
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
        _legendHitAreas.Clear();
        _sliceAngles.Clear();

        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var smallSemibold = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var bodySemibold = Theme.GetFont(ThemeFont.BodySemibold, this);
        var centerNumFont = Theme.GetFont(ThemeFont.KpiValue, this);
        var microFont = Theme.GetFont(ThemeFont.Micro, this);

        if (_items.Count == 0)
        {
            TextDraw.Draw(g, _emptyText, smallFont, ClientRectangle, Theme.TextSecondary, TextDraw.CenterMiddle);
            if (_interactive && Focused)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
            }
            return;
        }

        int pad = this.Px(6);
        bool sideBySide = Width >= this.Px(330);
        int diameter;
        int legendX;
        int legendY;
        int legendW;

        if (sideBySide)
        {
            int maxRingByW = (int)(Width * 0.45f);
            int maxRingByH = Height - pad * 2;
            diameter = Math.Clamp(Math.Min(maxRingByW, maxRingByH), this.Px(112), this.Px(204));
            int ringX = pad + Math.Max(0, (maxRingByW - diameter) / 2);
            int ringY = pad + Math.Max(0, (Height - pad * 2 - diameter) / 2);
            _ringBounds = new RectangleF(ringX, ringY, diameter, diameter);

            legendX = Math.Max((int)Math.Ceiling(_ringBounds.Right) + this.Px(16), (int)(Width * 0.47f));
            legendW = Math.Max(this.Px(120), Width - legendX - pad);
            int rowH = this.Px(28);
            int totalLegendH = _items.Count * rowH;
            legendY = Math.Max(pad, (Height - totalLegendH) / 2);
        }
        else
        {
            int rowH = this.Px(26);
            int legendH = _items.Count * rowH;
            int availRingH = Math.Max(this.Px(96), Height - legendH - pad * 3);
            diameter = Math.Clamp(Math.Min(Width - pad * 2, availRingH), this.Px(96), this.Px(170));
            _ringBounds = new RectangleF((Width - diameter) / 2f, pad, diameter, diameter);
            legendX = pad;
            legendW = Math.Max(this.Px(120), Width - pad * 2);
            legendY = (int)_ringBounds.Bottom + this.Px(10);
        }

        float thickness = Math.Max(this.PxF(18f), _ringBounds.Width * 0.24f);
        _outerRadius = _ringBounds.Width / 2f;
        _innerRadius = Math.Max(this.PxF(18f), _outerRadius - thickness);
        float centerX = _ringBounds.X + _outerRadius;
        float centerY = _ringBounds.Y + _outerRadius;

        decimal totalValue = _items.Sum(i => Math.Max(0m, i.Value));
        if (totalValue <= 0m)
        {
            // Draw muted placeholder ring when all counts are 0 so status legend stays honest and readable.
            using var ringPen = new Pen(Theme.Divider, thickness);
            var placeholderRect = new RectangleF(
                _ringBounds.X + thickness / 2f,
                _ringBounds.Y + thickness / 2f,
                _ringBounds.Width - thickness,
                _ringBounds.Height - thickness);
            g.DrawEllipse(ringPen, placeholderRect);
            for (int i = 0; i < _items.Count; i++)
            {
                _sliceAngles.Add((0f, 0f));
            }
        }
        else
        {
            int nonZeroCount = _items.Count(i => i.Value > 0m);
            float gapDeg = nonZeroCount > 1 ? 2.2f : 0f;
            float totalGapDeg = nonZeroCount * gapDeg;
            float usableDeg = Math.Max(1f, 360f - totalGapDeg);
            float currentAngle = -90f;

            for (int i = 0; i < _items.Count; i++)
            {
                decimal val = Math.Max(0m, _items[i].Value);
                if (val <= 0m)
                {
                    _sliceAngles.Add((currentAngle, 0f));
                    continue;
                }

                float sweep = (float)(val / totalValue) * usableDeg;
                float clampedSweep = Math.Max(1.2f, sweep);
                _sliceAngles.Add((currentAngle, clampedSweep));

                bool highlighted = i == _hoverIndex || i == _selectedIndex;
                float expand = highlighted ? this.PxF(3.5f) : 0f;
                float sliceOuter = _outerRadius + expand;
                float sliceInner = Math.Max(this.PxF(12f), _innerRadius - (highlighted ? this.PxF(1f) : 0f));

                Color color = highlighted
                    ? Theme.Blend(_items[i].SliceColor, Theme.BrandNavy, 0.14f)
                    : _items[i].SliceColor;

                DrawRingSegment(g, centerX, centerY, sliceInner, sliceOuter, currentAngle, clampedSweep, color);
                currentAngle += sweep + gapDeg;
            }
        }

        // Center total counter + caption (step down metric font if inner diameter is narrow)
        int innerDiam = Math.Max(this.Px(36), (int)(_innerRadius * 1.85f));
        string totalText = totalValue.ToString("N0", Formatters.Culture);
        Font pickedNumFont = centerNumFont;
        foreach (var role in new[] { ThemeFont.KpiValue, ThemeFont.ChartHeadline, ThemeFont.CardTitle, ThemeFont.BodySemibold, ThemeFont.SmallSemibold })
        {
            var candidate = Theme.GetFont(role, this);
            var sz = TextDraw.Measure(g, totalText, candidate);
            if (sz.Width <= innerDiam - this.Px(6) && sz.Height + this.Px(18) <= innerDiam)
            {
                pickedNumFont = candidate;
                break;
            }

            pickedNumFont = candidate;
        }

        int numH = Math.Max(this.Px(20), TextDraw.Measure(g, totalText, pickedNumFont).Height + this.Px(2));
        int capH = Math.Max(this.Px(14), TextDraw.Measure(g, _centerCaption, microFont).Height + this.Px(2));
        int groupH = numH + capH;
        int groupTop = (int)(centerY - groupH / 2f);
        int textW = Math.Max(this.Px(24), innerDiam - this.Px(4));
        int textLeft = (int)(centerX - textW / 2f);
        var centerTextRect = new Rectangle(textLeft, groupTop, textW, numH);
        var centerCapRect = new Rectangle(textLeft, groupTop + numH, textW, capH);

        TextDraw.Draw(g, totalText, pickedNumFont, centerTextRect, Theme.TextPrimary, TextDraw.CenterMiddleEllipsis);
        TextDraw.Draw(g, _centerCaption, microFont, centerCapRect, Theme.TextSecondary, TextDraw.CenterMiddleEllipsis);

        // Legend rows with status dot, name, count, and share %
        int legendRowH = sideBySide ? this.Px(28) : this.Px(26);
        int dotSize = this.Px(9);
        for (int i = 0; i < _items.Count; i++)
        {
            int ry = legendY + i * legendRowH;
            if (ry + legendRowH > Height + this.Px(2))
            {
                _legendHitAreas.Add(Rectangle.Empty);
                continue;
            }

            var item = _items[i];
            var rowRect = new Rectangle(legendX, ry, legendW, legendRowH - this.Px(2));
            _legendHitAreas.Add(rowRect);

            bool highlighted = i == _hoverIndex || i == _selectedIndex;
            if (i == _selectedIndex)
            {
                Shapes.FillRounded(g, rowRect, this.PxF(Theme.Radius.Small), Theme.SkyTint);
            }
            else if (i == _hoverIndex)
            {
                Shapes.FillRounded(g, rowRect, this.PxF(Theme.Radius.Small), Theme.SurfaceSubtle);
            }

            int dotX = rowRect.X + this.Px(6);
            float dotY = rowRect.Y + (rowRect.Height - dotSize) / 2f;
            using (var dotBrush = new SolidBrush(item.SliceColor))
            {
                g.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
            }

            decimal pct = totalValue > 0m
                ? decimal.Round(Math.Max(0m, item.Value) * 100m / totalValue, 1, MidpointRounding.AwayFromZero)
                : 0m;
            string shareSuffix = $"  •  {pct:0.0}%";
            var countSize = TextDraw.Measure(g, item.ValueText, smallSemibold);
            var shareSize = TextDraw.Measure(g, shareSuffix, smallFont);
            int metricW = Math.Min(rowRect.Width / 2, countSize.Width + shareSize.Width + this.Px(10));
            var metricRect = new Rectangle(rowRect.Right - metricW - this.Px(4), rowRect.Y, metricW, rowRect.Height);

            int labelX = dotX + dotSize + this.Px(8);
            int labelW = Math.Max(0, metricRect.Left - labelX - this.Px(6));
            var labelRect = new Rectangle(labelX, rowRect.Y, labelW, rowRect.Height);

            int shareColW = Math.Min(metricRect.Width, shareSize.Width + this.Px(2));
            var countRect = new Rectangle(metricRect.X, metricRect.Y, Math.Max(0, metricRect.Width - shareColW), rowRect.Height);
            var shareRect = new Rectangle(metricRect.Right - shareColW, metricRect.Y, shareColW, rowRect.Height);

            TextDraw.Draw(g, item.Label, highlighted ? bodySemibold : bodyFont, labelRect, Theme.TextPrimary, TextDraw.LeftMiddle);
            TextDraw.Draw(g, item.ValueText, smallSemibold, countRect, Theme.TextPrimary, TextDraw.RightMiddle);
            TextDraw.Draw(g, shareSuffix, smallFont, shareRect, Theme.TextSecondary, TextDraw.RightMiddle);
        }

        if (_hoverIndex >= 0 && _hoverIndex < _items.Count)
        {
            PaintCallout(g, _items[_hoverIndex], totalValue, smallSemibold);
        }

        if (_interactive && Focused)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
        }
    }

    private int HitTest(Point location)
    {
        for (int i = 0; i < _legendHitAreas.Count; i++)
        {
            if (!_legendHitAreas[i].IsEmpty && _legendHitAreas[i].Contains(location))
            {
                return i;
            }
        }

        if (_outerRadius <= 0f)
        {
            return -1;
        }

        float cx = _ringBounds.X + _outerRadius;
        float cy = _ringBounds.Y + _outerRadius;
        float dx = location.X - cx;
        float dy = location.Y - cy;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < _innerRadius - this.PxF(2f) || dist > _outerRadius + this.PxF(5f))
        {
            return -1;
        }

        float angle = MathF.Atan2(dy, dx) * (180f / MathF.PI);
        if (angle < -90f)
        {
            angle += 360f;
        }

        for (int i = 0; i < _sliceAngles.Count; i++)
        {
            var (start, sweep) = _sliceAngles[i];
            if (sweep <= 0f) continue;
            if (angle >= start && angle <= start + sweep)
            {
                return i;
            }
        }

        return -1;
    }

    private static void DrawRingSegment(
        Graphics g,
        float cx,
        float cy,
        float innerR,
        float outerR,
        float startDeg,
        float sweepDeg,
        Color color)
    {
        if (sweepDeg <= 0f || outerR <= innerR)
        {
            return;
        }

        var outerRect = new RectangleF(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
        var innerRect = new RectangleF(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);

        using var path = new GraphicsPath();
        if (sweepDeg >= 359.5f)
        {
            path.AddEllipse(outerRect);
            path.AddEllipse(innerRect);
            path.FillMode = FillMode.Alternate;
        }
        else
        {
            path.AddArc(outerRect, startDeg, sweepDeg);
            path.AddArc(innerRect, startDeg + sweepDeg, -sweepDeg);
            path.CloseFigure();
        }

        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private void PaintCallout(Graphics g, DoughnutSliceItem item, decimal totalValue, Font font)
    {
        decimal share = totalValue > 0m
            ? decimal.Round(Math.Max(0m, item.Value) * 100m / totalValue, 1, MidpointRounding.AwayFromZero)
            : 0m;
        string text = !string.IsNullOrWhiteSpace(item.TooltipText)
            ? item.TooltipText
            : $"{item.Label}: {item.ValueText} ({share:0.0}%)";

        var size = TextDraw.Measure(g, text, font);
        int width = Math.Min(Width - this.Px(8), size.Width + this.Px(20));
        int height = this.Px(28);
        int x = Math.Clamp((int)(_ringBounds.X + _ringBounds.Width / 2f - width / 2f), this.Px(4), Math.Max(this.Px(4), Width - width - this.Px(4)));
        int y = this.Px(4);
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

using RealEstate.desktop.Common;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Self-painted monthly bar chart (no packages). Muted bars for past months, terracotta for the
/// current month (labelled MTD), compact ₱ labels and a hover callout with the exact value.
/// </summary>
public sealed class SalesBarChart : Control
{
    private readonly List<Rectangle> _hitAreas = [];
    private IReadOnlyList<MonthlySales> _data = [];
    private int _hoverIndex = -1;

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

    public void SetData(IReadOnlyList<MonthlySales>? data)
    {
        _data = data ?? [];
        _hoverIndex = -1;
        UpdateAccessibility();
        Invalidate();
    }

    private void UpdateAccessibility()
    {
        if (_data.Count == 0)
        {
            AccessibleName = "Sales overview chart, no data";
            AccessibleDescription = null;
            return;
        }

        var highest = _data.MaxBy(d => d.Amount)!;
        AccessibleName =
            $"Closed sales last {_data.Count} months, {Formatters.MonthLong(highest.Month)} highest at {Formatters.CompactCurrency(highest.Amount)}";
        AccessibleDescription = string.Join(", ", _data.Select(d =>
            $"{Formatters.MonthLong(d.Month)}{(d.IsMonthToDate ? " (month-to-date)" : string.Empty)}: {Formatters.Currency(d.Amount)}"));
    }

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

        if (_data.Count == 0)
        {
            TextDraw.Draw(g, "No sales data available", small, ClientRectangle, Theme.TextSecondary, TextDraw.CenterMiddle);
            return;
        }

        // Headline (compact, same format as the bar labels)
        decimal total = _data.Sum(d => d.Amount);
        TextDraw.Draw(g, Formatters.CompactCurrency(total), Theme.GetFont(ThemeFont.ChartHeadline, this),
            new Rectangle(0, 0, Width, this.Px(34)), Theme.TextPrimary);

        if (_data.Count > 1 && _data[^2].Amount > 0)
        {
            decimal change = (_data[^1].Amount - _data[^2].Amount) / _data[^2].Amount;
            bool up = change >= 0;
            Color color = up ? Theme.PositiveDelta : Theme.NegativeDelta;
            int x = 0;
            int lineTop = this.Px(36);
            int lineHeight = this.Px(20);

            string arrow = up ? "\u25B2" : "\u25BC";
            var arrowFont = Theme.GetFont(ThemeFont.DeltaSymbol, this);
            var arrowSize = TextDraw.Measure(g, arrow, arrowFont);
            TextDraw.Draw(g, arrow, arrowFont, new Rectangle(x, lineTop, arrowSize.Width, lineHeight), color);
            x += arrowSize.Width + this.Px(4);

            string percent = Formatters.Percent(Math.Abs(change));
            var percentSize = TextDraw.Measure(g, percent, smallSemibold);
            TextDraw.Draw(g, percent, smallSemibold, new Rectangle(x, lineTop, percentSize.Width, lineHeight), color);
            x += percentSize.Width + this.Px(5);

            TextDraw.Draw(g, "vs last month", small, new Rectangle(x, lineTop, Math.Max(0, Width - x), lineHeight), Theme.TextSecondary);
        }

        var current = _data[^1];
        string? note = current.IsMonthToDate ? $"{Formatters.MonthShort(current.Month)} is month-to-date" : null;
        int noteHeight = note is null ? 0 : this.Px(22);
        int labelHeight = this.Px(24);
        int top = this.Px(88);
        int bottom = Height - noteHeight - labelHeight - this.Px(4);

        if (note is not null)
        {
            TextDraw.Draw(g, note, small, new Rectangle(0, Height - noteHeight, Width, noteHeight), Theme.TextSecondary);
        }

        if (bottom - top < this.Px(40))
        {
            return;
        }

        int plotHeight = bottom - top;
        decimal max = _data.Max(d => d.Amount) * 1.15m;

        using (var gridPen = new Pen(Theme.Divider) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
        using (var basePen = new Pen(Theme.Border))
        {
            for (int k = 1; k <= 3; k++)
            {
                int y = bottom - plotHeight * k / 3;
                g.DrawLine(gridPen, 0, y, Width, y);
            }

            g.DrawLine(basePen, 0, bottom, Width, bottom);
        }

        float slot = Width / (float)_data.Count;
        int barWidth = Math.Max(this.Px(8), Math.Min(this.Px(30), (int)(slot * 0.5f)));
        float radius = this.PxF(3);
        var barTops = new int[_data.Count];

        for (int i = 0; i < _data.Count; i++)
        {
            var point = _data[i];
            bool isCurrent = i == _data.Count - 1;
            bool hovered = i == _hoverIndex;
            int slotLeft = (int)Math.Round(slot * i);
            int slotRight = (int)Math.Round(slot * (i + 1));
            int slotWidth = slotRight - slotLeft;
            int barHeight = max <= 0 ? 0 : (int)(plotHeight * (point.Amount / max));
            float barLeft = slotLeft + (slotWidth - barWidth) / 2f;
            barTops[i] = bottom - barHeight;

            _hitAreas.Add(new Rectangle(slotLeft, top - this.Px(24), slotWidth, plotHeight + this.Px(24) + labelHeight));

            if (barHeight > 0)
            {
                Color fill = isCurrent
                    ? (hovered ? Theme.AccentBarHover : Theme.Accent)
                    : (hovered ? Theme.ChartBarHover : Theme.ChartBar);
                using var brush = new SolidBrush(fill);
                using var path = Shapes.RoundedRect(new RectangleF(barLeft, bottom - barHeight, barWidth, barHeight), radius);
                g.FillPath(brush, path);
                float square = Math.Min(radius, barHeight);
                g.FillRectangle(brush, barLeft, bottom - square, barWidth, square);
            }

            TextDraw.Draw(g, Formatters.CompactCurrency(point.Amount), isCurrent ? smallSemibold : small,
                new Rectangle(slotLeft - this.Px(8), bottom - barHeight - this.Px(22), slotWidth + this.Px(16), this.Px(18)),
                isCurrent ? Theme.TextPrimary : Theme.TextSecondary, TextDraw.CenterMiddle);

            string label = isCurrent && point.IsMonthToDate
                ? $"{Formatters.MonthShort(point.Month)} (MTD)"
                : Formatters.MonthShort(point.Month);
            var labelFont = isCurrent ? smallSemibold : small;
            int labelWidth = TextDraw.Measure(g, label, labelFont).Width + this.Px(4);
            int labelLeft = Math.Clamp(slotLeft + (slotWidth - labelWidth) / 2, 0, Math.Max(0, Width - labelWidth));
            TextDraw.Draw(g, label, labelFont, new Rectangle(labelLeft, bottom + this.Px(6), labelWidth, this.Px(18)),
                isCurrent ? Theme.TextPrimary : Theme.TextSecondary, TextDraw.CenterMiddle);
        }

        if (_hoverIndex >= 0 && _hoverIndex < _data.Count)
        {
            PaintCallout(g, _data[_hoverIndex], _hoverIndex, slot, barTops[_hoverIndex], smallSemibold);
        }
    }

    private void PaintCallout(Graphics g, MonthlySales point, int index, float slot, int barTop, Font font)
    {
        string text = $"{Formatters.MonthLong(point.Month)} {point.Month.Year}" +
                      $"{(point.IsMonthToDate ? " (MTD)" : string.Empty)}: {Formatters.Currency(point.Amount)}";
        var size = TextDraw.Measure(g, text, font);
        int width = size.Width + this.Px(20);
        int height = this.Px(30);
        int centerX = (int)(slot * index + slot / 2);
        int x = Math.Clamp(centerX - width / 2, 0, Math.Max(0, Width - width - 1));
        int y = Math.Max(0, barTop - this.Px(26) - height);
        var bounds = new Rectangle(x, y, width, height);

        float radius = this.PxF(Theme.Radius.Control);
        Shapes.FillRounded(g, bounds, radius, Theme.White);
        using (var path = Shapes.RoundedRect(new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1f, bounds.Height - 1f), radius))
        using (var pen = new Pen(Theme.Border))
        {
            g.DrawPath(pen, path);
        }

        TextDraw.Draw(g, text, font, bounds, Theme.TextPrimary, TextDraw.CenterMiddle);
    }
}

using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Data point for <see cref="HorizontalBarChart"/>.
/// </summary>
internal sealed record HorizontalBarItem(
    string Label,
    decimal Value,
    string ValueText,
    Color? AccentColor = null,
    string? SecondaryText = null,
    string? TooltipText = null,
    string? GroupLabel = null,
    int? Rank = null);

/// <summary>
/// Analytical horizontal bar chart with left-aligned labels (plus optional rank badges and
/// category group dividers), subtle reference gridlines, solid proportional bars,
/// right-aligned dual metrics, and hover callouts for full untruncated details.
/// </summary>
internal sealed class HorizontalBarChart : Control
{
    private readonly List<Rectangle> _rowHitAreas = [];
    private List<HorizontalBarItem> _items = [];
    private string _emptyText = "No data available for the selected filters.";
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

    public HorizontalBarChart()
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
            int count = _items.Count;
            if (count == 0)
            {
                return this.Px(120);
            }

            int groupCount = CountGroupHeaders();
            int rowsH = count * this.Px(34);
            int groupsH = groupCount * this.Px(22);
            return Math.Max(this.Px(130), rowsH + groupsH + this.Px(12));
        }
    }

    public void SetData(IEnumerable<HorizontalBarItem>? items, string? emptyText = null)
    {
        _items = items?.ToList() ?? [];
        if (!string.IsNullOrWhiteSpace(emptyText))
        {
            _emptyText = emptyText.Trim();
        }

        _hoverIndex = -1;
        if (_selectedIndex >= _items.Count)
        {
            _selectedIndex = -1;
        }

        AccessibleName = _items.Count == 0
            ? $"Distribution chart, {_emptyText}"
            : string.Join(", ", _items.Select(i =>
                string.IsNullOrWhiteSpace(i.SecondaryText)
                    ? $"{i.Label}: {i.ValueText}"
                    : $"{i.Label}: {i.ValueText} ({i.SecondaryText})"));
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        _interactive && (keyData == Keys.Enter || keyData == Keys.Space)
            ? true
            : base.IsInputKey(keyData);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = _rowHitAreas.FindIndex(r => !r.IsEmpty && r.Contains(e.Location));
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

        int idx = _rowHitAreas.FindIndex(r => !r.IsEmpty && r.Contains(e.Location));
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
        _rowHitAreas.Clear();

        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var bodySemibold = Theme.GetFont(ThemeFont.BodySemibold, this);
        var valueFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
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

        decimal maxVal = _items.Max(i => i.Value);
        if (maxVal <= 0m)
        {
            maxVal = 1m;
        }

        int padX = this.Px(4);
        int rowHeight = this.Px(34);
        int groupHeaderH = this.Px(22);
        int barHeight = this.Px(14);
        float barRadius = this.PxF(4);
        int innerWidth = Math.Max(this.Px(180), Width - padX * 2);

        bool hasRanks = _items.Any(i => i.Rank.HasValue);
        bool hasSecondary = _items.Any(i => !string.IsNullOrWhiteSpace(i.SecondaryText));
        int rankColW = hasRanks ? this.Px(28) : 0;

        // Dynamically size right metric column so numbers never truncate
        int measuredPrimaryW = 0;
        int measuredSecondaryW = 0;
        foreach (var item in _items)
        {
            measuredPrimaryW = Math.Max(measuredPrimaryW, TextDraw.Measure(g, item.ValueText, valueFont).Width);
            if (!string.IsNullOrWhiteSpace(item.SecondaryText))
            {
                measuredSecondaryW = Math.Max(measuredSecondaryW, TextDraw.Measure(g, item.SecondaryText, smallFont).Width);
            }
        }

        int primaryValW = Math.Min(innerWidth / 4, measuredPrimaryW + this.Px(8));
        int secondaryValW = hasSecondary ? Math.Min(innerWidth / 5, measuredSecondaryW + this.Px(10)) : 0;
        int metricGap = hasSecondary ? this.Px(6) : 0;
        int rightColW = primaryValW + metricGap + secondaryValW + this.Px(4);

        // Size left label column cleanly while guaranteeing a generous bar plot area
        int measuredLabelW = 0;
        foreach (var item in _items)
        {
            measuredLabelW = Math.Max(measuredLabelW, TextDraw.Measure(g, item.Label, bodySemibold).Width);
        }

        int maxLeftCol = Math.Max(this.Px(76), (int)(innerWidth * 0.36f));
        int leftColW = Math.Clamp(rankColW + measuredLabelW + this.Px(12), this.Px(76), maxLeftCol);
        int colGap = this.Px(10);

        int rightColLeft = Math.Max(padX, padX + innerWidth - rightColW);
        int maxAllowedLeftCol = Math.Max(this.Px(40), rightColLeft - padX - colGap * 2 - this.Px(32));
        leftColW = Math.Min(leftColW, maxAllowedLeftCol);

        int plotLeft = padX + leftColW + colGap;
        int plotRight = Math.Max(plotLeft, rightColLeft - colGap);
        int plotWidth = Math.Max(0, plotRight - plotLeft);

        // Draw subtle vertical reference lines behind plot area
        int contentHeight = Math.Min(Height - this.Px(4), NaturalHeight);
        using (var refPen = new Pen(Theme.Divider) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
        using (var axisPen = new Pen(Theme.Border))
        {
            g.DrawLine(axisPen, plotLeft, this.Px(4), plotLeft, contentHeight);
            g.DrawLine(refPen, plotLeft + plotWidth / 2f, this.Px(4), plotLeft + plotWidth / 2f, contentHeight);
            g.DrawLine(refPen, plotRight, this.Px(4), plotRight, contentHeight);
        }

        int y = this.Px(4);
        string? previousGroup = null;
        Rectangle hoveredBarRect = Rectangle.Empty;

        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (!string.IsNullOrWhiteSpace(item.GroupLabel) &&
                !string.Equals(previousGroup, item.GroupLabel, StringComparison.Ordinal))
            {
                if (y + groupHeaderH > Height)
                {
                    _rowHitAreas.Add(Rectangle.Empty);
                    continue;
                }

                if (previousGroup is not null)
                {
                    using var sepPen = new Pen(Theme.Divider);
                    g.DrawLine(sepPen, padX, y + this.Px(2), padX + innerWidth, y + this.Px(2));
                }

                TextDraw.Draw(
                    g,
                    item.GroupLabel.ToUpperInvariant(),
                    microFont,
                    new Rectangle(padX + this.Px(4), y + this.Px(4), innerWidth - this.Px(8), groupHeaderH - this.Px(4)),
                    Theme.TextMuted,
                    TextDraw.LeftMiddle);

                previousGroup = item.GroupLabel;
                y += groupHeaderH;
            }

            if (y + rowHeight > Height + this.Px(4))
            {
                _rowHitAreas.Add(Rectangle.Empty);
                continue;
            }

            var rowRect = new Rectangle(padX, y, innerWidth, rowHeight - this.Px(2));
            _rowHitAreas.Add(rowRect);

            bool hovered = i == _hoverIndex;
            bool selected = i == _selectedIndex;
            if (selected)
            {
                Shapes.FillRounded(g, rowRect, this.PxF(Theme.Radius.Small), Theme.SkyTint);
                using var selectedPath = Shapes.RoundedRect(
                    new RectangleF(rowRect.X + 0.5f, rowRect.Y + 0.5f, rowRect.Width - 1f, rowRect.Height - 1f),
                    this.PxF(Theme.Radius.Small));
                using var selectedPen = new Pen(Theme.InfoBorder, 1f);
                g.DrawPath(selectedPen, selectedPath);
            }
            else if (_interactive && hovered)
            {
                Shapes.FillRounded(g, rowRect, this.PxF(Theme.Radius.Small), Theme.SurfaceSubtle);
            }

            int textX = padX + this.Px(4);
            if (item.Rank is int rank)
            {
                var rankRect = new Rectangle(textX, y + (rowRect.Height - this.Px(18)) / 2, this.Px(22), this.Px(18));
                bool topRank = rank == 1;
                Color pillFill = topRank ? Theme.SkyTint : Theme.Canvas;
                Color pillFore = topRank ? Theme.BrandBlue : Theme.TextSecondary;
                Shapes.FillRounded(g, rankRect, this.PxF(4), pillFill);
                TextDraw.Draw(g, $"#{rank}", microFont, rankRect, pillFore, TextDraw.CenterMiddle);
                textX += rankColW;
            }

            int labelWidth = Math.Max(0, plotLeft - colGap - textX);
            var labelRect = new Rectangle(textX, rowRect.Y, labelWidth, rowRect.Height);
            TextDraw.Draw(g, item.Label, selected || hovered ? bodySemibold : bodyFont, labelRect, Theme.TextPrimary, TextDraw.LeftMiddle);

            if (plotWidth > this.Px(4))
            {
                float trackTop = rowRect.Y + (rowRect.Height - barHeight) / 2f;
                var trackRect = new RectangleF(plotLeft, trackTop, plotWidth, barHeight);
                Shapes.FillRounded(g, trackRect, barRadius, Theme.SurfaceSubtle);

                if (item.Value > 0m)
                {
                    float ratio = (float)Math.Clamp((double)(item.Value / maxVal), 0.0, 1.0);
                    float fillWidth = Math.Min(trackRect.Width, Math.Max(this.PxF(6), trackRect.Width * ratio));
                    Color baseColor = item.AccentColor ?? Theme.BrandBlue;
                    Color fillColor = hovered || selected ? Theme.Blend(baseColor, Theme.BrandNavy, 0.16f) : baseColor;

                    var fillRect = new RectangleF(trackRect.X, trackRect.Y, fillWidth, barHeight);
                    using var fillBrush = new SolidBrush(fillColor);
                    using var fillPath = Shapes.RoundedRect(fillRect, barRadius);
                    g.FillPath(fillBrush, fillPath);
                }
            }

            if (hovered)
            {
                hoveredBarRect = rowRect;
            }

            // Right-aligned primary & secondary metrics
            int primaryRightX = rightColLeft + primaryValW;
            var primaryRect = new Rectangle(rightColLeft, rowRect.Y, primaryValW, rowRect.Height);
            TextDraw.Draw(g, item.ValueText, valueFont, primaryRect, Theme.TextPrimary, TextDraw.RightMiddle);

            if (hasSecondary && !string.IsNullOrWhiteSpace(item.SecondaryText))
            {
                var secondaryRect = new Rectangle(primaryRightX + metricGap, rowRect.Y, secondaryValW, rowRect.Height);
                TextDraw.Draw(g, item.SecondaryText, smallFont, secondaryRect, Theme.TextSecondary, TextDraw.RightMiddle);
            }

            y += rowHeight;
        }

        if (_hoverIndex >= 0 && _hoverIndex < _items.Count && !hoveredBarRect.IsEmpty)
        {
            PaintCallout(g, _items[_hoverIndex], hoveredBarRect, valueFont);
        }

        if (_interactive && Focused)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, this.PxF(Theme.Radius.Control));
        }
    }

    private int CountGroupHeaders()
    {
        int count = 0;
        string? prev = null;
        foreach (var item in _items)
        {
            if (!string.IsNullOrWhiteSpace(item.GroupLabel) &&
                !string.Equals(prev, item.GroupLabel, StringComparison.Ordinal))
            {
                count++;
                prev = item.GroupLabel;
            }
        }
        return count;
    }

    private void PaintCallout(Graphics g, HorizontalBarItem item, Rectangle rowRect, Font font)
    {
        string text = !string.IsNullOrWhiteSpace(item.TooltipText)
            ? item.TooltipText
            : string.IsNullOrWhiteSpace(item.SecondaryText)
                ? $"{item.Label}: {item.ValueText}"
                : $"{item.Label}: {item.ValueText}  •  {item.SecondaryText}";

        var size = TextDraw.Measure(g, text, font);
        int width = Math.Min(Width - this.Px(8), size.Width + this.Px(20));
        int height = this.Px(26);
        int x = Math.Clamp((Width - width) / 2, this.Px(4), Math.Max(this.Px(4), Width - width - this.Px(4)));
        int y = rowRect.Y >= height + this.Px(6)
            ? rowRect.Y - height - this.Px(4)
            : Math.Min(Math.Max(0, Height - height - this.Px(2)), rowRect.Bottom + this.Px(4));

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

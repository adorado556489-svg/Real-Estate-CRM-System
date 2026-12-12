using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// One upcoming viewing: date tile (serif day, small-caps month), client and property,
/// and the time as the primary right-aligned text. Hover tint, hand cursor, keyboard activation.
/// </summary>
public sealed class AppointmentRow : InteractiveControl
{
    private readonly ToolTip _toolTip = new();
    private DateTime _start = DateTime.MinValue;
    private string _client = string.Empty;
    private string _detail = string.Empty;
    private bool _emphasize;
    private bool _showDivider = true;
    private Rectangle _contentBounds;
    private bool _isContentTruncated;
    private bool _tooltipVisible;

    public AppointmentRow()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.ListItem;
    }

    [Category("Appearance"), DefaultValue(true)]
    public bool ShowDivider
    {
        get => _showDivider;
        set
        {
            _showDivider = value;
            Invalidate();
        }
    }

    /// <param name="emphasize">Highlights the date tile border (next appointment).</param>
    public void Bind(DateTime start, string client, string property, string agent, bool emphasize)
    {
        _start = start;
        _client = client ?? string.Empty;
        _detail = $"{property}  ·  with {agent}";
        _emphasize = emphasize;
        AccessibleName = $"{_client}, viewing {property} with {agent}, {Formatters.LongDay(start)} at {Formatters.Time(start)}";
        HideTooltip();
        Invalidate();
    }

    /// <summary>Binds an upcoming appointment using a preformatted detail line.</summary>
    public void BindDetail(DateTime start, string client, string detail, bool emphasize)
    {
        _start = start;
        _client = client ?? string.Empty;
        _detail = detail ?? string.Empty;
        _emphasize = emphasize;
        AccessibleName = $"{_client}, {_detail}, {Formatters.LongDay(start)} at {Formatters.Time(start)}";
        HideTooltip();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool overTruncated = _isContentTruncated && _contentBounds.Contains(e.Location);
        if (overTruncated && !_tooltipVisible)
        {
            string tip = string.IsNullOrWhiteSpace(_detail) ? _client : $"{_client}\n{_detail}";
            _toolTip.Show(tip, this, _contentBounds.Left, _contentBounds.Bottom - this.Px(6));
            _tooltipVisible = true;
        }
        else if (!overTruncated && _tooltipVisible)
        {
            HideTooltip();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HideTooltip();
    }

    private void HideTooltip()
    {
        if (_tooltipVisible)
        {
            _toolTip.Hide(this);
            _tooltipVisible = false;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        if (IsHovered)
        {
            Shapes.FillRounded(g, new RectangleF(0, 1, Width - 1, Height - 3), radius, Theme.SkyTint);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        if (_start == DateTime.MinValue)
        {
            return;
        }

        int pad = this.Px(8);
        int tileWidth = this.Px(44);
        int tileHeight = this.Px(48);
        var tile = new Rectangle(pad, (Height - tileHeight) / 2, tileWidth, tileHeight);
        Shapes.FillRounded(g, tile, radius, _emphasize ? Theme.SkyTint : Theme.SurfaceSubtle);
        using (var path = Shapes.RoundedRect(new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f), radius))
        using (var pen = new Pen(_emphasize ? Theme.BrandBlue : Theme.Border))
        {
            g.DrawPath(pen, path);
        }

        TextDraw.Draw(g, _start.Day.ToString(CultureInfo.InvariantCulture), Theme.GetFont(ThemeFont.DateDay, this),
            new Rectangle(tile.X, tile.Y + this.Px(3), tile.Width, this.Px(25)),
            _emphasize ? Theme.BrandBlue : Theme.TextPrimary, TextDraw.CenterMiddle);
        TextDraw.Draw(g, Theme.Track(Formatters.MonthShort(_start).ToUpperInvariant()), Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(tile.X, tile.Y + this.Px(29), tile.Width, this.Px(15)),
            _emphasize ? Theme.BrandBlueHover : Theme.TextMuted, TextDraw.CenterMiddle);

        int textLeft = tile.Right + this.Px(12);
        int right = Width - pad - this.Px(4);
        string time = Formatters.Time(_start);
        var timeFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var timeSize = TextDraw.Measure(g, time, timeFont);
        int timeWidth = Math.Min(timeSize.Width + this.Px(2), Math.Max(this.Px(44), (right - textLeft) / 2));
        int timeLeft = Math.Max(textLeft, right - timeWidth);
        TextDraw.Draw(g, time, timeFont, new Rectangle(timeLeft, 0, timeWidth, Height),
            Theme.TextPrimary, TextDraw.RightMiddle);

        int textWidth = Math.Max(0, timeLeft - this.Px(12) - textLeft);
        var clientFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var detailFont = Theme.GetFont(ThemeFont.Small, this);
        var clientBounds = new Rectangle(textLeft, this.Px(13), textWidth, this.Px(22));
        var detailBounds = new Rectangle(textLeft, this.Px(37), textWidth, this.Px(20));
        _contentBounds = Rectangle.Union(clientBounds, detailBounds);
        _isContentTruncated =
            TextDraw.Measure(g, _client, clientFont).Width > textWidth ||
            TextDraw.Measure(g, _detail, detailFont).Width > textWidth;

        TextDraw.Draw(g, _client, clientFont, clientBounds, Theme.TextPrimary);
        TextDraw.Draw(g, _detail, detailFont, detailBounds, Theme.TextSecondary);

        if (_showDivider && !IsHovered)
        {
            using var divider = new Pen(Theme.Divider);
            g.DrawLine(divider, textLeft, Height - 1, Width - pad, Height - 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}

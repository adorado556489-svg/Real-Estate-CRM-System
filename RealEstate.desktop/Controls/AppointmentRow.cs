using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// One upcoming viewing: date tile (serif day, small-caps month), client and property,
/// and the time as the primary right-aligned text. Hover tint, hand cursor, keyboard activation.
/// </summary>
public sealed class AppointmentRow : InteractiveControl
{
    private DateTime _start = DateTime.MinValue;
    private string _client = string.Empty;
    private string _detail = string.Empty;
    private bool _emphasize;
    private bool _showDivider = true;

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
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        if (IsHovered)
        {
            Shapes.FillRounded(g, new RectangleF(0, 1, Width - 1, Height - 3), radius, Theme.RowHover);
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
        Shapes.FillRounded(g, tile, radius, Theme.Ivory);
        using (var path = Shapes.RoundedRect(new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f), radius))
        using (var pen = new Pen(_emphasize ? Theme.Accent : Theme.Border))
        {
            g.DrawPath(pen, path);
        }

        TextDraw.Draw(g, _start.Day.ToString(CultureInfo.InvariantCulture), Theme.GetFont(ThemeFont.DateDay, this),
            new Rectangle(tile.X, tile.Y + this.Px(4), tile.Width, this.Px(24)), Theme.TextPrimary, TextDraw.CenterMiddle);
        TextDraw.Draw(g, Theme.Track(Formatters.MonthShort(_start).ToUpperInvariant()), Theme.GetFont(ThemeFont.SmallSemibold, this),
            new Rectangle(tile.X, tile.Y + this.Px(27), tile.Width, this.Px(16)), Theme.TextSecondary, TextDraw.CenterMiddle);

        int right = Width - pad - this.Px(4);
        string time = Formatters.Time(_start);
        var timeFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var timeSize = TextDraw.Measure(g, time, timeFont);
        TextDraw.Draw(g, time, timeFont, new Rectangle(right - timeSize.Width, 0, timeSize.Width + this.Px(2), Height),
            Theme.TextPrimary, TextDraw.RightMiddle);

        int textLeft = tile.Right + this.Px(12);
        int textWidth = Math.Max(0, right - timeSize.Width - this.Px(16) - textLeft);
        TextDraw.Draw(g, _client, Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(textLeft, this.Px(10), textWidth, this.Px(22)), Theme.TextPrimary);
        TextDraw.Draw(g, _detail, Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(textLeft, this.Px(32), textWidth, this.Px(20)), Theme.TextSecondary);

        if (_showDivider && !IsHovered)
        {
            using var divider = new Pen(Theme.Divider);
            g.DrawLine(divider, textLeft, Height - 1, Width - pad, Height - 1);
        }
    }
}

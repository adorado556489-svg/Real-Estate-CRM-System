using System.ComponentModel;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Editorial empty state for modules that are not implemented yet.
/// </summary>
public sealed class PlaceholderView : UserControl
{
    private PageInfo? _page;

    public PlaceholderView()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PageInfo? Page
    {
        get => _page;
        set
        {
            _page = value;
            AccessibleName = value is null
                ? null
                : $"{value.Title}. {value.Description} This module is planned for the next development phase.";
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_page is null)
        {
            return;
        }

        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int centerX = Width / 2;
        int top = Math.Max(this.Px(40), Height / 2 - this.Px(140));

        int circleSize = this.Px(76);
        var circle = new Rectangle(centerX - circleSize / 2, top, circleSize, circleSize);
        using (var brush = new SolidBrush(Theme.Beige))
        {
            g.FillEllipse(brush, circle);
        }
        TextDraw.Draw(g, _page.Glyph, Theme.GetFont(ThemeFont.IconLarge, this), circle, Theme.TextPrimary, TextDraw.CenterMiddle);

        int textWidth = Math.Max(0, Math.Min(Width - this.Px(80), this.Px(480)));
        int textLeft = centerX - textWidth / 2;
        int y = circle.Bottom + this.Px(24);

        TextDraw.Draw(g, _page.Title, Theme.GetFont(ThemeFont.PageTitle, this),
            new Rectangle(textLeft, y, textWidth, this.Px(40)), Theme.TextPrimary, TextDraw.CenterMiddle);
        y += this.Px(50);

        using (var accent = new SolidBrush(Theme.Accent))
        {
            g.FillRectangle(accent, centerX - this.Px(16), y, this.Px(32), this.Px(2));
        }
        y += this.Px(18);

        var descFont = Theme.GetFont(ThemeFont.Body, this);
        int descH = Math.Max(this.Px(36), TextDraw.MeasureWrapped(_page.Description, descFont, Math.Max(this.Px(120), textWidth)).Height + this.Px(8));
        const TextFormatFlags wrap = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        TextDraw.Draw(g, _page.Description, descFont,
            new Rectangle(textLeft, y, textWidth, descH), Theme.TextPrimary, wrap);
        y += descH + this.Px(10);

        TextDraw.Draw(g, "This module is planned for the next development phase.", Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(textLeft, y, textWidth, this.Px(40)), Theme.TextSecondary, wrap);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }
}

using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Card header link ("View all", "View calendar"): ≥24px hit area, hand cursor,
/// darker underlined hover state and a keyboard focus ring.
/// </summary>
public sealed class CardActionLink : InteractiveControl
{
    public CardActionLink()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.Link;
    }

    /// <summary>Preferred size including padding; height is never below 28 logical px.</summary>
    public Size GetIdealSize()
    {
        var textSize = TextDraw.Measure(Text, Theme.GetFont(ThemeFont.SmallSemibold, this));
        return new Size(textSize.Width + this.Px(16), Math.Max(this.Px(28), textSize.Height + this.Px(8)));
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        if (Width <= 2 || Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Small);
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);

        if (IsHovered)
        {
            Shapes.FillRounded(g, bounds, radius, Theme.SkyTint);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        var font = Theme.GetFont(ThemeFont.SmallSemibold, this);
        TextDraw.Draw(g, Text, font, ClientRectangle, IsHovered ? Theme.BrandBlueHover : Theme.BrandBlue, TextDraw.CenterMiddle);
    }
}

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace RealEstate.desktop.Styling;

/// <summary>DPI helpers for code-built layouts and custom painting (values are logical px at 96 DPI).</summary>
internal static class DpiExtensions
{
    public static int Px(this Control control, int value) =>
        (int)Math.Round(value * control.DeviceDpi / 96d);

    public static float PxF(this Control control, float value) =>
        value * control.DeviceDpi / 96f;
}

/// <summary>Consistent high-quality rendering settings for custom painting.</summary>
internal static class GraphicsQuality
{
    public static void Apply(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }
}

/// <summary>Shape helpers.</summary>
internal static class Shapes
{
    public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));

        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, RectangleF bounds, float radius, Color color)
    {
        using var path = RoundedRect(bounds, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }
}

/// <summary>GDI text helpers; always disables '&amp;' mnemonics so labels like "Agents &amp; Users" render correctly.</summary>
internal static class TextDraw
{
    private const TextFormatFlags BaseFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    public const TextFormatFlags LeftMiddle =
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    public const TextFormatFlags CenterMiddle =
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

    public const TextFormatFlags RightMiddle =
        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    public static void Draw(IDeviceContext dc, string? text, Font font, Rectangle bounds, Color color,
        TextFormatFlags flags = LeftMiddle)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        TextRenderer.DrawText(dc, text, font, bounds, color, flags | BaseFlags);
    }

    public static Size Measure(IDeviceContext dc, string? text, Font font) =>
        string.IsNullOrEmpty(text)
            ? Size.Empty
            : TextRenderer.MeasureText(dc, text, font, new Size(int.MaxValue, int.MaxValue), BaseFlags | TextFormatFlags.SingleLine);

    public static Size Measure(string? text, Font font) =>
        string.IsNullOrEmpty(text)
            ? Size.Empty
            : TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), BaseFlags | TextFormatFlags.SingleLine);
}

/// <summary>Shared surfaces: cards and focus indicators.</summary>
internal static class Surface
{
    /// <summary>White card with 8px corners and a 1px border (no heavy shadow).</summary>
    public static void PaintCard(Graphics g, Control card, Color borderColor)
    {
        g.Clear(card.Parent?.BackColor ?? Theme.Ivory);
        GraphicsQuality.Apply(g);

        using var path = Shapes.RoundedRect(new RectangleF(0.5f, 0.5f, card.Width - 1f, card.Height - 1f), card.PxF(Theme.Radius.Card));
        using var fill = new SolidBrush(Theme.White);
        using var border = new Pen(borderColor);
        g.FillPath(fill, path);
        g.DrawPath(border, path);
    }

    /// <summary>2px keyboard focus ring drawn just inside <paramref name="bounds"/>.</summary>
    public static void PaintFocusRing(Graphics g, Control owner, Rectangle bounds, float radius, Color? color = null)
    {
        var previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = owner.PxF(1.5f);
        using var path = Shapes.RoundedRect(
            new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2 - 1, bounds.Height - inset * 2 - 1), radius);
        using var pen = new Pen(color ?? Theme.AccentStrong, owner.PxF(2f));
        g.DrawPath(pen, path);
        g.SmoothingMode = previous;
    }
}

/// <summary>Status badge: rounded pill with a 6px dot and a text label (never colour alone).</summary>
internal static class Badge
{
    public static Rectangle Draw(Graphics g, Control owner, string label, int x, int centerY, bool alignRight)
    {
        var colors = Theme.GetBadgeColors(label);
        var font = Theme.GetFont(ThemeFont.SmallSemibold, owner);
        var textSize = TextDraw.Measure(g, label, font);

        int padLeft = owner.Px(8);
        int dot = owner.Px(6);
        int gap = owner.Px(6);
        int padRight = owner.Px(10);
        int width = padLeft + dot + gap + textSize.Width + padRight;
        int height = owner.Px(22);
        var bounds = new Rectangle(alignRight ? x - width : x, centerY - height / 2, width, height);

        var previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Shapes.FillRounded(g, bounds, owner.PxF(Theme.Radius.Control), colors.Back);
        using (var dotBrush = new SolidBrush(colors.Fore))
        {
            g.FillEllipse(dotBrush, bounds.X + padLeft, centerY - dot / 2f, dot, dot);
        }
        g.SmoothingMode = previous;

        TextDraw.Draw(g, label, font,
            new Rectangle(bounds.X + padLeft + dot + gap, bounds.Y, textSize.Width + owner.Px(2), height), colors.Fore);
        return bounds;
    }
}

/// <summary>Initials avatar.</summary>
internal static class Avatar
{
    public static void Draw(Graphics g, Rectangle bounds, string initials, Font font, Color back, Color fore)
    {
        var previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(back))
        {
            g.FillEllipse(brush, bounds);
        }
        g.SmoothingMode = previous;

        TextDraw.Draw(g, initials, font, bounds, fore, TextDraw.CenterMiddle);
    }
}

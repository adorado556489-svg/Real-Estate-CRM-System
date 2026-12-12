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

    public const TextFormatFlags CenterMiddleEllipsis =
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    public const TextFormatFlags RightMiddle =
        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    public const TextFormatFlags WordWrapLeft =
        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

    public static void Draw(IDeviceContext dc, string? text, Font font, Rectangle bounds, Color color,
        TextFormatFlags flags = LeftMiddle)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        TextRenderer.DrawText(dc, text, font, bounds, color, flags | BaseFlags);
    }

    public static Size Measure(IDeviceContext dc, string? text, Font font)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Size.Empty;
        }

        var size = TextRenderer.MeasureText(dc, text, font, new Size(int.MaxValue, int.MaxValue), BaseFlags | TextFormatFlags.SingleLine);
        return new Size(size.Width + 2, size.Height);
    }

    public static Size Measure(string? text, Font font)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Size.Empty;
        }

        var size = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), BaseFlags | TextFormatFlags.SingleLine);
        return new Size(size.Width + 2, size.Height);
    }

    public static Size MeasureWrapped(string? text, Font font, int maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
        {
            return Size.Empty;
        }

        return TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(1, maxWidth), int.MaxValue),
            WordWrapLeft | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Shared surfaces: cards and focus indicators.</summary>
internal static class Surface
{
    /// <summary>White card with 12px corners, subtle 1px bottom shadow edge, optional top accent bar, and 1px border.</summary>
    public static void PaintCard(
        Graphics g,
        Control card,
        Color borderColor,
        bool showAccentStrip = false,
        Color? accentColor = null)
    {
        g.Clear(card.Parent?.BackColor ?? Theme.Canvas);
        if (card.Width <= 2 || card.Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);

        float radius = card.PxF(Theme.Radius.Card);
        var cardBounds = new RectangleF(0.5f, 0.5f, card.Width - 1.5f, card.Height - 2.5f);
        if (cardBounds.Width <= 0 || cardBounds.Height <= 0)
        {
            return;
        }

        // Subtle 1px bottom elevation edge matched to the card corner radius
        if (card.Height > 6)
        {
            var shadowBounds = new RectangleF(0.5f, 1.5f, card.Width - 1.5f, card.Height - 2.5f);
            using var shadowPath = Shapes.RoundedRect(shadowBounds, radius);
            using var shadowPen = new Pen(Color.FromArgb(16, 15, 23, 42), 1f);
            g.DrawPath(shadowPen, shadowPath);
        }

        using var path = Shapes.RoundedRect(cardBounds, radius);
        using (var fill = new SolidBrush(Theme.White))
        {
            g.FillPath(fill, path);
        }

        if (showAccentStrip)
        {
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            using var accentBrush = new SolidBrush(accentColor ?? Theme.BrandBlue);
            g.FillRectangle(accentBrush, 0f, 0f, card.Width, card.PxF(3f));
            g.Restore(state);
        }

        using (var border = new Pen(borderColor, 1f))
        {
            g.DrawPath(border, path);
        }
    }

    /// <summary>2px keyboard focus ring drawn just inside <paramref name="bounds"/>.</summary>
    public static void PaintFocusRing(Graphics g, Control owner, Rectangle bounds, float radius, Color? color = null)
    {
        var previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = owner.PxF(1.5f);
        using var path = Shapes.RoundedRect(
            new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2 - 1, bounds.Height - inset * 2 - 1), radius);
        using var pen = new Pen(color ?? Theme.FocusBlue, owner.PxF(2f));
        g.DrawPath(pen, path);
        g.SmoothingMode = previous;
    }
}

/// <summary>Login-matched architectural brand mark inside a rounded square badge.</summary>
internal static class BrandMark
{
    public static void Draw(Graphics g, Control owner, RectangleF emblemRect, Color badgeFill, Color strokeColor)
    {
        _ = owner;
        if (emblemRect.Width <= 2f || emblemRect.Height <= 2f)
        {
            return;
        }

        float scale = emblemRect.Width / 36f;
        Shapes.FillRounded(g, emblemRect, 8f * scale, badgeFill);

        float cx = emblemRect.X + emblemRect.Width / 2f;
        float topY = emblemRect.Y + 8f * scale;
        float eaveY = emblemRect.Y + 16.5f * scale;
        float baseY = emblemRect.Bottom - 8f * scale;
        float halfRoofW = 9.5f * scale;
        float halfWallW = 6.5f * scale;

        using var markPen = new Pen(strokeColor, Math.Max(1f, 1.8f * scale))
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };

        g.DrawLines(markPen,
        [
            new PointF(cx - halfRoofW, eaveY),
            new PointF(cx, topY),
            new PointF(cx + halfRoofW, eaveY),
        ]);
        g.DrawLines(markPen,
        [
            new PointF(cx - halfWallW, eaveY - 1f * scale),
            new PointF(cx - halfWallW, baseY),
            new PointF(cx + halfWallW, baseY),
            new PointF(cx + halfWallW, eaveY - 1f * scale),
        ]);
    }
}

/// <summary>Rounded banner surface with a 4px clipped left accent stripe (matching LoginForm.ErrorBannerPanel).</summary>
internal static class StatusBannerDraw
{
    public static void Paint(Graphics g, Control owner, Rectangle bounds, Color fill, Color border, Color accent)
    {
        if (bounds.Width <= 2 || bounds.Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);

        float radius = owner.PxF(Theme.Radius.Small);
        var rectF = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1.5f, bounds.Height - 1.5f);
        using var path = Shapes.RoundedRect(rectF, radius);
        using (var fillBrush = new SolidBrush(fill))
        {
            g.FillPath(fillBrush, path);
        }

        var state = g.Save();
        g.SetClip(path, CombineMode.Intersect);
        using (var accentBrush = new SolidBrush(accent))
        {
            g.FillRectangle(accentBrush, bounds.X, bounds.Y, owner.PxF(4f), bounds.Height);
        }
        g.Restore(state);

        using var borderPen = new Pen(border, 1f);
        g.DrawPath(borderPen, path);
    }
}

/// <summary>Status badge: rounded pill with a 6px dot and a text label (never colour alone).</summary>
internal static class Badge
{
    public static int MeasureWidth(Control owner, string? label)
    {
        string text = string.IsNullOrWhiteSpace(label) ? "—" : label;
        var font = Theme.GetFont(ThemeFont.SmallSemibold, owner);
        var textSize = TextDraw.Measure(text, font);
        return owner.Px(9 + 6 + 6 + 10) + textSize.Width;
    }

    public static Rectangle Draw(Graphics g, Control owner, string label, int x, int centerY, bool alignRight, int maxWidth = int.MaxValue)
    {
        var colors = Theme.GetBadgeColors(label);
        var font = Theme.GetFont(ThemeFont.SmallSemibold, owner);
        var textSize = TextDraw.Measure(g, label, font);

        int padLeft = owner.Px(9);
        int dot = owner.Px(6);
        int gap = owner.Px(6);
        int padRight = owner.Px(10);
        int desiredWidth = padLeft + dot + gap + textSize.Width + padRight;
        int cappedMax = maxWidth <= 0 ? 0 : Math.Min(desiredWidth, maxWidth);
        int width = cappedMax <= 0 ? 0 : Math.Min(desiredWidth, Math.Max(owner.Px(24), cappedMax));
        int height = owner.Px(24);
        var bounds = new Rectangle(alignRight ? x - width : x, centerY - height / 2, width, height);
        if (width <= 0)
        {
            return bounds;
        }

        var previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Shapes.FillRounded(g, bounds, owner.PxF(Theme.Radius.Small), colors.Back);
        using (var dotBrush = new SolidBrush(colors.Fore))
        {
            g.FillEllipse(dotBrush, bounds.X + padLeft, centerY - dot / 2f, dot, dot);
        }
        g.SmoothingMode = previous;

        int textLeft = bounds.X + padLeft + dot + gap;
        int textWidth = Math.Max(0, bounds.Right - textLeft - owner.Px(6));
        TextDraw.Draw(g, label, font, new Rectangle(textLeft, bounds.Y, textWidth, height), colors.Fore, TextDraw.LeftMiddle);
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

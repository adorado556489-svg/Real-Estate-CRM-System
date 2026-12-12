using System.Drawing.Drawing2D;
using System.Reflection;

namespace RealEstate.desktop.Styling;

/// <summary>
/// Provides access to the official embedded Gold geometric A logo image and multi-resolution
/// application window icon across the consolidated WinForms desktop client.
/// </summary>
internal static class BrandLogo
{
    private const string LogoPngResourceName = "RealEstate.desktop.Assets.brand-logo.png";
    private const string LogoIcoResourceName = "RealEstate.desktop.Assets.brand-logo.ico";

    private static readonly Lazy<Image?> LazyLogoImage = new(LoadLogoImage);
    private static readonly Lazy<Icon?> LazyAppIcon = new(LoadAppIcon);

    public static Image? LogoImage => LazyLogoImage.Value;

    public static Icon? AppIcon => LazyAppIcon.Value;

    public static void ApplyWindowIcon(Form form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var icon = AppIcon;
        if (icon is not null)
        {
            form.Icon = icon;
        }
    }

    public static void Draw(
        Graphics g,
        RectangleF bounds,
        bool drawPlate = false,
        Color? plateColor = null,
        Color? plateBorderColor = null,
        float plateRadius = 0f)
    {
        if (bounds.Width <= 2f || bounds.Height <= 2f)
        {
            return;
        }

        var prevInterpolation = g.InterpolationMode;
        var prevPixelOffset = g.PixelOffsetMode;
        var prevCompositing = g.CompositingQuality;

        try
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            GraphicsQuality.Apply(g);

            RectangleF imageBounds = bounds;
            if (drawPlate)
            {
                using var path = Shapes.RoundedRect(bounds, plateRadius);
                using (var fillBrush = new SolidBrush(plateColor ?? Theme.PureWhite))
                {
                    g.FillPath(fillBrush, path);
                }

                if (plateBorderColor.HasValue)
                {
                    using var borderPen = new Pen(plateBorderColor.Value, 1f);
                    g.DrawPath(borderPen, path);
                }

                float inset = Math.Max(2f, bounds.Width * 0.14f);
                imageBounds = new RectangleF(
                    bounds.X + inset,
                    bounds.Y + inset,
                    Math.Max(2f, bounds.Width - inset * 2f),
                    Math.Max(2f, bounds.Height - inset * 2f));
            }

            var img = LogoImage;
            if (img is not null)
            {
                float scale = Math.Min(imageBounds.Width / img.Width, imageBounds.Height / img.Height);
                float drawW = img.Width * scale;
                float drawH = img.Height * scale;
                float drawX = imageBounds.X + (imageBounds.Width - drawW) / 2f;
                float drawY = imageBounds.Y + (imageBounds.Height - drawH) / 2f;
                g.DrawImage(img, new RectangleF(drawX, drawY, drawW, drawH));
                return;
            }

            // Designer fallback when embedded resources are unavailable at design time
            DrawVectorFallback(g, imageBounds);
        }
        finally
        {
            g.InterpolationMode = prevInterpolation;
            g.PixelOffsetMode = prevPixelOffset;
            g.CompositingQuality = prevCompositing;
        }
    }

    private static Image? LoadLogoImage()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(LogoPngResourceName);
            if (stream is null)
            {
                return null;
            }

            using var temp = Image.FromStream(stream);
            return new Bitmap(temp);
        }
        catch
        {
            return null;
        }
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(LogoIcoResourceName);
            return stream is null ? null : new Icon(stream);
        }
        catch
        {
            return null;
        }
    }

    private static void DrawVectorFallback(Graphics g, RectangleF bounds)
    {
        float cx = bounds.X + bounds.Width / 2f;
        float topY = bounds.Y + bounds.Height * 0.10f;
        float bottomY = bounds.Bottom - bounds.Height * 0.10f;
        float halfW = bounds.Width * 0.34f;
        using var pen = new Pen(Theme.RoyalGold, Math.Max(1.5f, bounds.Width * 0.08f))
        {
            LineJoin = LineJoin.Miter,
            StartCap = LineCap.Flat,
            EndCap = LineCap.Flat,
        };
        g.DrawLines(pen,
        [
            new PointF(cx - halfW, bottomY),
            new PointF(cx, topY),
            new PointF(cx + halfW, bottomY),
        ]);
    }
}

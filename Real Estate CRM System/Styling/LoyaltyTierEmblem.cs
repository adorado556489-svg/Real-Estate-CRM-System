using System.Drawing.Drawing2D;

namespace RealEstate.desktop.Styling;

public enum LoyaltyTierKind
{
    Standard,
    Silver,
    Gold,
    Platinum,
}

public enum LoyaltyEmblemSize
{
    Compact,
    Medium,
    Prominent,
}

/// <summary>
/// Renders sculpted metallic loyalty award emblems (heraldic shield medallion paired with a
/// beveled swallowtail ribbon) for Standard, Silver, Gold, and Platinum membership tiers.
/// Visual presentation only; preserves API tier codes and qualification rules unchanged.
/// </summary>
internal static class LoyaltyTierEmblem
{
    private sealed record EmblemPalette(
        Color RibbonTop,
        Color RibbonMid,
        Color RibbonBottom,
        Color ShieldTop,
        Color ShieldMid,
        Color ShieldBottom,
        Color OuterBorder,
        Color InnerHighlight,
        Color DarkBevel,
        Color Text,
        Color TextSheen,
        Color InsigniaLight,
        Color InsigniaMid,
        Color InsigniaDark,
        Color InsigniaAccent);

    private readonly record struct EmblemSpec(
        float ShieldWidth,
        float ShieldHeight,
        float RibbonHeight,
        float RibbonTextPadLeft,
        float RibbonTextPadRight,
        float SwallowtailDepth,
        float MinTotalWidth,
        float FontPointSize);

    private static readonly EmblemPalette StandardPalette = new(
        RibbonTop: Color.FromArgb(232, 230, 224),
        RibbonMid: Color.FromArgb(207, 203, 194),
        RibbonBottom: Color.FromArgb(177, 172, 162),
        ShieldTop: Color.FromArgb(238, 236, 231),
        ShieldMid: Color.FromArgb(210, 206, 198),
        ShieldBottom: Color.FromArgb(174, 169, 159),
        OuterBorder: Color.FromArgb(120, 115, 105),
        InnerHighlight: Color.FromArgb(247, 245, 240),
        DarkBevel: Color.FromArgb(148, 143, 134),
        Text: Color.FromArgb(34, 33, 30),
        TextSheen: Color.FromArgb(240, 238, 233),
        InsigniaLight: Color.FromArgb(246, 244, 239),
        InsigniaMid: Color.FromArgb(195, 190, 181),
        InsigniaDark: Color.FromArgb(132, 127, 118),
        InsigniaAccent: Color.FromArgb(156, 151, 142));

    private static readonly EmblemPalette SilverPalette = new(
        RibbonTop: Color.FromArgb(242, 246, 250),
        RibbonMid: Color.FromArgb(206, 214, 225),
        RibbonBottom: Color.FromArgb(154, 165, 182),
        ShieldTop: Color.FromArgb(248, 251, 255),
        ShieldMid: Color.FromArgb(211, 219, 230),
        ShieldBottom: Color.FromArgb(150, 161, 178),
        OuterBorder: Color.FromArgb(90, 102, 120),
        InnerHighlight: Color.FromArgb(255, 255, 255),
        DarkBevel: Color.FromArgb(118, 130, 148),
        Text: Color.FromArgb(23, 23, 23),
        TextSheen: Color.FromArgb(246, 249, 253),
        InsigniaLight: Color.FromArgb(255, 255, 255),
        InsigniaMid: Color.FromArgb(221, 229, 239),
        InsigniaDark: Color.FromArgb(126, 138, 156),
        InsigniaAccent: Color.FromArgb(255, 255, 255));

    // Royal Gold #D4A63B, Champagne #F2E4AF, Bronze #9A6F17
    private static readonly EmblemPalette GoldPalette = new(
        RibbonTop: Color.FromArgb(244, 218, 128),
        RibbonMid: Color.FromArgb(212, 166, 59),
        RibbonBottom: Color.FromArgb(154, 111, 23),
        ShieldTop: Color.FromArgb(249, 228, 148),
        ShieldMid: Color.FromArgb(212, 166, 59),
        ShieldBottom: Color.FromArgb(150, 106, 20),
        OuterBorder: Color.FromArgb(105, 73, 12),
        InnerHighlight: Color.FromArgb(255, 243, 196),
        DarkBevel: Color.FromArgb(132, 92, 16),
        Text: Color.FromArgb(23, 23, 23),
        TextSheen: Color.FromArgb(252, 233, 164),
        InsigniaLight: Color.FromArgb(255, 247, 208),
        InsigniaMid: Color.FromArgb(242, 228, 175),
        InsigniaDark: Color.FromArgb(154, 111, 23),
        InsigniaAccent: Color.FromArgb(255, 250, 224));

    private static readonly EmblemPalette PlatinumPalette = new(
        RibbonTop: Color.FromArgb(254, 252, 244),
        RibbonMid: Color.FromArgb(242, 228, 175),
        RibbonBottom: Color.FromArgb(196, 177, 122),
        ShieldTop: Color.FromArgb(255, 254, 248),
        ShieldMid: Color.FromArgb(242, 228, 175),
        ShieldBottom: Color.FromArgb(189, 170, 114),
        OuterBorder: Color.FromArgb(118, 99, 54),
        InnerHighlight: Color.FromArgb(255, 255, 255),
        DarkBevel: Color.FromArgb(156, 138, 86),
        Text: Color.FromArgb(23, 23, 23),
        TextSheen: Color.FromArgb(255, 253, 245),
        InsigniaLight: Color.FromArgb(255, 255, 255),
        InsigniaMid: Color.FromArgb(247, 240, 210),
        InsigniaDark: Color.FromArgb(148, 126, 70),
        InsigniaAccent: Color.FromArgb(212, 166, 59));

    private static readonly int SystemDpi = ReadSystemDpi();
    private static readonly object FontLock = new();
    private static readonly Dictionary<(LoyaltyEmblemSize Size, int Dpi), Font> EmblemFontCache = [];

    public static bool TryParseTier(string? value, out LoyaltyTierKind tier)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            tier = LoyaltyTierKind.Standard;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "standard":
                tier = LoyaltyTierKind.Standard;
                return true;
            case "silver":
                tier = LoyaltyTierKind.Silver;
                return true;
            case "gold":
                tier = LoyaltyTierKind.Gold;
                return true;
            case "platinum":
                tier = LoyaltyTierKind.Platinum;
                return true;
            default:
                tier = LoyaltyTierKind.Standard;
                return false;
        }
    }

    public static string GetDisplayLabel(LoyaltyTierKind tier) => tier switch
    {
        LoyaltyTierKind.Silver => "SILVER",
        LoyaltyTierKind.Gold => "GOLD",
        LoyaltyTierKind.Platinum => "PLATINUM",
        _ => "STANDARD",
    };

    public static Size MeasureSize(Control owner, LoyaltyTierKind tier, LoyaltyEmblemSize size)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var spec = GetSpec(size);
        var font = GetEmblemFont(size, owner.DeviceDpi);
        string label = GetDisplayLabel(tier);
        var textSize = TextDraw.Measure(label, font);

        float shieldW = owner.PxF(spec.ShieldWidth);
        float shieldH = owner.PxF(spec.ShieldHeight);
        float shieldVisibleOverlap = shieldW * 0.42f;
        float textPadL = owner.PxF(spec.RibbonTextPadLeft);
        float textPadR = owner.PxF(spec.RibbonTextPadRight);
        float notchDepth = owner.PxF(spec.SwallowtailDepth);
        float minTotalW = owner.PxF(spec.MinTotalWidth);

        float desiredRibbonW = shieldVisibleOverlap + textPadL + textSize.Width + textPadR + notchDepth;
        float shieldLead = shieldW * 0.58f;
        int totalW = (int)Math.Ceiling(Math.Max(minTotalW, shieldLead + desiredRibbonW)) + 2;
        int totalH = (int)Math.Ceiling(shieldH) + owner.Px(3);
        return new Size(totalW, totalH);
    }

    public static Rectangle Draw(
        Graphics g,
        Control owner,
        LoyaltyTierKind tier,
        int x,
        int centerY,
        LoyaltyEmblemSize size = LoyaltyEmblemSize.Compact,
        bool alignRight = false,
        int maxWidth = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(owner);

        var palette = GetPalette(tier);
        var spec = GetSpec(size);
        var font = GetEmblemFont(size, owner.DeviceDpi);
        string label = GetDisplayLabel(tier);
        var textSize = TextDraw.Measure(g, label, font);

        float shieldW = owner.PxF(spec.ShieldWidth);
        float shieldH = owner.PxF(spec.ShieldHeight);
        float ribbonH = owner.PxF(spec.RibbonHeight);
        float textPadL = owner.PxF(spec.RibbonTextPadLeft);
        float textPadR = owner.PxF(spec.RibbonTextPadRight);
        float notchDepth = owner.PxF(spec.SwallowtailDepth);
        float minTotalW = owner.PxF(spec.MinTotalWidth);

        float shieldLead = shieldW * 0.58f;
        float shieldOverlap = shieldW * 0.42f;
        float rawTotalW = Math.Max(minTotalW, shieldLead + shieldOverlap + textPadL + textSize.Width + textPadR + notchDepth);
        int cappedMaxW = maxWidth <= 0 ? 0 : (int)Math.Floor((float)maxWidth);
        if (cappedMaxW <= owner.Px(28))
        {
            return Rectangle.Empty;
        }

        float totalW = Math.Min(rawTotalW, cappedMaxW);
        int widthInt = (int)Math.Ceiling(totalW);
        int heightInt = (int)Math.Ceiling(shieldH);

        float left = alignRight ? x - totalW : x;
        float shieldLeft = left;
        float shieldTop = centerY - shieldH / 2f;
        float ribbonStartX = shieldLeft + shieldLead;
        float ribbonRightX = left + totalW;
        float ribbonTop = centerY - ribbonH / 2f;
        float ribbonBottom = ribbonTop + ribbonH;

        var shieldRect = new RectangleF(shieldLeft, shieldTop, shieldW, shieldH);
        var prevSmooth = g.SmoothingMode;
        var prevPixelOffset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            // 1. Metallic Swallowtail Award Ribbon
            if (ribbonRightX - ribbonStartX > notchDepth + 6f)
            {
                using var ribbonPath = CreateSwallowtailRibbonPath(ribbonStartX, ribbonTop, ribbonRightX, ribbonBottom, notchDepth);

                // Subtle bottom drop shadow for depth
                using (var shadowPath = (GraphicsPath)ribbonPath.Clone())
                using (var shadowMatrix = new Matrix())
                using (var shadowBrush = new SolidBrush(Color.FromArgb(42, Theme.Midnight)))
                {
                    shadowMatrix.Translate(0f, owner.PxF(1.4f));
                    shadowPath.Transform(shadowMatrix);
                    g.FillPath(shadowBrush, shadowPath);
                }

                // Full-bleed metallic 3-stop gradient
                var ribbonBounds = new RectangleF(ribbonStartX, ribbonTop, ribbonRightX - ribbonStartX, ribbonH);
                using (var ribbonBrush = new LinearGradientBrush(ribbonBounds, palette.RibbonTop, palette.RibbonBottom, LinearGradientMode.Vertical))
                {
                    ribbonBrush.InterpolationColors = new ColorBlend
                    {
                        Colors = [palette.RibbonTop, palette.RibbonMid, palette.RibbonBottom],
                        Positions = [0f, 0.48f, 1f],
                    };
                    g.FillPath(ribbonBrush, ribbonPath);
                }

                // Upper metallic sheen + engraved inner top/bottom bevel lines
                var clipState = g.Save();
                g.SetClip(ribbonPath, CombineMode.Intersect);
                var upperSheen = new RectangleF(ribbonBounds.X, ribbonBounds.Y, ribbonBounds.Width, ribbonBounds.Height * 0.48f);
                using (var sheenBrush = new LinearGradientBrush(
                           upperSheen,
                           Color.FromArgb(95, palette.InnerHighlight),
                           Color.FromArgb(8, palette.InnerHighlight),
                           LinearGradientMode.Vertical))
                {
                    g.FillRectangle(sheenBrush, upperSheen);
                }

                float trimInset = owner.PxF(2.2f);
                using (var topTrimPen = new Pen(Color.FromArgb(185, palette.InnerHighlight), owner.PxF(0.95f)))
                using (var bottomTrimPen = new Pen(Color.FromArgb(120, palette.DarkBevel), owner.PxF(0.95f)))
                {
                    g.DrawLine(topTrimPen, ribbonStartX, ribbonTop + trimInset, ribbonRightX - 1f, ribbonTop + trimInset);
                    g.DrawLine(bottomTrimPen, ribbonStartX, ribbonBottom - trimInset, ribbonRightX - 1f, ribbonBottom - trimInset);
                }
                g.Restore(clipState);

                // Crisp outer metallic border
                using (var ribbonBorderPen = new Pen(palette.OuterBorder, owner.PxF(1.15f)) { LineJoin = LineJoin.Round })
                {
                    g.DrawPath(ribbonBorderPen, ribbonPath);
                }
            }

            // 2. Crisp Tier Name Lettering centered inside the Ribbon Body (ClearType sharp)
            float textAreaLeft = shieldRect.Right + owner.PxF(3f);
            float textAreaRight = ribbonRightX - notchDepth - owner.PxF(3f);
            if (textAreaRight - textAreaLeft > owner.PxF(14f))
            {
                int textX = (int)Math.Round(textAreaLeft);
                int textY = (int)Math.Round(ribbonTop);
                int textW = Math.Max(1, (int)Math.Round(textAreaRight - textAreaLeft));
                int textH = Math.Max(1, (int)Math.Round(ribbonH));

                var sheenRect = new Rectangle(textX, textY + 1, textW, textH);
                TextDraw.Draw(g, label, font, sheenRect, Color.FromArgb(145, palette.TextSheen), TextDraw.CenterMiddle);

                var mainTextRect = new Rectangle(textX, textY, textW, textH);
                TextDraw.Draw(g, label, font, mainTextRect, palette.Text, TextDraw.CenterMiddleEllipsis);
            }

            // 3. Sculpted Heraldic Shield Medallion overlapping the ribbon anchor
            using var shieldPath = CreateShieldPath(shieldRect);

            // Shield cast shadow onto ribbon junction
            using (var shieldShadow = (GraphicsPath)shieldPath.Clone())
            using (var matrix = new Matrix())
            using (var shadowBrush = new SolidBrush(Color.FromArgb(52, Theme.Midnight)))
            {
                matrix.Translate(owner.PxF(1.1f), owner.PxF(1.5f));
                shieldShadow.Transform(matrix);
                g.FillPath(shadowBrush, shieldShadow);
            }

            // Full-bleed metallic shield fill
            using (var shieldBrush = new LinearGradientBrush(shieldRect, palette.ShieldTop, palette.ShieldBottom, LinearGradientMode.ForwardDiagonal))
            {
                shieldBrush.InterpolationColors = new ColorBlend
                {
                    Colors = [palette.ShieldTop, palette.ShieldMid, palette.ShieldBottom],
                    Positions = [0f, 0.45f, 1f],
                };
                g.FillPath(shieldBrush, shieldPath);
            }

            // Left-half diagonal bevel gloss highlight inside shield (architectural metal facet)
            var shieldClip = g.Save();
            g.SetClip(shieldPath, CombineMode.Intersect);
            using (var facetBrush = new LinearGradientBrush(
                       shieldRect,
                       Color.FromArgb(90, palette.InnerHighlight),
                       Color.FromArgb(0, palette.InnerHighlight),
                       LinearGradientMode.Horizontal))
            {
                g.FillRectangle(facetBrush, shieldRect.X, shieldRect.Y, shieldRect.Width * 0.52f, shieldRect.Height);
            }
            g.Restore(shieldClip);

            // Recessed double metallic inner shield rim
            float rimPad = owner.PxF(2.2f);
            var innerRect = RectangleF.Inflate(shieldRect, -rimPad, -rimPad);
            using (var innerShield = CreateShieldPath(innerRect))
            using (var rimPen = new Pen(Color.FromArgb(190, palette.InnerHighlight), owner.PxF(0.95f)))
            {
                g.DrawPath(rimPen, innerShield);
            }

            // Outer metallic shield border
            using (var shieldBorder = new Pen(palette.OuterBorder, owner.PxF(1.25f)) { LineJoin = LineJoin.Round })
            {
                g.DrawPath(shieldBorder, shieldPath);
            }

            // 4. Tier-Unique Heraldic Insignia inside the Shield
            var insigniaCenter = new PointF(
                shieldRect.X + shieldRect.Width / 2f,
                shieldRect.Y + shieldRect.Height * 0.44f);
            DrawTierInsignia(g, owner, tier, palette, insigniaCenter, shieldRect.Width);
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevPixelOffset;
        }

        return new Rectangle(
            (int)Math.Floor(left),
            (int)Math.Floor(shieldTop),
            widthInt,
            heightInt);
    }

    private static GraphicsPath CreateSwallowtailRibbonPath(float left, float top, float right, float bottom, float notchDepth)
    {
        float midY = (top + bottom) / 2f;
        float notchApexX = Math.Max(left + 4f, right - notchDepth);
        float radius = 2.5f;

        var path = new GraphicsPath();
        path.AddArc(left, top, radius * 2, radius * 2, 180, 90);
        path.AddLine(left + radius, top, right, top);
        path.AddLine(right, top, notchApexX, midY);
        path.AddLine(notchApexX, midY, right, bottom);
        path.AddLine(right, bottom, left + radius, bottom);
        path.AddArc(left, bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath CreateShieldPath(RectangleF bounds)
    {
        float l = bounds.Left;
        float r = bounds.Right;
        float t = bounds.Top;
        float b = bounds.Bottom;
        float w = bounds.Width;
        float h = bounds.Height;
        float cx = l + w / 2f;
        float crestLift = h * 0.06f;
        float shoulderY = t + h * 0.14f;
        float taperY = t + h * 0.56f;

        var path = new GraphicsPath();
        // Gently arched top crest
        path.AddBezier(
            new PointF(l + w * 0.08f, shoulderY),
            new PointF(l + w * 0.28f, t - crestLift * 0.3f),
            new PointF(cx - w * 0.16f, t),
            new PointF(cx, t));
        path.AddBezier(
            new PointF(cx, t),
            new PointF(cx + w * 0.16f, t),
            new PointF(r - w * 0.28f, t - crestLift * 0.3f),
            new PointF(r - w * 0.08f, shoulderY));

        // Right sculpted flank down to pointed apex
        path.AddLine(r - w * 0.08f, shoulderY, r - w * 0.03f, taperY);
        path.AddBezier(
            new PointF(r - w * 0.03f, taperY),
            new PointF(r - w * 0.08f, t + h * 0.80f),
            new PointF(cx + w * 0.18f, t + h * 0.92f),
            new PointF(cx, b));

        // Left sculpted flank up from pointed apex
        path.AddBezier(
            new PointF(cx, b),
            new PointF(cx - w * 0.18f, t + h * 0.92f),
            new PointF(l + w * 0.08f, t + h * 0.80f),
            new PointF(l + w * 0.03f, taperY));
        path.AddLine(l + w * 0.03f, taperY, l + w * 0.08f, shoulderY);
        path.CloseFigure();
        return path;
    }

    private static void DrawTierInsignia(
        Graphics g,
        Control owner,
        LoyaltyTierKind tier,
        EmblemPalette palette,
        PointF center,
        float shieldWidth)
    {
        float stroke = owner.PxF(0.95f);

        switch (tier)
        {
            case LoyaltyTierKind.Standard:
            {
                float rOuter = shieldWidth * 0.22f;
                float rInner = shieldWidth * 0.085f;
                var outerRect = new RectangleF(center.X - rOuter, center.Y - rOuter, rOuter * 2f, rOuter * 2f);
                using var ringPen = new Pen(palette.InsigniaDark, stroke * 1.3f);
                g.DrawEllipse(ringPen, outerRect);

                using var dotBrush = new SolidBrush(palette.InsigniaDark);
                g.FillEllipse(dotBrush, center.X - rInner, center.Y - rInner, rInner * 2f, rInner * 2f);
                break;
            }
            case LoyaltyTierKind.Silver:
            {
                float outerR = shieldWidth * 0.30f;
                float innerR = outerR * 0.34f;
                using var star = CreateStarPath(center, points: 4, outerRadius: outerR, innerRadius: innerR);
                FillFacetedStar(g, star, palette, stroke);
                break;
            }
            case LoyaltyTierKind.Gold:
            {
                float outerR = shieldWidth * 0.29f;
                float innerR = outerR * 0.44f;
                using var star = CreateStarPath(center, points: 5, outerRadius: outerR, innerRadius: innerR);
                FillFacetedStar(g, star, palette, stroke);
                break;
            }
            case LoyaltyTierKind.Platinum:
            {
                // Pinnacle 4-point primary star + secondary diagonal rays + luminous Royal Gold diamond core
                float mainOuter = shieldWidth * 0.32f;
                float mainInner = mainOuter * 0.30f;
                float secOuter = mainOuter * 0.68f;
                float secInner = mainOuter * 0.22f;

                using (var secondaryStar = CreateStarPath(center, points: 4, outerRadius: secOuter, innerRadius: secInner, startAngleDeg: -45f))
                using (var secBrush = new SolidBrush(palette.InsigniaMid))
                using (var secPen = new Pen(palette.InsigniaDark, stroke * 0.8f) { LineJoin = LineJoin.Round })
                {
                    g.FillPath(secBrush, secondaryStar);
                    g.DrawPath(secPen, secondaryStar);
                }

                using (var primaryStar = CreateStarPath(center, points: 4, outerRadius: mainOuter, innerRadius: mainInner))
                {
                    FillFacetedStar(g, primaryStar, palette, stroke * 0.9f);
                }

                float gemR = mainOuter * 0.22f;
                var gemPts = new[]
                {
                    new PointF(center.X, center.Y - gemR),
                    new PointF(center.X + gemR, center.Y),
                    new PointF(center.X, center.Y + gemR),
                    new PointF(center.X - gemR, center.Y),
                };
                using (var gemBrush = new SolidBrush(palette.InsigniaAccent))
                using (var gemPen = new Pen(palette.OuterBorder, stroke * 0.7f))
                {
                    g.FillPolygon(gemBrush, gemPts);
                    g.DrawPolygon(gemPen, gemPts);
                }
                break;
            }
        }
    }

    private static void FillFacetedStar(Graphics g, GraphicsPath star, EmblemPalette palette, float stroke)
    {
        var bounds = star.GetBounds();
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            using var brush = new LinearGradientBrush(bounds, palette.InsigniaLight, palette.InsigniaMid, LinearGradientMode.ForwardDiagonal);
            g.FillPath(brush, star);
        }

        using var outline = new Pen(palette.InsigniaDark, stroke) { LineJoin = LineJoin.Round };
        g.DrawPath(outline, star);
    }

    private static GraphicsPath CreateStarPath(
        PointF center,
        int points,
        float outerRadius,
        float innerRadius,
        float startAngleDeg = -90f)
    {
        var path = new GraphicsPath();
        int totalVertices = points * 2;
        var vertices = new PointF[totalVertices];
        double step = Math.PI / points;
        double startRad = startAngleDeg * Math.PI / 180.0;

        for (int i = 0; i < totalVertices; i++)
        {
            double angle = startRad + i * step;
            float r = (i % 2 == 0) ? outerRadius : innerRadius;
            vertices[i] = new PointF(
                center.X + (float)(Math.Cos(angle) * r),
                center.Y + (float)(Math.Sin(angle) * r));
        }

        path.AddPolygon(vertices);
        path.CloseFigure();
        return path;
    }

    private static EmblemPalette GetPalette(LoyaltyTierKind tier) => tier switch
    {
        LoyaltyTierKind.Silver => SilverPalette,
        LoyaltyTierKind.Gold => GoldPalette,
        LoyaltyTierKind.Platinum => PlatinumPalette,
        _ => StandardPalette,
    };

    private static EmblemSpec GetSpec(LoyaltyEmblemSize size) => size switch
    {
        LoyaltyEmblemSize.Medium => new EmblemSpec(
            ShieldWidth: 30f,
            ShieldHeight: 37f,
            RibbonHeight: 27f,
            RibbonTextPadLeft: 10f,
            RibbonTextPadRight: 10f,
            SwallowtailDepth: 7f,
            MinTotalWidth: 112f,
            FontPointSize: 8.25f),
        LoyaltyEmblemSize.Prominent => new EmblemSpec(
            ShieldWidth: 36f,
            ShieldHeight: 45f,
            RibbonHeight: 33f,
            RibbonTextPadLeft: 12f,
            RibbonTextPadRight: 12f,
            SwallowtailDepth: 8.5f,
            MinTotalWidth: 132f,
            FontPointSize: 9.25f),
        _ => new EmblemSpec(
            ShieldWidth: 25f,
            ShieldHeight: 31f,
            RibbonHeight: 23f,
            RibbonTextPadLeft: 8f,
            RibbonTextPadRight: 8f,
            SwallowtailDepth: 6f,
            MinTotalWidth: 94f,
            FontPointSize: 7.5f),
    };

    private static Font GetEmblemFont(LoyaltyEmblemSize size, int dpi)
    {
        int effectiveDpi = dpi > 0 ? dpi : SystemDpi;
        lock (FontLock)
        {
            if (EmblemFontCache.TryGetValue((size, effectiveDpi), out var cached))
            {
                return cached;
            }

            float pt = GetSpec(size).FontPointSize;
            var font = new Font("Segoe UI", pt * effectiveDpi / SystemDpi, FontStyle.Bold, GraphicsUnit.Point);
            EmblemFontCache[(size, effectiveDpi)] = font;
            return font;
        }
    }

    private static int ReadSystemDpi()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return Math.Max(96, (int)Math.Round(g.DpiY));
    }
}

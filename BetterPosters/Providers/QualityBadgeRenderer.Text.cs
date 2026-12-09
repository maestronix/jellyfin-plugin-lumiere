using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BetterPosters.Configuration;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BetterPosters.Providers;

/// <content>
/// Fonts and text drawing shared by every badge and the studio posters.
/// </content>
public static partial class QualityBadgeRenderer
{
    // btttr.cc's resolution chip uses an Arial-style bold: Arimo (same shapes and widths as Arial, free to ship)
    internal static Font ChipFont(float size) => Fonts.Value[3].CreateFont(Math.Max(1f, size), FontStyle.Regular);

    internal static Font Font(int weight, float size)
    {
        var families = Fonts.Value;
        var family = weight >= 800 ? families[2] : weight >= 700 ? families[1] : families[0];
        return family.CreateFont(Math.Max(1f, size), FontStyle.Regular);
    }

    private static FontFamily[] LoadFonts()
    {
        var collection = new FontCollection();
        var asm = typeof(QualityBadgeRenderer).Assembly;
        FontFamily Load(string weight)
        {
            using var stream = asm.GetManifestResourceStream("BetterPosters.Fonts.FunnelSans-" + weight + ".ttf")
                ?? throw new InvalidOperationException("Embedded font missing: " + weight);
            return collection.Add(stream);
        }

        using var arimo = asm.GetManifestResourceStream("BetterPosters.Fonts.Arimo-700.ttf")
            ?? throw new InvalidOperationException("Embedded font missing: Arimo");
        return [Load("500"), Load("700"), Load("800"), collection.Add(arimo)];
    }

    private static IPath RoundedRect(float x, float y, float w, float h, float r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2f);
        var pts = new List<PointF>();
        void Arc(float cx, float cy, float start)
        {
            for (var i = 0; i <= 6; i++)
            {
                var a = (start + (90f * i / 6f)) * MathF.PI / 180f;
                pts.Add(new PointF(cx + (r * MathF.Cos(a)), cy + (r * MathF.Sin(a))));
            }
        }

        Arc(x + w - r, y + r, 270);
        Arc(x + w - r, y + h - r, 0);
        Arc(x + r, y + h - r, 90);
        Arc(x + r, y + r, 180);
        return new Polygon(new LinearLineSegment(pts.ToArray()));
    }

    // letter spacing (em): only the wide-spaced small capitals use it; tiny values are left to the font
    internal static float Advance(string text, Font font, float tracking)
    {
        if (Math.Abs(tracking) < 0.05f)
        {
            return TextMeasurer.MeasureAdvance(text, new TextOptions(font)).Width;
        }

        var w = 0f;
        foreach (var ch in text)
        {
            w += TextMeasurer.MeasureAdvance(ch.ToString(), new TextOptions(font)).Width + (tracking * font.Size);
        }

        return w - (tracking * font.Size);
    }

    internal static void DrawText(IImageProcessingContext ctx, string text, Font font, float tracking, float x, float centerY, Color color)
        => DrawText(ctx, text, font, tracking, x, centerY, Brushes.Solid(color));

    internal static void DrawText(IImageProcessingContext ctx, string text, Font font, float tracking, float x, float centerY, Brush color)
    {
        if (Math.Abs(tracking) < 0.05f)
        {
            DrawRun(ctx, text, font, x, centerY, color);
            return;
        }

        foreach (var ch in text)
        {
            var c = ch.ToString();
            DrawRun(ctx, c, font, x, centerY, color);
            x += TextMeasurer.MeasureAdvance(c, new TextOptions(font)).Width + (tracking * font.Size);
        }
    }

    private static void DrawRun(IImageProcessingContext ctx, string text, Font font, float x, float centerY, Brush color)
    {
        ctx.DrawText(
            new RichTextOptions(font)
            {
                Origin = new PointF(x, centerY),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            },
            text,
            color);
    }
}

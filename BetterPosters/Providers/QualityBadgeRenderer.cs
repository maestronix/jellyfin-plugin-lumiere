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

/// <summary>
/// Draws the quality badges onto a poster, in the same look as the Ushereats theme's poster badges:
/// a row centred near the top - the Dolby logo (with ATMOS / VISION underneath), the HDR kind, and a light
/// resolution chip - in Funnel Sans, with a soft shadow so it reads on any artwork.
/// Sizes are the theme's (designed for a ~185 px wide poster card) scaled to the poster's real width.
/// </summary>
public static class QualityBadgeRenderer
{
    private const float DesignWidth = 185f;
    private const float PlatePadX = 7f;
    private const float PlatePadY = 4.5f;
    private static readonly Lazy<FontFamily[]> Fonts = new(LoadFonts);

    /// <summary>
    /// Draws the badges onto the poster.
    /// </summary>
    /// <param name="posterBytes">The poster image (any format ImageSharp reads).</param>
    /// <param name="quality">What to show.</param>
    /// <param name="untaggedBytes">The same poster without btttr.cc's trend tag ("Oscar Nominee"...), when trend tags are on:
    /// comparing the two finds the tag, so the badges sit just under it instead of on top of it.</param>
    /// <param name="style">How the badges look.</param>
    /// <param name="languages">The audio / subtitle language row under the badges, or null for none.</param>
    /// <param name="tintImages">Draw uploaded badge images in the style's colour.</param>
    /// <param name="shade">A soft shade behind the badges when the poster is bright there.</param>
    /// <returns>The poster as a JPEG with the badges on it.</returns>
    public static byte[] ApplyBadge(byte[] posterBytes, QualityInfo quality, byte[]? untaggedBytes = null, BadgeStyle style = BadgeStyle.Flat, LanguageLine? languages = null, bool tintImages = false, bool shade = false)
    {
        ArgumentNullException.ThrowIfNull(posterBytes);
        ArgumentNullException.ThrowIfNull(quality);

        using var image = Image.Load<Rgba32>(posterBytes);
        if (quality.HasAnything || languages is not null)
        {
            var below = 0;
            if (untaggedBytes is not null)
            {
                try
                {
                    using var plain = Image.Load<Rgba32>(untaggedBytes);
                    below = TagBottom(image, plain);
                }
                catch (Exception ex) when (ex is ImageFormatException or UnknownImageFormatException)
                {
                    below = 0;
                }
            }

            Draw(image, quality, below, style, languages, tintImages, shade);
        }

        using var output = new MemoryStream();
        image.SaveAsJpeg(output, new JpegEncoder { Quality = 95, ColorType = JpegEncodingColor.YCbCrRatio444 });
        return output.ToArray();
    }

    /// <summary>
    /// Draws the badges onto an image already in memory.
    /// </summary>
    /// <param name="image">The poster.</param>
    /// <param name="quality">What to show.</param>
    /// <param name="below">Keep the badges below this row (the bottom of a trend tag), 0 for none.</param>
    /// <param name="style">How the badges look.</param>
    /// <param name="languages">The audio / subtitle language row under the badges, or null for none.</param>
    /// <param name="tintImages">Draw uploaded badge images in the style's colour.</param>
    /// <param name="shade">A soft shade behind the badges when the poster is bright there (not with Glass, which has its own plate).</param>
    public static void Draw(Image<Rgba32> image, QualityInfo quality, int below = 0, BadgeStyle style = BadgeStyle.Flat, LanguageLine? languages = null, bool tintImages = false, bool shade = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(quality);

        var s = image.Width / DesignWidth;
        var parts = BuildParts(quality, s, image, style, tintImages);
        if (parts.Count == 0)
        {
            if (languages is not null)
            {
                DrawLanguages(image, languages, below > 0 ? below + (7 * s) : 12.6f * s, image.Width / DesignWidth, style);
            }

            return;
        }

        var gap = 9 * s;
        var total = -gap;
        foreach (var p in parts)
        {
            total += p.Width + gap;
        }

        // never wider than the poster (small posters / long rows): shrink to fit
        // glass: the plate's side padding counts too
        var maxWidth = image.Width - (20 * s) - (style == BadgeStyle.Glass ? 2 * PlatePadX * s : 0);
        if (total > maxWidth)
        {
            var k = maxWidth / total;
            s *= k;
            parts = BuildParts(quality, s, image, style, tintImages);
            gap = 9 * s;
            total = -gap;
            foreach (var p in parts)
            {
                total += p.Width + gap;
            }
        }

        var rowHeight = 17 * s;
        // no tag: the chip's top edge where btttr.cc puts it (37 px down on a 500 x 750 poster)
        var top = below > 0 ? below + (7 * s) : 12.6f * s;

        // the edition ("EXTENDED EDITION") in small spaced capitals under the row
        var edition = quality.Edition;
        var editionFont = Font(700, 5.6f * s);
        var editionWidth = edition is null ? 0 : Advance(edition, editionFont, 0.3f);
        if (edition is not null && editionWidth > image.Width - (24 * s))
        {
            editionFont = Font(700, 5.6f * s * (image.Width - (24 * s)) / editionWidth);
            editionWidth = Advance(edition, editionFont, 0.3f);
        }

        var editionH = edition is null ? 0 : 8.5f * s;
        var centerY = top + (rowHeight / 2f);
        var x = (image.Width - total) / 2f;

        if (shade && style != BadgeStyle.Glass)
        {
            Shade(image, x - (10 * s), top - (5 * s), total + (20 * s), rowHeight + editionH + (10 * s), s);
        }

        if (style == BadgeStyle.Glass)
        {
            var plateW = Math.Max(total, editionWidth) + (2 * PlatePadX * s);
            DrawPlate(image, (image.Width - plateW) / 2f, top - (PlatePadY * s), plateW, rowHeight + editionH + (2 * PlatePadY * s), s);
        }

        // white marks, or chrome for Metallic (a bright-dark-bright band across the row, like polished metal)
        Brush ink = style == BadgeStyle.Metallic
            ? new LinearGradientBrush(
                new PointF(0, top - (1 * s)),
                new PointF(0, top + rowHeight + (1 * s)),
                GradientRepetitionMode.None,
                new ColorStop(0f, Color.FromRgb(255, 255, 255)),
                new ColorStop(0.4f, Color.FromRgb(222, 224, 228)),
                new ColorStop(0.5f, Color.FromRgb(120, 124, 130)),
                new ColorStop(0.7f, Color.FromRgb(196, 200, 206)),
                new ColorStop(1f, Color.FromRgb(245, 246, 248)))
            : Brushes.Solid(Color.White);

        // everything is drawn on its own layer first, so the shadow can be made from it
        using var layer = new Image<Rgba32>(image.Width, (int)Math.Min(image.Height, Math.Ceiling(top + rowHeight + editionH + (16 * s))));
        var editionX = (image.Width - editionWidth) / 2f;
        var editionY = top + rowHeight + (4.6f * s);
        layer.Mutate(ctx =>
        {
            // Metallic: a dark edge just under the chrome marks, so they still read on bright artwork
            if (style == BadgeStyle.Metallic)
            {
                var edge = Brushes.Solid(Color.FromRgba(18, 18, 22, 210));
                var ex = x;
                foreach (var p in parts)
                {
                    if (p is not ChipPart and not ImagePart)
                    {
                        foreach (var (dx, dy) in new[] { (0f, 0.7f), (-0.35f, 0.35f), (0.35f, 0.35f), (0f, -0.3f) })
                        {
                            p.Draw(ctx, ex + (dx * s), centerY + (dy * s), edge);
                        }
                    }

                    ex += p.Width + gap;
                }

                if (edition is not null)
                {
                    foreach (var (dx, dy) in new[] { (0f, 0.6f), (-0.3f, 0.3f), (0.3f, 0.3f) })
                    {
                        DrawText(ctx, edition, editionFont, 0.3f, editionX + (dx * s), editionY + (dy * s), edge);
                    }
                }
            }

            foreach (var p in parts)
            {
                p.Draw(ctx, x, centerY, ink);
                x += p.Width + gap;
            }

            if (edition is not null)
            {
                DrawText(ctx, edition, editionFont, 0.3f, editionX, editionY, ink is SolidBrush ? Brushes.Solid(Color.FromRgba(255, 255, 255, 235)) : ink);
            }
        });

        using var shadow = layer.Clone(ctx => ctx
            .ProcessPixelRowsAsVector4(row =>
            {
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = new System.Numerics.Vector4(0, 0, 0, row[i].W * 0.6f);
                }
            })
            .GaussianBlur(Math.Max(1f, 2f * s)));

        image.Mutate(ctx =>
        {
            ctx.DrawImage(shadow, new Point(0, (int)Math.Round((style == BadgeStyle.Flat ? 1 : 1.6f) * s)), 1f);
            ctx.DrawImage(layer, new Point(0, 0), 1f);
        });

        if (languages is not null)
        {
            // just under the badges (under the glass plate for Glass), at the full size even if the row above shrank
            var rowBottom = top + rowHeight + editionH + (style == BadgeStyle.Glass ? PlatePadY * s : 0);
            DrawLanguages(image, languages, rowBottom + (4 * s), image.Width / DesignWidth, style);
        }
    }

    // bright artwork under the badges (white walls, sky, snow): a soft fade from the top edge, darkest at the very
    // top and gone just under the badges, across the whole width - like the dimmed top of a streaming app's
    // artwork, not a box or a blob. Only on bright tops, and only as strong as the brightness needs.
    private static void Shade(Image<Rgba32> image, float x, float y, float w, float h, float s)
    {
        var rect = new Rectangle((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Ceiling(w), (int)Math.Ceiling(h));
        rect.Intersect(new Rectangle(0, 0, image.Width, image.Height));
        if (rect.Width < 4 || rect.Height < 4)
        {
            return;
        }

        double sum = 0;
        var n = 0;
        for (var yy = rect.Top; yy < rect.Bottom; yy += 3)
        {
            for (var xx = rect.Left; xx < rect.Right; xx += 3)
            {
                var p = image[xx, yy];
                sum += ((0.2126 * p.R) + (0.7152 * p.G) + (0.0722 * p.B)) / 255.0;
                n++;
            }
        }

        var brightness = n == 0 ? 0 : sum / n;
        if (brightness < 0.42)
        {
            return;   // dark enough already: nothing added
        }

        // 0.42 (mid grey) -> a light touch; 0.8+ (near white) -> 62 % black at the very top edge
        var strength = (float)Math.Clamp((brightness - 0.42) / 0.38, 0.0, 1.0);
        var top = 0.22f + (0.40f * strength);
        var end = Math.Min(image.Height, rect.Bottom + (26 * s));
        byte A(float k) => (byte)Math.Round(255 * top * k);
        image.Mutate(c => c.Fill(
            new LinearGradientBrush(
                new PointF(0, 0),
                new PointF(0, end),
                GradientRepetitionMode.None,
                new ColorStop(0f, Color.FromRgba(0, 0, 0, A(1f))),
                new ColorStop(0.3f, Color.FromRgba(0, 0, 0, A(0.78f))),
                new ColorStop(0.55f, Color.FromRgba(0, 0, 0, A(0.45f))),
                new ColorStop(0.8f, Color.FromRgba(0, 0, 0, A(0.15f))),
                new ColorStop(1f, Color.FromRgba(0, 0, 0, 0))),
            new RectangleF(0, 0, image.Width, end)));
    }

    // the poster under rect, blurred: blurs a wider area and cuts rect out of it, so a small rect can take a
    // big blur (and the edges aren't pulled in from outside the crop)
    private static Image<Rgba32> Blurred(Image<Rgba32> image, Rectangle rect, float sigma)
    {
        var pad = (int)Math.Ceiling(sigma * 3);
        var outer = Rectangle.Inflate(rect, pad, pad);
        outer.Intersect(new Rectangle(0, 0, image.Width, image.Height));
        var maxSigma = Math.Max(1f, (Math.Min(outer.Width, outer.Height) - 1) / 6f);
        using var area = image.Clone(c => c.Crop(outer).GaussianBlur(Math.Min(sigma, maxSigma)));
        return area.Clone(c => c.Crop(new Rectangle(rect.X - outer.X, rect.Y - outer.Y, rect.Width, rect.Height)));
    }

    // the language row: [speaker EN FR JA] [CC EN ES], each group on a small dark (or frosted) pill
    private static void DrawLanguages(Image<Rgba32> image, LanguageLine line, float top, float s, BadgeStyle style)
    {
        var groups = new List<(bool Subs, IReadOnlyList<string> Codes, int More)>();
        if (line.Audio.Count > 0 || line.AudioMore > 0)
        {
            groups.Add((false, line.Audio, line.AudioMore));
        }

        if (line.Subtitles.Count > 0 || line.SubtitlesMore > 0)
        {
            groups.Add((true, line.Subtitles, line.SubtitlesMore));
        }

        if (groups.Count == 0)
        {
            return;
        }

        float Measure(float k, out List<float> widths)
        {
            widths = [];
            var font = Font(800, 5.3f * k);
            var total = 0f;
            foreach (var g in groups)
            {
                var w = (2.6f * k) + (6.4f * k);   // left padding + icon
                foreach (var c in g.Codes)
                {
                    w += (1.6f * k) + Advance(c, font, 0) + (2.6f * k);
                }

                if (g.More > 0)
                {
                    w += (1.8f * k) + Advance("+" + g.More.ToString(CultureInfo.InvariantCulture), font, 0);
                }

                w += 2.6f * k;   // right padding
                widths.Add(w);
                total += w;
            }

            return total + ((groups.Count - 1) * 4.5f * k);
        }

        var totalWidth = Measure(s, out var groupWidths);
        var maxWidth = image.Width - (20 * s);
        if (totalWidth > maxWidth)
        {
            s *= maxWidth / totalWidth;
            totalWidth = Measure(s, out groupWidths);
        }

        var h = 9.6f * s;
        var chipH = 6.6f * s;
        var font = Font(800, 5.3f * s);
        var x = (image.Width - totalWidth) / 2f;
        var cy = top + (h / 2f);
        var r = 3.2f * s;

        // pills first (Glass: frosted, so the blurred poster is cut from the poster as it is now)
        var gx = x;
        for (var i = 0; i < groups.Count; i++)
        {
            var w = groupWidths[i];
            var rect = new Rectangle((int)Math.Floor(gx), (int)Math.Floor(top), (int)Math.Ceiling(w), (int)Math.Ceiling(h));
            rect.Intersect(new Rectangle(0, 0, image.Width, image.Height));
            if (rect.Width > 2 && rect.Height > 2)
            {
                if (style == BadgeStyle.Glass)
                {
                    using var glass = Blurred(image, rect, Math.Max(1f, 4f * s));
                    glass.Mutate(c => c.Fill(Color.FromRgba(255, 255, 255, 60)));
                    using var shape = new Image<Rgba32>(rect.Width, rect.Height);
                    shape.Mutate(c => c.Fill(Color.White, RoundedRect(0, 0, rect.Width, rect.Height, r)));
                    glass.ProcessPixelRows(shape, (g, m) =>
                    {
                        for (var row = 0; row < g.Height; row++)
                        {
                            var gr = g.GetRowSpan(row);
                            var mr = m.GetRowSpan(row);
                            for (var j = 0; j < gr.Length; j++)
                            {
                                gr[j].A = mr[j].A;
                            }
                        }
                    });
                    glass.Mutate(c => c.Draw(Color.FromRgba(255, 255, 255, 80), Math.Max(1f, 0.45f * s), RoundedRect(0.5f, 0.5f, rect.Width - 1, rect.Height - 1, r)));
                    image.Mutate(c => c.DrawImage(glass, new Point(rect.X, rect.Y), 1f));
                }
                else
                {
                    var fill = style == BadgeStyle.Metallic ? Color.FromRgba(12, 10, 6, 135) : Color.FromRgba(0, 0, 0, 108);
                    image.Mutate(c => c.Fill(fill, RoundedRect(gx, top, w, h, r)));
                }
            }

            gx += w + (4.5f * s);
        }

        image.Mutate(ctx =>
        {
            var px = x;
            var text = Color.FromRgb(28, 36, 40);
            for (var i = 0; i < groups.Count; i++)
            {
                var (subs, codes, more) = groups[i];
                var cx = px + (2.6f * s);
                if (subs)
                {
                    DrawCc(ctx, cx, cy, s);
                }
                else
                {
                    DrawSpeaker(ctx, cx, cy, s);
                }

                cx += 6.4f * s;
                foreach (var code in codes)
                {
                    cx += 1.6f * s;
                    var cw = Advance(code, font, 0) + (2.6f * s);
                    var chip = RoundedRect(cx, cy - (chipH / 2f), cw, chipH, 1.6f * s);
                    if (style == BadgeStyle.Metallic)
                    {
                        ctx.Fill(
                            new LinearGradientBrush(
                                new PointF(cx, cy - (chipH / 2f)),
                                new PointF(cx + cw, cy + (chipH / 2f)),
                                GradientRepetitionMode.None,
                                new ColorStop(0f, Color.FromRgb(249, 231, 168)),
                                new ColorStop(0.45f, Color.FromRgb(214, 173, 74)),
                                new ColorStop(0.6f, Color.FromRgb(255, 241, 194)),
                                new ColorStop(1f, Color.FromRgb(196, 148, 52))),
                            chip);
                    }
                    else
                    {
                        ctx.Fill(Color.FromRgba(255, 255, 255, 236), chip);
                    }

                    DrawText(ctx, code, font, 0, cx + (1.3f * s), cy + (0.2f * s), style == BadgeStyle.Metallic ? Color.FromRgb(30, 24, 12) : text);
                    cx += cw;
                }

                if (more > 0)
                {
                    cx += 1.8f * s;
                    DrawText(ctx, "+" + more.ToString(CultureInfo.InvariantCulture), font, 0, cx, cy + (0.2f * s), Color.FromRgba(255, 255, 255, 215));
                }

                px += groupWidths[i] + (4.5f * s);
            }
        });
    }

    // speaker: a small box and cone, with two sound waves
    private static void DrawSpeaker(IImageProcessingContext ctx, float x, float cy, float s)
    {
        var k = 5.4f * s / 7f;
        var oy = cy - (3.5f * k);
        PointF P(float px, float py) => new(x + (px * k), oy + (py * k));
        ctx.Fill(Color.White, new Polygon(new LinearLineSegment(P(0, 2.3f), P(1.8f, 2.3f), P(4f, 0.4f), P(4f, 6.6f), P(1.8f, 4.7f), P(0, 4.7f))));
        foreach (var radius in new[] { 1.5f, 2.9f })
        {
            var pts = new List<PointF>();
            for (var i = 0; i <= 10; i++)
            {
                var a = (-50f + (100f * i / 10f)) * MathF.PI / 180f;
                pts.Add(P(4.4f + (radius * MathF.Cos(a)), 3.5f + (radius * MathF.Sin(a))));
            }

            ctx.Draw(Color.White, Math.Max(1f, 0.55f * k), new SixLabors.ImageSharp.Drawing.Path(new LinearLineSegment(pts.ToArray())));
        }
    }

    // subtitles: a small white box with "CC" in it
    private static void DrawCc(IImageProcessingContext ctx, float x, float cy, float s)
    {
        var w = 5.6f * s;
        var h = 4.3f * s;
        ctx.Fill(Color.White, RoundedRect(x, cy - (h / 2f), w, h, 0.9f * s));
        var f = Font(800, 3.1f * s);
        var tw = Advance("CC", f, 0);
        DrawText(ctx, "CC", f, 0, x + ((w - tw) / 2f), cy + (0.15f * s), Color.FromRgb(20, 20, 24));
    }

    // Glass: a frosted plate behind the whole row - the poster blurred under it, a white sheen that fades
    // downwards, a thin bright rim, and a soft shadow so it floats above the art
    private static void DrawPlate(Image<Rgba32> image, float x, float y, float w, float h, float s)
    {
        var rect = new Rectangle((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Ceiling(w), (int)Math.Ceiling(h));
        rect.Intersect(new Rectangle(0, 0, image.Width, image.Height));
        if (rect.Width < 4 || rect.Height < 4)
        {
            return;
        }

        var r = 5.5f * s;
        var pad = (int)Math.Ceiling(10 * s);
        using (var shadow = new Image<Rgba32>(rect.Width + (2 * pad), rect.Height + (2 * pad)))
        {
            shadow.Mutate(c => c
                .Fill(Color.FromRgba(0, 0, 0, 110), RoundedRect(pad, pad + (2.5f * s), rect.Width, rect.Height, r))
                .GaussianBlur(Math.Max(1f, 4f * s)));
            image.Mutate(c => c.DrawImage(shadow, new Point(rect.X - pad, rect.Y - pad), 1f));
        }

        using var glass = Blurred(image, rect, Math.Max(1f, 5f * s));
        glass.Mutate(c => c.Fill(new LinearGradientBrush(
            new PointF(0, 0),
            new PointF(0, rect.Height),
            GradientRepetitionMode.None,
            new ColorStop(0f, Color.FromRgba(255, 255, 255, 84)),
            new ColorStop(1f, Color.FromRgba(255, 255, 255, 22)))));
        using var shape = new Image<Rgba32>(rect.Width, rect.Height);
        shape.Mutate(c => c.Fill(Color.White, RoundedRect(0, 0, rect.Width, rect.Height, r)));
        glass.ProcessPixelRows(shape, (g, m) =>
        {
            for (var row = 0; row < g.Height; row++)
            {
                var gr = g.GetRowSpan(row);
                var mr = m.GetRowSpan(row);
                for (var i = 0; i < gr.Length; i++)
                {
                    gr[i].A = mr[i].A;
                }
            }
        });
        glass.Mutate(c => c
            .Draw(Color.FromRgba(255, 255, 255, 70), Math.Max(1f, 0.55f * s), RoundedRect(0.5f, 0.5f, rect.Width - 1, rect.Height - 1, r))
            .Draw(Color.FromRgba(255, 255, 255, 150), Math.Max(1f, 0.5f * s), new Polygon(new LinearLineSegment(new PointF(r, 0.8f * s), new PointF(rect.Width - r, 0.8f * s)))));
        image.Mutate(c => c.DrawImage(glass, new Point(rect.X, rect.Y), 1f));
    }

    /// <summary>
    /// Finds the bottom of btttr.cc's trend tag, the tab that hangs from the top edge ("Oscar Nominee", "À Binger"):
    /// a block of one colour centred at the top, with text in it. 0 when there's none.
    /// It reads the tagged poster's own shape rather than its difference from the untagged one: btttr.cc sometimes
    /// crops the two differently, so they differ everywhere.
    /// </summary>
    /// <param name="tagged">The poster with the tag.</param>
    /// <param name="plain">The same poster without it (only used to check the tag has text in it).</param>
    /// <returns>The row just under the tag, or 0.</returns>
    internal static int TagBottom(Image<Rgba32> tagged, Image<Rgba32> plain)
    {
        if (tagged.Width != plain.Width || tagged.Height != plain.Height || tagged.Height < 40)
        {
            return 0;
        }

        static bool Near(Rgba32 a, Rgba32 b, int tolerance)
            => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < tolerance;

        var w = tagged.Width;
        var h = tagged.Height;
        const int Y0 = 2;
        var tag = tagged[w / 2, Y0];

        // the tag's width along the top: a full-width run is the artwork's own background, not a tag
        int left = w / 2, right = w / 2;
        while (left > 0 && Near(tagged[left - 1, Y0], tag, 40))
        {
            left--;
        }

        while (right < w - 1 && Near(tagged[right + 1, Y0], tag, 40))
        {
            right++;
        }

        var width = right - left + 1;
        if (width < w * 0.12 || width > w * 0.9)
        {
            return 0;
        }

        // its height: down the inside of each side (the padding beside the text), where the colour ends
        int Edge(int x)
        {
            int last = Y0, miss = 0;
            for (var y = Y0; y < h / 6; y++)
            {
                if (Near(tagged[x, y], tag, 48))
                {
                    last = y;
                    miss = 0;
                }
                else if (++miss > 2)
                {
                    break;
                }
            }

            return last + 1;
        }

        var bottom = Math.Max(Edge(left + (int)(width * 0.06)), Edge(right - (int)(width * 0.06)));
        if (bottom < h * 0.03 || bottom > h * 0.13)
        {
            return 0;
        }

        // a tag has text in it: inside the block, the tagged poster differs from the untagged one somewhere
        int changed = 0, samples = 0;
        for (var y = Y0; y < bottom; y += 2)
        {
            for (var x = left; x <= right; x += 2)
            {
                samples++;
                var a = tagged[x, y];
                var b = plain[x, y];
                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 60)
                {
                    changed++;
                }
            }
        }

        if (changed < samples * 0.03)
        {
            return 0;
        }

        // btttr.cc's tags are always the same height (70 px on a 750 px poster); a dark tag over dark art can
        // look taller than it is
        return Math.Min(bottom, (int)Math.Round(h * 70f / 750f));
    }

    /// <summary>
    /// The keys of the badges a quality shows (to look up uploaded badge images, and for the poster signature).
    /// </summary>
    /// <param name="q">The quality.</param>
    /// <returns>The keys.</returns>
    public static IEnumerable<string> BadgeKeys(QualityInfo q)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (q.DolbyVision)
        {
            yield return "dolbyvision";
        }

        if (DolbyAudioKey(q.DolbyAudio) is { } dolby)
        {
            yield return dolby;
        }

        if (DtsKey(q.Dts) is { } dts)
        {
            yield return dts;
        }

        if (HdrKey(q.Hdr) is { } hdr)
        {
            yield return hdr;
        }

        if (q.Imax)
        {
            yield return "imax";
        }

        if (q.Resolution is not null)
        {
            yield return "res-" + q.Resolution.ToLowerInvariant();
        }

        if (q.ThreeD)
        {
            yield return "3d";
        }
    }

    private static string? DolbyAudioKey(string? a) => a switch
    {
        "ATMOS" => "atmos",
        "TRUEHD" => "truehd",
        "DIGITAL+" => "digitalplus",
        "DIGITAL" => "digital",
        _ => null
    };

    private static string? DtsKey(string? d) => d switch
    {
        "DTS:X" => "dtsx",
        "DTS-HD MA" => "dtshdma",
        "DTS" => "dts",
        _ => null
    };

    private static string? HdrKey(string? h) => h switch
    {
        "HDR10+" => "hdr10plus",
        "HDR" => "hdr",
        "HLG" => "hlg",
        _ => null
    };

    // an uploaded image for this badge, if there is one
    private static List<Part> BuildParts(QualityInfo q, float s, Image<Rgba32> poster, BadgeStyle style, bool tint)
    {
        Part? Custom(string? key, float k) => key is not null && BadgeImages.Get(key) is { } img ? new ImagePart(img, k, tint ? style : null) : null;
        var parts = new List<Part>();
        var visionImage = q.DolbyVision ? Custom("dolbyvision", s) : null;
        var dolbyAudioImage = Custom(DolbyAudioKey(q.DolbyAudio), s);
        if (visionImage is null && dolbyAudioImage is null)
        {
            if (q.DolbyVision || q.DolbyAudio is not null)
            {
                var sub = string.Join(" · ", new[] { q.DolbyAudio, q.DolbyVision ? "VISION" : null }.Where2());
                parts.Add(new DolbyPart(sub, s));
            }
        }
        else
        {
            // with an uploaded image for either, Vision and the audio become two badges
            if (q.DolbyVision)
            {
                parts.Add(visionImage ?? new DolbyPart("VISION", s));
            }

            if (q.DolbyAudio is not null)
            {
                parts.Add(dolbyAudioImage ?? new DolbyPart(q.DolbyAudio, s));
            }
        }

        if (Custom(DtsKey(q.Dts), s) is { } dtsImage)
        {
            parts.Add(dtsImage);
        }
        else if (q.Dts is not null)
        {
            // two lines like the Dolby mark, in Lumière's own font (not DTS's logo)
            var (word, sub) = q.Dts switch
            {
                "DTS:X" => ("DTS:X", "IMMERSIVE"),
                "DTS-HD MA" => ("DTS-HD", "MASTER AUDIO"),
                _ => ("DTS", "SURROUND")
            };
            parts.Add(new StackPart(word, sub, s));
        }

        // any codec: a 5.1 FLAC, Opus or AAC track shows its channels too, just without an audio format badge
        if (q.Channels is not null)
        {
            parts.Add(new TextPart(q.Channels, Font(700, 8 * s), 0.02f));
        }

        if (Custom(HdrKey(q.Hdr), s) is { } hdrImage)
        {
            parts.Add(hdrImage);
        }
        else if (q.Hdr is not null)
        {
            parts.Add(new TextPart(q.Hdr, Font(800, 11 * s), 0.02f));
        }

        if (q.Imax && Custom("imax", s) is { } imaxImage)
        {
            parts.Add(imaxImage);
        }
        else if (q.Imax)
        {
            // plain letters like HDR, in Lumière's own font (not IMAX's logo)
            parts.Add(new TextPart("IMAX", Font(800, 11 * s), 0.06f));
        }

        if (q.Resolution is not null)
        {
            parts.Add(Custom("res-" + q.Resolution.ToLowerInvariant(), s) ?? new ChipPart(q.Resolution, s, poster, style));
        }

        if (q.ThreeD)
        {
            parts.Add(Custom("3d", s) ?? new ChipPart("3D", s, poster, style));
        }

        return parts;
    }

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

    private abstract class Part
    {
        public float Width { get; protected set; }

        public abstract void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink);
    }

    // resolution chip measured from btttr.cc's own quality badge (500 px poster: 40 px tall chip, ~21 px
    // capitals, ~12 px side padding, ~8 px corners, near-black bold text on light grey), at the 185 px design size
    private sealed class ChipPart : Part
    {
        private readonly string _text;
        private readonly Font _font;
        private readonly float _s;
        private readonly float _textWidth;
        private readonly Image<Rgba32> _poster;
        private readonly BadgeStyle _style;

        // btttr.cc's letters sit tighter and heavier than plain Arial bold
        private const float Tracking = -0.05f;

        public ChipPart(string text, float s, Image<Rgba32> poster, BadgeStyle style)
        {
            _text = text;
            _s = s;
            _poster = poster;
            _style = style;
            _font = ChipFont(11.3f * s);
            _textWidth = Advance(text, _font, Tracking);
            Width = Math.Max(15 * s, _textWidth + (7.2f * s));
        }

        // btttr.cc's chip: frosted light glass over the poster, the letters cut out of it (the poster shows
        // through them, darkened), Arial-style bold, small round corners
        public override void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink)
        {
            if (_style == BadgeStyle.Metallic)
            {
                DrawGold(ctx, x, centerY);
                return;
            }

            if (_style == BadgeStyle.Glass)
            {
                DrawSolid(ctx, x, centerY);
                return;
            }

            var h = 14.8f * _s;
            var rect = new Rectangle((int)Math.Round(x), (int)Math.Round(centerY - (h / 2f)), (int)Math.Round(Width), (int)Math.Round(h));
            rect.Intersect(new Rectangle(0, 0, _poster.Width, _poster.Height));
            if (rect.Width < 2 || rect.Height < 2)
            {
                return;
            }

            using var under = _poster.Clone(c => c.Crop(rect));
            using var glass = under.Clone(c => c.GaussianBlur(Math.Max(1f, 2.5f * _s)).Fill(Color.FromRgba(240, 240, 238, 230)));
            using var letters = under.Clone(c => c.Fill(Color.FromRgba(0, 0, 0, 118)));
            using var mask = new Image<Rgba32>(rect.Width, rect.Height);
            mask.Mutate(c =>
            {
                // drawn twice, a hair apart sideways: the heavier weight of btttr.cc's letters
                foreach (var dx in new[] { -0.22f * _s, 0.22f * _s })
                {
                    var cx = ((rect.Width - _textWidth) / 2f) + dx;
                    foreach (var ch in _text)
                    {
                        var t = ch.ToString();
                        c.DrawText(
                            new RichTextOptions(_font)
                            {
                                Origin = new PointF(cx, (rect.Height / 2f) + (0.3f * _s)),
                                HorizontalAlignment = HorizontalAlignment.Left,
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            t,
                            Color.White);
                        cx += Advance(t, _font, 0) + (Tracking * _font.Size);
                    }
                }
            });
            using var shape = new Image<Rgba32>(rect.Width, rect.Height);
            shape.Mutate(c => c.Fill(Color.White, RoundedRect(0, 0, rect.Width, rect.Height, 3f * _s)));

            glass.ProcessPixelRows(letters, mask, (g, l, m) =>
            {
                for (var y = 0; y < g.Height; y++)
                {
                    var gr = g.GetRowSpan(y);
                    var lr = l.GetRowSpan(y);
                    var mr = m.GetRowSpan(y);
                    for (var i = 0; i < gr.Length; i++)
                    {
                        var a = mr[i].A / 255f;
                        if (a > 0)
                        {
                            gr[i] = new Rgba32(
                                (byte)((gr[i].R * (1 - a)) + (lr[i].R * a)),
                                (byte)((gr[i].G * (1 - a)) + (lr[i].G * a)),
                                (byte)((gr[i].B * (1 - a)) + (lr[i].B * a)),
                                255);
                        }
                    }
                }
            });
            glass.ProcessPixelRows(shape, (g, m) =>
            {
                for (var y = 0; y < g.Height; y++)
                {
                    var gr = g.GetRowSpan(y);
                    var mr = m.GetRowSpan(y);
                    for (var i = 0; i < gr.Length; i++)
                    {
                        gr[i].A = mr[i].A;
                    }
                }
            });

            ctx.DrawImage(glass, new Point(rect.X, rect.Y), 1f);
        }

        // Metallic: a raised gold bar - diagonal gold sheen, a darker gold edge underneath for depth,
        // a bright bevel line along the top, and the letters pressed into it
        private void DrawGold(IImageProcessingContext ctx, float x, float centerY)
        {
            var s = _s;
            var h = 14.8f * s;
            var r = 3f * s;
            var y = centerY - (h / 2f);
            var depth = 1.6f * s;
            ctx.Fill(Color.FromRgb(96, 66, 14), RoundedRect(x, y + depth, Width, h, r));
            ctx.Fill(Color.FromRgb(140, 100, 30), RoundedRect(x, y + (depth * 0.5f), Width, h, r));
            ctx.Fill(
                new LinearGradientBrush(
                    new PointF(x, y),
                    new PointF(x + Width, y + h),
                    GradientRepetitionMode.None,
                    new ColorStop(0f, Color.FromRgb(249, 231, 168)),
                    new ColorStop(0.3f, Color.FromRgb(214, 173, 74)),
                    new ColorStop(0.5f, Color.FromRgb(255, 241, 194)),
                    new ColorStop(0.72f, Color.FromRgb(184, 134, 43)),
                    new ColorStop(1f, Color.FromRgb(243, 217, 138))),
                RoundedRect(x, y, Width, h, r));
            ctx.Draw(Color.FromRgba(255, 250, 225, 170), Math.Max(1f, 0.45f * s), new Polygon(new LinearLineSegment(new PointF(x + r, y + (0.55f * s)), new PointF(x + Width - r, y + (0.55f * s)))));
            ctx.Draw(Color.FromRgba(110, 75, 12, 150), Math.Max(1f, 0.35f * s), RoundedRect(x, y, Width, h, r));
            Letters(ctx, x, centerY + (0.5f * s), Color.FromRgba(255, 244, 205, 190));
            Letters(ctx, x, centerY, Color.FromRgb(30, 24, 12));
        }

        // Glass: a solid white chip with a faint shade at the bottom and dark letters, sitting on the plate
        private void DrawSolid(IImageProcessingContext ctx, float x, float centerY)
        {
            var s = _s;
            var h = 14.8f * s;
            var y = centerY - (h / 2f);
            ctx.Fill(
                new LinearGradientBrush(
                    new PointF(0, y),
                    new PointF(0, y + h),
                    GradientRepetitionMode.None,
                    new ColorStop(0f, Color.FromRgba(255, 255, 255, 245)),
                    new ColorStop(1f, Color.FromRgba(222, 228, 230, 240))),
                RoundedRect(x, y, Width, h, 3f * s));
            Letters(ctx, x, centerY, Color.FromRgb(28, 36, 40));
        }

        // the chip's letters, centred, drawn twice a hair apart (btttr.cc's heavier weight)
        private void Letters(IImageProcessingContext ctx, float x, float centerY, Color colour)
        {
            foreach (var dx in new[] { -0.22f * _s, 0.22f * _s })
            {
                var cx = x + ((Width - _textWidth) / 2f) + dx;
                foreach (var ch in _text)
                {
                    var t = ch.ToString();
                    ctx.DrawText(
                        new RichTextOptions(_font)
                        {
                            Origin = new PointF(cx, centerY + (0.3f * _s)),
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        t,
                        colour);
                    cx += Advance(t, _font, 0) + (Tracking * _font.Size);
                }
            }
        }
    }

    // plain white wordmark: "HDR", "HDR10+", "HLG"
    private sealed class TextPart : Part
    {
        private readonly string _text;
        private readonly Font _font;
        private readonly float _tracking;

        public TextPart(string text, Font font, float tracking)
        {
            _text = text;
            _font = font;
            _tracking = tracking;
            Width = Advance(text, font, tracking);
        }

        public override void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink)
            => DrawText(ctx, _text, _font, _tracking, x, centerY, ink);
    }

    // an uploaded badge image, as tall as the chips (wide ones capped), centred on the row; with a tint, drawn as
    // a white (or chrome, for Metallic) mark in the shape of the logo
    private sealed class ImagePart : Part
    {
        private readonly Image<Rgba32> _image;
        private readonly float _h;
        private readonly BadgeStyle? _tint;

        public ImagePart(Image<Rgba32> image, float s, BadgeStyle? tint = null)
        {
            _image = image;
            _tint = tint;
            _h = 14.8f * s;
            Width = _h * image.Width / Math.Max(1, image.Height);
            if (Width > 70 * s)
            {
                _h *= 70 * s / Width;
                Width = 70 * s;
            }
        }

        public override void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink)
        {
            var w = Math.Max(1, (int)Math.Round(Width));
            var h = Math.Max(1, (int)Math.Round(_h));
            using var scaled = _image.Clone(c => c.Resize(w, h, KnownResamplers.Lanczos3));
            if (_tint is { } style)
            {
                Tint(scaled, style);
            }

            ctx.DrawImage(scaled, new Point((int)Math.Round(x), (int)Math.Round(centerY - (h / 2f))), 1f);
        }

        // the logo's shape becomes the alpha: its own transparency when it has some, otherwise its light (on a
        // dark background) or dark (on a light background) parts; then it's filled with the style's colour
        internal static void Tint(Image<Rgba32> img, BadgeStyle style)
        {
            int transparent = 0, total = img.Width * img.Height;
            img.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    foreach (var p in rows.GetRowSpan(y))
                    {
                        if (p.A < 245)
                        {
                            transparent++;
                        }
                    }
                }
            });

            static float Lum(Rgba32 p) => ((0.2126f * p.R) + (0.7152f * p.G) + (0.0722f * p.B)) / 255f;
            var useAlpha = transparent > total * 0.02;
            var darkBackground = (Lum(img[0, 0]) + Lum(img[img.Width - 1, 0]) + Lum(img[0, img.Height - 1]) + Lum(img[img.Width - 1, img.Height - 1])) / 4f < 0.5f;

            // the shape's strength per pixel, stretched so the background is fully clear and the logo fully solid
            var shape = new float[total];
            float lo = 1, hi = 0;
            img.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        var v = useAlpha ? row[x].A / 255f : darkBackground ? Lum(row[x]) : 1f - Lum(row[x]);
                        shape[(y * row.Length) + x] = v;
                        lo = Math.Min(lo, v);
                        hi = Math.Max(hi, v);
                    }
                }
            });
            if (useAlpha)
            {
                lo = 0;
            }

            // one flat colour with no transparency (a plain block): nothing to cut out, so all of it is the mark
            var flat = !useAlpha && hi - lo < 0.15f;
            var range = Math.Max(0.05f, hi - lo);
            var h = img.Height;
            img.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    // Metallic: the same bright-dark-bright band as the chrome marks, top to bottom
                    var t = h <= 1 ? 0 : (float)y / (h - 1);
                    var c = style == BadgeStyle.Metallic ? Chrome(t) : 255f;
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        var a = flat ? 1f : Math.Clamp((shape[(y * row.Length) + x] - lo) / range, 0f, 1f);
                        row[x] = new Rgba32((byte)c, (byte)c, (byte)Math.Min(255, c + 4), (byte)(a * 255));
                    }
                }
            });
        }

        private static float Chrome(float t)
        {
            (float At, float V)[] stops = [(0f, 255), (0.4f, 223), (0.5f, 122), (0.7f, 198), (1f, 246)];
            for (var i = 1; i < stops.Length; i++)
            {
                if (t <= stops[i].At)
                {
                    var k = (t - stops[i - 1].At) / (stops[i].At - stops[i - 1].At);
                    return stops[i - 1].V + ((stops[i].V - stops[i - 1].V) * k);
                }
            }

            return 246;
        }
    }

    // a word with small spaced capitals underneath ("DTS-HD" over "MASTER AUDIO"), the size of the Dolby mark
    private sealed class StackPart : Part
    {
        private readonly string _word;
        private readonly string _sub;
        private readonly float _s;
        private readonly Font _wordFont;
        private readonly Font _subFont;
        private readonly float _wordWidth;
        private readonly float _subWidth;

        public StackPart(string word, string sub, float s)
        {
            _word = word;
            _sub = sub;
            _s = s;
            _wordFont = Font(800, 10.8f * s);
            _subFont = Font(700, 5.5f * s);
            _wordWidth = Advance(word, _wordFont, 0.01f);
            _subWidth = Advance(sub, _subFont, 0.22f);
            Width = Math.Max(_wordWidth, _subWidth);
        }

        public override void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink)
        {
            var s = _s;
            var topY = centerY - (3.6f * s);
            DrawText(ctx, _word, _wordFont, 0.01f, x + ((Width - _wordWidth) / 2f), topY + (0.4f * s), ink);
            var subInk = ink is SolidBrush ? Brushes.Solid(Color.FromRgba(255, 255, 255, 230)) : ink;
            DrawText(ctx, _sub, _subFont, 0.22f, x + ((Width - _subWidth) / 2f) + (0.6f * s), topY + (7.6f * s), subInk);
        }
    }

    // the Dolby double-D mark + "Dolby", with ATMOS / VISION in small spaced capitals underneath
    private sealed class DolbyPart : Part
    {
        private readonly string _sub;
        private readonly float _s;
        private readonly Font _word;
        private readonly Font _subFont;
        private readonly float _wordWidth;
        private readonly float _subWidth;
        private readonly float _topWidth;

        public DolbyPart(string sub, float s)
        {
            _sub = sub;
            _s = s;
            _word = Font(500, 10.5f * s);
            _subFont = Font(700, 5.5f * s);
            _wordWidth = Advance("Dolby", _word, -0.01f);
            _subWidth = string.IsNullOrEmpty(sub) ? 0 : Advance(sub, _subFont, 0.22f);
            _topWidth = (13 * s) + (2 * s) + _wordWidth;
            Width = Math.Max(_topWidth, _subWidth);
        }

        public override void Draw(IImageProcessingContext ctx, float x, float centerY, Brush ink)
        {
            var s = _s;
            var hasSub = _subWidth > 0;
            var topY = hasSub ? centerY - (3.6f * s) : centerY;
            var left = x + ((Width - _topWidth) / 2f);

            // mark: 13 x 7.5, from the 24 x 14 logo (two D's back to back)
            var k = 13f * s / 24f;
            var markTop = topY - (7.5f * s / 2f);
            ctx.Fill(ink, DShape(left, markTop, k, false));
            ctx.Fill(ink, DShape(left, markTop, k, true));

            DrawText(ctx, "Dolby", _word, -0.01f, left + (15 * s), topY + (0.4f * s), ink);
            if (hasSub)
            {
                var subInk = ink is SolidBrush ? Brushes.Solid(Color.FromRgba(255, 255, 255, 230)) : ink;
                DrawText(ctx, _sub, _subFont, 0.22f, x + ((Width - _subWidth) / 2f) + (0.6f * s), topY + (7.6f * s), subInk);
            }
        }

        // left D: square edge at x=0, round side bulging right; right D mirrored at x=24
        private static IPath DShape(float ox, float oy, float k, bool mirrored)
        {
            var pts = new List<PointF>();
            PointF P(float px, float py) => new(ox + ((mirrored ? 24 - px : px) * k), oy + (py * k));
            pts.Add(P(0, 0));
            pts.Add(P(5.5f, 0));
            for (var i = 0; i <= 16; i++)
            {
                var a = (-90f + (180f * i / 16f)) * MathF.PI / 180f;
                pts.Add(P(5.5f + (4.5f * MathF.Cos(a)), 7 + (7 * MathF.Sin(a))));
            }

            pts.Add(P(0, 14));
            return new Polygon(new LinearLineSegment(pts.ToArray()));
        }
    }
}

/// <summary>
/// Small helpers.
/// </summary>
internal static class Seq
{
    /// <summary>
    /// The non-empty strings of a list.
    /// </summary>
    /// <param name="items">The list.</param>
    /// <returns>Its non-empty strings.</returns>
    public static IEnumerable<string> Where2(this IEnumerable<string?> items)
    {
        foreach (var i in items)
        {
            if (!string.IsNullOrEmpty(i))
            {
                yield return i;
            }
        }
    }
}

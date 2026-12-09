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
public static partial class QualityBadgeRenderer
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

        using var image = Imaging.Load(posterBytes);
        if (quality.HasAnything || languages is not null)
        {
            var below = 0;
            if (untaggedBytes is not null)
            {
                try
                {
                    using var plain = Imaging.Load(untaggedBytes);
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

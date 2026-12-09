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
/// The audio / subtitle language row under the badges.
/// </content>
public static partial class QualityBadgeRenderer
{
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
}

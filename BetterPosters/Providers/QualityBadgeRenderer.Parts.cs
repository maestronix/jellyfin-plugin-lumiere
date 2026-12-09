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
/// Which badges a title gets, and how each kind of badge is drawn.
/// </content>
public static partial class QualityBadgeRenderer
{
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

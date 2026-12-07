using System;
using System.Globalization;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BetterPosters.Providers;

/// <summary>
/// Backdrops and episode thumbnails: a soft fade on backdrops (for the logo and details Jellyfin puts over them), and
/// the title card on episode stills ("S1 · E3" and the episode's title over a fade at the bottom).
/// </summary>
public static class ArtRenderer
{
    /// <summary>Width of the episode thumbnails made (16:9). They're small cards even on a TV: 1080p is plenty.</summary>
    public const int EpisodeWidth = 1920;

    /// <summary>Height of the episode thumbnails made.</summary>
    public const int EpisodeHeight = 1080;

    private const int MaxBackdropWidth = 3840;

    /// <summary>
    /// A backdrop as it's saved: at most 4K wide, with an optional soft fade on the left and at the bottom.
    /// </summary>
    /// <param name="source">The backdrop.</param>
    /// <param name="fade">Add the fade.</param>
    /// <returns>JPEG bytes.</returns>
    public static byte[] Backdrop(byte[] source, bool fade)
    {
        using var image = Image.Load<Rgba32>(source);
        if (image.Width > MaxBackdropWidth)
        {
            image.Mutate(c => c.Resize(MaxBackdropWidth, 0, KnownResamplers.Lanczos3));
        }

        if (fade)
        {
            var w = image.Width;
            var h = image.Height;
            image.Mutate(c => c
                .Fill(
                    new LinearGradientBrush(
                        new PointF(0, 0),
                        new PointF(w * 0.55f, 0),
                        GradientRepetitionMode.None,
                        new ColorStop(0f, Color.FromRgba(0, 0, 0, 120)),
                        new ColorStop(0.45f, Color.FromRgba(0, 0, 0, 55)),
                        new ColorStop(1f, Color.FromRgba(0, 0, 0, 0))),
                    new RectangleF(0, 0, w * 0.55f, h))
                .Fill(
                    new LinearGradientBrush(
                        new PointF(0, h * 0.6f),
                        new PointF(0, h),
                        GradientRepetitionMode.None,
                        new ColorStop(0f, Color.FromRgba(0, 0, 0, 0)),
                        new ColorStop(0.55f, Color.FromRgba(0, 0, 0, 50)),
                        new ColorStop(1f, Color.FromRgba(0, 0, 0, 130))),
                    new RectangleF(0, h * 0.6f, w, h * 0.4f)));
        }

        return Jpeg(image);
    }

    /// <summary>
    /// An episode thumbnail: the still filling 1920 x 1080, with the title card when a label and title are given.
    /// </summary>
    /// <param name="source">The still (or the show's backdrop).</param>
    /// <param name="label">"S1 · E3", or null for no title card.</param>
    /// <param name="title">The episode's title.</param>
    /// <returns>JPEG bytes.</returns>
    public static byte[] EpisodeCard(byte[] source, string? label, string? title)
    {
        using var image = Image.Load<Rgba32>(source);
        image.Mutate(c => c.Resize(new ResizeOptions { Size = new Size(EpisodeWidth, EpisodeHeight), Mode = ResizeMode.Crop, Position = AnchorPositionMode.Center, Sampler = KnownResamplers.Lanczos3 }));
        if (label is not null)
        {
            const float W = EpisodeWidth;
            const float H = EpisodeHeight;
            image.Mutate(c => c.Fill(
                new LinearGradientBrush(
                    new PointF(0, H * 0.42f),
                    new PointF(0, H),
                    GradientRepetitionMode.None,
                    new ColorStop(0f, Color.FromRgba(0, 0, 0, 0)),
                    new ColorStop(0.35f, Color.FromRgba(0, 0, 0, 70)),
                    new ColorStop(0.7f, Color.FromRgba(0, 0, 0, 165)),
                    new ColorStop(1f, Color.FromRgba(0, 0, 0, 215))),
                new RectangleF(0, H * 0.42f, W, H * 0.58f)));

            var x = 96f;
            var max = W - (2 * x);
            var name = (title ?? string.Empty).Trim();
            var size = 88f;
            var font = QualityBadgeRenderer.Font(700, size);
            while (name.Length > 0 && size > 56 && QualityBadgeRenderer.Advance(name, font, 0) > max)
            {
                size -= 4;
                font = QualityBadgeRenderer.Font(700, size);
            }

            while (name.Length > 1 && QualityBadgeRenderer.Advance(name + "…", font, 0) > max)
            {
                name = name[..^1].TrimEnd();
            }

            if (!string.Equals(name, (title ?? string.Empty).Trim(), StringComparison.Ordinal))
            {
                name += "…";
            }

            var labelFont = QualityBadgeRenderer.Font(700, 40);
            var titleY = H - 120;
            image.Mutate(c =>
            {
                QualityBadgeRenderer.DrawText(c, label, labelFont, 0.08f, x + 4, titleY - (size * 0.5f) - 46, Color.FromRgba(232, 232, 238, 255));
                if (name.Length > 0)
                {
                    QualityBadgeRenderer.DrawText(c, name, font, 0, x, titleY, Color.White);
                }
            });
        }

        return Jpeg(image);
    }

    /// <summary>
    /// "S1 · E3" in the poster language's own letters (French "S1 · É3", Spanish "T1 · E3", German "S1 · F3"...).
    /// </summary>
    /// <param name="season">Season number.</param>
    /// <param name="episode">Episode number.</param>
    /// <param name="language">The two-letter language, or null for English.</param>
    /// <returns>The label.</returns>
    public static string EpisodeLabel(int season, int episode, string? language)
    {
        var (s, e) = (language ?? "en").Split('-')[0].ToLowerInvariant() switch
        {
            "fr" => ("S", "É"),
            "es" or "pt" => ("T", "E"),
            "de" => ("S", "F"),
            "nl" => ("S", "A"),
            "pl" => ("S", "O"),
            "sv" or "da" or "no" => ("S", "A"),
            _ => ("S", "E")
        };
        return season == 0
            ? e + episode.ToString(CultureInfo.InvariantCulture)
            : s + season.ToString(CultureInfo.InvariantCulture) + "  ·  " + e + episode.ToString(CultureInfo.InvariantCulture);
    }

    private static byte[] Jpeg(Image<Rgba32> image)
    {
        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms, new JpegEncoder { Quality = 90 });
        return ms.ToArray();
    }
}

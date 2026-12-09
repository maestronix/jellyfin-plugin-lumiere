using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterPosters.Providers;

/// <summary>
/// Every image Lumière reads goes through here: only JPEG, PNG and WebP are decoded (TIFF, GIF, BMP, EXR... are
/// refused before any decoder runs), one frame only, no metadata (ICC / EXIF profiles aren't parsed at all), and
/// nothing larger than 100 megapixels.
/// </summary>
public static class Imaging
{
    private const long MaxPixels = 100_000_000;

    private static readonly DecoderOptions Options = new()
    {
        Configuration = new SixLabors.ImageSharp.Configuration(new JpegConfigurationModule(), new PngConfigurationModule(), new WebpConfigurationModule()),
        MaxFrames = 1,
        SkipMetadata = true
    };

    /// <summary>Reads an image.</summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <returns>The image.</returns>
    public static Image<Rgba32> Load(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        CheckSize(Image.Identify(Options, bytes));
        return Image.Load<Rgba32>(Options, bytes);
    }

    /// <summary>Reads an image file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The image.</returns>
    public static Image<Rgba32> Load(string path) => Load(File.ReadAllBytes(path));

    /// <summary>An image file's size, without decoding it.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its width and height.</returns>
    public static Size SizeOf(string path)
    {
        var info = Image.Identify(Options, path);
        return new Size(info.Width, info.Height);
    }

    private static void CheckSize(ImageInfo info)
    {
        if ((long)info.Width * info.Height > MaxPixels)
        {
            throw new InvalidImageContentException("The image is too large (" + info.Width + " x " + info.Height + ").");
        }
    }
}

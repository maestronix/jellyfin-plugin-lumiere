using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterPosters.Providers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BetterPosters;

/// <summary>
/// Badge images the admin uploaded to use in place of a built-in badge (one PNG per badge, e.g. their own IMAX or
/// DTS:X artwork). Stored in the plugin's data folder; an empty slot keeps the built-in badge.
/// </summary>
public static class BadgeImages
{
    /// <summary>The largest upload accepted, in bytes.</summary>
    public const int MaxBytes = 3 * 1024 * 1024;

    // stored at most this tall: badges are drawn ~60-80 px tall on a 1000 px poster, so this stays sharp
    private const int StoredHeight = 240;

    private static readonly ConcurrentDictionary<string, Image<Rgba32>?> Cache = new(StringComparer.Ordinal);
    private static string? s_folder;

    /// <summary>
    /// Gets every badge that can have its own image: its key and the name shown on the settings page.
    /// </summary>
    public static IReadOnlyList<(string Key, string Label, string Group)> Slots { get; } =
    [
        ("res-4k", "4K", "Resolution"),
        ("res-1440p", "1440p", "Resolution"),
        ("res-1080p", "1080p", "Resolution"),
        ("res-720p", "720p", "Resolution"),
        ("res-sd", "SD", "Resolution"),
        ("hdr", "HDR", "HDR"),
        ("hdr10plus", "HDR10+", "HDR"),
        ("hlg", "HLG", "HDR"),
        ("dolbyvision", "Dolby Vision", "Dolby"),
        ("atmos", "Dolby Atmos", "Dolby"),
        ("truehd", "Dolby TrueHD", "Dolby"),
        ("digitalplus", "Dolby Digital+", "Dolby"),
        ("digital", "Dolby Digital", "Dolby"),
        ("dtsx", "DTS:X", "DTS"),
        ("dtshdma", "DTS-HD MA", "DTS"),
        ("dts", "DTS", "DTS"),
        ("imax", "IMAX", "Other"),
        ("3d", "3D", "Other")
    ];

    /// <summary>
    /// Gets or sets the folder the images live in (the plugin's data folder unless a test sets it).
    /// </summary>
    public static string Folder
    {
        get => s_folder ?? Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "badges");
        set
        {
            s_folder = value;
            Clear();
        }
    }

    /// <summary>
    /// Whether a key is one of the badges.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>True when it is.</returns>
    public static bool IsKnown(string? key) => key is not null && Slots.Any(s => s.Key == key);

    /// <summary>
    /// The uploaded image for a badge, or null to use the built-in one.
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <returns>The image (shared: don't change or dispose it), or null.</returns>
    public static Image<Rgba32>? Get(string key) => Cache.GetOrAdd(key, static k =>
    {
        try
        {
            var path = PathOf(k);
            return File.Exists(path) ? Imaging.Load(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageFormatException or UnknownImageFormatException)
        {
            return null;
        }
    });

    /// <summary>
    /// When a badge's image last changed (part of the poster signature, so new artwork redoes those posters).
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <returns>A short stamp, or null when it has no image.</returns>
    public static string? Stamp(string key)
    {
        try
        {
            var path = PathOf(key);
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the current stamp for the uploaded images used by a previously rendered poster.
    /// </summary>
    /// <param name="keys">Comma-separated badge keys saved with the applied poster.</param>
    /// <returns>The current stamp, or null when no uploaded images were used.</returns>
    public static string? StampForKeys(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys))
        {
            return null;
        }

        return string.Join(',', keys.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(key => key + "@" + (Stamp(key) ?? "-")));
    }

    /// <summary>
    /// The keys that have an uploaded image.
    /// </summary>
    /// <returns>The keys.</returns>
    public static IReadOnlyList<string> Present() => Slots.Select(s => s.Key).Where(k => File.Exists(PathOf(k))).ToList();

    /// <summary>
    /// Saves an uploaded image for a badge: checked, trimmed of empty edges, scaled down, stored as PNG.
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <param name="bytes">The uploaded file (PNG, JPEG, WebP...).</param>
    /// <returns>Null when saved, otherwise why not.</returns>
    public static string? Save(string key, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (!IsKnown(key))
        {
            return "Unknown badge.";
        }

        if (bytes.Length == 0 || bytes.Length > MaxBytes)
        {
            return "The image must be under 3 MB.";
        }

        try
        {
            using var image = Imaging.Load(bytes);
            var box = VisibleBounds(image);
            if (box.Width < 2 || box.Height < 2)
            {
                return "The image is empty.";
            }

            image.Mutate(c => c.Crop(box));
            if (image.Height > StoredHeight)
            {
                image.Mutate(c => c.Resize(0, StoredHeight, KnownResamplers.Lanczos3));
            }

            Directory.CreateDirectory(Folder);
            image.SaveAsPng(PathOf(key));
        }
        catch (Exception ex) when (ex is ImageFormatException or UnknownImageFormatException or InvalidImageContentException)
        {
            return "That file isn't an image Lumière can read (use PNG, JPEG or WebP).";
        }

        Forget(key);
        return null;
    }

    /// <summary>
    /// Removes a badge's image (back to the built-in badge).
    /// </summary>
    /// <param name="key">The badge's key.</param>
    public static void Delete(string key)
    {
        if (!IsKnown(key))
        {
            return;
        }

        var path = PathOf(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        Forget(key);
    }

    /// <summary>
    /// The file of a badge's image.
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <returns>The path.</returns>
    public static string PathOf(string key) => Path.Combine(Folder, key + ".png");

    private static void Forget(string key)
    {
        if (Cache.TryRemove(key, out var old))
        {
            old?.Dispose();
        }
    }

    private static void Clear()
    {
        foreach (var key in Cache.Keys.ToList())
        {
            Forget(key);
        }
    }

    // the image without its transparent margins, so every badge lines up by what's actually drawn
    private static Rectangle VisibleBounds(Image<Rgba32> image)
    {
        int minX = image.Width, minY = image.Height, maxX = -1, maxY = -1;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    if (row[x].A > 8)
                    {
                        minX = Math.Min(minX, x);
                        maxX = Math.Max(maxX, x);
                        minY = Math.Min(minY, y);
                        maxY = Math.Max(maxY, y);
                    }
                }
            }
        });
        return maxX < 0 ? Rectangle.Empty : new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }
}

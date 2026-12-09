using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using BetterPosters.Providers;
using SixLabors.ImageSharp;

namespace BetterPosters;

/// <summary>
/// A poster picked by hand for one title: a TMDb poster, or the one picked in Jellyfin.
/// </summary>
/// <param name="Path">The TMDb path ("/abc.jpg"), or null for the poster picked in Jellyfin.</param>
/// <param name="Textless">The TMDb poster has no text on it (so it gets the logo and info line).</param>
/// <param name="Own">The file name of the copy of the poster picked in Jellyfin, or null.</param>
public sealed record Pin(string? Path, bool Textless, string? Own = null)
{
    /// <summary>Gets what changes the poster when the pin changes.</summary>
    public string Key => Own is not null ? "own:" + Own : "tmdb:" + Path + (Textless ? ":t" : ":p");
}

/// <summary>
/// The posters picked by hand (pins.json in the data folder, copies of posters picked in Jellyfin in pins/), and
/// fingerprints of the posters Lumière saved, so a picked-in-Jellyfin poster is never one of Lumière's own.
/// </summary>
public static class Pins
{
    private static readonly JsonStore<Guid, Pin> Picked = new("pins.json");
    private static readonly JsonStore<Guid, string> Made = new("made-posters.json");

    /// <summary>Gets the folder with the copies of posters picked in Jellyfin.</summary>
    public static string Folder => System.IO.Path.Combine(Stores.Folder ?? Plugin.Instance?.DataFolderPath ?? System.IO.Path.GetTempPath(), "pins");

    /// <summary>Gets how many titles have a picked poster.</summary>
    public static int Count => Picked.Count;

    /// <summary>The titles with a picked poster.</summary>
    /// <returns>Their ids.</returns>
    public static IReadOnlyList<Guid> All() => Picked.Keys;

    /// <summary>A title's picked poster, or null.</summary>
    /// <param name="itemId">The title.</param>
    /// <returns>The pin, or null.</returns>
    public static Pin? Get(Guid itemId) => Picked.TryGet(itemId, out var pin) ? pin : null;

    /// <summary>Picks a TMDb poster for a title.</summary>
    /// <param name="itemId">The title.</param>
    /// <param name="path">The TMDb path.</param>
    /// <param name="textless">Whether it has no text on it.</param>
    public static void SetTmdb(Guid itemId, string path, bool textless)
    {
        DeleteOwnCopy(itemId);
        Picked.Set(itemId, new Pin(path, textless));
    }

    /// <summary>
    /// Keeps the poster a title has in Jellyfin as its picked poster (re-saved as a fresh JPEG).
    /// </summary>
    /// <param name="itemId">The title.</param>
    /// <param name="currentPoster">The file of its current poster.</param>
    /// <returns>Null when done, otherwise why not.</returns>
    public static string? SetOwn(Guid itemId, string? currentPoster)
    {
        if (string.IsNullOrEmpty(currentPoster) || !File.Exists(currentPoster))
        {
            return "It has no poster in Jellyfin. Pick one first: ⋯ → Edit images.";
        }

        var bytes = File.ReadAllBytes(currentPoster);
        if (IsLumieres(itemId, bytes))
        {
            return "That's Lumière's poster. Pick a different one in Jellyfin first (⋯ → Edit images), then press this again.";
        }

        try
        {
            using var image = Imaging.Load(bytes);
            Directory.CreateDirectory(Folder);
            var name = itemId.ToString("N") + "-" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".jpg";
            DeleteOwnCopy(itemId);
            image.SaveAsJpeg(System.IO.Path.Combine(Folder, name), new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 95 });
            Picked.Set(itemId, new Pin(null, false, name));
            return null;
        }
        catch (Exception ex) when (ex is ImageFormatException or UnknownImageFormatException or InvalidImageContentException)
        {
            return "Lumière can't read that poster (it takes JPEG, PNG and WebP).";
        }
    }

    /// <summary>The copy of a poster picked in Jellyfin.</summary>
    /// <param name="pin">The pin.</param>
    /// <returns>Its bytes, or null.</returns>
    public static byte[]? OwnBytes(Pin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if (pin.Own is null)
        {
            return null;
        }

        var path = System.IO.Path.Combine(Folder, System.IO.Path.GetFileName(pin.Own));
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Back to automatic for a title.</summary>
    /// <param name="itemId">The title.</param>
    /// <returns>True when it had a pin.</returns>
    public static bool Remove(Guid itemId)
    {
        DeleteOwnCopy(itemId);
        return Picked.Remove(itemId);
    }

    /// <summary>Remembers the poster Lumière saved for a title (its fingerprint only).</summary>
    /// <param name="itemId">The title.</param>
    /// <param name="bytes">The poster.</param>
    public static void MarkMade(Guid itemId, byte[] bytes) => Made.Set(itemId, Hash(bytes));

    private static bool IsLumieres(Guid itemId, byte[] bytes) => Made.TryGet(itemId, out var hash) && hash == Hash(bytes);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..32];

    private static void DeleteOwnCopy(Guid itemId)
    {
        if (Get(itemId)?.Own is { } own)
        {
            try
            {
                File.Delete(System.IO.Path.Combine(Folder, System.IO.Path.GetFileName(own)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left behind: harmless
            }
        }
    }
}

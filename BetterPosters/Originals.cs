using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BetterPosters;

/// <summary>
/// Copies of the posters Lumière replaced, so they can be put back: before a title's poster is replaced for the
/// first time, whatever poster it had (a folder.jpg someone made by hand, Jellyfin's download...) is copied here.
/// </summary>
public static class Originals
{
    private static readonly object Lock = new();
    private static Dictionary<string, string>? s_index;   // item id (N) -> backup file name
    private static string? s_folder;

    /// <summary>
    /// Gets or sets the folder the copies live in (the plugin's data folder unless a test sets it).
    /// </summary>
    public static string Folder
    {
        get => s_folder ?? Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "originals");
        set
        {
            lock (Lock)
            {
                s_folder = value;
                s_index = null;
            }
        }
    }

    /// <summary>
    /// Gets how many titles have their original poster kept.
    /// </summary>
    public static int Count
    {
        get
        {
            lock (Lock)
            {
                return Index().Count;
            }
        }
    }

    /// <summary>
    /// Keeps a copy of a title's current poster, unless one is already kept.
    /// </summary>
    /// <param name="itemId">The title.</param>
    /// <param name="currentPoster">The file of its current poster.</param>
    /// <returns>True when a copy was made (or already exists).</returns>
    public static bool Keep(Guid itemId, string? currentPoster)
    {
        if (string.IsNullOrEmpty(currentPoster) || !File.Exists(currentPoster))
        {
            return false;
        }

        lock (Lock)
        {
            var index = Index();
            var key = itemId.ToString("N");
            if (index.ContainsKey(key))
            {
                return true;
            }

            Directory.CreateDirectory(Folder);
            var name = key + Path.GetExtension(currentPoster).ToLowerInvariant();
            File.Copy(currentPoster, Path.Combine(Folder, name), true);
            index[key] = name;
            SaveIndex();
            return true;
        }
    }

    /// <summary>
    /// The kept original of a title: its file, or null.
    /// </summary>
    /// <param name="itemId">The title.</param>
    /// <returns>The path, or null.</returns>
    public static string? Get(Guid itemId)
    {
        lock (Lock)
        {
            return Index().TryGetValue(itemId.ToString("N"), out var name) && File.Exists(Path.Combine(Folder, name))
                ? Path.Combine(Folder, name)
                : null;
        }
    }

    /// <summary>
    /// The titles with a kept original.
    /// </summary>
    /// <returns>Their ids.</returns>
    public static IReadOnlyList<Guid> All()
    {
        lock (Lock)
        {
            return Index().Keys.Select(k => Guid.TryParse(k, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        }
    }

    /// <summary>
    /// Forgets a title's kept original (after it was put back), deleting the copy.
    /// </summary>
    /// <param name="itemId">The title.</param>
    public static void Forget(Guid itemId)
    {
        lock (Lock)
        {
            var index = Index();
            var key = itemId.ToString("N");
            if (!index.Remove(key, out var name))
            {
                return;
            }

            try
            {
                File.Delete(Path.Combine(Folder, name));
            }
            catch (IOException)
            {
                // left behind: harmless
            }

            SaveIndex();
        }
    }

    private static Dictionary<string, string> Index()
    {
        if (s_index is not null)
        {
            return s_index;
        }

        try
        {
            var path = Path.Combine(Folder, "index.json");
            s_index = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            s_index = new();
        }

        return s_index;
    }

    private static void SaveIndex()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "index.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(s_index));
        File.Move(path + ".tmp", path, true);
    }
}

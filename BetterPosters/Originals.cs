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
    public static bool Keep(Guid itemId, string? currentPoster) => Keep(itemId.ToString("N"), currentPoster);

    /// <summary>
    /// Keeps a copy of an image under a key: the title's id for its poster (or episode thumbnail),
    /// "id:backdrop:N" for its backdrops.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="currentPoster">The file of the image it has now.</param>
    /// <returns>True when a copy was made (or already exists).</returns>
    public static bool Keep(string key, string? currentPoster)
    {
        if (Plugin.Instance?.Configuration.KeepOriginals == false)
        {
            return false;   // turned off: nothing is kept
        }

        if (string.IsNullOrEmpty(currentPoster) || !File.Exists(currentPoster))
        {
            return false;
        }

        lock (Lock)
        {
            var index = Index();
            if (index.ContainsKey(key))
            {
                return true;
            }

            Directory.CreateDirectory(Folder);
            var name = key.Replace(':', '-') + Path.GetExtension(currentPoster).ToLowerInvariant();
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
    public static string? Get(Guid itemId) => Get(itemId.ToString("N"));

    /// <summary>
    /// The kept copy under a key: its file, or null.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>The path, or null.</returns>
    public static string? Get(string key)
    {
        lock (Lock)
        {
            return Index().TryGetValue(key, out var name) && File.Exists(Path.Combine(Folder, name))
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
    /// Every key with a kept copy ("id" for posters and episode thumbnails, "id:backdrop:N" for backdrops).
    /// </summary>
    /// <returns>The keys.</returns>
    public static IReadOnlyList<string> AllKeys()
    {
        lock (Lock)
        {
            return Index().Keys.ToList();
        }
    }

    /// <summary>
    /// Forgets a title's kept original (after it was put back), deleting the copy.
    /// </summary>
    /// <param name="itemId">The title.</param>
    public static void Forget(Guid itemId) => Forget(itemId.ToString("N"));

    /// <summary>
    /// Forgets the copy kept under a key, deleting it.
    /// </summary>
    /// <param name="key">The key.</param>
    public static void Forget(string key)
    {
        lock (Lock)
        {
            var index = Index();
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

    /// <summary>
    /// Gets how much space the kept copies take, in bytes.
    /// </summary>
    public static long Bytes
    {
        get
        {
            lock (Lock)
            {
                long total = 0;
                foreach (var name in Index().Values)
                {
                    try
                    {
                        var file = new FileInfo(Path.Combine(Folder, name));
                        total += file.Exists ? file.Length : 0;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                return total;
            }
        }
    }

    /// <summary>
    /// Deletes every kept copy without putting any back (the images Lumière made stay as they are).
    /// </summary>
    /// <returns>How many files were deleted and the space freed.</returns>
    public static (int Files, long Bytes) DeleteAll()
    {
        lock (Lock)
        {
            var files = 0;
            long bytes = 0;
            if (Directory.Exists(Folder))
            {
                foreach (var path in Directory.EnumerateFiles(Folder))
                {
                    try
                    {
                        var length = new FileInfo(path).Length;
                        File.Delete(path);
                        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        {
                            files++;
                        }

                        bytes += length;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // in use: left behind
                    }
                }
            }

            s_index = new();
            SaveIndex();
            return (files, bytes);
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

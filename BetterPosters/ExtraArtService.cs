using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterPosters.Configuration;
using BetterPosters.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace BetterPosters;

/// <summary>
/// What Lumière put on as backdrops and episode thumbnails, by key ("id:backdrop:N" for a backdrop, the episode's id
/// for its thumbnail), so unchanged ones aren't made again and Lumière's own can be told from the library's.
/// </summary>
public static class ExtraArt
{
    private static readonly object Lock = new();
    private static ConcurrentDictionary<string, string>? s_made;
    private static Timer? s_saveTimer;

    private static string StatePath => Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "applied-extra.json");

    private static ConcurrentDictionary<string, string> Made
    {
        get
        {
            if (s_made is not null)
            {
                return s_made;
            }

            lock (Lock)
            {
                if (s_made is null)
                {
                    var made = new ConcurrentDictionary<string, string>();
                    try
                    {
                        if (File.Exists(StatePath) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StatePath)) is { } data)
                        {
                            foreach (var kv in data)
                            {
                                made[kv.Key] = kv.Value;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                    {
                    }

                    s_made = made;
                }

                return s_made;
            }
        }
    }

    /// <summary>What Lumière put on under a key, or null.</summary>
    /// <param name="key">The key.</param>
    /// <returns>Its signature, or null.</returns>
    public static string? Get(string key) => Made.TryGetValue(key, out var s) ? s : null;

    /// <summary>Records what Lumière put on under a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="signature">What it was made from.</param>
    public static void Set(string key, string signature)
    {
        Made[key] = signature;
        Save();
    }

    /// <summary>Forgets a key (its original was put back).</summary>
    /// <param name="key">The key.</param>
    public static void Forget(string key)
    {
        if (Made.TryRemove(key, out _))
        {
            Save();
        }
    }

    /// <summary>Forgets everything (the next run makes every one again).</summary>
    public static void Reset()
    {
        Made.Clear();
        Save();
    }

    // written a few seconds after the last change (a run can make thousands of episode thumbnails)
    private static void Save()
    {
        lock (Lock)
        {
            s_saveTimer ??= new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
            s_saveTimer.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
        }
    }

    private static void SaveNow()
    {
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                File.WriteAllText(StatePath, JsonSerializer.Serialize(Made.ToDictionary(kv => kv.Key, kv => kv.Value)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>
/// Backdrops (TMDb's best textless one, 4K when there is one, never swapped for a smaller one) and episode thumbnails
/// (a clean 1920 x 1080 still with an optional title card). Both off unless turned on; the originals are kept and
/// "Restore" puts them back.
/// </summary>
public sealed class ExtraArtService
{
    private readonly IProviderManager _providerManager;
    private readonly PosterService _posters;
    private readonly StudioPosterBuilder _studio;
    private readonly ILogger<ExtraArtService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExtraArtService"/> class.
    /// </summary>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="posters">The poster service.</param>
    /// <param name="studio">TMDb lookups.</param>
    /// <param name="logger">The logger.</param>
    public ExtraArtService(IProviderManager providerManager, PosterService posters, StudioPosterBuilder studio, ILogger<ExtraArtService> logger)
    {
        _providerManager = providerManager;
        _posters = posters;
        _studio = studio;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Whether a title gets backdrops from Lumière (a film's main version, a show, a collection).
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>True when it does.</returns>
    public static bool TakesBackdrops(BaseItem item) => item is Movie { PrimaryVersionId: null } or Series or BoxSet;

    /// <summary>
    /// Puts TMDb's best textless backdrops on a film, show or collection.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="force">Make them again even when nothing changed.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>What happened.</returns>
    public async Task<PosterResult> ApplyBackdropsAsync(BaseItem item, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var config = Config;
        if (!config.EnableBackdrops || config.Paused || !TakesBackdrops(item) || PosterService.LeaveAlone(item) || !_posters.IsEnabledFor(item))
        {
            return PosterResult.Skipped;
        }

        var best = await _studio.BestBackdropsAsync(item, config.BackdropCount, config, cancellationToken).ConfigureAwait(false);
        if (best.Count == 0)
        {
            return PosterResult.NotAvailable;
        }

        var result = PosterResult.Unchanged;
        for (var i = 0; i < best.Count; i++)
        {
            var (path, width) = best[i];
            var key = item.Id.ToString("N") + ":backdrop:" + i.ToString(CultureInfo.InvariantCulture);
            var signature = path + "|" + (config.BackdropFade ? "fade" : "plain");
            var ours = ExtraArt.Get(key);
            if (!force && ours == signature && item.HasImage(ImageType.Backdrop, i))
            {
                continue;
            }

            var current = item.HasImage(ImageType.Backdrop, i) ? item.GetImagePath(ImageType.Backdrop, i) : null;
            if (ours is null && current is not null && WidthOf(item, i, current) >= Math.Min(width, 3840))
            {
                continue;   // the library's own is as big or bigger: never swapped for a smaller one
            }

            if (i > 0 && !item.HasImage(ImageType.Backdrop, i - 1))
            {
                break;      // backdrops go on in order
            }

            var bytes = await _studio.DownloadAsync(path, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
            {
                return result == PosterResult.Updated ? result : PosterResult.Failed;
            }

            byte[] made;
            try
            {
                made = ArtRenderer.Backdrop(bytes, config.BackdropFade);
            }
            catch (Exception ex) when (ex is SixLabors.ImageSharp.ImageFormatException or SixLabors.ImageSharp.UnknownImageFormatException)
            {
                _logger.LogWarning(ex, "Lumière: couldn't read TMDb's backdrop for {Name}", item.Name);
                return PosterResult.Failed;
            }

            if (ours is null)
            {
                Keep(key, current, item.Name);
            }

            await SaveAsync(item, made, ImageType.Backdrop, i, cancellationToken).ConfigureAwait(false);
            ExtraArt.Set(key, signature);
            result = PosterResult.Updated;
        }

        if (result == PosterResult.Updated)
        {
            _logger.LogInformation("Lumière: new backdrop for {Name}", item.Name);
        }

        return result;
    }

    /// <summary>
    /// Puts a clean 1920 x 1080 thumbnail (TMDb's still, else the show's backdrop) with an optional title card on an
    /// episode.
    /// </summary>
    /// <param name="episode">The episode.</param>
    /// <param name="force">Make it again even when nothing changed.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>What happened.</returns>
    public async Task<PosterResult> ApplyEpisodeAsync(Episode episode, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(episode);
        var config = Config;
        if (!config.EnableEpisodeCards || config.Paused || episode.IndexNumber is not { } number || episode.Series is not { } show
            || PosterService.LeaveAlone(episode) || PosterService.LeaveAlone(show) || !_posters.IsEnabledFor(show))
        {
            return PosterResult.Skipped;
        }

        var path = await _studio.BestStillAsync(episode, config, cancellationToken).ConfigureAwait(false);
        if (path is null)
        {
            var backdrops = await _studio.BestBackdropsAsync(show, 1, config, cancellationToken).ConfigureAwait(false);
            path = backdrops.Count > 0 ? backdrops[0].Path : null;
        }

        if (path is null)
        {
            return PosterResult.NotAvailable;
        }

        var season = episode.ParentIndexNumber ?? episode.Season?.IndexNumber ?? 1;
        var label = config.EpisodeTitleCard ? ArtRenderer.EpisodeLabel(season, number, episode.GetPreferredMetadataLanguage()) : null;
        var title = config.EpisodeTitleCard ? episode.Name : null;
        var key = episode.Id.ToString("N");
        var signature = string.Join('|', path, label, title);
        var ours = ExtraArt.Get(key);
        if (!force && ours == signature && episode.HasImage(ImageType.Primary, 0))
        {
            return PosterResult.Unchanged;
        }

        var bytes = await _studio.DownloadAsync(path, cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return PosterResult.Failed;
        }

        byte[] made;
        try
        {
            made = ArtRenderer.EpisodeCard(bytes, label, title);
        }
        catch (Exception ex) when (ex is SixLabors.ImageSharp.ImageFormatException or SixLabors.ImageSharp.UnknownImageFormatException)
        {
            _logger.LogWarning(ex, "Lumière: couldn't read TMDb's still for {Name}", episode.Name);
            return PosterResult.Failed;
        }

        if (ours is null)
        {
            Keep(key, episode.HasImage(ImageType.Primary, 0) ? episode.GetImagePath(ImageType.Primary, 0) : null, episode.Name);
        }

        await SaveAsync(episode, made, ImageType.Primary, null, cancellationToken).ConfigureAwait(false);
        ExtraArt.Set(key, signature);
        return PosterResult.Updated;
    }

    // the library's backdrop's width: from Jellyfin's details, else from the file
    private static int WidthOf(BaseItem item, int index, string path)
    {
        var info = item.GetImageInfo(ImageType.Backdrop, index);
        if (info is { Width: > 0 })
        {
            return info.Width;
        }

        try
        {
            return path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? 0 : SixLabors.ImageSharp.Image.Identify(path).Width;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SixLabors.ImageSharp.ImageFormatException or SixLabors.ImageSharp.UnknownImageFormatException)
        {
            return 0;
        }
    }

    private void Keep(string key, string? path, string name)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && !path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Originals.Keep(key, path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogWarning(ex, "Lumière: couldn't keep a copy of the original image of {Name}", name);
        }
    }

    private async Task SaveAsync(BaseItem item, byte[] bytes, ImageType type, int? index, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes);
        await _providerManager.SaveImage(item, stream, "image/jpeg", type, index, cancellationToken).ConfigureAwait(false);
        await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
    }
}

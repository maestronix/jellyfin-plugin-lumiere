using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterPosters.Configuration;
using BetterPosters.Providers;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.BaseItemManager;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace BetterPosters;

/// <content>
/// Keeping the images Lumière replaces, and putting them back.
/// </content>
public sealed partial class PosterService : IDisposable
{
    /// <summary>
    /// Before a title's poster is replaced for the first time, keeps a copy of the one it had.
    /// </summary>
    /// <param name="item">The title.</param>
    public void KeepOriginal(BaseItem item)
    {
        if (Applied.Contains(item.Id))
        {
            return;   // its poster is already one of Lumière's
        }

        try
        {
            var path = item.HasImage(ImageType.Primary, 0) ? item.GetImagePath(ImageType.Primary, 0) : null;
            if (!string.IsNullOrEmpty(path) && !path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Originals.Keep(item.Id, path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogWarning(ex, "Lumière: couldn't keep a copy of the original poster of {Name}", item.Name);
        }
    }

    private static int s_restoring;
    private static int s_restoreDone;
    private static int s_restoreTotal;

    /// <summary>
    /// Gets where putting the original posters back is at.
    /// </summary>
    public static (bool Running, int Done, int Total) RestoreState => (Volatile.Read(ref s_restoring) == 1, Volatile.Read(ref s_restoreDone), Volatile.Read(ref s_restoreTotal));

    /// <summary>
    /// Puts every kept original poster back, and pauses Lumière so they stay (it can be resumed in the settings).
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many were put back, or -1 when it's already running.</returns>
    public async Task<int> RestoreAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref s_restoring, 1, 0) != 0)
        {
            return -1;
        }

        try
        {
            if (Plugin.Instance is { } plugin)
            {
                plugin.Configuration.Paused = true;
                plugin.SaveConfiguration();
            }

            var keys = Originals.AllKeys();
            Volatile.Write(ref s_restoreTotal, keys.Count);
            Volatile.Write(ref s_restoreDone, 0);
            var restored = 0;
            foreach (var key in keys)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // "id" = the poster (or an episode's thumbnail); "id:backdrop:N" = a backdrop
                var parts = key.Split(':');
                var type = parts.Length == 3 && parts[1] == "backdrop" ? ImageType.Backdrop : ImageType.Primary;
                int? imageIndex = type == ImageType.Backdrop && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
                var path = Originals.Get(key);
                var item = Guid.TryParse(parts[0], out var id) ? _libraryManager.GetItemById(id) : null;
                if (path is not null && item is not null)
                {
                    await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var mime = Path.GetExtension(path).ToLowerInvariant() switch
                        {
                            ".png" => "image/png",
                            ".webp" => "image/webp",
                            _ => "image/jpeg"
                        };
                        await using (var file = File.OpenRead(path))
                        {
                            await _providerManager.SaveImage(item, file, mime, type, imageIndex, cancellationToken).ConfigureAwait(false);
                        }

                        await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
                        if (type == ImageType.Primary)
                        {
                            Applied.Remove(item.Id);
                        }

                        ExtraArt.Forget(key);
                        Originals.Forget(key);
                        restored++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        _logger.LogWarning(ex, "Lumière: couldn't put back the original image of {Name}", item.Name);
                    }
                    finally
                    {
                        _gate.Release();
                    }
                }

                Interlocked.Increment(ref s_restoreDone);
            }

            _logger.LogInformation("Lumière: put back {Count} original posters; Lumière is paused", restored);
            return restored;
        }
        finally
        {
            Volatile.Write(ref s_restoring, 0);
        }
    }
}

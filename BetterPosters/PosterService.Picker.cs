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
/// The poster picker: posters to choose from, picking one, and back to automatic.
/// </content>
public sealed partial class PosterService : IDisposable
{
    /// <summary>
    /// Every poster TMDb has for a title (the poster picker).
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The posters.</returns>
    public Task<IReadOnlyList<PosterOption>> PostersAsync(BaseItem item, CancellationToken cancellationToken)
        => _studio.PostersAsync(item, ForItem(item, Config), cancellationToken);

    /// <summary>
    /// Picks a TMDb poster for a title (or, with path null, keeps the poster picked in Jellyfin) and puts it on now.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="path">The TMDb path, or null for the poster it has in Jellyfin.</param>
    /// <param name="textless">The TMDb poster has no text on it.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Null when done, otherwise why not.</returns>
    public async Task<string?> PinAsync(BaseItem item, string? path, bool textless, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        item = MainVersion(item);
        if (LeaveAlone(item))
        {
            return "This title is locked or tagged lumiere-skip, so Lumière leaves it alone.";
        }

        if (path is null)
        {
            var error = Pins.SetOwn(item.Id, item.HasImage(ImageType.Primary, 0) ? item.GetImagePath(ImageType.Primary, 0) : null);
            if (error is not null)
            {
                return error;
            }
        }
        else
        {
            Pins.SetTmdb(item.Id, path, textless);
        }

        var result = await ApplyAsync(item, true, cancellationToken).ConfigureAwait(false);
        return result switch
        {
            PosterResult.Updated => null,
            PosterResult.Skipped => "Saved. Lumière is paused or off for this library, so it goes on when it runs again.",
            _ => "Saved, but the poster couldn't be made right now (see the log). Lumière tries again on its next run."
        };
    }

    /// <summary>
    /// Back to the automatic poster for a title, put on now.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task UnpinAsync(BaseItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        item = MainVersion(item);
        if (Pins.Remove(item.Id))
        {
            await ApplyAsync(item, true, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Titles to pick a poster for, by name (movies, shows, seasons as "Show · Season 2", collections).
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <returns>Up to 30 titles.</returns>
    public IReadOnlyList<BaseItem> Find(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.BoxSet],
                Recursive = true,
                IsVirtualItem = false,
                SearchTerm = text.Trim(),
                Limit = 30
            })
            .Where(i => i is not Video { PrimaryVersionId: not null })
            .ToList();
    }

    /// <summary>
    /// A show's seasons (to pick a season's poster).
    /// </summary>
    /// <param name="show">The show.</param>
    /// <returns>Its seasons.</returns>
    public IReadOnlyList<BaseItem> SeasonsOf(Series show)
    {
        ArgumentNullException.ThrowIfNull(show);
        return _libraryManager.GetItemList(new InternalItemsQuery
            {
                Parent = show,
                IncludeItemTypes = [BaseItemKind.Season],
                IsVirtualItem = false
            })
            .OrderBy(s => s.IndexNumber ?? int.MaxValue)
            .ToList();
    }

    /// <summary>
    /// A title's label for lists ("Breaking Bad · Season 2", "Inception (2010)").
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>The label.</returns>
    public static string Label(BaseItem item) => ItemLabel(item);

    // a film's main version (pins and posters belong to it)
    private BaseItem MainVersion(BaseItem item)
        => item is Video { PrimaryVersionId: { } mainId } && mainId != item.Id && _libraryManager.GetItemById(mainId) is Video main ? main : item;
}

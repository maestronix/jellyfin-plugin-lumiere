using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace BetterPosters;

/// <content>
/// Cheap file metadata fingerprints used to avoid asking Jellyfin to resolve media streams for unchanged titles.
/// </content>
public sealed partial class PosterService
{
    /// <summary>
    /// Fingerprints the files that contribute to a title's quality badges without reading media streams or file
    /// contents. A normal file replacement changes its path, length, or last-write time and therefore invalidates
    /// the cached poster. If a file cannot be inspected, null disables the early exit for this title.
    /// </summary>
    /// <param name="item">The movie, show, season, or collection.</param>
    /// <returns>A stable fingerprint, or null when the source files cannot be inspected reliably.</returns>
    private string? SourceFingerprint(BaseItem item, IReadOnlyList<BaseItem> versions)
    {
        ArgumentNullException.ThrowIfNull(item);

        var sources = item switch
        {
            BoxSet set => set.GetLinkedChildren().OfType<Movie>().Take(40).Cast<BaseItem>().ToList(),
            Series or Season => _libraryManager.GetItemList(new InternalItemsQuery
            {
                Parent = item,
                IncludeItemTypes = [BaseItemKind.Episode],
                Recursive = true,
                IsVirtualItem = false
            }).OrderByDescending(e => e.DateCreated).Take(30).ToList(),
            _ => versions.ToList()
        };

        var builder = new StringBuilder();
        builder.Append(item.Id).Append('|');

        foreach (var source in sources.OrderBy(s => s.Id))
        {
            var path = source.Path;
            builder.Append(source.Id).Append('|')
                .Append(path ?? string.Empty).Append('|')
                .Append(source is Video video ? video.Video3DFormat?.ToString() ?? string.Empty : string.Empty)
                .Append('|');

            if (string.IsNullOrWhiteSpace(path))
            {
                builder.Append("no-path|");
                continue;
            }

            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    builder.Append("missing|");
                    continue;
                }

                builder.Append(info.Length).Append('|')
                    .Append(info.LastWriteTimeUtc.Ticks).Append('|');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}

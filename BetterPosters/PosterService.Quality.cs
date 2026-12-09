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
/// Reading a title's real quality from its files: resolution, HDR, audio, 3D, IMAX, edition.
/// </content>
public sealed partial class PosterService : IDisposable
{
    /// <summary>
    /// Reads a title's real quality: a movie's own file, or for a show the best of its newest episodes.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="settings">The settings deciding which extras are drawn (the saved ones when null).</param>
    /// <returns>The quality, or null if there's no video file.</returns>
    public QualityInfo? ResolveQuality(BaseItem item, PluginConfiguration? settings = null)
        => ReadQuality(item)?.For(settings ?? Config);

    private QualityInfo? ReadQuality(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item is BoxSet set)
        {
            // a collection: the best of its films
            QualityInfo? bestFilm = null;
            foreach (var film in set.GetLinkedChildren().OfType<Movie>().Take(40))
            {
                bestFilm = QualityInfo.Best(bestFilm, With3D(film, QualityInfo.FromStreams(_mediaSourceManager.GetMediaStreams(new MediaStreamQuery { ItemId = film.Id }))));
            }

            return bestFilm;
        }

        if (item is Series or Season)
        {
            var episodes = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Parent = item,
                IncludeItemTypes = [BaseItemKind.Episode],
                Recursive = true,
                IsVirtualItem = false
            });

            QualityInfo? best = null;
            foreach (var episode in episodes.OrderByDescending(e => e.DateCreated).Take(30))
            {
                var q = QualityInfo.FromStreams(_mediaSourceManager.GetMediaStreams(new MediaStreamQuery { ItemId = episode.Id }));
                best = QualityInfo.Best(best, q);
            }

            return best;
        }

        // a film with several versions (a 4K and a 1080p file): the best of them
        QualityInfo? bestVersion = null;
        foreach (var version in Versions(item))
        {
            bestVersion = QualityInfo.Best(bestVersion, With3D(version, QualityInfo.FromStreams(_mediaSourceManager.GetMediaStreams(new MediaStreamQuery { ItemId = version.Id }))));
        }

        return bestVersion;
    }

    // what only the file name / Jellyfin's item says: 3D (Jellyfin's "3D format", from tags like 3D / HSBS / HOU /
    // MVC in the file name, or set by hand) and IMAX ("IMAX" in the file or folder name, or a version's name)
    private static QualityInfo? With3D(BaseItem item, QualityInfo? quality)
    {
        if (quality is null)
        {
            return null;
        }

        var threeD = item is Video { Video3DFormat: not null };
        var imax = IsImax(item.Path) || (item is Video v && v.LocalAlternateVersions?.Any(IsImax) == true);
        var edition = EditionOf(item.Path, item.Name);
        return threeD || imax || edition is not null ? quality with { ThreeD = threeD, Imax = imax, Edition = edition } : quality;
    }

    private static readonly (System.Text.RegularExpressions.Regex Pattern, string Label)[] Editions =
    [
        (new(@"director'?s[ ._-]*cut", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "DIRECTOR'S CUT"),
        (new(@"(?<![a-z])extended([ ._-]*(cut|edition|version))?(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "EXTENDED EDITION"),
        (new(@"(?<![a-z])ultimate[ ._-]*(cut|edition)", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "ULTIMATE EDITION"),
        (new(@"(?<![a-z])final[ ._-]*cut(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "FINAL CUT"),
        (new(@"(?<![a-z])special[ ._-]*edition(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "SPECIAL EDITION"),
        (new(@"(?<![a-z])unrated(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "UNRATED"),
        (new(@"(?<![a-z])uncut(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "UNCUT"),
        (new(@"(?<![a-z])theatrical([ ._-]*(cut|edition|version))?(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "THEATRICAL CUT"),
        (new(@"(?<![a-z])remastered(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "REMASTERED"),
        (new(@"(?<![a-z])criterion(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "CRITERION"),
        (new(@"(?<![a-z])(\d+(st|nd|rd|th))[ ._-]*anniversary([ ._-]*edition)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "ANNIVERSARY EDITION")
    ];

    /// <summary>
    /// The edition named in a file or folder name: Jellyfin's "{edition-...}" tag first ("{edition-Extended}" is
    /// "EXTENDED EDITION"), otherwise common names like "Director's Cut" or "Unrated". IMAX is its own badge.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <param name="title">The title, so words of it ("Uncut Gems", "Final Cut") aren't taken for an edition.</param>
    /// <returns>The edition in capitals, or null.</returns>
    internal static string? EditionOf(string? path, string? title = null)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var tag = System.Text.RegularExpressions.Regex.Match(path, @"\{edition-([^}]+)\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (tag.Success)
        {
            // "IMAX" / "IMAX Enhanced" is shown by the IMAX badge: what's left, if anything, is the edition
            var text = System.Text.RegularExpressions.Regex.Replace(tag.Groups[1].Value, @"(?<![a-z])imax([ ._-]*enhanced)?(?![a-z])", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim(' ', '-', '.', '_');
            if (text.Length == 0)
            {
                return null;
            }

            foreach (var (pattern, label) in Editions)
            {
                if (pattern.IsMatch(text))
                {
                    return label;
                }
            }

            text = text.ToUpperInvariant();
            return text.Contains("CUT", StringComparison.Ordinal) || text.Contains("EDITION", StringComparison.Ordinal) || text.Contains("VERSION", StringComparison.Ordinal)
                ? text
                : text + " EDITION";
        }

        // the file name only, without the title, and only what comes after the year when there is one:
        // "Aliens.1986.Directors.Cut.1080p" -> ".Directors.Cut.1080p"
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (!string.IsNullOrWhiteSpace(title))
        {
            var words = System.Text.RegularExpressions.Regex.Split(title.Trim(), @"[\s._-]+").Where(w => w.Length > 0).Select(System.Text.RegularExpressions.Regex.Escape);
            name = System.Text.RegularExpressions.Regex.Replace(name, string.Join(@"[\s._:'-]*", words), " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        var year = System.Text.RegularExpressions.Regex.Match(name, @"(?<!\d)(19|20)\d{2}(?!\d)");
        if (year.Success)
        {
            name = name[(year.Index + 4)..];
        }

        foreach (var (pattern, label) in Editions)
        {
            if (pattern.IsMatch(name))
            {
                return label;
            }
        }

        return null;
    }

    // "IMAX" as its own word: "Dune (2021) {edition-IMAX}", "Oppenheimer.2023.IMAX.2160p" - not inside another word
    internal static bool IsImax(string? path)
        => !string.IsNullOrEmpty(path)
        && System.Text.RegularExpressions.Regex.IsMatch(path, "(?<![A-Za-z])IMAX(?![A-Za-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}

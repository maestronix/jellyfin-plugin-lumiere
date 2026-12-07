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

/// <summary>
/// The result of putting a poster on one title.
/// </summary>
public enum PosterResult
{
    /// <summary>The poster was replaced.</summary>
    Updated,

    /// <summary>Already up to date (same poster, same quality): nothing downloaded.</summary>
    Unchanged,

    /// <summary>Not handled (no IMDb id, not a movie/show, or switched off for that library).</summary>
    Skipped,

    /// <summary>btttr.cc has no poster for this title.</summary>
    NotAvailable,

    /// <summary>Something went wrong (see the log).</summary>
    Failed
}

/// <summary>
/// Puts Lumière posters on titles: downloads the btttr.cc poster, draws the real quality badges onto it
/// (from Jellyfin's own scan of the file) and saves it as the title's poster. Remembers what each title got,
/// so later runs only touch titles whose poster or quality changed (new titles, upgraded files, new settings).
/// </summary>
public sealed class PosterService : IDisposable
{
    /// <summary>The name the original Better Posters plugin uses for its image fetcher.</summary>
    public const string OriginalFetcherName = "Better Posters";

    private const string StateVersion = "3";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IProviderManager _providerManager;
    private readonly IBaseItemManager _baseItemManager;
    private readonly ILogger<PosterService> _logger;
    private readonly StudioPosterBuilder _studio;
    // three titles at a time: posters are mostly downloading, so this is ~3x faster without loading the server
    private readonly SemaphoreSlim _gate = new(3, 3);
    private readonly ConcurrentDictionary<Guid, string> _applied = new();
    private readonly object _saveLock = new();
    private readonly object _coverageLock = new();
    private (int Done, int Total)? _coverage;
    private DateTime _coverageAt;
    private List<BaseItem>? _previewItems;
    private DateTime _previewAt;
    private Timer? _saveTimer;
    private bool _loaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="PosterService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="baseItemManager">The base item manager.</param>
    /// <param name="studio">The studio poster builder.</param>
    /// <param name="logger">The logger.</param>
    public PosterService(
        IHttpClientFactory httpClientFactory,
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        IProviderManager providerManager,
        IBaseItemManager baseItemManager,
        StudioPosterBuilder studio,
        ILogger<PosterService> logger)
    {
        _studio = studio;
        _httpClientFactory = httpClientFactory;
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _providerManager = providerManager;
        _baseItemManager = baseItemManager;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    private static string StatePath => Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "applied.json");

    /// <summary>
    /// Whether a title is one this plugin handles at all.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>True for movies and shows.</returns>
    public static bool Handles(BaseItem? item) => item is Movie or Series or Season or BoxSet;

    /// <summary>
    /// Whether a title can only get a studio poster (btttr.cc has none for seasons and collections).
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>True for seasons and collections.</returns>
    public static bool StudioOnly(BaseItem item) => item is Season or BoxSet;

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

    /// <summary>
    /// A film and all its other versions (a 4K and a 1080p file of the same film), main version first; just the
    /// title itself for anything else.
    /// </summary>
    /// <param name="item">The title (any of the versions).</param>
    /// <returns>The versions.</returns>
    public IReadOnlyList<BaseItem> Versions(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item is not Video video)
        {
            return [item];
        }

        var main = video.PrimaryVersionId is { } primaryId && _libraryManager.GetItemById(primaryId) is Video p ? p : video;
        var all = new List<BaseItem> { main };
        try
        {
            all.AddRange(_libraryManager.GetLocalAlternateVersionIds(main).Select(id => _libraryManager.GetItemById(id)).OfType<Video>());
            all.AddRange(_libraryManager.GetLinkedAlternateVersions(main));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException)
        {
            // version lookups failing never stop the poster
        }

        if (all.All(v => v.Id != video.Id))
        {
            all.Add(video);
        }

        return all.GroupBy(v => v.Id).Select(g => g.First()).ToList();
    }

    /// <summary>
    /// Whether a title should be left alone: locked in Jellyfin ("Lock this item"), or tagged "lumiere-skip"
    /// (on the title, its show, or its film's main version).
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>True to leave it alone.</returns>
    public static bool LeaveAlone(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        static bool Tagged(BaseItem? i) => i?.Tags?.Any(t => string.Equals(t?.Trim(), SkipTag, StringComparison.OrdinalIgnoreCase)) == true;
        var owner = item is Season s ? s.Series : null;
        return item.IsLocked || Tagged(item) || Tagged(owner) || owner?.IsLocked == true;
    }

    /// <summary>
    /// Before a title's poster is replaced for the first time, keeps a copy of the one it had.
    /// </summary>
    /// <param name="item">The title.</param>
    public void KeepOriginal(BaseItem item)
    {
        if (_applied.ContainsKey(item.Id))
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
                            _applied.TryRemove(item.Id, out _);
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

            ScheduleSave();
            _logger.LogInformation("Lumière: put back {Count} original posters; Lumière is paused", restored);
            return restored;
        }
        finally
        {
            Volatile.Write(ref s_restoring, 0);
        }
    }

    /// <summary>The tag that keeps Lumière away from a title.</summary>
    public const string SkipTag = "lumiere-skip";

    /// <summary>
    /// Whether Lumière can make a poster for a title with these settings: seasons and collections in Studio style;
    /// films and shows with an IMDb id, or in Studio style without one (found on TMDb by name).
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="config">The settings.</param>
    /// <returns>True when it can.</returns>
    public static bool Eligible(BaseItem item, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        return config.Style == PosterStyle.Studio || (!StudioOnly(item) && !string.IsNullOrWhiteSpace(item.GetProviderId(MetadataProvider.Imdb)));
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

    /// <summary>
    /// Whether posters should be put on this title's library.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <returns>True when allowed.</returns>
    public bool IsEnabledFor(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Config.ApplyToAllLibraries)
        {
            return true;
        }

        var typeOptions = _libraryManager.GetLibraryOptions(item).GetTypeOptions(item.GetType().Name);
        return _baseItemManager.IsImageFetcherEnabled(item, typeOptions, Plugin.PluginName)
            || _baseItemManager.IsImageFetcherEnabled(item, typeOptions, Plugin.OldPluginName)
            || _baseItemManager.IsImageFetcherEnabled(item, typeOptions, OriginalFetcherName);
    }

    /// <summary>
    /// Downloads a poster and draws the quality badges on it (used by the image provider too).
    /// </summary>
    /// <param name="url">The btttr.cc poster link.</param>
    /// <param name="quality">The quality to draw, or null for none.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="settings">Settings to use instead of the saved ones (the settings page preview).</param>
    /// <returns>The status code and the finished image bytes (null when not found).</returns>
    public async Task<(HttpStatusCode Status, byte[]? Bytes)> DownloadAsync(string url, QualityInfo? quality, CancellationToken cancellationToken, PluginConfiguration? settings = null)
    {
        var cfg = settings ?? Config;
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        using var response = await client.GetAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (cfg.EnableQualityTags && quality is not null && quality.HasAnything)
        {
            try
            {
                // with trend tags on, the same poster without the tag shows where the tag is (badges go under it)
                byte[]? untagged = null;
                if (cfg.EnableTrendTags && cfg.Style != PosterStyle.Studio)
                {
                    var plainUrl = url + (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "tag=none";
                    using var plain = await client.GetAsync(new Uri(plainUrl), cancellationToken).ConfigureAwait(false);
                    if (plain.IsSuccessStatusCode)
                    {
                        untagged = await plain.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                bytes = QualityBadgeRenderer.ApplyBadge(bytes, quality, untagged, cfg.BadgeStyle, LanguageLine.For(quality, cfg), cfg.TintBadgeImages, cfg.AdaptiveShade);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // a badge problem (or the untagged download)  never stops the poster itself
                _logger.LogWarning(ex, "Couldn't draw the quality badges on {Url}; using the poster without them", url);
            }
        }

        return (response.StatusCode, bytes);
    }

    /// <summary>
    /// Makes a title's poster in the chosen style: a studio poster, or btttr.cc's when that's chosen or the
    /// title has no clean artwork on TMDb.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="btttrUrl">Its btttr.cc poster link (the fallback).</param>
    /// <param name="quality">The quality to draw, or null.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The status code and the finished image bytes (null when not found).</returns>
    public async Task<(HttpStatusCode Status, byte[]? Bytes)> MakeAsync(BaseItem item, string? btttrUrl, QualityInfo? quality, CancellationToken cancellationToken, MissReason? miss = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var config = ForItem(item, Config);
        if (config.Style == PosterStyle.Studio)
        {
            try
            {
                var studio = await _studio.BuildAsync(item, config.EnableQualityTags ? quality : null, config, cancellationToken, miss).ConfigureAwait(false);
                if (studio is not null)
                {
                    return (HttpStatusCode.OK, studio);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't make the studio poster for {Name}; using btttr.cc's", item.Name);
            }
        }

        if (string.IsNullOrEmpty(btttrUrl))
        {
            miss?.Set("no studio poster, and seasons / collections have no btttr.cc poster to fall back to");
            return (HttpStatusCode.NotFound, null);   // seasons / collections: no btttr.cc poster to fall back to
        }

        var result = await DownloadAsync(btttrUrl, quality, cancellationToken).ConfigureAwait(false);
        if (result.Bytes is null && result.Status == HttpStatusCode.NotFound)
        {
            // Studio: why the studio poster failed comes first, then that btttr.cc had nothing either
            var why = miss?.Why;
            miss?.Clear();
            miss?.Set(why is null ? "btttr.cc has no poster for it" : why + ", and btttr.cc has no poster either");
        }

        return result;
    }

    // everything in the settings that changes how a studio poster looks
    /// <summary>
    /// The settings for one title: with Language set to "Library", the title's library's preferred language.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="config">The settings.</param>
    /// <returns>The settings to use for it.</returns>
    public static PluginConfiguration ForItem(BaseItem item, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        return config.Language == PosterLanguage.Library
            ? config.WithLanguage(BetterPosterUrlBuilder.FromCode(item.GetPreferredMetadataLanguage()))
            : config;
    }

    // "Breaking Bad · Season 2", "Inception (2010)"
    private static string ItemLabel(BaseItem item) => item switch
    {
        Season { Series: { } show } => show.Name + " · " + item.Name,
        _ when item.ProductionYear is { } y => item.Name + " (" + y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")",
        _ => item.Name
    };

    // the badge style only joins the key when it isn't Flat, so existing posters aren't redone after the update
    private static string StyleKey(PluginConfiguration c) => (c.Style == PosterStyle.Studio
        ? string.Join(',', "studio5", c.StudioTopTag, c.StudioLogo, c.StudioFade, c.StudioShowYear, c.EnableGenre, c.EnableRating, c.EnableAgeRating, c.Language)
            + (c.PreferOwnLogo ? ",ownlogo" : string.Empty) + (c.LargePosters ? ",2000" : string.Empty)
        : "btttr") + (c.BadgeStyle == BadgeStyle.Flat ? string.Empty : "," + c.BadgeStyle) + (c.AdaptiveShade ? ",shade" : string.Empty);

    /// <summary>
    /// Puts the poster on one title, unless it already has this exact poster.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="force">Replace even if nothing changed.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>What happened.</returns>
    public async Task<PosterResult> ApplyAsync(BaseItem item, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Handles(item))
        {
            return PosterResult.Skipped;
        }

        // another version of a film: its main version does the work, and gives every version the poster
        if (item is Video { PrimaryVersionId: { } mainId } && mainId != item.Id && _libraryManager.GetItemById(mainId) is Video main)
        {
            return await ApplyAsync(main, force, cancellationToken).ConfigureAwait(false);
        }

        var config = ForItem(item, Config);
        var imdbId = item.GetProviderId(MetadataProvider.Imdb);
        var studioOnly = StudioOnly(item);
        if (config.Paused || !Eligible(item, config) || !IsEnabledFor(item) || LeaveAlone(item))
        {
            return PosterResult.Skipped;
        }

        EnsureLoaded();
        var url = studioOnly || string.IsNullOrWhiteSpace(imdbId) ? string.Empty : BetterPosterUrlBuilder.Build(imdbId, config);
        var quality = config.EnableQualityTags ? ResolveQuality(item, config) : null;
        var signature = string.Join('|', StateVersion, StyleKey(config), url, config.EnableQualityTags ? quality?.Key ?? "none" : "off");
        if (config.EnableQualityTags && quality is not null)
        {
            // uploaded badge images this poster uses: new artwork redoes just those posters
            var custom = QualityBadgeRenderer.BadgeKeys(quality).Select(k => BadgeImages.Stamp(k) is { } t ? k + "@" + t : null).Where(x => x is not null).ToList();
            if (custom.Count > 0)
            {
                signature += "|img:" + string.Join(',', custom) + (config.TintBadgeImages ? "|tint" : string.Empty);
            }
        }

        if (config.EnableQualityTags && config.EnableLanguageBadges)
        {
            // only when the language row is on, so turning it on doesn't redo posters for everyone else
            signature += "|lang:" + (LanguageLine.For(quality, config)?.Key ?? "none");
        }


        var versions = Versions(item);
        if (!force && versions.All(v => _applied.TryGetValue(v.Id, out var had) && had == signature && v.HasImage(ImageType.Primary, 0)))
        {
            return PosterResult.Unchanged;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var miss = new MissReason();
            var (status, bytes) = await MakeAsync(item, url, quality, cancellationToken, miss).ConfigureAwait(false);
            if (bytes is null)
            {
                if (status == HttpStatusCode.NotFound)
                {
                    var why = miss.Why ?? "no poster found";
                    var tmdb = item.GetProviderId(MetadataProvider.Tmdb);
                    _logger.LogInformation(
                        "Lumière: no poster for {Name} ({Type}, tmdb:{Tmdb}, imdb:{Imdb}): {Why}",
                        item.Name,
                        item.GetType().Name,
                        string.IsNullOrEmpty(tmdb) ? "-" : tmdb,
                        string.IsNullOrEmpty(imdbId) ? "-" : imdbId,
                        why);
                    RunStatus.Miss(item.Id, ItemLabel(item), item.GetType().Name, why);
                    return PosterResult.NotAvailable;
                }

                _logger.LogWarning("btttr.cc answered {Status} for {Name} ({Url})", (int)status, item.Name, url);
                return PosterResult.Failed;
            }

            foreach (var version in versions)
            {
                KeepOriginal(version);
                using var stream = new MemoryStream(bytes);
                await _providerManager.SaveImage(version, stream, "image/jpeg", ImageType.Primary, null, cancellationToken).ConfigureAwait(false);
                await version.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
                _applied[version.Id] = signature;
            }

            ScheduleSave();
            return PosterResult.Updated;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't update the poster of {Name} ({Id})", item.Name, item.Id);
            return PosterResult.Failed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// How many of the titles this plugin covers have one of its posters (for the settings page).
    /// Counted at most every 30 seconds.
    /// </summary>
    /// <returns>Titles with a poster, and titles in total.</returns>
    public (int Done, int Total) Coverage()
    {
        lock (_coverageLock)
        {
            if (_coverage is { } c && DateTime.UtcNow - _coverageAt < TimeSpan.FromSeconds(30))
            {
                return c;
            }

            EnsureLoaded();
            var config = Config;
            int done = 0, total = 0;
            foreach (var item in _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.BoxSet],
                Recursive = true,
                IsVirtualItem = false
            }))
            {
                if (!Eligible(item, config) || !IsEnabledFor(item) || LeaveAlone(item) || item is Video { PrimaryVersionId: not null })
                {
                    continue;
                }

                total++;
                if (_applied.ContainsKey(item.Id))
                {
                    done++;
                }
            }

            _coverage = (done, total);
            _coverageAt = DateTime.UtcNow;
            return (done, total);
        }
    }

    /// <summary>
    /// One title by its id (for previewing a particular title), or null.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>The title, or null.</returns>
    public BaseItem? GetItem(Guid id) => _libraryManager.GetItemById(id);

    /// <summary>
    /// A movie from the library to preview the settings on (the n-th of up to 40 recent ones with an IMDb id).
    /// </summary>
    /// <param name="pick">Which one (wraps around).</param>
    /// <returns>The movie, or null when the library has none.</returns>
    public BaseItem? PreviewItem(int pick)
    {
        lock (_coverageLock)
        {
            if (_previewItems is null || DateTime.UtcNow - _previewAt > TimeSpan.FromMinutes(5))
            {
                _previewItems = _libraryManager.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = [BaseItemKind.Movie],
                    Recursive = true,
                    IsVirtualItem = false,
                    HasImdbId = true
                })
                .OrderByDescending(i => i.DateCreated)
                .Take(40)
                .ToList();
                _previewAt = DateTime.UtcNow;
            }

            var movies = _previewItems;
            return movies.Count == 0 ? null : movies[((pick % movies.Count) + movies.Count) % movies.Count];
        }
    }

    /// <summary>
    /// Makes a poster for one title with the given (maybe unsaved) settings, without saving it anywhere.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="settings">The settings to use.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The poster as a JPEG, or null when none can be made.</returns>
    public async Task<byte[]?> PreviewAsync(BaseItem item, PluginConfiguration settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);
        settings = ForItem(item, settings);
        var imdbId = item.GetProviderId(MetadataProvider.Imdb);
        var quality = settings.EnableQualityTags ? ResolveQuality(item, settings) : null;
        if (settings.Style == PosterStyle.Studio)
        {
            var studio = await _studio.BuildAsync(item, quality, settings, cancellationToken).ConfigureAwait(false);
            if (studio is not null)
            {
                return studio;
            }
        }

        if (string.IsNullOrWhiteSpace(imdbId))
        {
            return null;
        }

        var (_, bytes) = await DownloadAsync(BetterPosterUrlBuilder.Build(imdbId, settings), quality, cancellationToken, settings).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>
    /// Whether a title has never had a poster from this plugin.
    /// </summary>
    /// <param name="id">The title id.</param>
    /// <returns>True when it hasn't.</returns>
    public bool IsNew(Guid id)
    {
        EnsureLoaded();
        return !_applied.ContainsKey(id);
    }

    /// <summary>
    /// Forgets every title (the next run puts every poster on again).
    /// </summary>
    public void Reset()
    {
        EnsureLoaded();
        _applied.Clear();
        ScheduleSave();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _saveTimer?.Dispose();
        SaveNow();
        _gate.Dispose();
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        lock (_saveLock)
        {
            if (_loaded)
            {
                return;
            }

            try
            {
                if (File.Exists(StatePath))
                {
                    var data = JsonSerializer.Deserialize<Dictionary<Guid, string>>(File.ReadAllText(StatePath));
                    if (data is not null)
                    {
                        foreach (var kv in data)
                        {
                            _applied[kv.Key] = kv.Value;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Couldn't read {Path}; posters will be checked again", StatePath);
            }

            _loaded = true;
        }
    }

    private void ScheduleSave()
    {
        lock (_saveLock)
        {
            _saveTimer ??= new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
            _saveTimer.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
        }
    }

    private void SaveNow()
    {
        lock (_saveLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                File.WriteAllText(StatePath, JsonSerializer.Serialize(_applied.ToDictionary(kv => kv.Key, kv => kv.Value)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Couldn't save {Path}", StatePath);
            }
        }
    }
}

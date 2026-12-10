using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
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
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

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
public sealed partial class PosterService : IDisposable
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
    private static readonly JsonStore<Guid, AppliedEntry> Applied = new("applied.json");
    private readonly object _coverageLock = new();
    private (int Done, int Total)? _coverage;
    private DateTime _coverageAt;
    private List<BaseItem>? _previewItems;
    private DateTime _previewAt;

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
        var pin = Pins.Get(item.Id);
        if (config.Style == PosterStyle.Studio || pin is not null)
        {
            try
            {
                var studio = await _studio.BuildAsync(item, config.EnableQualityTags ? quality : null, config, cancellationToken, miss, pin).ConfigureAwait(false);
                if (studio is not null)
                {
                    return (HttpStatusCode.OK, OptimizePoster(studio, config));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't make the studio poster for {Name}; using btttr.cc's", item.Name);
            }
        }

        if (string.IsNullOrEmpty(btttrUrl))
        {
            miss?.Set("no studio poster or btttr.cc URL");
            return MakeFromExistingPoster(item, quality, config, miss);
        }

        var result = await DownloadAsync(btttrUrl, quality, cancellationToken).ConfigureAwait(false);
        if (result.Bytes is null && result.Status == HttpStatusCode.NotFound)
        {
            // Studio: why the studio poster failed comes first, then that btttr.cc had nothing either
            var why = miss?.Why;
            miss?.Clear();
            miss?.Set(why is null ? "btttr.cc has no poster for it" : why + ", and btttr.cc has no poster either");
            return MakeFromExistingPoster(item, quality, config, miss);
        }

        return result.Bytes is null ? result : (result.Status, OptimizePoster(result.Bytes, config));
    }

    /// <summary>
    /// Uses the title's existing Jellyfin poster when neither TMDb nor btttr.cc has a replacement.
    /// If Lumière has already replaced the poster, use the saved pre-Lumière original instead of stacking badges
    /// onto a poster Lumière made on an earlier run.
    /// </summary>
    private (HttpStatusCode Status, byte[]? Bytes) MakeFromExistingPoster(
        BaseItem item,
        QualityInfo? quality,
        PluginConfiguration config,
        MissReason? miss)
    {
        var alreadyApplied = Applied.Contains(item.Id);
        var originalPath = Originals.Get(item.Id);
        var useOriginal = originalPath is not null;
        string? path = originalPath ?? (alreadyApplied
            ? null
            : item.HasImage(ImageType.Primary, 0) ? item.GetImagePath(ImageType.Primary, 0) : null);

        if (string.IsNullOrWhiteSpace(path) || path.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            miss?.Set("no usable existing Jellyfin poster to use as fallback");
            return (HttpStatusCode.NotFound, null);
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            if (config.EnableQualityTags && quality is { HasAnything: true })
            {
                try
                {
                    bytes = QualityBadgeRenderer.ApplyBadge(
                        bytes,
                        quality,
                        null,
                        config.BadgeStyle,
                        LanguageLine.For(quality, config),
                        config.TintBadgeImages,
                        config.AdaptiveShade);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Lumière: couldn't draw quality badges on the existing poster for {Name}; using it without badges", item.Name);
                }
            }

            _logger.LogInformation(
                "Lumière: using the existing {Source} poster for {Name}; no TMDb or btttr.cc poster was available",
                useOriginal ? "original" : "Jellyfin",
                item.Name);

            return (HttpStatusCode.OK, OptimizePoster(bytes, config));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageFormatException or UnknownImageFormatException or InvalidImageContentException)
        {
            _logger.LogWarning(ex, "Lumière: couldn't use the existing Jellyfin poster for {Name}", item.Name);
            miss?.Set("the existing Jellyfin poster could not be read");
            return (HttpStatusCode.NotFound, null);
        }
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

    internal static byte[] OptimizePoster(byte[] bytes, PluginConfiguration config)
    {
        if (!config.EnablePosterOptimization)
        {
            return bytes;
        }

        using var image = Imaging.Load(bytes);
        var maxWidth = config.EffectivePosterMaxWidth;
        if (image.Width > maxWidth)
        {
            var height = Math.Max(1, (int)Math.Round((double)image.Height * maxWidth / image.Width));
            image.Mutate(x => x.Resize(new SixLabors.ImageSharp.Size(maxWidth, height)));
        }

        using var output = new MemoryStream();
        image.SaveAsJpeg(output, new JpegEncoder { Quality = config.EffectivePosterJpegQuality });
        return output.ToArray();
    }

    private static string? CurrentPosterHash(BaseItem item)
    {
        if (!item.HasImage(ImageType.Primary, 0))
        {
            return null;
        }

        var path = item.GetImagePath(ImageType.Primary, 0);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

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
        var pin = Pins.Get(item.Id);
        if (config.Paused || (!Eligible(item, config) && pin is null) || !IsEnabledFor(item) || LeaveAlone(item))
        {
            return PosterResult.Skipped;
        }

        var url = studioOnly || string.IsNullOrWhiteSpace(imdbId) ? string.Empty : BetterPosterUrlBuilder.Build(imdbId, config);
        var baseSignature = string.Join('|',
            StateVersion,
            StyleKey(config),
            url,
            config.EnableQualityTags ? "quality-on" : "quality-off",
            config.EnableLanguageBadges,
            config.TintBadgeImages,
            config.EnablePosterOptimization
                ? "poster-jpeg:" + config.EffectivePosterMaxWidth.ToString(CultureInfo.InvariantCulture) + ":" + config.EffectivePosterJpegQuality.ToString(CultureInfo.InvariantCulture)
                : "poster-jpeg:off")
            + (pin is null ? string.Empty : "|pin:" + pin.Key);

        var versions = Versions(item);
        var sourceFingerprint = SourceFingerprint(item, versions);
        if (!force && sourceFingerprint is not null && versions.All(v =>
            Applied.TryGet(v.Id, out var had)
            && had.BaseSignature == baseSignature
            && had.SourceFingerprint == sourceFingerprint
            && had.BadgeImageStamp == BadgeImages.StampForKeys(had.BadgeImageKeys)
            && had.PosterHash is { Length: 64 } savedHash
            && string.Equals(CurrentPosterHash(v), savedHash, StringComparison.OrdinalIgnoreCase)))
        {
            return PosterResult.Unchanged;
        }

        // Media streams are queried only after the cheap file fingerprint says something changed.
        var quality = config.EnableQualityTags ? ResolveQuality(item, config) : null;
        var signature = baseSignature + "|quality:" + (config.EnableQualityTags ? quality?.Key ?? "none" : "off");
        string? badgeImageKeys = null;
        string? badgeImageStamp = null;
        if (config.EnableQualityTags && quality is not null)
        {
            // Remember every badge key used, including built-in ones: uploading a custom replacement later
            // must invalidate this poster even when no custom image existed during the previous run.
            badgeImageKeys = string.Join(',', QualityBadgeRenderer.BadgeKeys(quality));
            badgeImageStamp = BadgeImages.StampForKeys(badgeImageKeys);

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

                var savedPath = version.GetImagePath(ImageType.Primary, 0);
                if (string.IsNullOrWhiteSpace(savedPath) || !File.Exists(savedPath))
                {
                    throw new IOException("Jellyfin saved the poster but its final image file could not be read.");
                }

                var savedBytes = await File.ReadAllBytesAsync(savedPath, cancellationToken).ConfigureAwait(false);
                var posterHash = Convert.ToHexString(SHA256.HashData(savedBytes));
                Pins.MarkMade(version.Id, savedBytes);
                Applied.Set(version.Id, new AppliedEntry(signature, posterHash, baseSignature, sourceFingerprint, badgeImageKeys, badgeImageStamp));
            }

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
                if (Applied.Contains(item.Id))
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
    /// <param name="pin">A poster to try instead of the title's own (the poster picker), or null.</param>
    public async Task<byte[]?> PreviewAsync(BaseItem item, PluginConfiguration settings, CancellationToken cancellationToken, Pin? pin = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);
        settings = ForItem(item, settings);
        var imdbId = item.GetProviderId(MetadataProvider.Imdb);
        var quality = settings.EnableQualityTags ? ResolveQuality(item, settings) : null;
        pin ??= Pins.Get(item.Id);
        if (settings.Style == PosterStyle.Studio || pin is not null)
        {
            var studio = await _studio.BuildAsync(item, quality, settings, cancellationToken, null, pin).ConfigureAwait(false);
            if (studio is not null)
            {
                return OptimizePoster(studio, settings);
            }
        }

        if (string.IsNullOrWhiteSpace(imdbId))
        {
            return null;
        }

        var (_, bytes) = await DownloadAsync(BetterPosterUrlBuilder.Build(imdbId, settings), quality, cancellationToken, settings).ConfigureAwait(false);
        return bytes is null ? null : OptimizePoster(bytes, settings);
    }

    /// <summary>
    /// Whether a title has never had a poster from this plugin.
    /// </summary>
    /// <param name="id">The title id.</param>
    /// <returns>True when it hasn't.</returns>
    public bool IsNew(Guid id)
    {
        return !Applied.Contains(id);
    }

    /// <summary>
    /// Forgets every title (the next run puts every poster on again).
    /// </summary>
    public void Reset()
    {
        Applied.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Stores.FlushAll();
        _gate.Dispose();
    }
}

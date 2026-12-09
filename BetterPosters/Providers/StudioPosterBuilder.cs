using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterPosters.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BetterPosters.Providers;

/// <summary>
/// One of the posters TMDb has for a title (for picking one by hand).
/// </summary>
/// <param name="Path">The TMDb path.</param>
/// <param name="Language">Its text's language, or null for a clean poster (no text).</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Vote">TMDb's vote average.</param>
/// <param name="Votes">How many votes.</param>
/// <param name="FromShow">A season borrowing its show's poster.</param>
public sealed record PosterOption(string Path, string? Language, int Width, int Height, double Vote, int Votes, bool FromShow);

/// <summary>
/// The info printed under the title on a studio poster.
/// </summary>
/// <param name="Title">The title (drawn as text when there's no logo).</param>
/// <param name="Rating">Community rating out of 10, or null.</param>
/// <param name="Year">Year, or null.</param>
/// <param name="Genre">First genre, or null.</param>
/// <param name="AgeRating">Age rating (PG-13, TV-MA...), or null.</param>
/// <param name="Tag">The coloured tag at the top (studio / network / genre), or null.</param>
/// <param name="Lead">Shown first in the info line ("Season 2", "4 films"), or null.</param>
public sealed record StudioInfo(string Title, float? Rating, int? Year, string? Genre, string? AgeRating, string? Tag = null, string? Lead = null);

/// <summary>
/// Studio posters: the title's clean artwork (no text on it) from TMDb, its logo placed at the bottom over a soft
/// fade, a small info line (rating, year, genre) and the real quality badges at the top. Titles TMDb has no clean
/// artwork for return null, and the caller falls back to btttr.cc's poster.
/// </summary>
public sealed partial class StudioPosterBuilder
{
    // 1 for 1000 x 1500, 2 for 2000 x 3000 (Large posters); set by Compose for the poster it's making
    [ThreadStatic]
    private static int t_scale;

    /// <summary>Gets the width of the posters made (2:3): 1000, or 2000 with Large posters while one is being made.</summary>
    public static int Width => 1000 * Math.Max(1, t_scale);

    /// <summary>Gets the height of the posters made: 1500, or 3000 with Large posters.</summary>
    public static int Height => 1500 * Math.Max(1, t_scale);

    private const string Api = "https://api.themoviedb.org/3/";
    private const string Images = "https://image.tmdb.org/t/p/";

    private readonly TmdbClient _tmdb;
    private readonly ILogger<StudioPosterBuilder> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="StudioPosterBuilder"/> class.
    /// </summary>
    /// <param name="tmdb">TMDb (cached).</param>
    /// <param name="logger">The logger.</param>
    public StudioPosterBuilder(TmdbClient tmdb, ILogger<StudioPosterBuilder> logger)
    {
        _tmdb = tmdb;
        _logger = logger;
    }

    /// <summary>
    /// Makes the studio poster for a title.
    /// </summary>
    /// <param name="item">The movie or show.</param>
    /// <param name="quality">The quality badges to draw, or null.</param>
    /// <param name="config">The settings.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="miss">Told why, when no poster could be made.</param>
    /// <param name="pin">The poster picked by hand for this title, or null for the best one.</param>
    /// <returns>The poster as a JPEG, or null when TMDb has no clean artwork for it.</returns>
    public async Task<byte[]?> BuildAsync(BaseItem item, QualityInfo? quality, PluginConfiguration config, CancellationToken cancellationToken, MissReason? miss = null, Pin? pin = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        var info = InfoFor(item, config);

        // the poster picked in Jellyfin: kept as it is, with the badges on top
        if (pin?.Own is not null)
        {
            var own = Pins.OwnBytes(pin);
            if (own is null)
            {
                miss?.Set("the copy of the picked poster is missing");
                return null;
            }

            return Compose(own, null, info, quality, config, printed: true);
        }

        var key = ApiKey(config);
        if (string.IsNullOrEmpty(key))
        {
            _logger.LogWarning("Studio posters need a TMDb key: none in the settings and Jellyfin's couldn't be found");
            miss?.Set("no TMDb key");
            return null;
        }

        var lang = BetterPosterUrlBuilder.GetLanguageCode(config.Language)?.Split('-')[0] ?? "en";
        string Langs() => $"include_image_language={lang},en,null";
        var k = Uri.EscapeDataString(key);

        // which TMDb lists hold the artwork (and the logos)
        string? artList;
        string? logoList;
        switch (item)
        {
            case Season season:
            {
                var show = season.Series;
                var showId = show is null ? null : await TmdbIdAsync(show, "tv", key, cancellationToken).ConfigureAwait(false);
                if (showId is null || season.IndexNumber is not { } n)
                {
                    miss?.Set("the show isn't found on TMDb (or the season has no number)");
                    return null;
                }

                if (config.Language == PosterLanguage.Original)
                {
                    lang = await OriginalLanguageAsync("tv", showId, k, cancellationToken).ConfigureAwait(false);
                }

                artList = $"{Api}tv/{showId}/season/{n}/images?api_key={k}&{Langs()}";
                logoList = $"{Api}tv/{showId}/images?api_key={k}&{Langs()}";
                break;
            }

            case BoxSet set:
            {
                var id = set.GetProviderId(MetadataProvider.TmdbCollection) ?? set.GetProviderId(MetadataProvider.Tmdb);
                if (string.IsNullOrWhiteSpace(id))
                {
                    miss?.Set("the collection has no TMDb id");
                    return null;
                }

                artList = $"{Api}collection/{Uri.EscapeDataString(id)}/images?api_key={k}&{Langs()}";
                logoList = null;   // TMDb has no logos for collections: the name is written in text
                break;
            }

            default:
            {
                var kind = item is Series ? "tv" : "movie";
                var id = await TmdbIdAsync(item, kind, key, cancellationToken).ConfigureAwait(false);
                if (id is null)
                {
                    miss?.Set("not found on TMDb (no TMDb or IMDb id in Jellyfin's metadata, and no match for its name and year)");
                    return null;
                }

                if (config.Language == PosterLanguage.Original)
                {
                    lang = await OriginalLanguageAsync(kind, id, k, cancellationToken).ConfigureAwait(false);
                }

                artList = $"{Api}{kind}/{id}/images?api_key={k}&{Langs()}";
                logoList = artList;
                break;
            }
        }

        using var doc = await _tmdb.GetJsonAsync(artList, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            miss?.Set("TMDb didn't answer");
            return null;
        }

        // a TMDb poster picked by hand: one with text on it gets just the badges, a clean one the full treatment
        if (pin?.Path is { } pinned && !pin.Textless)
        {
            var pinnedBytes = await _tmdb.GetImageAsync($"{Images}original{pinned}", cancellationToken).ConfigureAwait(false);
            if (pinnedBytes is null)
            {
                miss?.Set("the picked poster's download failed");
                return null;
            }

            return Compose(pinnedBytes, null, info, quality, config, printed: true);
        }

        // clean artwork: posters with no language are the ones without the title printed on them
        var art = pin?.Path ?? Pick(doc.RootElement, "posters", p => Lang(p) is null);
        if (art is null && item is Season)
        {
            // a season with no clean artwork of its own: its show's clean artwork, with "Season 2" underneath
            using var showDoc = logoList is null ? null : await _tmdb.GetJsonAsync(logoList, cancellationToken).ConfigureAwait(false);
            art = showDoc is null ? null : Pick(showDoc.RootElement, "posters", p => Lang(p) is null);
        }

        if (art is null)
        {
            // no clean artwork: the full-size official poster (its title is printed on it, so nothing is added but
            // the quality badges) - much sharper than btttr.cc's 500 px fallback
            var printed = Pick(doc.RootElement, "posters", p => Lang(p) == lang) ?? Pick(doc.RootElement, "posters", p => Lang(p) == "en");
            var printedBytes = printed is null ? null : await _tmdb.GetImageAsync($"{Images}original{printed}", cancellationToken).ConfigureAwait(false);
            if (printedBytes is null)
            {
                miss?.Set(printed is null ? "TMDb has no artwork or poster for it" : "the poster download failed");
                return null;
            }

            return Compose(printedBytes, null, info, quality, config, printed: true);
        }

        string? logoPath = null;
        if (config.StudioLogo && logoList is not null)
        {
            using var logos = logoList == artList ? null : await _tmdb.GetJsonAsync(logoList, cancellationToken).ConfigureAwait(false);
            var root = (logos ?? doc).RootElement;
            logoPath = Pick(root, "logos", p => Lang(p) == lang && IsPng(p))
                ?? Pick(root, "logos", p => Lang(p) == "en" && IsPng(p))
                ?? Pick(root, "logos", p => Lang(p) is null && IsPng(p));
        }

        var artBytes = await _tmdb.GetImageAsync($"{Images}original{art}", cancellationToken).ConfigureAwait(false);
        if (artBytes is null)
        {
            miss?.Set("the artwork download failed");
            return null;
        }

        // the logo picked in Jellyfin first when asked (TMDb can't tell France's logo from Québec's), otherwise
        // TMDb's, and Jellyfin's when TMDb has none (never for collections)
        var ownLogo = config.StudioLogo && config.PreferOwnLogo ? OwnLogo(item) : null;
        byte[]? logoBytes = ownLogo ?? (logoPath is null ? null : await _tmdb.GetImageAsync($"{Images}original{logoPath}", cancellationToken).ConfigureAwait(false));
        if (logoBytes is null && config.StudioLogo)
        {
            logoBytes = OwnLogo(item);
        }

        return Compose(artBytes, logoBytes, info, quality, config);
    }

    // the title's own logo in Jellyfin (from fanart.tv, a logo.png next to the files...), a season using its
    // show's; only a real cut-out logo (with transparency), not a picture of one on a background
    private static byte[]? OwnLogo(BaseItem item)
    {
        var source = item is Season { Series: { } show } ? show : item;
        try
        {
            if (!source.HasImage(ImageType.Logo, 0))
            {
                return null;
            }

            var path = source.GetImagePath(ImageType.Logo, 0);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            using var image = Imaging.Load(bytes);
            var clear = 0;
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y += 2)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x += 2)
                    {
                        if (row[x].A < 200)
                        {
                            clear++;
                        }
                    }
                }
            });
            return clear > (image.Width / 2) * (image.Height / 2) * 0.05 ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageFormatException or UnknownImageFormatException or InvalidImageContentException)
        {
            return null;
        }
    }

    // "Original": the title's own language from TMDb ("ko" for Parasite), English when it isn't known
    private async Task<string> OriginalLanguageAsync(string kind, string id, string key, CancellationToken cancellationToken)
    {
        using var details = await _tmdb.GetJsonAsync($"{Api}{kind}/{id}?api_key={key}", cancellationToken).ConfigureAwait(false);
        if (details is not null
            && details.RootElement.TryGetProperty("original_language", out var o)
            && o.ValueKind == System.Text.Json.JsonValueKind.String
            && o.GetString() is { Length: 2 } code
            && code != "xx")
        {
            return code;
        }

        return "en";
    }

    private async Task<string?> TmdbIdAsync(BaseItem item, string kind, string key, CancellationToken cancellationToken)
    {
        var id = item.GetProviderId(MetadataProvider.Tmdb);
        if (string.IsNullOrWhiteSpace(id))
        {
            id = await FindByImdbAsync(item.GetProviderId(MetadataProvider.Imdb), kind, key, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            // no ids at all (anime set up with AniDB / AniList metadata...): search TMDb by name and year
            id = await SearchAsync(item, kind, key, cancellationToken).ConfigureAwait(false);
        }

        return string.IsNullOrWhiteSpace(id) ? null : Uri.EscapeDataString(id);
    }

    // the TMDb id of a title found by its name (or original name) and year; only a clear match
    private async Task<string?> SearchAsync(BaseItem item, string kind, string key, CancellationToken cancellationToken)
    {
        static string Norm(string? s) => new string((s ?? string.Empty).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var year = item.ProductionYear;
        foreach (var name in new[] { item.Name, item.OriginalTitle }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
        {
            var yearParam = year is { } y ? (kind == "tv" ? "&first_air_date_year=" : "&year=") + y.ToString(CultureInfo.InvariantCulture) : string.Empty;
            using var doc = await _tmdb.GetJsonAsync($"{Api}search/{kind}?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(name!)}{yearParam}", cancellationToken).ConfigureAwait(false);
            if (doc is null || !doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                continue;
            }

            var want = Norm(name);
            foreach (var r in results.EnumerateArray().Take(5))
            {
                var titles = new[] { "title", "name", "original_title", "original_name" }
                    .Select(p => r.TryGetProperty(p, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? Norm(v.GetString()) : string.Empty);
                if (titles.Any(t => t.Length > 0 && t == want) && r.TryGetProperty("id", out var idProp) && idProp.TryGetInt64(out var found))
                {
                    return found.ToString(CultureInfo.InvariantCulture);
                }
            }

            // a year was given and TMDb found exactly one title: that's it
            if (year is not null && results.GetArrayLength() == 1 && results[0].TryGetProperty("id", out var only) && only.TryGetInt64(out var onlyId))
            {
                return onlyId.ToString(CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>
    /// The info line for a title, as the settings ask.
    /// </summary>
    /// <param name="item">The title.</param>
    /// <param name="config">The settings.</param>
    /// <returns>The info.</returns>
    public static StudioInfo InfoFor(BaseItem item, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        // seasons take their show's studio, genre and age rating; their own name ("Season 2") leads the info line
        var source = item is Season { Series: { } show } ? show : item;
        var tag = config.StudioTopTag switch
        {
            StudioTag.Studio => source.Studios?.FirstOrDefault(),
            StudioTag.Genre => source.Genres?.FirstOrDefault(),
            _ => null
        };
        if (item is Season season)
        {
            return new StudioInfo(
                source.Name ?? string.Empty,
                null,
                config.StudioShowYear ? season.ProductionYear : null,
                config.EnableGenre && config.StudioTopTag != StudioTag.Genre ? source.Genres?.FirstOrDefault() : null,
                config.EnableAgeRating && !string.IsNullOrWhiteSpace(source.OfficialRating) ? source.OfficialRating : null,
                string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
                season.Name);
        }

        if (item is BoxSet set)
        {
            var films = set.GetLinkedChildren().Count(c => c is MediaBrowser.Controller.Entities.Movies.Movie);
            return new StudioInfo(
                set.Name ?? string.Empty,
                null,
                null,
                null,
                null,
                null,
                films > 0 ? films.ToString(CultureInfo.InvariantCulture) + (films == 1 ? " film" : " films") : null);
        }

        return new StudioInfo(
            item.Name ?? string.Empty,
            config.EnableRating && item.CommunityRating is > 0 ? item.CommunityRating : null,
            config.StudioShowYear ? item.ProductionYear : null,
            // the genre isn't repeated in the info line when it's already the tag
            config.EnableGenre && config.StudioTopTag != StudioTag.Genre ? item.Genres?.FirstOrDefault() : null,
            config.EnableAgeRating && !string.IsNullOrWhiteSpace(item.OfficialRating) ? item.OfficialRating : null,
            string.IsNullOrWhiteSpace(tag) ? null : tag.Trim());
    }

    private static string? Lang(JsonElement p) =>
        p.TryGetProperty("iso_639_1", out var l) && l.ValueKind == JsonValueKind.String && l.GetString() is { Length: > 0 } s && s != "xx" ? s : null;

    private static bool IsPng(JsonElement p) =>
        p.TryGetProperty("file_path", out var f) && (f.GetString() ?? string.Empty).EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    // the best-voted image of a kind (most votes as the tie-break)
    private static string? Pick(JsonElement root, string kind, Func<JsonElement, bool> filter)
    {
        if (!root.TryGetProperty(kind, out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return list.EnumerateArray()
            .Where(filter)
            .OrderByDescending(p => p.TryGetProperty("vote_average", out var v) && v.TryGetDouble(out var d) ? d : 0)
            .ThenByDescending(p => p.TryGetProperty("vote_count", out var c) && c.TryGetInt32(out var n) ? n : 0)
            .Select(p => p.TryGetProperty("file_path", out var f) ? f.GetString() : null)
            .FirstOrDefault(f => !string.IsNullOrEmpty(f));
    }

    private async Task<string?> FindByImdbAsync(string? imdbId, string kind, string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imdbId))
        {
            return null;
        }

        using var doc = await _tmdb.GetJsonAsync($"{Api}find/{Uri.EscapeDataString(imdbId)}?external_source=imdb_id&api_key={Uri.EscapeDataString(key)}", cancellationToken).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty(kind == "tv" ? "tv_results" : "movie_results", out var results))
        {
            return null;
        }

        foreach (var r in results.EnumerateArray())
        {
            if (r.TryGetProperty("id", out var id))
            {
                return id.ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// The best textless backdrops TMDb has for a film, show or collection: at least 1920 wide, the widest (4K)
    /// first, then the best voted.
    /// </summary>
    /// <param name="item">The film, show or collection.</param>
    /// <param name="count">How many.</param>
    /// <param name="config">The settings.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The backdrops: TMDb path and width.</returns>
    public async Task<IReadOnlyList<(string Path, int Width)>> BestBackdropsAsync(BaseItem item, int count, PluginConfiguration config, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        var key = ApiKey(config);
        if (key is null)
        {
            return [];
        }

        var k = Uri.EscapeDataString(key);
        string? list;
        if (item is BoxSet)
        {
            var cid = item.GetProviderId(MetadataProvider.TmdbCollection) ?? item.GetProviderId(MetadataProvider.Tmdb);
            list = string.IsNullOrWhiteSpace(cid) ? null : $"{Api}collection/{Uri.EscapeDataString(cid)}/images?api_key={k}&include_image_language=null";
        }
        else
        {
            var kind = item is Series ? "tv" : "movie";
            var id = await TmdbIdAsync(item, kind, key, cancellationToken).ConfigureAwait(false);
            list = id is null ? null : $"{Api}{kind}/{id}/images?api_key={k}&include_image_language=null";
        }

        if (list is null)
        {
            return [];
        }

        using var doc = await _tmdb.GetJsonAsync(list, cancellationToken).ConfigureAwait(false);
        return Ranked(doc, "backdrops", 1920, textlessOnly: true).Take(Math.Clamp(count, 1, 5)).ToList();
    }

    /// <summary>
    /// Every poster TMDb has for a title, for picking one by hand: clean ones (no text) first, then the ones in the
    /// poster language, English, and the rest; best voted first within each. A season also lists its show's clean
    /// posters.
    /// </summary>
    /// <param name="item">The movie, show, season or collection.</param>
    /// <param name="config">The settings.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The posters.</returns>
    public async Task<IReadOnlyList<PosterOption>> PostersAsync(BaseItem item, PluginConfiguration config, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        var key = ApiKey(config);
        if (key is null)
        {
            return [];
        }

        var k = Uri.EscapeDataString(key);
        var lists = new List<(string Url, bool FromShow)>();
        switch (item)
        {
            case Season { Series: { } show, IndexNumber: { } n }:
            {
                var showId = await TmdbIdAsync(show, "tv", key, cancellationToken).ConfigureAwait(false);
                if (showId is not null)
                {
                    lists.Add(($"{Api}tv/{showId}/season/{n.ToString(CultureInfo.InvariantCulture)}/images?api_key={k}", false));
                    lists.Add(($"{Api}tv/{showId}/images?api_key={k}", true));
                }

                break;
            }

            case BoxSet set:
            {
                var id = set.GetProviderId(MetadataProvider.TmdbCollection) ?? set.GetProviderId(MetadataProvider.Tmdb);
                if (!string.IsNullOrWhiteSpace(id))
                {
                    lists.Add(($"{Api}collection/{Uri.EscapeDataString(id)}/images?api_key={k}", false));
                }

                break;
            }

            case Movie or Series:
            {
                var kind = item is Series ? "tv" : "movie";
                var id = await TmdbIdAsync(item, kind, key, cancellationToken).ConfigureAwait(false);
                if (id is not null)
                {
                    lists.Add(($"{Api}{kind}/{id}/images?api_key={k}", false));
                }

                break;
            }
        }

        var lang = BetterPosterUrlBuilder.GetLanguageCode(config.Language)?.Split('-')[0] ?? "en";
        var found = new List<PosterOption>();
        foreach (var (url, fromShow) in lists)
        {
            using var doc = await _tmdb.GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            if (doc is null || !doc.RootElement.TryGetProperty("posters", out var posters) || posters.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var p in posters.EnumerateArray())
            {
                if (!p.TryGetProperty("file_path", out var fp) || fp.GetString() is not { Length: > 0 } path || found.Any(f => f.Path == path))
                {
                    continue;
                }

                var language = Lang(p);
                if (fromShow && language is not null)
                {
                    continue;   // a season only borrows its show's clean posters
                }

                found.Add(new PosterOption(
                    path,
                    language,
                    p.TryGetProperty("width", out var w) && w.TryGetInt32(out var wv) ? wv : 0,
                    p.TryGetProperty("height", out var h) && h.TryGetInt32(out var hv) ? hv : 0,
                    p.TryGetProperty("vote_average", out var v) && v.TryGetDouble(out var vv) ? Math.Round(vv, 2) : 0,
                    p.TryGetProperty("vote_count", out var c) && c.TryGetInt32(out var cv) ? cv : 0,
                    fromShow));
            }
        }

        static int Group(PosterOption o, string lang) => o.Language is null ? 0 : o.Language == lang ? 1 : o.Language == "en" ? 2 : 3;
        return found
            .OrderBy(o => Group(o, lang))
            .ThenBy(o => o.FromShow)
            .ThenByDescending(o => o.Vote)
            .ThenByDescending(o => o.Votes)
            .ThenByDescending(o => o.Width)
            .ToList();
    }

    /// <summary>
    /// The best still TMDb has for an episode (the widest, then the best voted), or null.
    /// </summary>
    /// <param name="episode">The episode.</param>
    /// <param name="config">The settings.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The TMDb path, or null.</returns>
    public async Task<string?> BestStillAsync(Episode episode, PluginConfiguration config, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(episode);
        ArgumentNullException.ThrowIfNull(config);
        var key = ApiKey(config);
        if (key is null || episode.Series is not { } show || episode.IndexNumber is not { } e)
        {
            return null;
        }

        var season = episode.ParentIndexNumber ?? episode.Season?.IndexNumber ?? 1;
        var id = await TmdbIdAsync(show, "tv", key, cancellationToken).ConfigureAwait(false);
        if (id is null)
        {
            return null;
        }

        // the whole season in one answer (cached a week): every episode's still from a single TMDb call
        using var doc = await _tmdb.GetJsonAsync(
            $"{Api}tv/{id}/season/{season.ToString(CultureInfo.InvariantCulture)}?api_key={Uri.EscapeDataString(key)}",
            cancellationToken).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("episodes", out var episodes) || episodes.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var ep in episodes.EnumerateArray())
        {
            if (ep.TryGetProperty("episode_number", out var num) && num.TryGetInt32(out var n) && n == e
                && ep.TryGetProperty("still_path", out var still) && still.ValueKind == JsonValueKind.String && still.GetString() is { Length: > 0 } path)
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// Downloads a TMDb image at its full size.
    /// </summary>
    /// <param name="path">The TMDb path ("/abc.jpg").</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The bytes, or null.</returns>
    public Task<byte[]?> DownloadAsync(string path, CancellationToken cancellationToken)
        => _tmdb.GetImageAsync($"{Images}original{path}", cancellationToken);

    // images of a TMDb list, widest first then best voted, skipping anything narrower than minWidth
    private static IEnumerable<(string Path, int Width)> Ranked(JsonDocument? doc, string list, int minWidth, bool textlessOnly)
    {
        if (doc is null || !doc.RootElement.TryGetProperty(list, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var found = new List<(string Path, int Width, double Vote)>();
        foreach (var img in arr.EnumerateArray())
        {
            if (!img.TryGetProperty("file_path", out var fp) || fp.GetString() is not { Length: > 0 } path)
            {
                continue;
            }

            if (textlessOnly && img.TryGetProperty("iso_639_1", out var lang) && lang.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(lang.GetString()))
            {
                continue;
            }

            var width = img.TryGetProperty("width", out var w) && w.TryGetInt32(out var wv) ? wv : 0;
            if (width < minWidth)
            {
                continue;
            }

            var vote = img.TryGetProperty("vote_average", out var v) && v.TryGetDouble(out var vv) ? vv : 0;
            found.Add((path, width, vote));
        }

        // 4K before 1440p before 1080p; within a size, the best voted
        return found.OrderByDescending(f => f.Width >= 3840 ? 3 : f.Width >= 2560 ? 2 : 1).ThenByDescending(f => f.Vote).ThenByDescending(f => f.Width)
            .Select(f => (f.Path, f.Width));
    }

    // the plugin's own key, else the one Jellyfin's built-in TMDb plugin uses (its settings, or its built-in key)
    private static string? ApiKey(PluginConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(config.TmdbApiKey))
        {
            return config.TmdbApiKey.Trim();
        }

        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "MediaBrowser.Providers");
            var pluginType = asm?.GetType("MediaBrowser.Providers.Plugins.Tmdb.Plugin");
            var instance = pluginType?.GetProperty("Instance")?.GetValue(null);
            var cfg = instance?.GetType().GetProperty("Configuration")?.GetValue(instance);
            if (cfg?.GetType().GetProperty("TmdbApiKey")?.GetValue(cfg) is string own && !string.IsNullOrWhiteSpace(own))
            {
                return own;
            }

            return asm?.GetType("MediaBrowser.Providers.Plugins.Tmdb.TmdbUtils")?.GetField("ApiKey")?.GetValue(null) as string;
        }
        catch (Exception ex) when (ex is System.Reflection.TargetInvocationException or MemberAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}

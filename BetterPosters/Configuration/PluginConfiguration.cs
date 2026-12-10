using MediaBrowser.Model.Plugins;

namespace BetterPosters.Configuration;

/// <summary>
/// Rating sources supported by btttr.cc.
/// </summary>
public enum PosterRatingSource
{
    /// <summary>
    /// Use the btttr.cc default average rating.
    /// </summary>
    Average,

    /// <summary>
    /// IMDb rating.
    /// </summary>
    Imdb,

    /// <summary>
    /// TMDB rating.
    /// </summary>
    Tmdb,

    /// <summary>
    /// Rotten Tomatoes rating.
    /// </summary>
    RottenTomatoes,

    /// <summary>
    /// Metacritic rating.
    /// </summary>
    Metacritic,

    /// <summary>
    /// Trakt rating.
    /// </summary>
    Trakt,

    /// <summary>
    /// Letterboxd rating.
    /// </summary>
    Letterboxd,

    /// <summary>
    /// Roger Ebert rating.
    /// </summary>
    RogerEbert
}

/// <summary>
/// Poster languages supported by btttr.cc.
/// </summary>
public enum PosterLanguage
{
    /// <summary>
    /// English posters.
    /// </summary>
    English,

    /// <summary>
    /// Spanish posters.
    /// </summary>
    Spanish,

    /// <summary>
    /// French posters.
    /// </summary>
    French,

    /// <summary>
    /// German posters.
    /// </summary>
    German,

    /// <summary>
    /// Brazilian Portuguese posters.
    /// </summary>
    PortugueseBrazil,

    /// <summary>
    /// Portugal Portuguese posters.
    /// </summary>
    PortuguesePortugal,

    /// <summary>
    /// Italian posters.
    /// </summary>
    Italian,

    /// <summary>
    /// Dutch posters.
    /// </summary>
    Dutch,

    /// <summary>
    /// Polish posters.
    /// </summary>
    Polish,

    /// <summary>
    /// Russian posters.
    /// </summary>
    Russian,

    /// <summary>
    /// Turkish posters.
    /// </summary>
    Turkish,

    /// <summary>
    /// Arabic posters.
    /// </summary>
    Arabic,

    /// <summary>
    /// Japanese posters.
    /// </summary>
    Japanese,

    /// <summary>
    /// Korean posters.
    /// </summary>
    Korean,

    /// <summary>
    /// Chinese posters.
    /// </summary>
    Chinese,

    /// <summary>
    /// Hindi posters.
    /// </summary>
    Hindi,

    /// <summary>
    /// Swedish posters.
    /// </summary>
    Swedish,

    /// <summary>
    /// Czech posters.
    /// </summary>
    Czech,

    /// <summary>
    /// Each title's own original language (a Korean film gets its Korean logo), English when it has none.
    /// btttr.cc posters use English.
    /// </summary>
    Original,

    /// <summary>
    /// Each library's own "preferred download language" (Jellyfin's library setting), English when it isn't
    /// one of the languages above.
    /// </summary>
    Library
}

/// <summary>
/// When the audio's channels (7.1, 5.1...) are shown.
/// </summary>
public enum ChannelsMode
{
    /// <summary>
    /// Never.
    /// </summary>
    Off,

    /// <summary>
    /// Only when the audio has no Dolby or DTS badge (FLAC, AAC, Opus, PCM...).
    /// </summary>
    OnlyOther,

    /// <summary>
    /// On every poster.
    /// </summary>
    Always
}

/// <summary>
/// How the quality badges look.
/// </summary>
public enum BadgeStyle
{
    /// <summary>
    /// The original look: white Dolby / HDR marks and a light frosted resolution chip.
    /// </summary>
    Flat,

    /// <summary>
    /// Chrome Dolby / HDR marks and a raised gold chip.
    /// </summary>
    Metallic,

    /// <summary>
    /// The whole row on a frosted glass plate, with solid white chips.
    /// </summary>
    Glass
}

/// <summary>
/// How posters are made.
/// </summary>
public enum PosterStyle
{
    /// <summary>
    /// Built here: clean artwork (no text) with the title's logo, a soft fade and the info line (TMDb artwork).
    /// </summary>
    Studio,

    /// <summary>
    /// btttr.cc's ready-made Better Posters.
    /// </summary>
    BetterPosters
}

/// <summary>
/// What the coloured tag at the top of a studio poster says.
/// </summary>
public enum StudioTag
{
    /// <summary>No tag.</summary>
    None,

    /// <summary>The studio (movies) or network (shows), e.g. "Adult Swim".</summary>
    Studio,

    /// <summary>The first genre.</summary>
    Genre
}

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        EnableTrendTags = true;
        EnableQualityTags = true;
        ApplyToAllLibraries = true;
        AutoApplyNewTitles = true;
        EnableGenre = true;
        EnableRating = true;
        RatingSource = PosterRatingSource.Average;
        EnableAgeRating = false;
        Language = PosterLanguage.English;
        Style = PosterStyle.Studio;
        StudioLogo = true;
        StudioFade = 70;
        StudioShowYear = true;
        TmdbApiKey = string.Empty;
        StudioTopTag = StudioTag.None;
    }

    /// <summary>
    /// Gets or sets what the coloured tag at the top of studio posters says (coloured from the poster).
    /// </summary>
    public StudioTag StudioTopTag { get; set; }

    /// <summary>
    /// A copy of these settings with another language (for "Library": each library's own).
    /// </summary>
    /// <param name="language">The language.</param>
    /// <returns>The copy.</returns>
    public PluginConfiguration WithLanguage(PosterLanguage language)
    {
        var copy = (PluginConfiguration)MemberwiseClone();
        copy.Language = language;
        return copy;
    }

    /// <summary>
    /// Gets or sets how the quality badges look (Flat is the original look).
    /// </summary>
    public BadgeStyle BadgeStyle { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a title's own logo in Jellyfin (picked in Jellyfin's image editor) is
    /// used before TMDb's. Fixes the wrong regional logo TMDb can't tell apart (France / Québec, Spain / Latin America).
    /// </summary>
    public bool PreferOwnLogo { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Studio posters are made at 2000 x 3000 instead of 1000 x 1500, for 4K TVs.
    /// </summary>
    public bool LargePosters { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether films, shows and collections get TMDb's best textless backdrop (4K when
    /// there is one). A backdrop is only replaced by a wider one.
    /// </summary>
    public bool EnableBackdrops { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Lumière keeps a copy of each image before it replaces it, so
    /// "Restore original images" can put them back. Off = no copies, and nothing to put back.
    /// </summary>
    public bool KeepOriginals { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether backdrops get a soft dark fade on the left and bottom, so the text
    /// Jellyfin puts over them stays readable.
    /// </summary>
    public bool BackdropFade { get; set; } = true;

    /// <summary>
    /// Gets or sets how many backdrops each title gets (1 to 5).
    /// </summary>
    public int BackdropCount { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether episodes get a clean 1920 x 1080 thumbnail from TMDb (the show's
    /// backdrop when TMDb has no still).
    /// </summary>
    public bool EnableEpisodeCards { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether episode thumbnails get a title card: "S1 · E3" and the episode's name.
    /// </summary>
    public bool EpisodeTitleCard { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Lumière leaves every poster alone (set after restoring the originals).
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a soft shade goes behind the badges on bright posters, so they stay
    /// readable on light artwork.
    /// </summary>
    public bool AdaptiveShade { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether uploaded badge images are drawn in the badge style's colour
    /// (white, or chrome for Metallic) instead of their own colours.
    /// </summary>
    public bool TintBadgeImages { get; set; }

    /// <summary>
    /// Gets or sets when the audio's channels (7.1, 5.1...) go next to the audio badge.
    /// </summary>
    public ChannelsMode ChannelBadges { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether channels are on (1.1.57's switch, before the dropdown): read as
    /// "Always" when the dropdown hasn't been set.
    /// </summary>
    public bool EnableChannels { get; set; }

    /// <summary>
    /// Gets when channels are shown, counting 1.1.57's switch.
    /// </summary>
    /// <returns>The mode.</returns>
    public ChannelsMode ChannelsShown() => ChannelBadges != ChannelsMode.Off ? ChannelBadges : EnableChannels ? ChannelsMode.Always : ChannelsMode.Off;

    /// <summary>
    /// Gets or sets a value indicating whether the edition from the file name ("Extended Edition", "Director's Cut")
    /// goes under the badges.
    /// </summary>
    public bool EnableEdition { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a row of audio and subtitle languages goes under the quality badges.
    /// </summary>
    public bool EnableLanguageBadges { get; set; }

    /// <summary>
    /// Gets or sets the languages to show (two-letter codes, comma separated, e.g. "en,fr"). Empty shows every
    /// language (the first three, then "+N"). Languages not in the list are counted as "+N".
    /// </summary>
    public string BadgeLanguages { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how posters are made (Studio: built here from TMDb artwork; BetterPosters: btttr.cc's).
    /// </summary>
    public PosterStyle Style { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether studio posters show the title's logo (off: the title in text).
    /// </summary>
    public bool StudioLogo { get; set; }

    /// <summary>
    /// Gets or sets how dark the fade at the bottom of studio posters is (0-100).
    /// </summary>
    public int StudioFade { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether studio posters show the year in the info line.
    /// </summary>
    public bool StudioShowYear { get; set; }

    /// <summary>
    /// Gets or sets an optional TMDb API key for studio posters (empty: the one Jellyfin's TMDb plugin uses).
    /// </summary>
    public string TmdbApiKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether trend tags are enabled.
    /// </summary>
    public bool EnableTrendTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether quality tags are enabled.
    /// </summary>
    public bool EnableQualityTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the genre label is enabled.
    /// </summary>
    public bool EnableGenre { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the rating label is enabled.
    /// </summary>
    public bool EnableRating { get; set; }

    /// <summary>
    /// Gets or sets the rating source.
    /// </summary>
    public PosterRatingSource RatingSource { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the age rating label is enabled.
    /// </summary>
    public bool EnableAgeRating { get; set; }

    /// <summary>
    /// Gets or sets the poster language.
    /// </summary>
    public PosterLanguage Language { get; set; }

    /// <summary>Gets or sets whether posters are optimized as JPEGs when Lumière saves them.</summary>
    public bool EnablePosterOptimization { get; set; } = true;

    /// <summary>Gets or sets the maximum poster width in pixels (values below 1 use 900).</summary>
    public int PosterMaxWidth { get; set; } = 900;

    /// <summary>Gets or sets the JPEG quality from 1 to 100 (invalid values use 85).</summary>
    public int PosterJpegQuality { get; set; } = 85;

    /// <summary>Gets a validated maximum poster width.</summary>
    public int EffectivePosterMaxWidth => PosterMaxWidth >= 1 ? PosterMaxWidth : 900;

    /// <summary>Gets a validated JPEG quality.</summary>
    public int EffectivePosterJpegQuality => PosterJpegQuality is >= 1 and <= 100 ? PosterJpegQuality : 85;

    /// <summary>
    /// Gets or sets a value indicating whether every movie/show library gets Better Posters
    /// (off: only libraries with "Better Posters" ticked as an image fetcher).
    /// </summary>
    public bool ApplyToAllLibraries { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether new titles (and upgraded files) get their poster straight away.
    /// </summary>
    public bool AutoApplyNewTitles { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the next run replaces every poster, even unchanged ones.
    /// </summary>
    public bool ForceNextRun { get; set; }
}

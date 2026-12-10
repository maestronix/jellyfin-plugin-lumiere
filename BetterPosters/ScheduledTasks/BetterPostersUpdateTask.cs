using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace BetterPosters.ScheduledTasks;

/// <summary>
/// Puts Lumière posters (with real quality badges) on every movie and show.
/// Only titles whose poster or quality changed are downloaded again, so the daily run is quick.
/// </summary>
public class BetterPostersUpdateTask : IScheduledTask, IConfigurableScheduledTask
{
    private readonly ILibraryManager _libraryManager;
    private readonly PosterService _posters;
    private readonly ExtraArtService _extra;
    private readonly BetterPosters.Providers.TmdbClient _tmdb;
    private readonly ILogger<BetterPostersUpdateTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="BetterPostersUpdateTask"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="posters">The poster service.</param>
    /// <param name="extra">Backdrops and episode thumbnails.</param>
    /// <param name="tmdb">TMDb (its cache is tidied after each run).</param>
    /// <param name="logger">The logger.</param>
    public BetterPostersUpdateTask(ILibraryManager libraryManager, PosterService posters, ExtraArtService extra, BetterPosters.Providers.TmdbClient tmdb, ILogger<BetterPostersUpdateTask> logger)
    {
        _tmdb = tmdb;
        _libraryManager = libraryManager;
        _posters = posters;
        _extra = extra;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Update Lumière posters";

    /// <inheritdoc />
    public string Key => "BetterPostersQualityFixUpdate";

    /// <inheritdoc />
    public string Description => "Puts posters with your files' real quality (4K, HDR, Dolby Vision, Atmos) on every movie, show, season and collection. Only titles that changed are made again.";

    /// <inheritdoc />
    public string Category => Plugin.PluginName;

    /// <inheritdoc />
    public bool IsHidden => false;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => true;

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var force = Plugin.Instance?.Configuration.ForceNextRun == true;
        if (force)
        {
            Plugin.Instance!.Configuration.ForceNextRun = false;
            Plugin.Instance.SaveConfiguration();
        }

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.BoxSet],
            Recursive = true,
            IsVirtualItem = false
        })
        // A secondary movie version is handled together with its primary version; don't enqueue it twice.
        .Where(i => i is not MediaBrowser.Controller.Entities.Video video
            || video.PrimaryVersionId is null
            || video.PrimaryVersionId == video.Id)
        // shows before their seasons
        .OrderBy(i => i is MediaBrowser.Controller.Entities.TV.Season ? 1 : 0)
        .ToList();

        // backdrops (films, shows, collections) and episode thumbnails, when turned on: after the posters
        var config = Plugin.Instance?.Configuration;
        var backdrops = config?.EnableBackdrops == true ? items.Where(ExtraArtService.TakesBackdrops).ToList() : [];
        var episodes = config?.EnableEpisodeCards == true
            ? _libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Episode], Recursive = true, IsVirtualItem = false })
                .OfType<MediaBrowser.Controller.Entities.TV.Episode>().ToList()
            : [];
        var total = items.Count + backdrops.Count + episodes.Count;

        var counts = new System.Collections.Concurrent.ConcurrentDictionary<PosterResult, int>();
        var done = 0;
        RunStatus.Start(total, force);
        try
        {
            // three at a time (the poster service allows three downloads at once)
            await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = cancellationToken }, async (item, ct) =>
            {
                RunStatus.Current = item.Name;
                var result = await _posters.ApplyAsync(item, force, ct).ConfigureAwait(false);
                counts.AddOrUpdate(result, 1, (_, n) => n + 1);
                RunStatus.Count(result);
                progress.Report(Interlocked.Increment(ref done) * 100D / total);
            }).ConfigureAwait(false);

            var options = new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(backdrops, options, async (item, ct) =>
            {
                RunStatus.Current = item.Name + " · backdrop";
                RunStatus.Count(await Safe(() => _extra.ApplyBackdropsAsync(item, force, ct), item.Name).ConfigureAwait(false));
                progress.Report(Interlocked.Increment(ref done) * 100D / total);
            }).ConfigureAwait(false);

            await Parallel.ForEachAsync(episodes, options, async (episode, ct) =>
            {
                RunStatus.Current = episode.SeriesName + " · " + episode.Name;
                RunStatus.Count(await Safe(() => _extra.ApplyEpisodeAsync(episode, force, ct), episode.Name).ConfigureAwait(false));
                progress.Report(Interlocked.Increment(ref done) * 100D / total);
            }).ConfigureAwait(false);
        }
        finally
        {
            RunStatus.Finish(cancellationToken.IsCancellationRequested);
        }

        _tmdb.Prune();
        progress.Report(100);
        _logger.LogInformation(
            "Lumière: {Updated} updated, {Unchanged} already up to date, {NotAvailable} no poster found, {Skipped} skipped, {Failed} failed (of {Total})",
            counts.GetValueOrDefault(PosterResult.Updated),
            counts.GetValueOrDefault(PosterResult.Unchanged),
            counts.GetValueOrDefault(PosterResult.NotAvailable),
            counts.GetValueOrDefault(PosterResult.Skipped),
            counts.GetValueOrDefault(PosterResult.Failed),
            total);
    }

    // one backdrop or thumbnail that goes wrong doesn't stop the run
    private async Task<PosterResult> Safe(Func<Task<PosterResult>> work, string name)
    {
        try
        {
            return await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lumière: couldn't update the backdrop / thumbnail of {Name}", name);
            return PosterResult.Failed;
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        // every night (new titles, upgraded files and changed settings are picked up)
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(4).Ticks };
    }
}

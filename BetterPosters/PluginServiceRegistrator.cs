using BetterPosters.Providers;
using BetterPosters.ScheduledTasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace BetterPosters;

/// <summary>
/// Registers Lumière services with Jellyfin.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<TmdbClient>();
        serviceCollection.AddSingleton<StudioPosterBuilder>();
        serviceCollection.AddSingleton<PosterService>();
        serviceCollection.AddSingleton<ExtraArtService>();
        serviceCollection.AddSingleton<IRemoteImageProvider, BetterPostersImageProvider>();
        serviceCollection.AddHostedService<NewTitleWatcher>();
        serviceCollection.AddSingleton<IScheduledTask, BetterPostersUpdateTask>();
    }
}

using Jellyfin.Plugin.JellyNotify.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.JellyNotify;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<Store>();
        serviceCollection.AddSingleton<LiveUpdates>();
        serviceCollection.AddSingleton<UserDirectory>();
        serviceCollection.AddSingleton<MediaFinder>();
        serviceCollection.AddSingleton<RequestSources>();
        serviceCollection.AddSingleton<Notifier>();
        serviceCollection.AddSingleton<Worker>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<Worker>());
        serviceCollection.AddTransient<IStartupFilter, ScriptInjectionStartupFilter>();
    }
}

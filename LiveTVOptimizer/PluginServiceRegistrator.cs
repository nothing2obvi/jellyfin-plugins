using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Jellyfin.Plugin.LiveTVOptimize;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton<OptimizationRuntime>();
        services.AddTransient<StartupFilter>();
        services.AddSingleton<IConfigureOptions<MvcOptions>, ConfigureStartupFilter>();
        if (HarmonyBootstrap.Ready) RegisterHooks(services);
        else services.AddHostedService<HookCompatibilityWarning>();
        // Deliberately do not replace/decorate ITranscodeManager, IMediaEncoder or tuner services.
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RegisterHooks(IServiceCollection services) => services.AddHostedService<RuntimeHooks>();
}

internal sealed class ConfigureStartupFilter : IConfigureOptions<MvcOptions>
{
    public void Configure(MvcOptions options) => options.Filters.AddService<StartupFilter>(-1000);
}

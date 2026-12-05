using System.Reflection;
using System.Runtime.Loader;
using Jellyfin.Plugin.LiveTVOptimize;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LiveTVOptimize.Tests;

public sealed class LoadingTests
{
    [Fact]
    public async Task PluginAndHarmonyLoadInJellyfinStyleCollectibleContext()
    {
        _ = typeof(Emby.Server.Implementations.Library.LiveStreamHelper).Assembly;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
        var dll = Path.Combine(root, "bin", configuration, "net10.0", "Jellyfin.Plugin.LiveTVOptimize.dll");
        var loadContext = new PluginContext(dll);
        IHostedService? hosted = null;
        try
        {
            var assembly = loadContext.LoadFromAssemblyPath(dll);
            var registration = (IPluginServiceRegistrator)Activator.CreateInstance(assembly.GetType(typeof(PluginServiceRegistrator).FullName!)!)!;
            IServiceCollection services = new ServiceCollection();
            var host = InterfaceProxy<IServerApplicationHost>.Create((m, _) => m.Name == "get_ApplicationVersion" ? new Version(12, 4, 0) : null);
            services.AddSingleton(host);
            services.AddSingleton(TestSources.Encoder(() => throw new NotSupportedException()));
            services.AddSingleton(InterfaceProxy<IApplicationPaths>.Create((_, _) => Path.GetTempPath()));
            services.AddLogging();
            registration.RegisterServices(services, host);
            using var provider = services.BuildServiceProvider();
            hosted = Assert.Single(provider.GetServices<IHostedService>());
            await hosted.StartAsync(default);
            var runtimeType = assembly.GetType("Jellyfin.Plugin.LiveTVOptimize.Runtime.OptimizationRuntime")!;
            var runtime = provider.GetRequiredService(runtimeType);
            var failures = (Dictionary<string, Exception>)hosted.GetType().GetField("HookFailures", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hosted)!;
            Assert.True((bool)runtimeType.GetProperty("ProbeOptimizationInstalled", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!,
                failures.TryGetValue("AddMediaInfoWithProbe", out var failure) ? failure.ToString() : "unknown");
            Assert.True((bool)runtimeType.GetProperty("AnalysisOptimizationInstalled", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!);
            Assert.True((bool)runtimeType.GetProperty("HlsOptimizationInstalled", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!,
                failures.TryGetValue("AttachMediaSourceInfo", out var hlsFailure) ? hlsFailure.ToString() : "unknown");
            Assert.Contains(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "0Harmony");
            Assert.DoesNotContain(loadContext.Assemblies, a => a.GetName().Name == "0Harmony");
            await hosted.StopAsync(default);
            hosted = null;
        }
        finally
        {
            if (hosted is not null) await hosted.StopAsync(default);
            loadContext.Unload();
        }
    }

    private sealed class PluginContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);
        protected override Assembly? Load(AssemblyName name)
        {
            var dependency = _resolver.ResolveAssemblyToPath(name);
            return dependency is null ? null : LoadFromAssemblyPath(dependency);
        }
    }
}

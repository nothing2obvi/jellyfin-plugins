using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Jellyfin.Plugin.LiveTVOptimize.Runtime;

internal static class HarmonyBootstrap
{
    internal static bool Ready { get; private set; }
    internal static string Status { get; private set; } = "not-initialized";

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "The shared patch library must be loaded before any hook type is used in Jellyfin's collectible plugin context.")]
    internal static void Initialize()
    {
        try
        {
            var existing = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a => a.GetName().Name == "0Harmony");
            var harmony = existing ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(
                Path.Combine(Path.GetDirectoryName(typeof(HarmonyBootstrap).Assembly.Location)!, "0Harmony.dll"));
            Ready = harmony.GetName().Version == new Version(2, 4, 3, 0);
            Status = Ready ? "shared-default-context-2.4.3" : "conflicting-shared-Harmony-version";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status = "unavailable-" + ex.GetType().Name;
        }
    }
}

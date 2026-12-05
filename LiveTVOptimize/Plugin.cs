using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;

namespace Jellyfin.Plugin.LiveTVOptimize;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public static readonly Guid PluginId = new("291646f6-43cf-45f8-b3bc-b863d8d5b351");
    public static Plugin? Instance { get; private set; }

    public Plugin(IApplicationPaths paths, IXmlSerializer serializer) : base(paths, serializer) => Instance = this;
    public override string Name => "LiveTVOptimize";
    public override Guid Id => PluginId;
    public override string Description => "Experimental, reversible Live TV HLS startup and stream analysis optimizations for Jellyfin 12.4.";
    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new() { Name = Name, EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html" }
    ];
}

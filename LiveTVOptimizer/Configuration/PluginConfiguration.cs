using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.LiveTVOptimize.Configuration;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public bool Enabled { get; set; }
    public bool OptimizeHls { get; set; } = true;
    public int SegmentLengthSeconds { get; set; } = 1;
    public int MinimumSegments { get; set; } = 1;
    public bool RemoveProbeDelay { get; set; } = true;
    public bool OptimizeStreamCopyStartup { get; set; } = true;
    public int StreamCopyBurstSeconds { get; set; } = 3;
    public bool OptimizeFreshNutProbe { get; set; } = true;
    public int FreshProbeAnalyzeDurationMs { get; set; } = 1000;
    public bool OptimizeInputAnalysis { get; set; } = true;
    public int AnalyzeDurationMs { get; set; } = 1000;
    public int ProbeSizeBytes { get; set; } = 1048576;
    public bool EnableMetadataCache { get; set; }
    public int MetadataCacheSeconds { get; set; } = 60;
    public int MetadataCacheEntries { get; set; } = 128;
    public string TrustedChannelIds { get; set; } = string.Empty;
    public string ExcludedChannelIds { get; set; } = string.Empty;
    public int FailureCooldownSeconds { get; set; } = 600;
    public bool DiagnosticLogging { get; set; } = true;
}

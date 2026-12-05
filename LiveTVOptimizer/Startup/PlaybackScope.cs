namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

internal sealed class PlaybackScope : IDisposable
{
    private static readonly AsyncLocal<PlaybackScope?> Slot = new();
    private readonly PlaybackScope? _previous;
    public static PlaybackScope? Current => Slot.Value;
    public Guid ChannelId { get; }
    public string Correlation { get; } = Guid.NewGuid().ToString("N")[..8];
    public int ProbeCalls;
    public int LiveProbeDepth;
    public bool FreshProbeApplied;
    public bool StreamCopyBurstApplied;
    public bool InputAnalysisApplied;
    public bool MetadataReused;
    public bool IsHls;
    public bool HlsApplied;

    public PlaybackScope(Guid channelId)
    {
        ChannelId = channelId;
        _previous = Slot.Value;
        Slot.Value = this;
    }

    public void Dispose() => Slot.Value = _previous;
}

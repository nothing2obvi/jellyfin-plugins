using System.Text.Json;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;

namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

internal sealed class MetadataSnapshot
{
    private readonly MediaSourceInfo _metadata;
    private MetadataSnapshot(MediaSourceInfo metadata) => _metadata = metadata;

    public static MetadataSnapshot Capture(MediaSourceInfo info)
    {
        if (!StartupPolicy.CompleteMetadata(info)
            || info.MediaStreams.Any(s => s.Index < 0 || ((s.Type is MediaStreamType.Audio or MediaStreamType.Video) && string.IsNullOrWhiteSpace(s.Codec))))
            throw new InvalidDataException("Incomplete probe metadata");
        // Store metadata only. In particular, never retain probe paths, headers or open tokens.
        return new MetadataSnapshot(new MediaSourceInfo
        {
            Container = info.Container, Formats = info.Formats.ToArray(), Bitrate = info.Bitrate,
            MediaStreams = CloneStreams(info.MediaStreams), MediaAttachments = info.MediaAttachments.ToArray(),
            Timestamp = info.Timestamp, Video3DFormat = info.Video3DFormat, VideoType = info.VideoType
        });
    }

    public void Apply(MediaSourceInfo source)
    {
        source.Container = _metadata.Container;
        source.Formats = _metadata.Formats.ToArray();
        source.Bitrate = _metadata.Bitrate;
        source.MediaStreams = CloneStreams(_metadata.MediaStreams);
        source.MediaAttachments = _metadata.MediaAttachments.ToArray();
        source.Timestamp = _metadata.Timestamp;
        source.Video3DFormat = _metadata.Video3DFormat;
        source.VideoType = _metadata.VideoType;
        source.DefaultAudioStreamIndex = source.MediaStreams.FirstOrDefault(s => s.Type == MediaStreamType.Audio)?.Index;
        source.DefaultSubtitleStreamIndex = null;
        // All open/close tokens, sharing flags, timing flags and playback capabilities are untouched.
    }

    private static List<MediaStream> CloneStreams(IReadOnlyList<MediaStream> streams) =>
        JsonSerializer.Deserialize<List<MediaStream>>(JsonSerializer.Serialize(streams))!;
}

internal sealed class MetadataCache
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new();
    private readonly Func<DateTimeOffset> _clock;
    private sealed record Entry(MetadataSnapshot Value, DateTimeOffset Created);
    public MetadataCache(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public bool TryGet(string key, int lifetimeSeconds, out MetadataSnapshot? snapshot)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry) && _clock() - entry.Created < TimeSpan.FromSeconds(Math.Clamp(lifetimeSeconds, 1, 3600)))
            {
                snapshot = entry.Value;
                return true;
            }
            _entries.Remove(key);
            snapshot = null;
            return false;
        }
    }

    public void Put(string key, MetadataSnapshot value, int capacity)
    {
        lock (_gate)
        {
            _entries.Remove(key);
            while (_entries.Count >= Math.Clamp(capacity, 1, 1024))
                _entries.Remove(_entries.MinBy(e => e.Value.Created).Key);
            _entries[key] = new(value, _clock());
        }
    }

    public void Clear() { lock (_gate) _entries.Clear(); }
    internal int Count { get { lock (_gate) return _entries.Count; } }
}

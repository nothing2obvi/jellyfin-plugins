using Jellyfin.Plugin.LiveTVOptimize.Startup;

namespace LiveTVOptimize.Tests;

public sealed class CacheTests
{
    [Fact]
    public void FullTracksAreCopiedWithoutChangingLifecycleOrCapabilities()
    {
        var snapshot = MetadataSnapshot.Capture(TestSources.Info(true));
        var a = TestSources.Live();
        snapshot.Apply(a);
        Assert.Equal(3, a.MediaStreams.Count);
        Assert.Equal("spa", a.MediaStreams[2].Language);
        Assert.Equal("opaque-token", a.OpenToken);
        Assert.Equal("opaque-id", a.LiveStreamId);
        Assert.Equal("http://example.invalid/stream?token=secret", a.Path);
        Assert.True(a.SupportsProbing);
        a.MediaStreams[0].Codec = "modified";
        var b = TestSources.Live();
        snapshot.Apply(b);
        Assert.Equal("h264", b.MediaStreams[0].Codec);
    }

    [Fact]
    public void CacheExpiresAndEvictsAtCapacity()
    {
        var now = DateTimeOffset.UtcNow;
        var cache = new MetadataCache(() => now);
        cache.Put("a", MetadataSnapshot.Capture(TestSources.Info()), 2);
        now = now.AddSeconds(1);
        cache.Put("b", MetadataSnapshot.Capture(TestSources.Info()), 2);
        now = now.AddSeconds(1);
        cache.Put("c", MetadataSnapshot.Capture(TestSources.Info()), 2);
        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("a", 60, out _));
        Assert.True(cache.TryGet("c", 60, out _));
        now = now.AddSeconds(61);
        Assert.False(cache.TryGet("c", 60, out _));
    }

    [Fact]
    public void IncompleteMetadataIsNotReusable()
    {
        var info = TestSources.Info();
        info.MediaStreams[1].Index = -1;
        Assert.Throws<InvalidDataException>(() => MetadataSnapshot.Capture(info));
    }
}

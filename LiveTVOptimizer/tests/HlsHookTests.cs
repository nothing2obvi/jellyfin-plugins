using System.Runtime.CompilerServices;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Streaming;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Dto;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests;

public sealed class HlsHookTests
{
    [Fact]
    public async Task Actual124SourceAttachmentTunesStateWithoutAnotherStreamLookup()
    {
        var runtime = Runtime(new() { Enabled = true });
        var hooks = new RuntimeHooks(runtime, NullLogger<RuntimeHooks>.Instance);
        await hooks.StartAsync(default);
        try
        {
            Assert.True(runtime.HlsOptimizationInstalled);
            // This source is the one core already resolved. No IMediaSourceManager is needed
            // by AttachMediaSourceInfo or our hook, even when a second lookup would fail.
            var helper = (EncodingHelper)RuntimeHelpers.GetUninitializedObject(typeof(EncodingHelper));
            var state = State();
            using var scope = new PlaybackScope(Guid.NewGuid()) { IsHls = true };
            helper.AttachMediaSourceInfo(state, new EncodingOptions(), TestSources.Live(), "m3u8");
            Assert.Equal(1, state.SegmentLength);
            Assert.Equal(1, state.MinSegments);
            Assert.True(scope.HlsApplied);
            Assert.Equal("copy", state.Request.VideoCodec);
            Assert.Equal("copy", state.Request.AudioCodec);
        }
        finally { await hooks.StopAsync(default); }
    }

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    public void ProgressiveNonLiveLoopingAndDisabledKeepCoreValues(bool hls, bool live, bool looping, bool enabled)
    {
        var runtime = Runtime(new() { Enabled = enabled });
        var source = TestSources.Live();
        source.IsInfiniteStream = live;
        source.RequiresLooping = looping;
        var state = State();
        using var scope = new PlaybackScope(Guid.NewGuid()) { IsHls = hls };
        runtime.ApplyResolvedHls(state, source);
        Assert.Null(state.Request.SegmentLength);
        Assert.Equal(3, state.MinSegments);
        Assert.False(scope.HlsApplied);
    }

    private static StreamState State() => new(null!, TranscodingJobType.Hls, null!)
    {
        Request = new VideoRequestDto { VideoCodec = "copy", AudioCodec = "copy" },
        OutputVideoCodec = "copy", UserAgent = "Jellyfin-AndroidTV"
    };

    private static OptimizationRuntime Runtime(PluginConfiguration config) => new(new(12, 4), () => config,
        TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
}

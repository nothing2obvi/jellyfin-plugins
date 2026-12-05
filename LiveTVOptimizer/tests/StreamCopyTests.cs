using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Streaming;
using MediaBrowser.Model.Dto;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests;

public sealed class StreamCopyTests
{
    [Theory]
    [InlineData("-re -readrate_catchup 100 -fflags +igndts+genpts", true)]
    [InlineData("-readrate 1 -fflags +genpts", true)]
    [InlineData("-readrate 2", false)]
    [InlineData("-readrate 0 -re", false)]
    [InlineData("-re -readrate_initial_burst 2", false)]
    [InlineData("-headers \"X-Test: -re -readrate_initial_burst 9\"", false)]
    public void BurstPreservesCorePacingAndDoesNotReadQuotedHeadersAsOptions(string input, bool applies)
    {
        var output = StreamCopyPolicy.InitialBurst(input, 3);
        Assert.Equal(applies ? input + " -readrate_initial_burst 3" : input, output);
        Assert.Equal(output, StreamCopyPolicy.InitialBurst(output, 3));
    }

    [Theory]
    [InlineData(true, "copy", "copy", "nut", "8.1", true)]
    [InlineData(false, "copy", "copy", "nut", "8.1", false)]
    [InlineData(true, "h264", "copy", "nut", "8.1", false)]
    [InlineData(true, "copy", "aac", "nut", "8.1", false)]
    [InlineData(true, "copy", "copy", "mpegts", "8.1", false)]
    [InlineData(true, "copy", "copy", "nut", "7.1", false)]
    public void ActualSelectedCopyModeIsRequiredAndClassificationIsUntouched(bool enabled, string video, string audio, string container, string ffmpeg, bool applies)
    {
        var config = new PluginConfiguration { Enabled = true, OptimizeStreamCopyStartup = enabled };
        var encoder = InterfaceProxy<IMediaEncoder>.Create((method, _) => method.Name == "get_EncoderVersion" ? new Version(ffmpeg) : throw new NotSupportedException());
        var runtime = new OptimizationRuntime(new(12, 4), () => config, encoder, Path.GetTempPath(), NullLogger.Instance);
        var source = TestSources.Live();
        source.Container = container;
        var state = new StreamState(null!, TranscodingJobType.Hls, null!)
        {
            Request = new VideoRequestDto { VideoCodec = video, AudioCodec = audio },
            OutputVideoCodec = video, OutputAudioCodec = audio, MediaSource = source
        };
        using var scope = new PlaybackScope(Guid.NewGuid()) { IsHls = true };
        var input = "-re -readrate_catchup 100";
        var result = runtime.OptimizeStreamCopyInput(state, input);
        Assert.Equal(applies ? input + " -readrate_initial_burst 3" : input, result);
        Assert.Equal(applies, scope.StreamCopyBurstApplied);
        Assert.Equal(video, state.OutputVideoCodec);
        Assert.Equal(audio, state.OutputAudioCodec);
        Assert.Equal(container, source.Container);
        Assert.Equal("opaque-id", source.LiveStreamId);
    }
}

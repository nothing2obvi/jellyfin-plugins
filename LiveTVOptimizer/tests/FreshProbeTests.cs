using Emby.Server.Implementations.Library;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests;

public sealed class FreshProbeTests
{
    [Fact]
    public void BudgetUsesPrivateCopyAndRetainsRequestFlagsHeadersAndTrackMetadata()
    {
        var source = TestSources.Live();
        var request = new MediaInfoRequest { MediaSource = source, MediaType = DlnaProfileType.Video };
        var prepared = Assert.IsType<MediaInfoRequest>(FreshProbePolicy.Prepare(request, 1000));
        Assert.Equal(1000, prepared.MediaSource.AnalyzeDurationMs);
        Assert.Equal(3000, source.AnalyzeDurationMs);
        Assert.NotSame(source, prepared.MediaSource);
        Assert.Equal(source.Path, prepared.MediaSource.Path);
        Assert.Equal(source.LiveStreamId, prepared.MediaSource.LiveStreamId);
        Assert.Equal(source.MediaStreams.Count, prepared.MediaSource.MediaStreams.Count);
    }

    [Theory]
    [InlineData(false, false, "nut", "http://example.invalid/live.nut", false)]
    [InlineData(true, true, "nut", "http://example.invalid/live.nut", false)]
    [InlineData(true, false, "mpegts", "http://example.invalid/live.nut", false)]
    [InlineData(true, false, null, "http://example.invalid/live.ts?file=.nut", false)]
    [InlineData(true, false, null, "http://example.invalid/live.nut?token=secret", true)]
    public void OnlyHttpLiveNutCandidatesUseShortProbe(bool live, bool loop, string? container, string path, bool expected)
    {
        var source = TestSources.Live();
        source.IsInfiniteStream = live;
        source.RequiresLooping = loop;
        source.Container = container;
        source.Path = path;
        var request = new MediaInfoRequest { MediaSource = source, MediaType = DlnaProfileType.Video };
        Assert.Equal(expected, FreshProbePolicy.Prepare(request, 1000) is not null);
        source.Protocol = MediaProtocol.File;
        Assert.Null(FreshProbePolicy.Prepare(request, 1000));
    }

    [Fact]
    public void AllReportedTracksRemainAndIncompleteOrDifferentContainerIsRejected()
    {
        var info = TestSources.Info(true);
        var alternate = new MediaBrowser.Model.Entities.MediaStream { Index = 3, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, SampleRate = 48000, Language = "fra" };
        info.MediaStreams = info.MediaStreams.Append(alternate).ToArray();
        FreshProbePolicy.Validate(info, TestSources.Live());
        Assert.Equal(4, info.MediaStreams.Count);
        Assert.Same(alternate, info.MediaStreams[3]);
        info.MediaStreams[3].SampleRate = null;
        Assert.Throws<InvalidDataException>(() => FreshProbePolicy.Validate(info, TestSources.Live()));
        info = TestSources.Info();
        info.Container = "mpegts";
        Assert.Throws<InvalidDataException>(() => FreshProbePolicy.Validate(info, TestSources.Live()));
    }

    [Fact]
    public async Task InvalidFastResultIsNotCachedAndRealCoreHelperRetriesNormallyOnce()
    {
        OptimizationRuntime runtime = null!;
        var budgets = new List<int?>();
        var target = new ProbeTarget(request =>
        {
            budgets.Add(request.MediaSource.AnalyzeDurationMs);
            var info = TestSources.Info(true);
            if (request.MediaSource.AnalyzeDurationMs == 1000) info.MediaStreams[0].Width = null;
            return Task.FromResult(info);
        });
        var encoder = InterfaceProxy<IMediaEncoder>.Create((method, args) => method.Name == "GetMediaInfo"
            ? target.GetMediaInfo((MediaInfoRequest)args![0]!, (CancellationToken)args[1]!) : throw new NotSupportedException());
        runtime = new(new(12, 4), () => new() { Enabled = true }, encoder, Path.GetTempPath(), NullLogger.Instance);
        var cache = Path.Combine(Path.GetTempPath(), "livetv-fast-probe-" + Guid.NewGuid().ToString("N"));
        var hooks = new RuntimeHooks(runtime, NullLogger<RuntimeHooks>.Instance);
        await hooks.StartAsync(default);
        var patch = new Harmony("LiveTVOptimize.Tests.FreshProbe");
        var prefix = typeof(RuntimeHooks).GetMethod("EncoderPrefix", BindingFlags.NonPublic | BindingFlags.Static)!;
        var postfix = typeof(RuntimeHooks).GetMethod("EncoderPostfix", BindingFlags.NonPublic | BindingFlags.Static)!;
        patch.Patch(typeof(ProbeTarget).GetMethod(nameof(ProbeTarget.GetMediaInfo))!, new HarmonyMethod(prefix), new HarmonyMethod(postfix));
        var paths = InterfaceProxy<IApplicationPaths>.Create((_, _) => cache);
        var helper = new LiveStreamHelper(encoder, NullLogger.Instance, paths);
        var source = TestSources.Live();
        using var scope = new PlaybackScope(Guid.NewGuid());
        try
        {
            await helper.AddMediaInfoWithProbe(source, false, "fast-probe-fixture", false, default);
            Assert.Equal(new int?[] { 1000, 3000 }, budgets);
            Assert.False(runtime.Enabled(scope.ChannelId));
            Assert.Equal(1920, source.MediaStreams[0].Width);
            Assert.Equal(2, source.MediaStreams.Count); // stock helper normalization remains intact
            Assert.Equal(0, scope.LiveProbeDepth);
            var cached = Assert.Single(Directory.GetFiles(Path.Combine(cache, "mediainfo"), "*.json"));
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cached));
            var streams = json.RootElement.GetProperty("MediaStreams");
            Assert.Equal(1920, streams[0].GetProperty("Width").GetInt32());
            Assert.Equal(3, streams.GetArrayLength()); // only the complete normal result was cached
        }
        finally
        {
            patch.UnpatchAll("LiveTVOptimize.Tests.FreshProbe");
            await hooks.StopAsync(default);
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
    }

    [Fact]
    public async Task CancellationDoesNotRetryFastProbe()
    {
        var runtime = new OptimizationRuntime(new(12, 4), () => new() { Enabled = true },
            TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
        using var scope = new PlaybackScope(Guid.NewGuid());
        var calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.OptimizeProbeAsync(TestSources.Live(), false, null, false, default, _ =>
        {
            calls++;
            return runtime.ValidateFreshProbeAsync(Task.FromCanceled<MediaInfo>(new CancellationToken(true)), TestSources.Live());
        }));
        Assert.Equal(1, calls);
        Assert.Equal(0, scope.LiveProbeDepth);
        Assert.True(runtime.Enabled(scope.ChannelId));
    }

    [Fact]
    public void NoScopeDisabledToggleAndSmallerExistingBudgetKeepStandardRequest()
    {
        var config = new PluginConfiguration { Enabled = true };
        var runtime = new OptimizationRuntime(new(12, 4), () => config,
            TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
        var source = TestSources.Live();
        var request = new MediaInfoRequest { MediaSource = source, MediaType = DlnaProfileType.Video };
        Assert.Null(runtime.PrepareFreshProbe(request));
        using var scope = new PlaybackScope(Guid.NewGuid()) { LiveProbeDepth = 1 };
        config.OptimizeFreshNutProbe = false;
        Assert.Null(runtime.PrepareFreshProbe(request));
        config.OptimizeFreshNutProbe = true;
        source.AnalyzeDurationMs = 500;
        Assert.Null(runtime.PrepareFreshProbe(request));
        source.AnalyzeDurationMs = 3000;
        request.ExtractChapters = true;
        Assert.Null(runtime.PrepareFreshProbe(request));
    }
    public sealed class ProbeTarget(Func<MediaInfoRequest, Task<MediaInfo>> probe)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Task<MediaInfo> GetMediaInfo(MediaInfoRequest request, CancellationToken cancellationToken) => probe(request);
    }

}

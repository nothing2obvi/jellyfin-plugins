using Emby.Server.Implementations.Library;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests;

public sealed class ProbeHookTests
{
    [Fact]
    public async Task Real124HelperIsInterceptedWithoutRemovingActualProbe()
    {
        var calls = 0;
        var config = new PluginConfiguration { Enabled = true };
        var encoder = TestSources.Encoder(() => { calls++; return Task.FromResult(TestSources.Info()); });
        var runtime = new OptimizationRuntime(new(12, 4), () => config, encoder, Path.GetTempPath(), NullLogger.Instance);
        var hooks = new RuntimeHooks(runtime, NullLogger<RuntimeHooks>.Instance);
        await hooks.StartAsync(default);
        try
        {
            Assert.True(runtime.ProbeOptimizationInstalled);
            Assert.True(runtime.AnalysisOptimizationInstalled);
            Assert.True(runtime.HlsOptimizationInstalled);
            var paths = InterfaceProxy<IApplicationPaths>.Create((_, _) => Path.GetTempPath());
            var helper = new LiveStreamHelper(encoder, NullLogger.Instance, paths);
            using var scope = new PlaybackScope(Guid.NewGuid());
            await helper.AddMediaInfoWithProbe(TestSources.Live(), false, null, true, default).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, calls);
        }
        finally { await hooks.StopAsync(default); }
    }

    [Fact]
    public async Task TrustedCachePreservesTracksAndDoesNotReprobe()
    {
        var channel = Guid.NewGuid();
        var calls = 0;
        var config = new PluginConfiguration { Enabled = true, EnableMetadataCache = true, TrustedChannelIds = channel.ToString() };
        var encoder = TestSources.Encoder(() => { calls++; return Task.FromResult(TestSources.Info(true)); });
        var runtime = new OptimizationRuntime(new(12, 4), () => config, encoder, Path.GetTempPath(), NullLogger.Instance);
        using var scope = new PlaybackScope(channel);
        var originalCalls = 0;
        Task Original(bool _) { originalCalls++; return Task.CompletedTask; }
        await runtime.OptimizeProbeAsync(TestSources.Live(), false, "key", true, default, Original);
        var second = TestSources.Live();
        await runtime.OptimizeProbeAsync(second, false, "key", true, default, Original);
        Assert.Equal(1, calls);
        Assert.Equal(0, originalCalls);
        Assert.Equal(3, second.MediaStreams.Count);
    }

    [Fact]
    public async Task FailedOptimizationRetriesNormalProbeOnceAndEntersCooldown()
    {
        var channel = Guid.NewGuid();
        var runtime = new OptimizationRuntime(new(12, 4), () => new() { Enabled = true }, TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
        using var scope = new PlaybackScope(channel);
        var attempts = new List<bool>();
        await runtime.OptimizeProbeAsync(TestSources.Live(), false, null, true, default, delay =>
        {
            attempts.Add(delay);
            return attempts.Count == 1 ? Task.FromException(new InvalidDataException("secret URL must not be logged")) : Task.CompletedTask;
        });
        Assert.Equal(new[] { false, true }, attempts);
        Assert.False(runtime.Enabled(channel));
    }

    [Fact]
    public async Task CancellationIsNotRetried()
    {
        var runtime = new OptimizationRuntime(new(12, 4), () => new() { Enabled = true }, TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
        using var scope = new PlaybackScope(Guid.NewGuid());
        var calls = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() => runtime.OptimizeProbeAsync(TestSources.Live(), false, null, true, default, _ =>
        { calls++; return Task.FromException(new OperationCanceledException()); }));
        Assert.Equal(1, calls);
    }
}

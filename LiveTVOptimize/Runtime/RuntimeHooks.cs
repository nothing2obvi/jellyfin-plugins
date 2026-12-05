using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Streaming;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveTVOptimize.Runtime;

public sealed class RuntimeHooks : IHostedService
{
    private const string Owner = "Jellyfin.Plugin.LiveTVOptimize.12.4";
    private readonly OptimizationRuntime _runtime;
    private readonly ILogger<RuntimeHooks> _logger;
    private Harmony? _harmony;
    internal readonly Dictionary<string, Exception> HookFailures = new();
    private static OptimizationRuntime? _active;
    private static MethodInfo? _probeMethod;
    private static readonly AsyncLocal<int> InvokeOriginal = new();

    public RuntimeHooks(OptimizationRuntime runtime, ILogger<RuntimeHooks> logger) { _runtime = runtime; _logger = logger; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_runtime.VersionSupported)
        {
            _logger.LogWarning("[LiveTVOptimize] Unsupported server version: optimizations disabled; requires Jellyfin 12.4.x");
            return Task.CompletedTask;
        }
        _active = _runtime;
        _harmony = new Harmony(Owner);
        _runtime.ProbeOptimizationInstalled = TryPatch("Emby.Server.Implementations", "Emby.Server.Implementations.Library.LiveStreamHelper",
            "AddMediaInfoWithProbe", [typeof(MediaSourceInfo), typeof(bool), typeof(string), typeof(bool), typeof(CancellationToken)],
            typeof(Task), nameof(ProbePrefix), null, method => _probeMethod = method);
        _runtime.HlsOptimizationInstalled = TryPatch("MediaBrowser.Controller", "MediaBrowser.Controller.MediaEncoding.EncodingHelper",
            "AttachMediaSourceInfo", [typeof(EncodingJobInfo), typeof(EncodingOptions), typeof(MediaSourceInfo), typeof(string)],
            typeof(void), null, nameof(SourcePostfix));
        _runtime.AnalysisOptimizationInstalled = TryPatch("MediaBrowser.Controller", "MediaBrowser.Controller.MediaEncoding.EncodingHelper",
            "GetInputModifier", [typeof(EncodingJobInfo), typeof(EncodingOptions), typeof(string)], typeof(string), null, nameof(InputPostfix));
        _runtime.ProbeObservationInstalled = TryPatch("MediaBrowser.MediaEncoding", "MediaBrowser.MediaEncoding.Encoder.MediaEncoder",
            "GetMediaInfo", [typeof(MediaInfoRequest), typeof(CancellationToken)], typeof(Task<MediaInfo>), nameof(EncoderPrefix), nameof(EncoderPostfix));
        TryPatch("Jellyfin.LiveTv", "Jellyfin.LiveTv.LiveTvMediaSourceProvider", "OpenMediaSource",
            [typeof(string), typeof(List<ILiveStream>), typeof(CancellationToken)], typeof(Task<ILiveStream>), nameof(TimingPrefix), nameof(OpenPostfix));
        TryPatch("MediaBrowser.MediaEncoding", "MediaBrowser.MediaEncoding.Transcoding.TranscodeManager", "StartFfMpeg",
            [typeof(StreamState), typeof(string), typeof(string), typeof(Guid), typeof(TranscodingJobType), typeof(CancellationTokenSource), typeof(string)],
            typeof(Task<TranscodingJob>), nameof(TimingPrefix), nameof(FfmpegPostfix));
        TryPatch("Emby.Server.Implementations", "Emby.Server.Implementations.Library.MediaSourceManager", "CloseLiveStream",
            [typeof(string)], typeof(Task), nameof(TimingPrefix), nameof(ClosePostfix));
        _logger.LogInformation("[LiveTVOptimize] Ready: probeHook={Probe}; inputAnalysisHook={Analysis}; HlsHook={Hls}; freshNutProbeHook={FreshProbe}; all clients eligible; ITranscodeManager registration untouched; no prewarming jobs",
            _runtime.ProbeOptimizationInstalled, _runtime.AnalysisOptimizationInstalled, _runtime.HlsOptimizationInstalled, _runtime.ProbeObservationInstalled);
        return Task.CompletedTask;
    }

    private bool TryPatch(string assembly, string type, string name, Type[] parameters, Type returns, string? prefix, string? postfix, Action<MethodInfo>? resolved = null)
    {
        try
        {
            var target = Assembly.Load(assembly).GetType(type)?.GetMethod(name, BindingFlags.Instance | BindingFlags.Public, parameters);
            if (target is null || target.ReturnType != returns) throw new MissingMethodException();
            var otherPrefixes = Harmony.GetPatchInfo(target)?.Prefixes.Any(p => p.owner != Owner) == true;
            if (otherPrefixes && (name == "AddMediaInfoWithProbe" || name == "GetInputModifier" || name == "AttachMediaSourceInfo" || name == "GetMediaInfo"))
                throw new InvalidOperationException("Another plugin owns a prefix");
            resolved?.Invoke(target);
            _harmony!.Patch(target,
                prefix is null ? null : new HarmonyMethod(typeof(RuntimeHooks), prefix),
                postfix is null ? null : new HarmonyMethod(typeof(RuntimeHooks), postfix));
            _logger.LogInformation("[LiveTVOptimize] hook={Hook} status=installed", name);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            HookFailures[name] = ex;
            _logger.LogWarning("[LiveTVOptimize] hook={Hook} status=unavailable reason={Reason}; corresponding behavior remains standard", name, ex.GetType().Name);
            return false;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _harmony?.UnpatchAll(Owner);
        _active = null;
        _probeMethod = null;
        _logger.LogInformation("[LiveTVOptimize] shutdown: owned runtime hooks removed; no upstream leases or speculative jobs to release");
        return Task.CompletedTask;
    }

    private static bool ProbePrefix(object __instance, MediaSourceInfo mediaSource, bool isAudio, string? cacheKey,
        bool addProbeDelay, CancellationToken cancellationToken, ref Task __result)
    {
        var runtime = _active;
        var scope = PlaybackScope.Current;
        if (InvokeOriginal.Value != 0 || runtime is null || scope is null || !runtime.Enabled(scope.ChannelId)
            || !StartupPolicy.HttpLiveSource(mediaSource)) return true;
        var c = runtime.Configuration;
        if (!c.RemoveProbeDelay && !c.OptimizeFreshNutProbe && !(c.EnableMetadataCache && StartupPolicy.ContainsChannel(c.TrustedChannelIds, scope.ChannelId))) return true;
        var method = _probeMethod!;
        __result = runtime.OptimizeProbeAsync(mediaSource, isAudio, cacheKey, addProbeDelay, cancellationToken, delay =>
            RunOriginalProbe(method, __instance, mediaSource, isAudio, cacheKey, delay, cancellationToken));
        return false;
    }

    private static Task RunOriginalProbe(MethodInfo method, object instance, MediaSourceInfo source, bool audio, string? key, bool delay, CancellationToken token)
    {
        InvokeOriginal.Value++;
        try { return (Task)method.Invoke(instance, [source, audio, key, delay, token])!; }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
        finally { InvokeOriginal.Value--; }
    }

    private static void SourcePostfix(EncodingJobInfo state, MediaSourceInfo mediaSource)
    {
        _active?.ApplyResolvedHls(state, mediaSource);
    }

    private static void InputPostfix(EncodingJobInfo state, ref string __result)
    {
        var runtime = _active;
        var scope = PlaybackScope.Current;
        if (runtime is null || scope is null || !runtime.Enabled(scope.ChannelId)) return;
        var original = __result;
        try
        {
            if (runtime.Configuration.OptimizeInputAnalysis)
            {
                if (StartupPolicy.FastAnalysisEligible(state.MediaSource))
                {
                    var result = StartupPolicy.LimitAnalysis(__result, runtime.Configuration);
                    scope.InputAnalysisApplied |= result != __result;
                    __result = result;
                    runtime.Log("input-analysis", "applied={Applied}; analyzeBudgetMs={Analyze}; probeBudgetBytes={Probe}; codecs-mapping-timestamps unchanged",
                        scope.InputAnalysisApplied, Math.Clamp(runtime.Configuration.AnalyzeDurationMs, 250, 10000), Math.Clamp(runtime.Configuration.ProbeSizeBytes, 32768, 100_000_000));
                }
                else runtime.Log("input-analysis", "skipped=unsupported-container-incomplete-metadata-or-subtitles");
            }
            __result = runtime.OptimizeStreamCopyInput(state, __result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            __result = original;
            runtime.Log("input-optimization", "skipped=internal-error; reason={Reason}", ex.GetType().Name);
        }
    }

    private static void TimingPrefix(out long __state) => __state = Stopwatch.GetTimestamp();

    private sealed record ProbeInvocation(long Started, OptimizationRuntime? Runtime, MediaSourceInfo? Expected);

    private static void EncoderPrefix(ref MediaInfoRequest request, out object __state)
    {
        var started = Stopwatch.GetTimestamp();
        OptimizationRuntime? runtime = null;
        MediaSourceInfo? expected = null;
        if (_active is { } r && PlaybackScope.Current is { } scope && r.Enabled(scope.ChannelId))
        {
            runtime = r;
            Interlocked.Increment(ref scope.ProbeCalls);
            r.Log("FFprobe", "requested=true");
            var prepared = r.PrepareFreshProbe(request);
            if (prepared is not null)
            {
                expected = request.MediaSource;
                request = prepared; // private per-call copy; no mutation of the shared source
            }
        }
        __state = new ProbeInvocation(started, runtime, expected);
    }

    private static void EncoderPostfix(ref Task<MediaInfo> __result, object __state)
    {
        var invocation = (ProbeInvocation)__state;
        if (invocation.Runtime is not { } runtime) return;
        if (invocation.Expected is not null) __result = runtime.ValidateFreshProbeAsync(__result, invocation.Expected);
        __result = Observe(__result, runtime, "FFprobe", invocation.Started);
    }

    private static void OpenPostfix(ref Task<ILiveStream> __result, long __state)
    {
        if (_active is { } r && PlaybackScope.Current is { } scope && r.Enabled(scope.ChannelId))
            __result = Observe(__result, r, "upstream-provider-open", __state);
    }

    private static void FfmpegPostfix(ref Task<TranscodingJob> __result, long __state)
    {
        if (_active is { } r && PlaybackScope.Current is { } scope && r.Enabled(scope.ChannelId))
            __result = Observe(__result, r, "core-FFmpeg-start-completion", __state);
    }

    private static void ClosePostfix(ref Task __result, string id, long __state)
    {
        if (_active is { } r && r.VersionSupported && r.Configuration.Enabled && r.Configuration.DiagnosticLogging)
            __result = ObserveClose(__result, r, StartupPolicy.Key(id ?? string.Empty)[..8], __state);
    }

    private static async Task<T> Observe<T>(Task<T> task, OptimizationRuntime runtime, string operation, long started)
    {
        try
        {
            var result = await task.ConfigureAwait(false);
            runtime.Log(operation, "completedMs={Elapsed}", (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            runtime.Log(operation, "failedMs={Elapsed}; reason={Reason}", (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, ex.GetType().Name);
            throw;
        }
    }

    private static async Task ObserveClose(Task task, OptimizationRuntime runtime, string stream, long started)
    {
        try
        {
            await task.ConfigureAwait(false);
            runtime.Log("cleanup", "core-close-completed; streamHash={Stream}; elapsedMs={Elapsed}; upstream retention remains provider-owned", stream, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            runtime.Log("cleanup", "core-close-failed; streamHash={Stream}; reason={Reason}", stream, ex.GetType().Name);
            throw;
        }
    }
}

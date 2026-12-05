using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveTVOptimize.Runtime;

public sealed class OptimizationRuntime
{
    private readonly Func<PluginConfiguration> _configuration;
    private readonly IMediaEncoder _encoder;
    private readonly string _cachePath;
    private readonly ILogger _logger;
    private readonly MetadataCache _metadata = new();
    private readonly SemaphoreSlim[] _probeGates = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1)).ToArray();
    private readonly object _failureGate = new();
    private readonly Dictionary<Guid, DateTimeOffset> _failures = new();
    public bool VersionSupported { get; }
    internal bool ProbeObservationInstalled { get; set; }
    internal bool ProbeOptimizationInstalled { get; set; }
    internal bool HlsOptimizationInstalled { get; set; }
    internal bool AnalysisOptimizationInstalled { get; set; }
    internal PluginConfiguration Configuration => _configuration();

    public OptimizationRuntime(IServerApplicationHost host, IMediaEncoder encoder, IApplicationPaths paths, ILogger<OptimizationRuntime> logger)
        : this(host.ApplicationVersion, () => Plugin.Instance?.Configuration ?? new(), encoder, paths.CachePath, logger) { }

    internal OptimizationRuntime(Version version, Func<PluginConfiguration> configuration, IMediaEncoder encoder, string cachePath, ILogger logger)
    {
        VersionSupported = StartupPolicy.SupportedVersion(version);
        _configuration = configuration;
        _encoder = encoder;
        _cachePath = cachePath;
        _logger = logger;
    }

    internal bool Enabled(Guid channelId)
    {
        var c = Configuration;
        if (!VersionSupported || !c.Enabled || channelId == Guid.Empty || StartupPolicy.ContainsChannel(c.ExcludedChannelIds, channelId)) return false;
        lock (_failureGate)
        {
            if (!_failures.TryGetValue(channelId, out var until)) return true;
            if (until > DateTimeOffset.UtcNow) return false;
            _failures.Remove(channelId);
            return true;
        }
    }

    internal void ApplyResolvedHls(MediaBrowser.Controller.MediaEncoding.EncodingJobInfo state, MediaSourceInfo source)
    {
        var scope = PlaybackScope.Current;
        if (scope is null || !scope.IsHls || !Enabled(scope.ChannelId) || !Configuration.OptimizeHls
            || state is not MediaBrowser.Controller.Streaming.StreamState stream) return;
        if (!StartupPolicy.HttpLiveSource(source))
        { Log("HLS", "skipped=non-http-looping-or-non-live-source"); return; }
        var request = stream.Request;
        var oldLength = request.SegmentLength;
        var oldMinimum = request.MinSegments;
        request.SegmentLength = StartupPolicy.Shorter(oldLength, Configuration.SegmentLengthSeconds, 6);
        request.MinSegments = oldMinimum == 0 ? 0 : StartupPolicy.Shorter(oldMinimum, Configuration.MinimumSegments, 3);
        scope.HlsApplied |= oldLength != request.SegmentLength || oldMinimum != request.MinSegments;
        Log("HLS", "source=core-resolved; effectiveSegmentSeconds={Length}; effectiveMinimumSegments={Minimum}; videoKeyframes=source-dependent",
            stream.SegmentLength, stream.MinSegments);
    }

    internal void Fallback(Guid channel, string reason)
    {
        _metadata.Clear(); // bounded, conservative invalidation; do not retain a possibly bad layout.
        lock (_failureGate)
        {
            if (_failures.Count >= 1024) _failures.Clear();
            _failures[channel] = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(Configuration.FailureCooldownSeconds, 10, 3600));
        }
        Log("fallback", "reason={Reason}; channel uses standard startup during cooldown", reason);
    }

    internal void Log(string operation, string message, params object?[] values)
    {
        if (!Configuration.DiagnosticLogging) return;
        var scope = PlaybackScope.Current;
        try
        {
            _logger.LogInformation("[LiveTVOptimize] " + operation + " channel={Channel} trace={Trace} " + message,
                new object?[] { scope?.ChannelId.ToString("N") ?? "none", scope?.Correlation ?? "none" }.Concat(values).ToArray());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* Diagnostics must not break playback. */ }
    }

    internal string OptimizeStreamCopyInput(EncodingJobInfo state, string arguments)
    {
        var scope = PlaybackScope.Current;
        if (scope is null || !scope.IsHls || !Enabled(scope.ChannelId) || !Configuration.OptimizeStreamCopyStartup) return arguments;
        if (state is not MediaBrowser.Controller.Streaming.StreamState stream
            || !string.Equals(stream.OutputVideoCodec, "copy", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(stream.OutputAudioCodec, "copy", StringComparison.OrdinalIgnoreCase)
            || !StartupPolicy.HttpLiveSource(state.MediaSource)
            || !string.Equals(state.MediaSource.Container, "nut", StringComparison.OrdinalIgnoreCase))
        { Log("stream-copy-startup", "skipped=not-nut-http-live-hls-with-both-codecs-copy"); return arguments; }
        if (_encoder.EncoderVersion is not { } version || version < new Version(8, 0))
        { Log("stream-copy-startup", "skipped=requires-FFmpeg-8-or-later"); return arguments; }
        var result = StreamCopyPolicy.InitialBurst(arguments, Configuration.StreamCopyBurstSeconds);
        scope.StreamCopyBurstApplied |= result != arguments;
        Log("stream-copy-startup", "applied={Applied}; initialBurstSeconds={Seconds}; nativePacingAfterBurst=true; classificationUnchanged=true",
            result != arguments, Math.Clamp(Configuration.StreamCopyBurstSeconds, 1, 6));
        return result;
    }

    internal MediaInfoRequest? PrepareFreshProbe(MediaInfoRequest request)
    {
        var scope = PlaybackScope.Current;
        if (scope is null || scope.LiveProbeDepth == 0 || !Enabled(scope.ChannelId) || !Configuration.OptimizeFreshNutProbe) return null;
        var prepared = FreshProbePolicy.Prepare(request, Configuration.FreshProbeAnalyzeDurationMs);
        if (prepared is null)
        { Log("fresh-probe", "skipped=unsupported-source-or-existing-smaller-budget"); return null; }
        scope.FreshProbeApplied = true;
        Log("fresh-probe", "applied=true; originalAnalyzeMs={Original}; effectiveAnalyzeMs={Effective}; validatesFullResult=true",
            request.MediaSource.AnalyzeDurationMs, prepared.MediaSource.AnalyzeDurationMs);
        return prepared;
    }

    internal async Task<MediaInfo> ValidateFreshProbeAsync(Task<MediaInfo> task, MediaSourceInfo expected)
    {
        var info = await task.ConfigureAwait(false);
        FreshProbePolicy.Validate(info, expected);
        Log("fresh-probe", "validated=true; reportedTracks={Tracks}; normalCoreCacheAndLifecycle=true", info.MediaStreams.Count);
        return info;
    }

    internal async Task OptimizeProbeAsync(MediaSourceInfo source, bool isAudio, string? cacheKey, bool originalDelay,
        CancellationToken cancellationToken, Func<bool, Task> original)
    {
        var scope = PlaybackScope.Current!;
        Interlocked.Increment(ref scope.LiveProbeDepth);
        var config = Configuration;
        var trusted = config.EnableMetadataCache && StartupPolicy.ContainsChannel(config.TrustedChannelIds, scope.ChannelId);
        var timer = Stopwatch.StartNew();
        var probes = scope.ProbeCalls;
        try
        {
            if (trusted && !isAudio && !string.IsNullOrEmpty(cacheKey))
            {
                var key = StartupPolicy.Key(scope.ChannelId.ToString("N") + "|" + cacheKey + "|" + source.Id);
                var gate = _probeGates[Convert.ToByte(key[..2], 16) % _probeGates.Length];
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (_metadata.TryGet(key, config.MetadataCacheSeconds, out var snapshot))
                    {
                        snapshot!.Apply(source);
                        scope.MetadataReused = true;
                        Log("metadata", "cache=hit; FFprobeBypassed=true; tracks={Count}", source.MediaStreams.Count);
                        return;
                    }
                    Log("metadata", "cache=miss; validating full stream metadata with FFprobe");
                    // Never derive a fresh entry from stock cached data or guessed codecs/indexes.
                    var input = JsonSerializer.Deserialize<MediaSourceInfo>(JsonSerializer.Serialize(source))!;
                    input.AnalyzeDurationMs ??= 3000;
                    if (originalDelay && !config.RemoveProbeDelay)
                        await Task.Delay(Math.Max(3000, input.AnalyzeDurationMs.Value), cancellationToken).ConfigureAwait(false);
                    var info = await _encoder.GetMediaInfo(new MediaInfoRequest
                    {
                        MediaSource = input, MediaType = DlnaProfileType.Video, ExtractChapters = false
                    }, cancellationToken).ConfigureAwait(false);
                    snapshot = MetadataSnapshot.Capture(info);
                    snapshot.Apply(source);
                    _metadata.Put(key, snapshot, config.MetadataCacheEntries);
                    Log("metadata", "cache=validated; FFprobeBypassed=false; tracks={Count}; elapsedMs={Elapsed}", source.MediaStreams.Count, timer.ElapsedMilliseconds);
                    return;
                }
                finally { gate.Release(); }
            }

            var candidate = !string.IsNullOrEmpty(cacheKey) && File.Exists(Path.Combine(_cachePath, "mediainfo",
                Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(cacheKey))).ToLowerInvariant() + ".json"));
            Log("probe", "coreCacheCandidate={Candidate}; removeArtificialDelay={Applied}; metadataReuse={Reuse}", candidate, originalDelay && config.RemoveProbeDelay, trusted);
            await original(originalDelay && !config.RemoveProbeDelay).ConfigureAwait(false);
            Log("probe", "completedMs={Elapsed}; FFprobeBypassed={Bypassed}", timer.ElapsedMilliseconds,
                ProbeObservationInstalled && _encoder.GetType().FullName == "MediaBrowser.MediaEncoding.Encoder.MediaEncoder"
                    ? (scope.ProbeCalls == probes).ToString() : "unobservable");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            // One normal-path retry, never another encoder process or a retry of admission failures.
            Fallback(scope.ChannelId, "probe-" + ex.GetType().Name);
            cancellationToken.ThrowIfCancellationRequested();
            await original(originalDelay).ConfigureAwait(false);
        }
        finally { Interlocked.Decrement(ref scope.LiveProbeDepth); }
    }
}

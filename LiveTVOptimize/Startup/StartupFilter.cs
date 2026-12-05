using System.Diagnostics;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

public sealed class StartupFilter : IAsyncActionFilter
{
    private readonly OptimizationRuntime _runtime;
    private readonly ILibraryManager _library;
    private readonly IMediaSourceManager _sources;
    public StartupFilter(OptimizationRuntime runtime, ILibraryManager library, IMediaSourceManager sources)
    { _runtime = runtime; _library = library; _sources = sources; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action || !_runtime.Configuration.Enabled || !_runtime.VersionSupported)
        { await next().ConfigureAwait(false); return; }

        var isHls = action.ControllerTypeInfo.FullName == "Jellyfin.Api.Controllers.DynamicHlsController" && action.MethodInfo.Name == "GetLiveHlsStream";
        var isInfo = action.ControllerTypeInfo.FullName == "Jellyfin.Api.Controllers.MediaInfoController"
            && action.MethodInfo.Name is "GetPostedPlaybackInfo" or "OpenLiveStream";
        if (!isHls && !isInfo) { await next().ConfigureAwait(false); return; }

        // Verify the library item, not a caller-controlled LiveStreamId alone. Recordings and VOD are excluded.
        var channelId = context.ActionArguments.TryGetValue("itemId", out var id) && id is Guid guid ? guid : Guid.Empty;
        if (channelId == Guid.Empty || _library.GetItemById(channelId) is not LiveTvChannel)
        { await next().ConfigureAwait(false); return; }
        using var scope = new PlaybackScope(channelId);
        scope.CompatibleClient = StartupPolicy.CompatibleClient(context.HttpContext.Request.Headers.UserAgent.ToString(), _runtime.Configuration.OptimizeOtherClients);
        if (!_runtime.Enabled(channelId))
        { _runtime.Log("startup", "skipped=excluded-channel-or-failure-cooldown"); await next().ConfigureAwait(false); return; }

        var config = _runtime.Configuration;
        var changed = false;
        if (isHls && config.OptimizeHls)
        {
            if (!StartupPolicy.CompatibleClient(context.HttpContext.Request.Headers.UserAgent.ToString(), config.OptimizeOtherClients))
                _runtime.Log("HLS", "skipped=client-compatibility; enable other clients explicitly to experiment");
            else if (context.ActionArguments.TryGetValue("liveStreamId", out var value) && value is string streamId && streamId.Length > 0)
            {
                try
                {
                    var source = await _sources.GetLiveStream(streamId, context.HttpContext.RequestAborted).ConfigureAwait(false);
                    if (StartupPolicy.HttpLiveSource(source))
                    {
                        var oldLength = context.ActionArguments["segmentLength"] as int?;
                        var oldMinimum = context.ActionArguments["minSegments"] as int?;
                        var length = StartupPolicy.Shorter(oldLength, config.SegmentLengthSeconds, 6);
                        var minimum = oldMinimum == 0 ? 0 : StartupPolicy.Shorter(oldMinimum, config.MinimumSegments, 3);
                        context.ActionArguments["segmentLength"] = length;
                        context.ActionArguments["minSegments"] = minimum;
                        changed = oldLength != length || oldMinimum != minimum;
                        _runtime.Log("HLS", "originalSegmentSeconds={OldLength}; originalMinimumSegments={OldMinimum}; effectiveSegmentSeconds={Length}; effectiveMinimumSegments={Minimum}",
                            oldLength?.ToString() ?? "server-default", oldMinimum?.ToString() ?? "server-default", length, minimum);
                    }
                    else _runtime.Log("HLS", "skipped=non-http-looping-or-non-live-source");
                }
                catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
                { _runtime.Log("HLS", "skipped=source-resolution; reason={Reason}", ex.GetType().Name); }
            }
            else _runtime.Log("HLS", "skipped=no-open-live-stream");
        }

        var timer = Stopwatch.StartNew();
        try
        {
            var result = await next().ConfigureAwait(false);
            var status = (result.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode;
            var denied = status is 401 or 403 || result.Exception is MediaBrowser.Controller.Net.SecurityException;
            var failed = result.Exception is not null || status >= 400;
            _runtime.Log(isHls ? "HLS-readiness" : "playback-info", "actionMs={Elapsed}; outcome={Outcome}; HlsApplied={Hls}; inputAnalysisApplied={Analysis}; metadataReused={Cache}",
                timer.ElapsedMilliseconds, denied ? "policy-denied" : failed ? "failed" : "ready", changed, scope.InputAnalysisApplied, scope.MetadataReused);
            if (failed && !denied && result.Exception is not OperationCanceledException && (changed || scope.InputAnalysisApplied || scope.MetadataReused))
                _runtime.Fallback(channelId, "startup-failed");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not MediaBrowser.Controller.Net.SecurityException)
        {
            if (changed || scope.InputAnalysisApplied || scope.MetadataReused) _runtime.Fallback(channelId, "startup-" + ex.GetType().Name);
            throw;
        }
        // A failure is never replayed here: a retry must pass Jellyfin/Transcode Guard admission again.
    }
}

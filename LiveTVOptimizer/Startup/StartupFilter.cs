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
    public StartupFilter(OptimizationRuntime runtime, ILibraryManager library)
    { _runtime = runtime; _library = library; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action || !_runtime.Configuration.Enabled || !_runtime.VersionSupported)
        { await next().ConfigureAwait(false); return; }

        var controller = action.ControllerTypeInfo.FullName;
        var isHls = controller == "Jellyfin.Api.Controllers.DynamicHlsController";
        var isInfo = controller == "Jellyfin.Api.Controllers.MediaInfoController"
            && action.MethodInfo.Name is "GetPlaybackInfo" or "GetPostedPlaybackInfo" or "OpenLiveStream";
        var isProgressive = controller is "Jellyfin.Api.Controllers.VideosController" or "Jellyfin.Api.Controllers.AudioController"
            && action.MethodInfo.Name is "GetVideoStream" or "GetVideoStreamByContainer" or "GetAudioStream" or "GetAudioStreamByContainer";
        if (!isHls && !isInfo && !isProgressive) { await next().ConfigureAwait(false); return; }

        // Verify the library item, not a caller-controlled LiveStreamId alone. Recordings and VOD are excluded.
        var channelId = context.ActionArguments.TryGetValue("itemId", out var id) && id is Guid guid ? guid : Guid.Empty;
        if (channelId == Guid.Empty && isInfo && action.MethodInfo.Name == "OpenLiveStream"
            && context.ActionArguments.TryGetValue("openLiveStreamDto", out var body)
            && body?.GetType().FullName == "Jellyfin.Api.Models.MediaInfoDtos.OpenLiveStreamDto")
            channelId = body.GetType().GetProperty("ItemId")?.GetValue(body) is Guid bodyId ? bodyId : Guid.Empty;
        if (channelId == Guid.Empty || _library.GetItemById(channelId) is not LiveTvChannel)
        { await next().ConfigureAwait(false); return; }
        using var scope = new PlaybackScope(channelId) { IsHls = isHls };
        if (!_runtime.Enabled(channelId))
        { _runtime.Log("startup", "skipped=excluded-channel-or-failure-cooldown"); await next().ConfigureAwait(false); return; }

        // HLS tuning runs in AttachMediaSourceInfo, after core source resolution and before
        // output-path generation. Do not resolve a second copy from the client stream token.
        var timer = Stopwatch.StartNew();
        try
        {
            var result = await next().ConfigureAwait(false);
            var status = (result.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode;
            var denied = status is 401 or 403 || result.Exception is MediaBrowser.Controller.Net.SecurityException;
            var failed = result.Exception is not null || status >= 400;
            _runtime.Log(isHls ? "HLS-request" : isInfo ? "playback-info" : "progressive-request", "actionMs={Elapsed}; outcome={Outcome}; HlsApplied={Hls}; inputAnalysisApplied={Analysis}; freshProbeApplied={FreshProbe}; streamCopyBurstApplied={Burst}; metadataReused={Cache}",
                timer.ElapsedMilliseconds, denied ? "policy-denied" : failed ? "failed" : "completed", scope.HlsApplied, scope.InputAnalysisApplied, scope.FreshProbeApplied, scope.StreamCopyBurstApplied, scope.MetadataReused);
            if (failed && !denied && result.Exception is not OperationCanceledException && (scope.HlsApplied || scope.InputAnalysisApplied || scope.FreshProbeApplied || scope.StreamCopyBurstApplied || scope.MetadataReused))
                _runtime.Fallback(channelId, "startup-failed");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not MediaBrowser.Controller.Net.SecurityException)
        {
            if (scope.HlsApplied || scope.InputAnalysisApplied || scope.FreshProbeApplied || scope.StreamCopyBurstApplied || scope.MetadataReused) _runtime.Fallback(channelId, "startup-" + ex.GetType().Name);
            throw;
        }
        // A failure is never replayed here: a retry must pass Jellyfin/Transcode Guard admission again.
    }
}

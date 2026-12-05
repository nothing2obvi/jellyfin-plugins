using System.Reflection;
using Jellyfin.Plugin.LiveTVOptimize;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Runtime;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests
{
    public sealed class FilterTests
    {
        private static (StartupFilter Filter, OptimizationRuntime Runtime, ActionExecutingContext Context) Create(
            PluginConfiguration config, bool channel = true)
        {
            var id = Guid.NewGuid();
            var runtime = new OptimizationRuntime(new(12, 4), () => config, TestSources.Encoder(() => throw new NotSupportedException()), Path.GetTempPath(), NullLogger.Instance);
            var library = InterfaceProxy<ILibraryManager>.Create((m, _) => m.Name == "GetItemById" && channel ? new LiveTvChannel { Id = id } : null);
            var sources = InterfaceProxy<IMediaSourceManager>.Create((m, _) => m.Name == "GetLiveStream" ? Task.FromResult(TestSources.Live()) : null);
            var http = new DefaultHttpContext();
            http.Request.Headers.UserAgent = "Mozilla Chrome/158.0 Safari/537.36";
            var controller = typeof(Jellyfin.Api.Controllers.DynamicHlsController);
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = controller.GetTypeInfo(), MethodInfo = controller.GetMethod("GetLiveHlsStream")!,
                Parameters = new List<ParameterDescriptor>()
            };
            var action = new ActionContext(http, new RouteData(), descriptor);
            var context = new ActionExecutingContext(action, new List<IFilterMetadata>(), new Dictionary<string, object?>
            {
                ["itemId"] = id, ["liveStreamId"] = "opaque", ["segmentLength"] = null, ["minSegments"] = 2
            }, new object());
            return (new(runtime, library, sources), runtime, context);
        }

        private static ActionExecutionDelegate Next(ActionExecutingContext context, int status = 200) => () =>
            Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller) { Result = new StatusCodeResult(status) });

        [Fact]
        public async Task LiveHlsGetsShorterParametersAndZeroWaitRemainsZero()
        {
            var (filter, _, context) = Create(new() { Enabled = true });
            await filter.OnActionExecutionAsync(context, Next(context));
            Assert.Equal(1, context.ActionArguments["segmentLength"]);
            Assert.Equal(1, context.ActionArguments["minSegments"]);
            context.ActionArguments["minSegments"] = 0;
            await filter.OnActionExecutionAsync(context, Next(context));
            Assert.Equal(0, context.ActionArguments["minSegments"]);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public async Task DisabledPluginAndNonChannelsAreUnchanged(bool enabled, bool channel)
        {
            var (filter, _, context) = Create(new() { Enabled = enabled }, channel);
            await filter.OnActionExecutionAsync(context, Next(context));
            Assert.Null(context.ActionArguments["segmentLength"]);
            Assert.Equal(2, context.ActionArguments["minSegments"]);
        }

        [Fact]
        public async Task SafariKeepsStandardParametersByDefault()
        {
            var (filter, _, context) = Create(new() { Enabled = true });
            context.HttpContext.Request.Headers.UserAgent = "Version/18.0 Safari/605.1";
            await filter.OnActionExecutionAsync(context, Next(context));
            Assert.Null(context.ActionArguments["segmentLength"]);
        }

        [Fact]
        public async Task FailedHlsUsesStandardParametersOnNextAttempt()
        {
            var (filter, runtime, context) = Create(new() { Enabled = true });
            var id = (Guid)context.ActionArguments["itemId"]!;
            await filter.OnActionExecutionAsync(context, Next(context, 500));
            Assert.False(runtime.Enabled(id));
            context.ActionArguments["segmentLength"] = null;
            context.ActionArguments["minSegments"] = 2;
            await filter.OnActionExecutionAsync(context, Next(context));
            Assert.Null(context.ActionArguments["segmentLength"]);
        }

        [Fact]
        public async Task AdmissionRefusalIsNotRetriedOrReclassified()
        {
            var (filter, runtime, context) = Create(new() { Enabled = true });
            var calls = 0;
            await Assert.ThrowsAsync<MediaBrowser.Controller.Net.SecurityException>(() => filter.OnActionExecutionAsync(context, () =>
            { calls++; throw new MediaBrowser.Controller.Net.SecurityException("denied"); }));
            Assert.Equal(1, calls);
            Assert.True(runtime.Enabled((Guid)context.ActionArguments["itemId"]!));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RegistrationLeavesTranscodeManagerDescriptorUntouched(bool decorated)
        {
            IServiceCollection services = new ServiceCollection();
            ServiceDescriptor descriptor = decorated
                ? ServiceDescriptor.Singleton<ITranscodeManager>(_ => throw new NotSupportedException("Guard factory"))
                : ServiceDescriptor.Singleton<ITranscodeManager, UnusedTranscodeManager>();
            services.Add(descriptor);
            new PluginServiceRegistrator().RegisterServices(services, null!);
            Assert.Same(descriptor, Assert.Single(services, s => s.ServiceType == typeof(ITranscodeManager)));
            Assert.DoesNotContain(typeof(Plugin).Assembly.GetReferencedAssemblies(), a => a.Name!.Contains("TranscodeGuard"));
        }
    }

    // Registration-only concrete type: never instantiated and never part of the plugin package.
    internal abstract class UnusedTranscodeManager : ITranscodeManager
    {
        public abstract MediaBrowser.Controller.MediaEncoding.TranscodingJob? GetTranscodingJob(string id);
        public abstract MediaBrowser.Controller.MediaEncoding.TranscodingJob? GetTranscodingJob(string path, MediaBrowser.Controller.MediaEncoding.TranscodingJobType type);
        public abstract void PingTranscodingJob(string id, bool? paused);
        public abstract Task KillTranscodingJobs(string device, string? session, Func<string, bool> delete);
        public abstract void ReportTranscodingProgress(MediaBrowser.Controller.MediaEncoding.TranscodingJob job, MediaBrowser.Controller.Streaming.StreamState state, TimeSpan? position, float? rate, double? percent, long? bytes, int? bitrate);
        public abstract Task<MediaBrowser.Controller.MediaEncoding.TranscodingJob> StartFfMpeg(MediaBrowser.Controller.Streaming.StreamState state, string output, string arguments, Guid user, MediaBrowser.Controller.MediaEncoding.TranscodingJobType type, CancellationTokenSource cancellation, string? directory = null);
        public abstract MediaBrowser.Controller.MediaEncoding.TranscodingJob? OnTranscodeBeginRequest(string path, MediaBrowser.Controller.MediaEncoding.TranscodingJobType type);
        public abstract void OnTranscodeEndRequest(MediaBrowser.Controller.MediaEncoding.TranscodingJob job);
        public abstract ValueTask<IDisposable> LockAsync(string output, CancellationToken cancellation);
    }
}

namespace Jellyfin.Api.Controllers
{
    // Supplies an MVC action descriptor without starting a server or accessing a Jellyfin installation.
    public sealed class DynamicHlsController { public void GetLiveHlsStream() { } }
}

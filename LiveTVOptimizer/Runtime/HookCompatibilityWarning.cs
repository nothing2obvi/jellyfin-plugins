using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveTVOptimize.Runtime;

internal sealed class HookCompatibilityWarning : IHostedService
{
    private readonly ILogger<HookCompatibilityWarning> _logger;
    public HookCompatibilityWarning(ILogger<HookCompatibilityWarning> logger) => _logger = logger;
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogWarning("[LiveTVOptimize] Runtime hooks unavailable: {Reason}; playback diagnostics remain available; HLS, probe and analysis behavior remain standard", HarmonyBootstrap.Status);
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

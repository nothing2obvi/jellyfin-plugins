using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Emby.Server.Implementations.Updates;
using Jellyfin.Plugin.LiveTVOptimize;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Events;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Updates;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveTVOptimize.Tests;

// Run scripts/package.py after building and before running this package integration test.
public sealed class CatalogUpdateTests
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));

    [Theory]
    [InlineData("12.4.0", true)]
    [InlineData("12.4.0.0", true)]
    [InlineData("12.4.0.0", false)]
    [InlineData("12.4.0.0", true, true)]
    public async Task CoreUpdaterSelectsRenamedPackageAndInstallsActualRelease(string hostVersion, bool autoUpdate, bool corruptPackage = false)
    {
        var artifacts = Path.Combine(Root, "artifacts");
        var candidatePath = Path.Combine(artifacts, "release-candidate.json");
        Assert.True(File.Exists(candidatePath), "Build Release and run scripts/package.py before testing the release package.");
        using var candidateDoc = JsonDocument.Parse(await File.ReadAllBytesAsync(candidatePath));
        var candidate = candidateDoc.RootElement;
        var version = candidate.GetProperty("version").GetString()!;
        var abi = candidate.GetProperty("abi").GetString()!;
        var binary = await File.ReadAllBytesAsync(Path.Combine(artifacts, candidate.GetProperty("asset").GetString()!));
        // Rehearse adding the staged bytes to a copy of the real catalog. Keep
        // historical checksums tied to their original, separately published ZIPs.
        var catalog = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Root, "..", "manifest.json")))!.AsArray();
        var plugin = Assert.Single(catalog.Where(row => Guid.Parse(row!["guid"]!.GetValue<string>()) == Plugin.PluginId));
        var versions = plugin!["versions"]!.AsArray();
        var existing = versions.SingleOrDefault(row => row!["version"]!.GetValue<string>() == version && row["targetAbi"]!.GetValue<string>() == abi);
        if (existing is not null) versions.Remove(existing);
        versions.Insert(0, new JsonObject
        {
            ["version"] = version, ["targetAbi"] = abi, ["sourceUrl"] = "https://catalog.invalid/candidate.zip",
            ["checksum"] = Convert.ToHexString(MD5.HashData(binary)).ToLowerInvariant(),
            ["timestamp"] = "2026-12-01T00:00:00Z", ["changelog"] = "Staged candidate"
        });
        if (corruptPackage) binary[^1] ^= 1; // The core updater must reject tampered bytes.
        var temp = Directory.CreateTempSubdirectory("livetvoptimizer-update-").FullName;
        try
        {
            var old = new LocalPlugin(Path.Combine(temp, "LiveTVOptimize_0.1.2.0"), true, new PluginManifest
            {
                Id = Plugin.PluginId, Name = "LiveTVOptimize", Version = "0.1.2.0",
                Status = PluginStatus.Active, AutoUpdate = autoUpdate
            });
            string? imported = null;
            var plugins = InterfaceProxy<IPluginManager>.Create((method, args) => method.Name switch
            {
                "get_Plugins" => new List<LocalPlugin> { old },
                "GetPlugin" => null,
                "PopulateManifest" => Task.FromResult(true),
                "ImportPluginFrom" => CaptureImport((string)args![0]!),
                _ => throw new NotSupportedException(method.Name)
            });
            object? CaptureImport(string folder) { imported = folder; return null; }
            var app = InterfaceProxy<IServerApplicationHost>.Create((method, _) => method.Name switch
            {
                "get_ApplicationVersion" => Version.Parse(hostVersion),
                "NotifyPendingRestart" => null,
                _ => throw new NotSupportedException(method.Name)
            });
            var paths = InterfaceProxy<IApplicationPaths>.Create((_, _) => temp);
            var config = InterfaceProxy<IServerConfigurationManager>.Create((_, _) => new ServerConfiguration
            {
                PluginRepositories = [new RepositoryInfo { Name = "test", Url = "https://catalog.invalid/manifest.json", Enabled = true }]
            });
            using var client = new HttpClient(new ResponseHandler(JsonSerializer.SerializeToUtf8Bytes(catalog), binary));
            var clients = InterfaceProxy<IHttpClientFactory>.Create((_, _) => client);
            var events = InterfaceProxy<IEventManager>.Create((_, _) => Task.CompletedTask);
            using var updater = new InstallationManager(NullLogger<InstallationManager>.Instance, app, paths, events, clients, config, plugins);
            var updates = (await updater.GetAvailablePluginUpdates()).ToList();
            if (!autoUpdate)
            {
                Assert.Empty(updates); // Core skips an opt-out before consulting newer package metadata.
                return;
            }
            var update = Assert.Single(updates);
            Assert.Equal(Plugin.PluginId, update.Id);
            Assert.Equal("Live TV Optimizer", update.Name);
            Assert.Equal(Version.Parse(version), update.Version);
            if (corruptPackage)
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallPackage(update, default));
                Assert.Null(imported);
                return;
            }
            await updater.InstallPackage(update, default); // Includes real MD5 validation and ZIP extraction.
            Assert.Equal(Path.Combine(temp, $"Live TV Optimizer_{version}"), imported);
            using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(imported!, "meta.json")));
            Assert.True(metadata.RootElement.GetProperty("autoUpdate").GetBoolean());
            Assert.Equal(Plugin.PluginId.ToString(), metadata.RootElement.GetProperty("guid").GetString());
            Assert.Equal("Live TV Optimizer", metadata.RootElement.GetProperty("name").GetString());
            var image = metadata.RootElement.GetProperty("imagePath").GetString()!;
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Root, "assets", "live-tv-optimizer.png")), await File.ReadAllBytesAsync(Path.Combine(imported!, image)));
            Assert.True(File.Exists(Path.Combine(imported!, "Jellyfin.Plugin.LiveTVOptimize.dll")));
            Assert.Single(updater.CompletedInstallations);
        }
        finally { Directory.Delete(temp, recursive: true); }
    }

    [Fact]
    public void RenamePreservesConfigurationIdentity()
    {
        var plugin = new Plugin(InterfaceProxy<IApplicationPaths>.Create((_, _) => Path.GetTempPath()),
            InterfaceProxy<IXmlSerializer>.Create((_, _) => throw new NotSupportedException()));
        Assert.Equal("Live TV Optimizer", plugin.Name);
        Assert.Equal("Jellyfin.Plugin.LiveTVOptimize.xml", plugin.ConfigurationFileName);
        Assert.Equal(new Guid("291646f6-43cf-45f8-b3bc-b863d8d5b351"), plugin.Id);
    }

    private sealed class ResponseHandler(byte[] catalog, byte[] binary) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith(".json", StringComparison.Ordinal) ? catalog : binary)
            });
    }
}

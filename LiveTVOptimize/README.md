# ⚠️ IN DEVELOPMENT — DO NOT USE

**LiveTVOptimize is unfinished development software. Do not install or use it for normal playback. Playback stability, compatibility and performance are unverified. Downloads are provided only for explicitly requested development testing.**

# LiveTVOptimize

Experimental standalone Jellyfin **12.4.x / .NET 10** plugin. No tuner migration, Transcode Guard dependency, JavaScript Injector, upstream change, or custom Jellyfin build is required.

This is an experimental development release. Compilation and focused local tests are complete; real-server playback, client compatibility and startup improvements have not been validated. The previous investigation's 8–14 second timings describe the unoptimized installation, not this release. A 1–3 second result is a target, not a measured claim.

## Install

**Development testing only. Requires Jellyfin 12.4.x.** The warning above applies to catalog and manual installation alike.

For requested development testing through the existing repository, add `https://raw.githubusercontent.com/nothing2obvi/jellyfin-plugins/main/manifest.json` in Dashboard → Plugins → Repositories, then install **LiveTVOptimize** from the catalog and restart Jellyfin. It is deliberately labeled **IN DEVELOPMENT — DO NOT USE**. The plugin's master toggle remains off until enabled in its settings.

For manual development installation:

1. Download `LiveTVOptimize_0.1.2_Jellyfin-12.4.zip` from the [development prerelease](https://github.com/nothing2obvi/jellyfin-plugins/releases/tag/livetvoptimize-0.1.2).
2. Stop Jellyfin. Create `LiveTVOptimize_0.1.2.0` inside the server's **data directory / plugins** directory, then extract the ZIP's contents directly into it. On a typical container mount, this is `/config/plugins/LiveTVOptimize_0.1.2.0`. Use the server's actual data directory; do not put it in the Web client directory. The ZIP is flat for compatibility with Jellyfin's catalog installer.
3. Keep `Jellyfin.Plugin.LiveTVOptimize.dll`, its `.deps.json`, and **`0Harmony.dll` together**. Do not copy test binaries, Jellyfin API assemblies, or a second version of this plugin.
4. Start Jellyfin. Open Dashboard → Plugins → LiveTVOptimize → Settings.
5. Turn on **Enable LiveTVOptimize**, retain the recommended settings, and Save. No second restart is needed to enable or disable individual optimizations.
6. Search the server log for `[LiveTVOptimize]`. Confirm `AddMediaInfoWithProbe`, `GetMediaInfo`, `GetInputModifier` and `AttachMediaSourceInfo` report `status=installed`. Missing hooks leave their corresponding behavior standard. Faster fresh probing requires both `AddMediaInfoWithProbe` and `GetMediaInfo`.

The master toggle is initially **off**. This allows installation without silently changing playback before you enable it.

## Implemented optimizations

| Feature | Recommended starting value | Behavior and tradeoff |
| --- | --- | --- |
| HLS startup tuning | On; 1-second target, 1 ready segment | Uses Jellyfin's already resolved HTTP live source to set segment and readiness parameters before output-path and FFmpeg command generation. Does not return incomplete segments. Keyframes can make segments longer than requested; lower buffering can expose network jitter. |
| Pre-probe delay removal | On | Removes the artificial wait while keeping actual FFprobe and Jellyfin's existing metadata cache. A failed optimized probe gets one normal probe-path retry. |
| Stream-copy startup burst | On; 3 seconds of media | For core-selected NUT-over-HTTP HLS remuxing with both audio/video copied and FFmpeg 8+, allows an initial burst read while retaining native pacing and catchup afterward. Helps only when input data is available faster than real time. Preserves existing explicit burst settings and leaves other read rates unchanged. Does not force Direct Play or change playback/admission classification. |
| Faster fresh NUT probe | On; 1000 ms | Shortens actual FFprobe analysis for HTTP Live TV with a NUT container or candidate `.nut` URL. Accepts only detected NUT H.264/HEVC video with complete reported video/audio parameters and no missing advertised tracks. Full returned metadata reaches the core helper; invalid, unsupported or failed results retry the standard probe once. TS and other containers keep normal probing. Does not impose a wall-clock timeout or remove upstream/keyframe delays. |
| FFmpeg input analysis limits | On; 1000 ms / 1048576 bytes | Limits standalone analysis options for eligible known NUT/TS H.264 or HEVC sources. Requires one advertised video and audio track, no advertised subtitles, and known indexes for TS. Does not alter FFprobe's budget, codecs, track mapping, timestamp/sync flags or transcode reasons. This analysis toggle does not change read pacing; the separate startup-burst toggle controls its own bounded burst. |
| Full metadata reuse | Off | Opt-in for explicitly listed stable channel GUIDs. Learns full metadata from a fresh successful FFprobe, retains all reported tracks, then bypasses FFprobe on valid in-memory cache hits. Default lifetime 60 seconds, capacity 128 entries, hard maximum 1024. |
| Failure cooldown | 600 seconds | Observable optimized-start failures invalidate enhanced metadata and make subsequent requests for that channel use standard startup. Does not replay HLS actions or bypass admission. |
| Diagnostics | On for initial testing | Searchable timings and decisions, without source URLs, credentials, raw errors or command lines. |

For the previously observed **NUT / H.264 / AAC** setup, start with HLS, delay removal and input-analysis limits enabled. Leave enhanced metadata reuse off until you verify a source's output format **and stream indexes** remain stable across programs, reconnects and provider failover. A continuous schedule is not proof of stable output. ErsatzTV stream-copy modes and Dispatcharr failover can change the layout.

All clients use the same server-side policy, including Android TV, Web, Safari, iOS, Apple TV and unknown players. There is no client opt-in or user-agent whitelist. The obsolete 0.1.0 `OptimizeOtherClients` configuration value is ignored. HLS settings apply to HLS routes; direct/progressive playback uses applicable probe/input tuning without being forced into HLS. Client-owned buffers and upstream keyframe spacing still affect visible startup.

Version 0.1.1 fixed a second source lookup that could skip HLS tuning with `KeyNotFoundException`. It tunes the source already resolved by Jellyfin, before the core builds output paths and commands. Update the plugin and restart Jellyfin; stop existing playback before comparing a different channel. A reused FFmpeg job retains its original parameters.

Version 0.1.2 adds a validated faster fresh FFprobe path and a bounded initial read burst for actual stream-copy HLS jobs. Both controls default on and apply to every client using an eligible source/path. Observed server traces showed a 5.17-second probe followed by a 2.08-second FFmpeg start on one channel; another channel bypassed FFprobe but still took 6.2 seconds in core FFmpeg startup. These measurements do not establish the cause of every delay or predict this release's improvement. The new NUT probe budget addresses the first case; initial stream connection/data availability, segment boundaries and player buffering can still dominate.

Packages from 0.1.2 enable automatic updates, as requested. Install 0.1.2 explicitly from the catalog if your installed 0.1.0/0.1.1 manifest still has updates disabled; subsequent **Update Plugins** runs can then find later versions. Restart Jellyfin after updating. No running server files are changed by development tooling.

All optimizations are independently reversible in the dashboard. Excluded channel GUIDs override all feature toggles. An empty trusted list enables no enhanced metadata reuse. Settings affect subsequent requests; existing FFmpeg jobs retain their startup parameters until they end.

## Transcode Guard compatibility

The plugin neither replaces nor decorates `ITranscodeManager`, `IMediaEncoder`, tuner hosts, or media-source services. Core FFmpeg starts still pass through Jellyfin's existing transcode manager, including Transcode Guard when installed. Input options are generated before admission; no encoding process is launched independently. Playback classification, user limits, GPU admission and refusal handling remain owned by the existing services.

Local tests check that concrete and factory/decorated transcode-manager registrations are unchanged, and that a policy refusal is neither retried nor reclassified. These checks do not substitute for installation testing with the deployed Guard version.

## Diagnostics and fallback

Every optional event starts with `[LiveTVOptimize]` and includes a channel GUID and short trace ID where available. No source name, URL, token, open token, raw command or exception message is logged.

| Event | Meaning |
| --- | --- |
| `HLS` | Original and effective segment/minimum-segment settings, or a reason for skipping. |
| `probe` | Stock cache candidate presence, artificial-delay decision, duration and observed FFprobe bypass. A cache file's presence is not itself a validated hit. |
| `metadata` | Enhanced cache miss, fresh validation, or hit. Hits explicitly report FFprobe bypass. |
| `FFprobe` | Core media-info request/completion, where the hook is available. |
| `stream-copy-startup` | Whether a bounded initial read burst was applied, the media-duration budget, and skip reasons. Native pacing afterward and playback classification remain unchanged. |
| `fresh-probe` | Original/effective FFprobe analysis budgets, skips, and validation of the complete reported NUT result. A rejected result reaches the normal probe fallback before the core can cache it. |
| `upstream-provider-open` | Provider open duration. A basic provider may defer upstream I/O, so this is **not necessarily upstream TTFB**. |
| `input-analysis` | Whether analysis options changed, configured limits and skip reasons. Unsupported numeric formats are preserved. |
| `core-FFmpeg-start-completion` | Time awaiting the core startup method, after any outer admission checks. May include waiting for output; not pure process launch time. |
| `HLS-request` | HLS action duration; a live playlist request includes its readiness wait. Polling requests may reuse existing output. Does not measure browser decoding or the first displayed frame. |
| `fallback` | Failure category and standard-path cooldown. Exception types only. |
| `cleanup` | Completion of the core close method, identified by a stream hash. Upstream retention remains provider-owned. |

No speculative streams, background encoders, persistent leases or prewarming tasks are created. The plugin does not change core sharing, consumer counts, tuner limits, recording code, upstream services or core cache files.

An optimized probe failure retries the original helper once, using its original delay setting. An HLS/server startup failure triggers standard behavior on later requests, allowing Jellyfin's ordinary player retry to pass through normal admission again. Cancellation and policy denial are not retried. Errors detected by the player **after** successful HTTP responses cannot reliably trigger this fallback: disable input analysis first, then HLS tuning, or exclude that channel.

## Brief manual test checklist

1. Confirm Jellyfin 12.4.x, plugin registration and available hooks. Enable the master toggle.
2. Try several **different** channels. Record click-to-visible-video time and whether each had cold metadata/upstream state; do not call a repeated-channel result cold.
3. Check normal playback, audio sync, alternate audio/subtitles and a program transition. Compare with input analysis disabled if anything regresses.
4. Try a channel switch, Stop, and a second viewer. Confirm ordinary tuner limits and stream cleanup still work; check a recording separately.
5. If Guard is installed, confirm a normal admitted stream and an applicable refusal still behave correctly. Do not weaken production policy to measure speed.
6. Turn the master toggle off, stop the existing playback, and start again to compare standard behavior. Share relevant `[LiveTVOptimize]` lines and the browser/client version with feedback.

Use your normal server configuration and the toggle for the initial comparison. Controlled removal of metadata or upstream resets is optional and should use a dedicated test setup.

## Known limits and experimental details

- Runtime hooks are experimental and gated to **12.4.x** with exact method-signature checks. MVC action filters establish playback scope; probing, resolved-source HLS tuning and input analysis use Harmony because those core helpers have no equivalent public hook.
- Conflicting prefixes on optimized helper methods cause that hook to stand down. Later-loading patches, inlining, other plugin behavior and future server changes can still affect compatibility. Startup logs identify available hooks.
- Harmony 2.4.3 is deliberately shared in the default assembly context; loading its merged dynamic-code helpers inside Jellyfin's collectible plugin context is incompatible. The package whitelist loads only the plugin as a plugin assembly. If another component already supplied a different shared Harmony version, runtime optimizations stand down; diagnostics remain available. Harmony stays loaded until server restart, even after hooks are removed.
- This release optimizes requests whose library item is an actual Live TV channel. Unrecognized actions, missing channel IDs, recordings, VOD, non-HTTP sources and looping sources retain standard behavior. Separate `/LiveStreams/Open` requests also accept a channel ID from the request body. HLS master, variant, live playlist and segment actions, GET/POST playback info, and progressive video/audio playback establish the same channel scope.
- Probe-delay removal leaves the stock helper's existing cache and metadata normalization intact. The opt-in enhanced path retains full freshly probed tracks, but reused layouts require a stable-source contract; TTL cannot guarantee transition detection.
- Reduced analysis budgets cannot prove every late stream property is known. The fresh-probe optimization is limited to header-described NUT, validates every reported video/audio stream and known advertised tracks, and falls back on incomplete results. Disable it if detection regresses.
- Reduced FFmpeg analysis budgets cannot prove every late track is known. Unsupported, multi-track and advertised-subtitle layouts are excluded from analysis tuning. Sources whose stock metadata omitted tracks may require turning analysis tuning off.
- A one-second HLS target does not generate new upstream keyframes during remuxing. This is conventional HLS, not LL-HLS or WebRTC, and no client buffer settings are injected.
- Disabling the plugin restores corresponding core behavior on new requests; it does not repair source defects, terminate other viewers, undo upstream retention, or change existing jobs.
- No end-to-end benchmarks, live installation, extensive browser automation, or prolonged integration tests were performed for this release.

## Not implemented

Bounded upstream prewarming, a decoder-aware ring buffer, persistent shared HLS output, speculative channel prediction, client-player buffer changes and changes to Jellyfin's global allocation lock are not included. They need source-specific lifecycle/resource work or core/client support. No empty controls imply these features exist.

## Build and package

Requires .NET SDK 10 and Python 3. Exact direct dependencies: Jellyfin.Controller/Model 12.4.0 and Lib.Harmony 2.4.3.

```sh
dotnet restore tests/LiveTVOptimize.Tests.csproj
dotnet test tests/LiveTVOptimize.Tests.csproj -c Release --no-restore -m:1
dotnet build Jellyfin.Plugin.LiveTVOptimize.csproj -c Release --no-restore
python3 scripts/package.py
```

The package script copies only the plugin, dependency manifest, Harmony and documentation/licenses. Jellyfin framework DLLs, test fixtures and test runners are excluded from the installable ZIP. Both archives exclude local investigation evidence. `artifacts/SHA256SUMS` records archive hashes. The root repository catalog references the development prerelease; the packaged metadata enables automatic updates starting with 0.1.2.

## Uninstall

Disable the master toggle and Save, then stop Jellyfin. Remove only the `LiveTVOptimize_0.1.2.0` plugin directory (and any older LiveTVOptimize version directories), then restart. Optionally remove the plugin's own XML configuration from the server's plugin-configuration directory. Do not remove Jellyfin's core `mediainfo` cache or another plugin's Harmony file. No upstream or tuner changes need reversing.

## License

Plugin source: GPL-2.0-or-later. The vendored test helper comes from Jellyfin v12.4 and is covered by Jellyfin's GPL license; see `tests/Fixtures/NOTICE.txt`. Harmony is MIT-licensed; its license is included with the package.

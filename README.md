# nothing2obvi Jellyfin Plugins

<p>
  <a href="https://ko-fi.com/yeahnoforsure_" target="_blank" rel="noopener noreferrer"><img src="assets/support_me_on_kofi_blue.png" alt="Support me on Ko-fi" width="240" /></a>
</p>

This repository is a fork of [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins).

The main active change in this fork is **JellyTag-Plus**, a renamed and expanded fork of the original plugin. **WatchSync has not been touched yet**, so if you only want WatchSync, it is best to use the original repository from Atilil.

> **Disclaimer:** The original plugins in [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins) are described by their author as built from vibecoding; see [Atilil/jellyfin-plugins#17](https://github.com/Atilil/jellyfin-plugins/issues/17). The additional and modified features in JellyTag-Plus in this fork are also vibecoded.

## Installation

1. Open Jellyfin and go to **Administration -> Dashboard -> Plugins -> Repositories**
2. Click **Add** and enter:
   - **Name:** `nothing2obvi Plugins`
   - **URL:** `https://raw.githubusercontent.com/nothing2obvi/jellyfin-plugins/main/manifest.json`
3. Click **Save**
4. Go to **Catalog** and install the plugin you want
5. Restart Jellyfin

## Release layout

New plugin packages from this repository are published together on the shared [jellyfin-plugins release](https://github.com/nothing2obvi/jellyfin-plugins/releases/tag/jellyfin-plugins). Each plugin keeps its own versioned install ZIP so Jellyfin can install and update it individually through `manifest.json`.

The shared release also includes a `jellyfin-plugins-source-<commit>.zip` snapshot containing the complete committed repository under one `jellyfin-plugins/` folder. Older release links remain available for compatibility.

To prepare a complete source snapshot after committing release changes:

```sh
python3 scripts/package-source.py --output-dir /tmp/jellyfin-plugins-release
```

Publish the plugin ZIP and source snapshot to the existing `jellyfin-plugins` release, verify their downloads, then point the plugin's catalog entry at its versioned ZIP there. Do not create a separate release for each new plugin version.

## Available Plugins

### WatchSync

<p align="center">
    <img src="WatchSync/Jellyfin.Plugin.WatchSync/WatchSync.png" />
</p>

WatchSync automatically synchronizes watch history between libraries of different qualities, such as 4K and HD libraries.

**Fork status:** WatchSync is currently unchanged from the original plugin in [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins). For WatchSync, use the original repository unless you specifically want everything from this fork in one plugin repository.

[More details](WatchSync/README.md)

---

### JellyTag-Plus

<p align="center">
    <img src="Jellytag/JellyTag-Plus.png" alt="JellyTag-Plus" width="60%" />
</p>

JellyTag-Plus adds quality, language, and collection badges to Jellyfin posters and thumbnails.

- Resolution, HDR, codec, audio, language, VOST, and collection badges
- Regex-based collection rules with custom images
- Per-library and per-image-target badge controls
- Alphabetized language flags with an undetermined-language fallback
- Optional Force Image Refresh for stubborn client caches
- Cache warmer with fixed client profiles and learned sizes for dynamic layouts

[More details](Jellytag/README.md)

---

### Task Grid

<p align="center">
    <img src="TaskGrid/TaskGrid-banner.png" alt="Task Grid" width="60%" />
</p>

Task Grid shows Jellyfin scheduled tasks on a Monday-first weekly grid, with days as rows and hours as columns. It includes per-task colors, heavy-task overlap warnings, a refresh button for recent schedule changes, and red warnings for tasks whose most recent result was aborted by server shutdown.

**Fork status:** Task Grid is not a fork of [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins). It is a new plugin added in this repository.

[More details](TaskGrid/README.md)

---

### Version Notifier

<p align="center"><img src="VersionNotifier/assets/version-notifier.png" alt="Version Notifier" width="60%" /></p>

Version Notifier tells viewers when an accessible 4K copy of their movie or episode is available. Supports grouped versions and separate libraries, with configurable message text and delay.

**Requires Jellyfin 12.x.** Install Version Notifier from this repository’s Jellyfin plugin catalog.

[Installation and details](VersionNotifier/README.md)

---

### JMP Notice

<p align="center"><img src="jellyfin-plugin-jmp-notice/assets/jmp-notice.png" alt="JMP Notice" width="60%" /></p>

JMP Notice displays a native notification when Jellyfin Media Player connects and whenever a distinct playback begins. Includes configurable message text and duration, with duplicate-event protection and no playback modification.

**Requires Jellyfin 12.x.** Initial release **0.1** (package version **0.1.0.0**). This is a personal-preference plugin; live client delivery remains unverified. See the README for detection limitations and the personal-use disclaimer.

[Installation and details](jellyfin-plugin-jmp-notice/README.md)

---

### Artist Pruner

> **WARNING: IN DEVELOPMENT — DO NOT USE.** Artist Pruner is unfinished and is not safe or supported for use on Jellyfin libraries. Do not install or run it, including dry-run mode. Existing downloads are development artifacts, not releases suitable for use.

<p align="center"><img src="ArtistPruner/assets/artist-pruner.png" alt="Artist Pruner" width="60%" /></p>

Preview music-credit discrepancies or apply reversible removal of eligible extra artist/album-artist credits on tracks and albums. Includes a proposed-prunes table, dry-run (default), full mode, recovery points, and restore. Artist records and music files are never deleted. Separate Jellyfin 10.11.x and 12.x builds; testing release.

[Development status and warnings](ArtistPruner/README.md)

---

### Live TV Optimizer

<p align="center"><img src="LiveTVOptimizer/assets/live-tv-optimizer.png" alt="Live TV Optimizer" width="640" /></p>

Built and tuned specifically for my **Jellyfin 12.4.x, ErsatzTV and Dispatcharr setup**. It brought my channel startup time from **15–17 seconds to an average of 3–4 seconds**. It might work for yours too; results depend on your setup and client.

For starters, **ensure that your channels Direct Play in Jellyfin on the clients you use**. If you use ErsatzTV and hit a bitrate limit, try the [ErsatzTV Jellyfin Bridge](https://github.com/nothing2obvi/ersatztv-jellyfin-bridge).

Includes HLS startup tuning, probe-delay removal, validated faster NUT probing, stream-copy startup bursts, conditional input-analysis limits and diagnostics. Applies to all clients using eligible playback paths. Transcode Guard is optional; its admission path is preserved. The master toggle defaults off until enabled.

[Setup, installation and limitations](LiveTVOptimizer/README.md) · [Repository release](https://github.com/nothing2obvi/jellyfin-plugins/releases/tag/jellyfin-plugins)

---

## Requirements

- Jellyfin 10.11.0 or higher; Version Notifier and JMP Notice require Jellyfin 12.x. Check each plugin’s README for compatibility.
- .NET 9 SDK for the original plugins, or .NET 10 SDK for Version Notifier and JMP Notice, if building from source.

## License

MIT License - see [LICENSE](LICENSE) file. Live TV Optimizer has a separate GPL-2.0-or-later license; see [Live TV Optimizer/LICENSE](LiveTVOptimizer/LICENSE). Bundled dependencies retain their own licenses.

## Author

**nothing2obvi**

## Disclaimer

This project includes code derived from the original Jellyfin plugin repository and local modifications for JellyTag-Plus.

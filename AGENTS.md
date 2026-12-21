# jellyfin-plugins project instructions

These instructions apply to all chats and agents working in this repository.

## Release the whole repository

- Treat `jellyfin-plugins` as one repository containing all plugin folders. Releases must represent the complete committed repository, not only the plugin being changed.
- Publish new packages to the existing shared GitHub release named/tagged `jellyfin-plugins` in `nothing2obvi/jellyfin-plugins`. Do not create separate release pages/tags for individual plugin versions.
- Keep the shared rolling `jellyfin-plugins` tag aligned with the committed repository being released so GitHub's built-in source downloads include every current plugin folder.
- Attach a complete repository source snapshot made with `scripts/package-source.py`, under a single `jellyfin-plugins/` folder. Keep versioned checksums with release assets.
- Jellyfin still installs plugins individually: retain separate, versioned, flat install ZIPs for each plugin. Add changed plugin ZIPs to the shared release and point their `manifest.json` entries at those assets.
- Preserve existing packages and historical download URLs. Do not overwrite an already published version with different bytes or remove other plugins' assets.
- Do not publish unrelated uncommitted work merely to make a whole-repository release. Include the complete committed tree and preserve other ongoing work.

## Preserve current installations and future update compatibility

- Preserve each plugin's GUID, assembly/configuration identity, and existing settings across updates and display-name/folder renames. If migration is necessary, implement and verify it before release.
- Increment a plugin's version for new installable builds. Keep catalog version, assembly version, packaged metadata, target ABI and checksum consistent.
- Keep automatic updates enabled in new packages. Check whether existing installed metadata opts out; a later catalog entry cannot by itself override that opt-out.
- Verify the supported Jellyfin version, package contents and checksum, existing-install update selection, configuration preservation, and public catalog/download availability before reporting a release ready.
- Leave unchanged plugins' binaries, catalog entries, settings and admission/playback behavior intact. Check relevant dependencies and optional plugin compatibility when behavior changes.
- Do not claim universal compatibility with future Jellyfin versions. State the supported versions and verify migrations when Jellyfin changes its APIs.

## Native workflow and Version Notifier

VersionNotifier/ in this monorepo is authoritative. Preserve its GUID, existing plugin layout, version identities, and historical standalone download URLs. Back up installed artifacts and settings, verify Jellyfin ABI, artifact checksum and catalog selection before a rollout. Keep the native server and unrelated plugins separate. Only normal authorized release work installs a new verified plugin artifact; do not install files directly from a working tree. Audit-only, local-only and release-only work does not install or restart.

For automated native plugin validation, tagged release and catalog update, follow NATIVE-RELEASES.md. A validation dispatch publishes only CI artifacts. Never overwrite an existing plugin version or restart Jellyfin to reinstall a byte-identical plugin.

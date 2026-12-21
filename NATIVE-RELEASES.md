# Native Jellyfin plugin releases

Normal changes begin in the authoritative Jellyfin Plugins monorepo. Identify the installed plugin, assembly version, Jellyfin ABI, source folder and current catalog entry. Preserve unrelated or unreleased local work. Never install the working tree into the live server.

Validate an affected plugin with the native release Action dispatch; it tests and produces a checksummed ZIP but does not publish or modify the catalog. For a real release use a unique tag on a reviewed commit already on main: `native-PLUGIN-abiABI-vASSEMBLY_VERSION` (four version components). Update the plugin recipe and version metadata together. The pipeline builds only the requested plugin/ABI, checks the existing packaging contract against the plugin GUID and version, publishes a GitHub release and adds the historical Jellyfin checksum plus the new source URL to the catalog. The release ZIP is also accompanied by SHA-256 and a source revision receipt.

If the release succeeds but the catalog push fails, download the existing artifacts to an up-to-date main checkout, verify SHA256SUMS, then use `python scripts/native_release.py catalog PATH/release.json`; review and commit only the catalog changes. Do not rebuild or overwrite a version. Preserve previous catalog rows and ABI-specific artifacts. WatchSync is an unchanged upstream entry and is not republished.

Version Notifier releases continue with GUID `c5ef5e31-b28c-4cfb-9e53-61bb01819a72`. Its new single-plugin catalog is `https://raw.githubusercontent.com/nothing2obvi/jellyfin-plugins/main/VersionNotifier/manifest.json`. Users may use it or the main catalog; the current historical releases and old source URLs remain valid. Do not add a duplicate copy under a different GUID. Verify that the chosen catalog serves the intended ZIP and compatible ABI before updating a native installation. Install only changed artifacts. Back up the installed plugin and its config; restart the native server only if required.

If a release recipe lacks a matching version or ABI asset, treat it as a validation failure and fix that plugin independently.

# Release, upgrade and recovery

## WP6.4 — maintainer checklist

Use only the public fork [ArneL25/jellyfin-plugin-language-aware-images](https://github.com/ArneL25/jellyfin-plugin-language-aware-images). Keep the original project's attribution and Git history. Do not copy any old shared credential into a build. The initial local version predates the catalog. Keep a separate source snapshot, last working ZIP, SHA256 and protected configuration backup outside the plugin directory.

1. Clear the TMDB rights and attribution review in [REVIEW.md](REVIEW.md) before public distribution. A push to a public development branch also makes the embedded logo public. Obtain owner approval before any GitHub changes.
2. Before pushing, check the default branch and its workflow, current PR head, active rulesets, environment and Actions settings. Keep the existing creation/update/deletion restrictions on v* until the old tag trigger has left main. Do not dispatch the old workflow. Confirm read-only defaults, no approval of PRs by Actions, no fork write tokens, GitHub-hosted runners and full SHA pinning. Protect main with an up-to-date PR and required build check. Keep release restricted to branch main with an explicit reviewer and a usable owner approval route.
3. Review only intended changes and verify a clean diff. Push a normal commit to the existing development branch. Verify the draft PR targets this fork's main. Inspect the new run on that exact head and merge commit. Require the three test targets, no known NuGet issues, read-only build token, skipped publish job, and both ZIPs. Review changes to CI before approving any external PR. Do not trust a modified workflow solely because the preceding one was safe.
4. Only after approval and successful required checks, mark the PR ready and merge through branch protection. Check the push build and resulting main SHA. Confirm the merged YAML no longer publishes from tags. Check repository-level action pins before the release.
5. The tag creation rule intentionally blocks all v* tags. With specific owner approval, permit creation only for the intended tag during a short window. For example, split creation from the update/deletion restrictions and exclude only refs/tags/v1.2.0 from the creation rule. Keep update and deletion blocked throughout. Verify the name is free, create v1.2.0 at the reviewed main commit, immediately restore the creation block even on failure, then verify every rule and the peeled commit. No force updates, permanent bypass or reused tag.
6. Dispatch **build** on protected main with release_tag set to v1.2.0. Verify the environment request, workflow SHA, tag SHA, test matrix, dependency audit and artifact hashes before approving release. Only the publish job has write permission. It rechecks main and the tag. A normal push or PR cannot publish. Archive that run’s plugin-zips artifact in a fresh directory. The release page links the exact source SHA. Keep source, build instructions and license notices accessible alongside binaries.
7. Verify the public release independently from the approved artifact using a clean checkout of the exact source commit. The verification command below uses only public GitHub reads and must run **after** publication. On failure keep the existing manifest unchanged.

```bash
set -eu
python3 tools/catalog.py "$APPROVED_ARTIFACT"
python3 tools/catalog.py "$APPROVED_ARTIFACT" --published > "$REVIEW_DIR/proposed.json"
```

Check the output for the one permanent GUID, correct version order, both ABI values, canonical owner, changelog, timestamp and actual ZIP URLs. SHA256SUMS covers the exact approved ZIP bytes. The downloaded ZIPs must match those bytes before the tool emits the MD5 required by Jellyfin. MD5 alone is inadequate for independent integrity verification. A separate reviewed PR updates manifest.json. Never redirect output directly into the tracked manifest. Preserve older verified versions when extending the feed. Re-fetch the raw file after merge, repeat the download comparison, and stop if any digest, URL or identity differs.

The feed URL is <https://raw.githubusercontent.com/ArneL25/jellyfin-plugin-language-aware-images/main/manifest.json>. **Do not add it until the published entries have passed verification.** Keep plugin auto-updates off during a controlled transition. If per-plugin auto-update is disabled, Jellyfin may suppress update offers. Inspect the compatible catalog version manually before enabling any automatic mechanism.

## WP7 — installation and upgrades

1. Confirm your server version and locate its actual plugin and configuration directories using the Jellyfin dashboard. Use an administrator account on a trusted connection. Before changing versions, stop Jellyfin normally and make a restorable backup of the database, metadata, plugins and configuration. Keep a verified copy of the previous release outside the active plugin directory.
2. Remove the original plugin and its feed before switching to this fork. Never run both together. This fork uses GUID `a7ee4092-c3d0-40e8-8b8f-e88b00ad6490` and stores its settings separately in `Jellyfin.Plugin.LanguageAwareImages.ArneL25.xml`. Protect that file and backups as secrets. The API key is stored in plaintext.
3. Choose one installation method.
   - **Catalog.** Start Jellyfin and add the feed above once under Dashboard → Plugins → Repositories. Only proceed if the verified release is listed. Install **Language-Aware Images (ArneL25)** from the catalog or select the compatible update for your existing fork. Stop if offered a duplicate or an unexpected version. Restart Jellyfin after installation.
   - **Manual.** With Jellyfin stopped, [verify the release checksums](../README.md#release-verification). Choose the [compatible ZIP](RELEASE.md#choosing-an-asset). Move the old plugin directory out of the plugin tree. Extract the two DLLs, meta.json, LICENSE, LICENSE.TMDbLib.txt and NOTICE.txt directly into one new versioned folder under plugins. Preserve the separate XML and permissions. Start Jellyfin.
4. Verify a single active plugin and the expected version. Reload the settings page. Configure your own TMDB v3 API key on first use. When upgrading, check the saved key indicator and leave it unchanged. Verify the image fetcher order and language choices. Test one movie and one series with missing artwork before considering larger refreshes. Avoid replacing custom artwork. Do not share raw logs, URLs, credentials or backups.

## WP8 — update policy and rollback

Review release notes, compatibility and integrity before each update. Disable automatic updates for controlled upgrades. Keep tested backups and the previous ZIP, checksums and corresponding source. A versioned plugin directory may disappear during startup.

If the plugin fails, prevent automatic reinstallation and stop Jellyfin. Move the new plugin directory outside the plugins tree. Restore the previous plugin directory and matching configuration from the same backup with their original permissions. If necessary restore the entire consistent server snapshot while stopped. Restart and check the version, settings and image fetchers before resuming normal operation. Restoring plugin code alone does not undo changes to saved images or metadata.

## Routine maintenance

Review upstream releases and compare changes with the common ancestor. Inspect credentials, network behavior, versioning, workflows, licenses, and upstream notices before selectively porting fixes to a new branch. No automatic upstream merge. Never import upstream binaries, GUID or catalog entries. Use a reviewed PR and full CI. For a new Jellyfin line verify API compatibility, server-provided dependencies and native behavior before changing ABI. Keep the baseline builds separate from compatibility runs. Revisit pinned SDKs, NuGet advisories and action SHAs together.

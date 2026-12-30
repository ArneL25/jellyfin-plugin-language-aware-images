# Language-Aware Images (ArneL25) v1.2.0

## Changes since the local 1.1.1.1 build

- English and Dutch settings follow Jellyfin Web. The page shows the current order for each image type, with advanced controls in expandable sections.
- Administrators can test the saved TMDB v3 API key, view in-memory activity and preview a reset before saving. Saving settings keeps the current key unless explicitly replaced or removed.
- The previous masked input could still receive the key through Jellyfin's configuration response. This release suppresses it server-side. The XML file and backups still contain the key in plaintext. Keep administration over HTTPS or local loopback.
- Existing ranking, synthetic labels and scores remain in place. No automatic artwork replacement, migration of other providers or background test is triggered.
- Optional episode title matching remains off by default. Its in-memory cache expires after 24 hours and holds up to 64 show/language pairs per credential. TMDB requests identify the plugin and version.
- See [TMDB terms and retention considerations](../README.md#tmdb-credits-and-release-prerequisites) before use. The plugin leaves Jellyfin storage unchanged.

## Choosing an asset

| Jellyfin | ZIP | Minimum ABI |
|---|---|---|
| 10.10 / 10.11 | language-aware-images_1.2.0.0.zip | 10.10.0.0 |
| 12.x | language-aware-images_1.2.0.1.zip | 12.0.0.0 |

The separate 12.4.0 validation build is not a third release asset. Use your own API key. Back up the entire Jellyfin data and configuration set before updating. Keep the existing fork GUID and XML file. Never install the original alongside this fork. See [installation and recovery](OPERATIONS.md) and [build instructions](../tests/README.md).

The release workflow links the exact source commit in the GitHub release body. Check both downloads against SHA256SUMS. Use only a verified catalog or one manual installation path.

Original plugin by superuser404notfound. GPL-3.0 with the bundled TMDbLib MIT notice. See [NOTICE](../NOTICE.txt).

This application uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.

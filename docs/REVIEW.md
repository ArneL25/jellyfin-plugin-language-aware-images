# WP6.3G–I and WP6.4 technical review

## Localization and user interface

Jellyfin Web writes the chosen UI culture to the standard document language in [10.10.7](https://github.com/jellyfin/jellyfin-web/blob/v10.10.7/src/lib/globalize/index.js#L90), [12.0](https://github.com/jellyfin/jellyfin-web/blob/v12.0/src/lib/globalize/index.js#L90) and [12.4](https://github.com/jellyfin/jellyfin-web/blob/v12.4/src/lib/globalize/index.js#L107). These are Web tag names. The plugin dashboard [serves the embedded resource](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Jellyfin.Api/Controllers/DashboardController.cs#L73-L95). No automatic plugin string catalog was identified for this page.

On pageshow the plugin reads html.lang, chooses Dutch for nl and nl variants, and otherwise uses English. It imports no private Web module. The language of library metadata remains separate. Future translators can extend the strings table, localeOf and column lookup. Keep technical field names and the English TMDB disclaimer unchanged. Language names use the browser’s local Intl data. Unrecognized codes fall back to their literal text. A different Web client can require reopening the page or fall back to English.

## Why the labels and scores stay synthetic

The server sources below correspond to the plugin's package baselines and compatibility check. Line ranges follow the same columns.

| Mechanism | [10.10.7](https://github.com/jellyfin/jellyfin/tree/aefb9b2cffca3ccb7a95d89af0d9fb2040de6ed3) | [12.0.0](https://github.com/jellyfin/jellyfin/tree/6c073e19ddf604b2369c638716164fdab4c952dc) | [12.4.0](https://github.com/jellyfin/jellyfin/tree/83d0d0e7f76e23e2e085c8ff67d28b772d35967d) |
|---|---|---|---|
| [ProviderManager.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/MediaBrowser.Providers/Manager/ProviderManager.cs#L301-L365) | 278–342 | 299–363 | 301–365 |
| [EnumerableExtensions.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/MediaBrowser.Model/Extensions/EnumerableExtensions.cs#L19-L54) | 19–54 | 19–54 | 19–54 |
| [ItemImageProvider.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/MediaBrowser.Providers/Manager/ItemImageProvider.cs#L301-L334) | 292–325 | 300–333 | 301–334 |
| [RemoteImageController.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Jellyfin.Api/Controllers/RemoteImageController.cs#L80-L106) | 80–106 | 80–106 | 80–106 |

Both paths call IRemoteImageProvider.GetImages. The caller's purpose and the all-languages flag are unavailable there. Automatic refresh works per enabled provider, requests all languages, checks existing images and gives neutral backdrops an extra preference. The picker can include disabled sources and apply a language filter. Both paths still order by preferred metadata language, English, neutral and other languages. They then rank by rating and votes. Version 12 rounds to a tenth.

With real labels, a Dutch image beats English in a Dutch library regardless of rating. With only synthetic labels, the higher genuine rating could still defeat the chosen language. RemoteImageInfo offers no independent reliable ranking field in those sorting paths. Keep the current workaround for ranked images. Episode stills use a label for filtering and have no ranked score. The preview shows conditional original and library choices until the item is known. Missing languages, votes and provider order affect actual availability. Strict original posters still honor a separately enabled neutral option if the original language is known.

## Security scope

- The API [discovers ControllerBase classes](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Emby.Server.Implementations/ApplicationHost.cs#L1010-L1017). [RequiresElevation](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Jellyfin.Server/Extensions/ApiServiceCollectionExtensions.cs#L87-L89) requires the administrator claim. All three routes use that policy and disable response caching. The loopback tests exercise MVC with a substitute identity scheme. Real client authentication still needs validation.
- GET LanguageAwareImages/Manage returns a sanitized copy, status and defaults. Jellyfin’s [generic configuration route](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Jellyfin.Api/Controllers/PluginsController.cs#L164-L204) also receives a sanitized copy. JSON ignores the XML key. The legacy update path keeps the credential. Save serializes changes under a lock and rejects stale revisions. Only the dedicated Save action can explicitly replace or remove the key. XML storage and administrative transport must be protected.
- POST Save and Test require JSON, a custom header and administrator authentication. Body limits are 16 KiB and 256 bytes respectively. The custom header blocks ordinary cross-site form submission. It cannot protect a compromised administrator session, XSS in another plugin, permissive credential-sharing proxies or an exposed server token. Keep CORS and proxy access narrow. The plugin uses textContent and DOM properties for dynamic text. It never writes arbitrary input as markup or displays exception bodies.
- Test always uses the stored key and fixed HTTPS /3/authentication endpoint. The in-process gate permits one in flight with a 15-second cooldown and honors 429 waits. The test makes no retry. Normal provider limits remain documented in README. Counters measure calls to the HTTP transport, not underlying TCP transmissions. Nothing measures the other providers. A process restart resets all state.
- TMDB receives the v3 key in its HTTPS request query. Do not enable HTTP body or full-URL tracing. No key is placed into the plugin dashboard URL, status or errors. External logging and TLS termination are outside the plugin's control.

## Distribution and upgrade evidence

[InstallationManager.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Emby.Server.Implementations/Updates/InstallationManager.cs#L230-L295) filters by GUID and minimum ABI, descending by version. Lines 501–518 check update eligibility. Lines 586–621 verify the ZIP MD5 and use a versioned directory. [PluginManager.cs](https://github.com/jellyfin/jellyfin/blob/83d0d0e7f76e23e2e085c8ff67d28b772d35967d/Emby.Server.Implementations/Plugins/PluginManager.cs#L792-L870) discovers newer versions and can delete older folders sharing the name. A manual installation must have the correct name, GUID and version. Local tests model catalog selection with real Jellyfin types and exercise XML retention. They cannot establish that an actual installation will be deduplicated.

The server supplies Jellyfin assemblies and Newtonsoft.Json as referenced by MediaBrowser.Providers on each tested line. TMDbLib 3.0.0 ships with its [MIT notice](https://github.com/jellyfin/TMDbLib/blob/7abd4c8e02ae3bba09c9f7a329b99c0f22978cb6/LICENSE.txt). Keep GPL-3.0, original attribution, dated modification notices, exact corresponding source, lockfiles, build scripts and instructions available with each binary release.

## TMDB data and review scope

The owner supplied the article 3 wording and article 1.C constraints from the API terms dated 20 October 2023. The only reusable TMDB content cache here is the optional episode title index. See [cache limits](../Providers/EpisodeTitleCache.cs). The fixed 24-hour lifetime is shorter than six months. Lookups check expiry under the same lock used for insertion. A timer prunes idle entries when the process can run. This does not guarantee immediate physical memory erasure.

The connection pool stores connections. Request buffers and per-item selection lists are transient. Activity counters, cooldowns and timestamps contain no media content. There is no plugin disk cache. Jellyfin can save images and metadata independently. The scope of the cache rule for server files and backups, and of the derivative works rule for local ranking fields, requires separate review. The plugin leaves image bytes unchanged.

## TMDB attribution decision for v1.2.0

The maintainer reviewed the [API terms](https://www.themoviedb.org/api-terms-of-use) dated 20 October 2023, [Terms of Use](https://www.themoviedb.org/terms-of-use) dated 10 May 2024 and [Logos & Attribution](https://www.themoviedb.org/about/logos-attribution). The logo page permits use of the provided logos in applications. Credits embeds the unmodified [Primary short (blue) asset](https://www.themoviedb.org/assets/v4/logos/v2/blue_square_1-5bdc75aaebeb75dc7ae79426ddd9be3b2be1e342510f8202baf6bffa71d7f5c4.svg) locally with the article 3 disclaimer, subordinate to the plugin name. The logo remains subject to TMDB's terms, separate from the GPL code. See [NOTICE](../NOTICE.txt).

The maintainer accepted the remaining interpretation risks for local ranking fields and Jellyfin's long-term storage. This release decision does not establish legal certainty or formal TMDB approval. Review the current terms for your own use and before further distribution.

# Language-Aware Images (ArneL25)

A drop-in TMDB image provider for Jellyfin that gets two long-standing image
issues out of the way:

1. **Posters in your library's language** with a clean fallback to English, no
   more textless no-language posters as the built-in provider's first fallback.
2. **Optional episode images that match your library's order** for shows like Bluey,
   Star Trek or Doctor Who Classic where TVDB and TMDB disagree on which
   episode lives at which (Season, Episode) position. Matched by title, not by
   index, so the image is bound to the episode itself rather than its slot.

Movies, series, seasons, episodes and collections (box sets, including the ones
the [TMDb Box Sets](https://github.com/jellyfin/jellyfin-plugin-tmdbboxsets)
plugin creates) are covered, with every image type TMDB has: posters, backdrops,
logos, thumbs (landscape art with the title in it) and episode stills. TMDB has
no banners or disc art, keep Fanart or TVDB enabled below this plugin for those.

> Also from the original developer, superuser404notfound: [Sodalite](https://github.com/superuser404notfound/Sodalite), a native Apple TV client for Jellyfin with first-class Jellyseerr integration ([TestFlight beta](https://testflight.apple.com/join/nWeQzmBX)). Built on [AetherEngine](https://github.com/superuser404notfound/AetherEngine), a reusable video player engine for iOS, tvOS and macOS.

## Quick start

For Dutch metadata with English artwork, keep Jellyfin’s preferred download language at Dutch. Enter `en` for preferred artwork and `nl` for fallback. Put **Language-Aware TMDB Images** first among image fetchers. Optionally select neutral backdrops first. Leave title matching off unless episode numbering differs. Saving has no effect on existing images until Jellyfin actually requests new ones.

See [release notes](docs/RELEASE.md), [manual installation, upgrades and recovery](docs/OPERATIONS.md) and [technical decisions](docs/REVIEW.md).

## Installation

Check the [fork releases](https://github.com/ArneL25/jellyfin-plugin-language-aware-images/releases) before installing. An empty catalog means no verified build is listed yet.
The v1.2.0 packages are 1.2.0.0 (net8.0, minimum ABI 10.10.0.0) and 1.2.0.1
(net10.0, minimum ABI 12.0.0.0). The 12.4.0 check runs separately.

**Never install this fork alongside the original plugin.** Both use the same
assembly and provider name (`Language-Aware TMDB Images`). Back up the original settings and remove the original
plugin and its feed before switching. The fork uses its own configuration
file (`Jellyfin.Plugin.LanguageAwareImages.ArneL25.xml`). Settings are not
migrated automatically. Recheck the image fetcher order after switching.

Only after the first verified release, add the following feed under
*Admin → Plugins → Repositories → +*:

```
https://raw.githubusercontent.com/ArneL25/jellyfin-plugin-language-aware-images/main/manifest.json
```

Then select *Catalog → Metadata → Language-Aware Images (ArneL25) → Install*
and restart Jellyfin.

> After install, go to *Admin → Library → (your library) → Image Fetchers* and
> drag **Language-Aware TMDB Images** to the top, otherwise the built-in
> provider still wins.

### Server compatibility

Each release ships two builds from the same source, and Jellyfin picks the
matching one for you. Nothing to choose at install time:

| Your Jellyfin | Version you get | Runtime |
| ------------- | --------------- | ------- |
| 12.x          | `X.Y.Z.1`       | net10.0 |
| 10.10 / 10.11 | `X.Y.Z.0`       | net8.0  |

Each controlled release builds both lines. If you upgrade
your server from 10.11 to 12, the plugin catalogue will offer `X.Y.Z.1` as an
update to the `X.Y.Z.0` you have installed.

## Configuration

*Admin → Plugins → Language-Aware Images (ArneL25)*

This plugin requires [your own TMDB API key](https://developer.themoviedb.org/docs/getting-started).
Register a non-commercial developer application if eligible, review the current TMDB terms and use the v3 key rather than a bearer token. Open **TMDB API key**, choose **Set or replace key**, enter the key and save. **Leave unchanged**
preserves it when editing other settings. Choose **Remove key** to disable
lookups. Without a key this plugin makes no TMDB requests and returns no
images. Other enabled Jellyfin providers remain available.

The page follows Jellyfin Web in English or Dutch. Other locales fall back to English. **Test saved key** makes one request to TMDB authentication, regardless of unsaved input. No periodic probes. Wait at least 15 seconds between tests and respect rate limits. A successful test indicates authentication at that instant. **Refresh counters** reads only local state.

Each logical API request covers one endpoint lookup and up to two HTTP attempts. Retries count only additional attempts. Failures count unsuccessful logical requests including cancellation after starting. HTTP 429 counts each response. Manual tests are included, image downloads and other providers are excluded. The last success covers all requests. The last manual result belongs to the current key. These aggregates reset on server restart. No activity history is stored.

**Restore image defaults** asks for confirmation, discards pending key edits, and changes only the form. Review and save to apply the defaults. Reopen without saving to discard. No library setting changes, image deletion or refresh occurs.

| Field                            | Default | Notes                                                                          |
| -------------------------------- | :-----: | ------------------------------------------------------------------------------ |
| `PreferredLanguageOverride`      | empty   | Empty = each library's language (a regional value like `pt-BR` auto-expands to `pt-br,pt`). Or an ordered list e.g. `pt-br,pt,pt-pt`. |
| `FallbackLanguage`               |  `en`   | Comma-separated fallback list, e.g. `en` or `en,fr`. Leave empty to disable fallback.                        |
| `IncludeOriginalLanguage`        | `false` | Add the title's original language as an extra bucket (e.g. Japanese for anime). |
| `OriginalLanguageLast`           | `true`  | Original-language bucket goes after the fallback (dead-last) so international names win; off = between preferred and fallback. Only applies when `IncludeOriginalLanguage` is on. |
| `OnlyOriginalLanguageForPosters` | `false` | Restrict labelled posters to the original language. Unknown original gives no poster. Neutral policy stays separate. |
| `IncludeNoLanguageForPosters`    | `false` | Allow textless posters as last resort.                                         |
| `IncludeNoLanguageForBackdrops`  | `true`  | Backdrops are usually language-agnostic anyway.                                |
| `IncludeNoLanguageForLogos`      | `true`  | Most studio logos are designed without text.                                   |
| `IncludeNoLanguageForThumbs`     | `false` | Thumbs are TMDB backdrops with the title in them (the built-in provider's split). On = a textless backdrop fills in, dead-last, when there is no titled one. |
| `PreferNoLanguageForPosters`     | `false` | Rank textless posters above titled art. Needs `IncludeNoLanguageForPosters`.   |
| `PreferNoLanguageForBackdrops`   | `false` | Rank textless backdrops first (clean, no burned-in title). Needs `IncludeNoLanguageForBackdrops`. |
| `PreferNoLanguageForLogos`       | `false` | Rank textless logos first. Needs `IncludeNoLanguageForLogos`.                  |
| `SortByVotes`                    | `true`  | Sort by `vote_count` (TMDB UI behavior). Off = sort by `vote_average`.         |
| `MinimumVoteCount`               |   `0`   | Drops images with fewer votes. `0` = keep everything (recommended).            |
| `MatchEpisodeImagesByTitle`      | `false` | Episode images by title-lookup, not by (S,E) position. Fixes alternative-order shows. |
| `PosterImageSize`                | `original` | TMDB poster size: w92, w154, w185, w342, w500, w780, original.            |
| `BackdropImageSize`              | `original` | TMDB backdrop size: w300, w780, w1280, original. Also used for thumbs.   |
| `LogoImageSize`                  | `original` | TMDB logo size: w45, w92, w154, w185, w300, w500, original.               |
| `StillImageSize`                 | `original` | TMDB episode still size: w92, w185, w300, original.                       |
| `TmdbApiKey`                     | empty   | Your own TMDB API key is required for lookups. |

The bucket order is preferred, fallback, then original (opt-in, dead-last by
default, see `OriginalLanguageLast`), then textless (opt-in per type, or moved
to the very top instead when `PreferNoLanguageFor*` is on for that type), with a
`vote_count DESC` tiebreak within each bucket. The exact order is enforced
through Jellyfin's own downstream image sort, so the picker shows synthetic
ratings rather than TMDB's and labels every image with the library language
even when it is really a regional variant or the original language (see "Note on
the image picker" below).

### Note on the image picker

To make its ordering survive Jellyfin's own downstream image sort and filter,
this plugin tags every image it returns with the library's metadata language and
encodes the bucket rank as a synthetic community rating. Two visible
consequences, both by design and not bugs:

- In the *Edit Images* dialog, images are labelled with the library language
  (and show synthetic ratings) even when the artwork is really English,
  textless, or another language. Changing the library's preferred download
  language changes those labels accordingly.
- The dialog’s **"All languages"** toggle does not change this plugin’s ranked results, because every
  image already carries the library-language tag its filter keys on.

This is the deliberate trade-off that guarantees the exact bucket order you
configured. If you would rather see real per-image language tags and give up the
ordering guarantee, use Jellyfin's built-in TMDB image provider instead.

## Why

### Posters / backdrops / logos

Jellyfin's built-in TMDB provider respects the library language for
language-matched images, but when no match exists it prefers **textless**
(no-language-tag) ones over the English fallback,
[jellyfin/jellyfin#9878](https://github.com/jellyfin/jellyfin/issues/9878).
Textless posters on TMDB are often awkwardly chosen: cropped stills, alternate
art, foreign-market exports without text. The result is a library that looks
visually inconsistent.

This plugin enforces a clean cascade:

1. Images in the library's language
2. English fallback (configurable)
3. Textless, only if you opt in per image type (useful for logos, off by
   default for posters)

Within a language, vote count wins by default. When disabled, the plugin encodes average rating in the score and Jellyfin uses votes to break ties.

**Regional variants.** TMDB tags some posters by region (`pt-BR` vs `pt-PT`)
but only exposes the region through its image-language *filter*, not the
response. The plugin therefore issues one TMDB call per regional code in your
cascade and merges by image, so a Brazilian library gets the `pt-br` poster
rather than the `pt` (Portugal) one. Plain 2-letter cascades keep the original
single-call behaviour.

### Episode images for shows with alternative orderings

If you watch *Bluey* in Disney+ order, *Star Trek* in chronological order, or
*Doctor Who Classic* in DVD order, your library's (Season, Episode) numbering
won't line up with TMDB's. The built-in TMDB image provider asks for "S2E5"
literally and pulls the still that *TMDB* has at that position, which is the
wrong episode entirely. TMDB's own `episode_groups` API exists in theory but
is community-edited and frequently inaccurate.

Title matching is off by default. Existing explicit settings are preserved.
If enabled, it fetches show details and one response per regular season
(excluding specials). The first matching title wins even when episode numbers
differ. Translated or duplicate titles can lead to missing or incorrect stills.
The plugin caches normalized titles and still paths in RAM for up to 24 hours
per entry. Reads do not renew the deadline. Each credential has room for 64
show/language pairs. The oldest goes first. Empty indexes, detected partial
season lookups and indexes over 4,096 titles or 262,144 combined title/path
characters are skipped. Available matches still work for that request.
Changing or removing the key isolates old entries. Parallel first requests
can duplicate work. Long shows may exceed the lookup budget.

Title normalisation handles the most common variations (case, leading
articles in German and English, punctuation, whitespace). Combined episode
titles ("A / B", common in altdvd-style libraries where one entry covers
two TMDB single-sketch episodes) are split on `/` and each half is tried;
the first half's still is returned for the combined entry. If no candidate
matches at all the plugin returns nothing and the built-in provider takes
over, no regression.

## Network and privacy

- Each language list accepts up to 16 distinct language codes, including
  regional variants. The provider skips invalid entries in older XML settings. Lists over 512 characters
  are ignored at lookup time. The settings editor rejects invalid input before saving. Unsupported sizes fall back to `original` for that image type.
- The API has a shared 30-second budget per provider lookup, 15 seconds per
  HTTP attempt. One retry is possible for 408, 429, 500, 502, 503 and 504.
  A valid Retry-After (seconds or HTTP date) must fit within the budget.
  Transport timeouts do not retry. Other items have separate budgets.
- The plugin only downloads artwork from `https://image.tmdb.org/t/p/`.
  It rejects redirects, caps connections at four per host, buffers at most
  32 MiB per response, and uses a
  separate 15-second timeout per download. Jellyfin can also fetch image
  URLs independently, outside these plugin controls.
- TMDB receives item IDs, languages and the API key over HTTPS. The masked
  key is stored unencrypted in XML and backups. From 1.2.0 admin responses exclude the key.
  Restrict access to both and avoid verbose HTTP tracing. Plugin logs omit exception
  details, titles, IDs, paths and URLs. Host and proxy logs are separate.

## Local builds

`./build.sh` (default net10.0) or `TFM=net8.0 ./build.sh` creates a fresh
`out/<target>.<suffix>/package/` folder. There is no install mode.
See [offline tests and dependency locking](tests/README.md).

## Support the original developer

If this plugin saves you time and you'd like to say thanks, there's a [Ko-fi](https://ko-fi.com/superuser404).

<a href="https://ko-fi.com/superuser404"><img src="https://img.shields.io/badge/Ko--fi-Support-FF5E5B?logo=kofi&logoColor=white"></a>

## License

GPL-3.0 (the plugin links against Jellyfin's GPL assemblies).

Forked from [superuser404notfound/jellyfin-plugin-language-aware-images](https://github.com/superuser404notfound/jellyfin-plugin-language-aware-images).
ArneL25 fork changes (2026-12-29 and 2026-12-30) cover plugin identity, configuration,
network handling, privacy, tests, builds and distribution. Both ZIPs include
[GPL-3.0](LICENSE), [credits and changes](NOTICE.txt) and the complete
[MIT notice](LICENSE.TMDbLib.txt) for the bundled [TMDbLib 3.0.0](https://github.com/jellyfin/TMDbLib/blob/7abd4c8e02ae3bba09c9f7a329b99c0f22978cb6/LICENSE.txt)
(Copyright (c) 2016 Michael Bisbjerg). Jellyfin supplies its own assemblies
and Newtonsoft.Json at runtime. Keep the corresponding source, lockfiles
and build scripts accessible at the commit linked from each release.

## Release verification

Download both ZIPs and `SHA256SUMS` from the same release. In that directory
run `sha256sum -c SHA256SUMS` (macOS: `shasum -a 256 -c SHA256SUMS`).
Both files must pass. These checks detect changed bytes and do not authenticate
the publisher. For the catalog, compute the separate MD5 of each verified
download using `md5sum` (macOS: `md5`). Use the matching ZIP's MD5 in its
Jellyfin `checksum` field. Never use a local rebuild for catalog checksums.

## TMDB credits and release prerequisites

This application uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.

Before distribution, verify the [API terms](https://www.themoviedb.org/api-terms-of-use),
[key registration](https://developer.themoviedb.org/docs/getting-started),
[attribution requirements](https://developer.themoviedb.org/docs/faq) and
[approved logo](https://www.themoviedb.org/about/logos-attribution).

This free, open-source plugin grants no sublicense to TMDB content or API
access. Each user needs their own valid TMDB API key. Commercial API use
requires separate permission from TMDB. Requests identify the plugin and
binary version in the User-Agent.

If your API license ends, stop API use and comply with the applicable deletion
obligations. Removing the plugin or key does not erase TMDB images or metadata
stored by Jellyfin. Review those copies and backups separately. The plugin
does not control Jellyfin storage or automatically delete content.

The plugin passes through image bytes unchanged. It sets local language
labels and ranking scores in Jellyfin to guide image selection. These values
can differ from TMDB's language and rating. How the restrictions on derivative
works and the six-month caching limit apply to these fields and Jellyfin's
own stored copies remains a legal question.

The Credits section embeds the [supplied TMDB logo](https://www.themoviedb.org/assets/v4/logos/v2/blue_square_1-5bdc75aaebeb75dc7ae79426ddd9be3b2be1e342510f8202baf6bffa71d7f5c4.svg) locally. See the [maintainer’s attribution review](docs/REVIEW.md#tmdb-attribution-decision-for-v120) and [NOTICE](NOTICE.txt) for the separate logo terms.

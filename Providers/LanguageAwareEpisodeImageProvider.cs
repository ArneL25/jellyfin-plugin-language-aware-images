using System.Runtime.CompilerServices;
using System.Text;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;
using TMDbLib.Objects.TvShows;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

// Episode-level image provider that looks up TMDB stills by episode TITLE
// rather than by (Season, Episode) index. Sidesteps the mess of alternative
// orderings (Disney+, DVD, Production, regional) where TVDB and TMDB
// disagree on which episode lives at which position.
//
// The provider always returns the title-matched still when it finds one,
// tagged with the preferred language so it wins Jellyfin's downstream sort
// (OrderByLanguageDescending) over the built-in provider's positional still.
// For in-sync libraries the still happens to be the same image the built-in
// would have returned, just with a proper language tag so our entry ranks
// at the top of the image picker.
//
// One show call plus one per regular season and language. Only complete
// lookups are eligible for the bounded in-memory cache.
public class LanguageAwareEpisodeImageProvider : LanguageAwareImageProviderBase, IRemoteImageProvider
{
    // Weak ownership lets old caches expire without retaining removed credentials.
    private static readonly ConditionalWeakTable<TmdbCredential, EpisodeTitleCache> ShowCaches = new();

    public LanguageAwareEpisodeImageProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<LanguageAwareEpisodeImageProvider> logger)
        : base(httpClientFactory, logger)
    {
    }

    public bool Supports(BaseItem item) => item is Episode;

    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => new[] { ImageType.Primary };

    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Config.MatchEpisodeImagesByTitle || GetClient() is not { } client)
        {
            return Array.Empty<RemoteImageInfo>();
        }

        if (item is not Episode episode || string.IsNullOrWhiteSpace(episode.Name))
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var seriesTmdbIdRaw = GetSeriesTmdbId(episode);
        if (!int.TryParse(seriesTmdbIdRaw, out var showId))
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var preferred = GetPreferredLanguages(item);
        var preferredLanguage = preferred.Count > 0 ? preferred[0] : string.Empty;
        var apiLanguageRaw = string.IsNullOrEmpty(preferredLanguage)
            ? (GetFallbackLanguages().FirstOrDefault() ?? string.Empty)
            : preferredLanguage;
        var apiLanguage = LanguageMatching.ToTmdbLanguage(apiLanguageRaw);

        if (!client.IsCurrent)
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var data = await GetOrBuildShowData(client, showId, apiLanguage, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!client.IsCurrent)
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var localNormalised = NormaliseTitle(episode.Name);

        // Look up the still by title. Build a list of candidate titles, the
        // full title first and then each "/"-separated component, to cover
        // combined-episode shows like SpongeBob altdvd where one library
        // entry "Hey, dein Schuh ist offen / Der Stellvertreter" maps to two
        // separate TMDB single-sketch episodes; the first half is canonical
        // enough that its still works for the combined episode.
        var candidates = BuildTitleCandidates(episode.Name, localNormalised);

        string? stillPath = null;
        foreach (var candidate in candidates)
        {
            if (data.TryGetValue(candidate, out var found))
            {
                stillPath = found;
                break;
            }
        }

        if (stillPath is null)
        {
            Logger.LogDebug("LanguageAwareImages: no episode title match.");
            return Array.Empty<RemoteImageInfo>();
        }

        // Tag the still with the library's metadata language so it survives
        // Jellyfin's downstream language filter (which allows {empty,
        // library-language, "en"}) AND ranks above the built-in provider's
        // wrong-position still in OrderByLanguageDescending. Episode stills are
        // language-agnostic images on TMDB; we only set Language here for
        // Jellyfin's pipeline arithmetic. Falls back to the configured fallback
        // language only when the library has no metadata language at all.
        var libraryTag = GetLibraryLanguageTag(item);
        var imageLanguage = !string.IsNullOrEmpty(libraryTag)
            ? libraryTag
            : (GetFallbackLanguages().FirstOrDefault());

        Logger.LogDebug("LanguageAwareImages: episode title matched.");

        return new[]
        {
            new RemoteImageInfo
            {
                ProviderName = Name,
                Type = ImageType.Primary,
                Url = BuildStillUrl(stillPath),
                Language = imageLanguage
            }
        };
    }

    internal virtual string? GetSeriesTmdbId(Episode episode) => episode.Series?.GetProviderId(MetadataProvider.Tmdb);

    private async Task<IReadOnlyDictionary<string, string>> GetOrBuildShowData(
        TmdbRequests client, int showId, string language, CancellationToken cancellationToken)
    {
        var cache = ShowCaches.GetValue(client.Credential, static _ => new EpisodeTitleCache(TimeProvider.System));
        var cacheKey = $"{showId}-{language}";
        if (cache.Get(cacheKey) is { } cached)
        {
            return cached;
        }

        var show = await client.GetAsync<TvShow>($"tv/{showId}", cancellationToken, language)
            .ConfigureAwait(false);

        var titleToStill = new Dictionary<string, string>(StringComparer.Ordinal);

        if (show?.Seasons is null)
        {
            return titleToStill;
        }

        // One API call per season (S0/specials excluded, they rarely have
        // alt-order issues and would just inflate the call count).
        var complete = true;
        foreach (var seasonInfo in show.Seasons.Where(s => s.SeasonNumber > 0))
        {
            var season = await client.GetAsync<TvSeason>(
                $"tv/{showId}/season/{seasonInfo.SeasonNumber}", cancellationToken, language)
                .ConfigureAwait(false);

            if (season?.Episodes is not { Count: > 0 })
            {
                complete = false;
                continue;
            }

            foreach (var ep in season.Episodes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(ep.Name) || string.IsNullOrWhiteSpace(ep.StillPath)
                    || !IsImageUrl(BuildStillUrl(ep.StillPath)))
                {
                    continue;
                }

                var key = NormaliseTitle(ep.Name);

                // First match wins, duplicate titles within a show are rare
                // (recap/clip episodes mostly), and the first occurrence is
                // usually the canonical one.
                titleToStill.TryAdd(key, ep.StillPath);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (complete && client.IsCurrent && !client.Incomplete)
        {
            cache.Store(cacheKey, titleToStill);
        }

        return titleToStill;
    }

    // Builds an ordered list of normalised titles to try against the TMDB
    // titleToStill dictionary. Order is significant: first match wins.
    //
    // 1. The full normalised title, in case the show legitimately has a "/"
    //    in a single episode's title.
    // 2. Each "/"-separated component, normalised. Covers combined-episode
    //    libraries (TVDB altdvd combined like "A / B", TMDB has A and B as
    //    separate single-sketch episodes), where the still for the first
    //    sketch is a reasonable image for the combined entry.
    //
    // Returns distinct entries only, in insertion order.
    private static IReadOnlyList<string> BuildTitleCandidates(string rawTitle, string normalisedFullTitle)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();

        void Add(string s)
        {
            if (!string.IsNullOrEmpty(s) && seen.Add(s))
            {
                ordered.Add(s);
            }
        }

        Add(normalisedFullTitle);

        if (rawTitle.Contains('/'))
        {
            foreach (var part in rawTitle.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                Add(NormaliseTitle(part));
            }
        }

        return ordered;
    }

    // Normalises titles for fuzzy-ish matching across providers:
    //   "Das Omelette" / "Omelette" / "OMELETTE!" → "omelette"
    // Strips a leading article (DE/EN), lowercases, drops whitespace and
    // punctuation. Survives most legitimate title variations between TVDB
    // and TMDB without resorting to full Levenshtein.
    private static readonly string[] LeadingArticles =
        { "der ", "die ", "das ", "den ", "dem ", "ein ", "eine ", "the ", "a ", "an " };

    private static string NormaliseTitle(string title)
    {
        var t = title.Trim().ToLowerInvariant();

        foreach (var prefix in LeadingArticles)
        {
            if (t.StartsWith(prefix, StringComparison.Ordinal))
            {
                t = t[prefix.Length..];
                break;
            }
        }

        var sb = new StringBuilder(t.Length);
        foreach (var c in t)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}

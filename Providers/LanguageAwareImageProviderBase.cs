using System.Text.RegularExpressions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;
using TMDbLib.Objects.General;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

public abstract class LanguageAwareImageProviderBase : IHasOrder
{
    // Public, well-known key that ships in Jellyfin's own source
    // (MediaBrowser.Providers/Plugins/Tmdb/TmdbUtils.cs). Used as a fallback
    // when the user hasn't provided their own.
    protected const string DefaultJellyfinTmdbKey = "4219e299c89411838049ab0dab19ebd5";

    private const string TmdbImageHost = "https://image.tmdb.org/t/p/";

    protected static bool IsImageUrl(string? url) =>
        url is { Length: <= 512 } && Regex.IsMatch(url,
            @"\Ahttps://image[.]tmdb[.]org/t/p/(original|w(45|92|154|185|300|342|500|780|1280))/[A-Za-z0-9_-]+([.][A-Za-z0-9]+)?\z");

    protected string BuildImageUrl(ImageType type, string? filePath)
    {
        var size = type switch
        {
            ImageType.Primary when Config.PosterImageSize is "w92" or "w154" or "w185" or "w342" or "w500" or "w780"
                => Config.PosterImageSize,
            ImageType.Backdrop or ImageType.Thumb when Config.BackdropImageSize is "w300" or "w780" or "w1280"
                => Config.BackdropImageSize,
            ImageType.Logo when Config.LogoImageSize is "w45" or "w92" or "w154" or "w185" or "w300" or "w500"
                => Config.LogoImageSize,
            _ => "original"
        };

        return TmdbImageHost + size + filePath;
    }

    protected string BuildStillUrl(string filePath)
    {
        var size = Config.StillImageSize;
        return TmdbImageHost + (size is "w92" or "w185" or "w300" ? size : "original") + filePath;
    }

    protected readonly ILogger Logger;
    internal virtual HttpClient Transport => TmdbRequests.Shared;

    protected LanguageAwareImageProviderBase(IHttpClientFactory httpClientFactory, ILogger logger)
    {
        // Keep the existing provider constructors. Jellyfin’s default client follows redirects.
        Logger = logger;
    }

    public string Name => "Language-Aware TMDB Images";

    // Lower than Jellyfin's bundled TmdbXxxImageProvider (Order = 0),
    // so this provider's results appear first.
    public int Order => -1;

    protected virtual Configuration.PluginConfiguration Config =>
        Plugin.Instance!.Configuration;

    private protected TmdbRequests GetClient() =>
        new(Transport, string.IsNullOrWhiteSpace(Config.TmdbApiKey) ? DefaultJellyfinTmdbKey : Config.TmdbApiKey, Logger);

    // Ordered preferred-language cascade for an item:
    // 1. If PreferredLanguageOverride is set, parse it as a comma list.
    // 2. Otherwise auto-expand the item's library language (pt-BR -> [pt-br, pt]).
    protected List<string> GetPreferredLanguages(BaseItem item)
    {
        var overrideList = LanguageMatching.ParseList(Config.PreferredLanguageOverride);
        return overrideList.Count > 0
            ? overrideList
            : LanguageMatching.ExpandLibraryLanguage(item.GetPreferredMetadataLanguage());
    }

    protected List<string> GetFallbackLanguages()
        => LanguageMatching.ParseList(Config.FallbackLanguage);

    // The library's metadata language, the ONLY tag Jellyfin's downstream filter
    // accepts besides {empty, "en"}: GetImages keeps images whose Language is
    // empty, == GetPreferredMetadataLanguage(), or "en", then sorts by that same
    // language. We tag every image we want to keep with this so it survives the
    // filter and lands in the top language-score tier, regardless of any
    // PreferredLanguageOverride (the override only drives which TMDB images we
    // *request*, never what Jellyfin filters by). Empty when the library has no
    // metadata language, in which case Jellyfin skips the filter entirely.
    protected static string GetLibraryLanguageTag(BaseItem item)
        => NormaliseLanguage(item.GetPreferredMetadataLanguage());

    protected static string NormaliseLanguage(string? lang) => LanguageMatching.Normalise(lang);

    protected bool IsTextlessAllowedFor(ImageType type) => type switch
    {
        ImageType.Primary => Config.IncludeNoLanguageForPosters,
        ImageType.Backdrop => Config.IncludeNoLanguageForBackdrops,
        ImageType.Logo => Config.IncludeNoLanguageForLogos,
        ImageType.Thumb => Config.IncludeNoLanguageForThumbs,
        _ => false
    };

    protected bool IsTextlessPreferredFor(ImageType type) => type switch
    {
        ImageType.Primary => Config.PreferNoLanguageForPosters,
        ImageType.Backdrop => Config.PreferNoLanguageForBackdrops,
        ImageType.Logo => Config.PreferNoLanguageForLogos,
        _ => false
    };

    protected bool AnyTextlessAllowed() =>
        Config.IncludeNoLanguageForPosters
        || Config.IncludeNoLanguageForBackdrops
        || Config.IncludeNoLanguageForLogos
        || Config.IncludeNoLanguageForThumbs;

    // True if any feature requires us to fetch the title's original_language
    // from TMDB. OnlyOriginalLanguageForPosters implies it.
    protected bool NeedsOriginalLanguage() =>
        Config.IncludeOriginalLanguage || Config.OnlyOriginalLanguageForPosters;

    // Posters/backdrops/logos from one images call. Season calls leave
    // Backdrops/Logos null.
    protected readonly record struct MultiImages(
        IReadOnlyList<ImageData>? Posters,
        IReadOnlyList<ImageData>? Backdrops,
        IReadOnlyList<ImageData>? Logos);

    private static IReadOnlyList<ImageData>? SelectType(MultiImages images, ImageType type) => type switch
    {
        ImageType.Primary => images.Posters,
        ImageType.Backdrop => images.Backdrops,
        ImageType.Logo => images.Logos,
        ImageType.Thumb => images.Backdrops,
        _ => null
    };

    // Drives the include_image_language calls (one collective call for simple
    // codes + null, plus one per regional code) and returns ranked, tagged
    // RemoteImageInfos for each requested image type.
    protected async Task<List<RemoteImageInfo>> FetchRankMapAsync(
        BaseItem item,
        ImageType[] types,
        string originalLanguage,
        Func<string, CancellationToken, Task<MultiImages>> fetch,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var preferred = GetPreferredLanguages(item);
        var fallback = GetFallbackLanguages();
        var tag = GetLibraryLanguageTag(item);
        var minVotes = Math.Max(0, Config.MinimumVoteCount);

        var normalBuckets = LanguageMatching.BuildOrderedBuckets(
            preferred, originalLanguage, Config.IncludeOriginalLanguage,
            Config.OriginalLanguageLast, fallback);

        // Per-type bucket lists. Posters honour the strict original-only mode.
        List<string> BucketsForType(ImageType type)
        {
            if (type == ImageType.Primary && Config.OnlyOriginalLanguageForPosters)
            {
                var orig = LanguageMatching.ValidCode(originalLanguage);
                return string.IsNullOrEmpty(orig) ? new List<string>() : new List<string> { orig };
            }

            return normalBuckets;
        }

        // Union of every code any type needs -> drives which calls we make.
        var allCodes = new List<string>();
        foreach (var type in types)
        {
            foreach (var c in BucketsForType(type))
            {
                if (!allCodes.Contains(c))
                {
                    allCodes.Add(c);
                }
            }
        }

        if (allCodes.Count == 0)
        {
            return new List<RemoteImageInfo>();
        }

        var simpleCodes = allCodes.Where(c => !LanguageMatching.IsRegional(c)).ToList();
        var regionalCodes = allCodes.Where(LanguageMatching.IsRegional).ToList();
        var anyTextless = AnyTextlessAllowed();

        var calls = new List<(string Code, MultiImages Images)>();

        // Collective call: simple codes + textless. Skip if nothing simple and no
        // textless wanted.
        var collectiveParts = new List<string>(simpleCodes);
        if (anyTextless)
        {
            collectiveParts.Add("null");
        }

        if (collectiveParts.Count > 0)
        {
            var images = await fetch(string.Join(",", collectiveParts), cancellationToken).ConfigureAwait(false);
            calls.Add((string.Empty, images));
        }

        // One call per regional code (sent in canonical pt-BR form).
        foreach (var rc in regionalCodes)
        {
            var images = await fetch(LanguageMatching.ToTmdbLanguage(rc), cancellationToken).ConfigureAwait(false);
            calls.Add((rc, images));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new List<RemoteImageInfo>();
        foreach (var type in types)
        {
            var buckets = BucketsForType(type);
            if (buckets.Count == 0)
            {
                continue;
            }

            int textlessRank;
            if (!IsTextlessAllowedFor(type))
            {
                textlessRank = int.MaxValue; // excluded for this type
            }
            else if (IsTextlessPreferredFor(type))
            {
                textlessRank = -1; // above every language bucket
            }
            else
            {
                textlessRank = buckets.Count; // dead-last (current behaviour)
            }
            var typeCalls = calls.Select(c => (c.Code, SelectType(c.Images, type)));
            var ranked = LanguageMatching.MergeAndRank(typeCalls, buckets, textlessRank, minVotes);

            foreach (var r in ranked)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = BuildRemoteImageInfo(type, r, tag, buckets.Count);
                if (IsImageUrl(image.Url))
                {
                    result.Add(image);
                }
            }
        }

        Logger.LogDebug("LanguageAwareImages: {Count} image candidates.", result.Count);
        return result;
    }

    // Maps a ranked image to a RemoteImageInfo, encoding our bucket order so it
    // survives Jellyfin's downstream re-sort. Jellyfin's OrderByLanguageDescending
    // sorts by language-score, THEN CommunityRating, THEN VoteCount, and its
    // GetImages filter drops anything not tagged {empty, library-language, "en"}.
    //
    // So we tag every image with the library language (top tier, passes the
    // filter) and bake the bucket rank into CommunityRating: a lower rank maps to
    // a higher value, so rank 0 sorts above rank 1 above ... regardless of vote
    // counts. Within a rank the value is identical, leaving Jellyfin's VoteCount
    // tiebreak to order by popularity (SortByVotes on). With SortByVotes off we
    // add a vote_average term so the within-bucket order is by rating instead.
    //
    // That term has to survive Jellyfin 12, which sorts on
    // Math.Round(CommunityRating, 1) rather than the raw value, so anything finer
    // than 0.1 is erased there. Scaling vote_average (0..10) by 1/10 puts it on
    // exactly that grid: ten distinct within-bucket tiers on 12, full precision on
    // 10.10, which does not round. The clamp to 9.4 caps the term at 0.94, which
    // rounds to at most 0.9 and so stays strictly inside the bucket. Buckets are a
    // whole 1.0 apart, so the term can never promote an image past its bucket.
    //
    // Cost: the picker shows these synthetic ratings instead of TMDB's, and every
    // image is labelled with the library language even when it is really a
    // regional variant or the original language. Both are accepted trade-offs for
    // exact ordering (see CLAUDE.md).
    private RemoteImageInfo BuildRemoteImageInfo(
        ImageType type,
        LanguageMatching.RankedImage ranked,
        string libraryTag,
        int maxRank)
    {
        var img = ranked.Image;

        double rating = maxRank + 1 - ranked.Rank;
        if (!Config.SortByVotes)
        {
            rating += Math.Clamp(img.VoteAverage, 0, 9.4) / 10.0;
        }

        return new RemoteImageInfo
        {
            ProviderName = Name,
            Type = type,
            Url = BuildImageUrl(type, img.FilePath),
            Width = img.Width,
            Height = img.Height,
            Language = string.IsNullOrEmpty(libraryTag) ? null : libraryTag,
            CommunityRating = rating,
            VoteCount = img.VoteCount,
            RatingType = RatingType.Score
        };
    }

    public async Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsImageUrl(url))
        {
            throw new HttpRequestException("Invalid TMDB image destination.");
        }

        try
        {
            var response = await Transport.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                response.Dispose();
                throw new HttpRequestException("Image redirect rejected.");
            }

            return response;
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new HttpRequestException("TMDB image download failed.");
        }
    }
}

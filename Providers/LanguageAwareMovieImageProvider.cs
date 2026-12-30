using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;
using TmdbMovie = TMDbLib.Objects.Movies.Movie;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

public class LanguageAwareMovieImageProvider : LanguageAwareImageProviderBase, IRemoteImageProvider
{
    public LanguageAwareMovieImageProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<LanguageAwareMovieImageProvider> logger)
        : base(httpClientFactory, logger)
    {
    }

    public bool Supports(BaseItem item) => item is Movie;

    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => new[]
    {
        ImageType.Primary,
        ImageType.Backdrop,
        ImageType.Logo,
        ImageType.Thumb
    };

    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var client = GetClient();
        if (client is null)
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var tmdbIdRaw = item.GetProviderId(MetadataProvider.Tmdb);
        if (!int.TryParse(tmdbIdRaw, out var tmdbId))
        {
            return Array.Empty<RemoteImageInfo>();
        }

        var preferred = GetPreferredLanguages(item);
        var apiLanguage = LanguageMatching.ToTmdbLanguage(
            preferred.Count > 0 ? preferred[0] : (GetFallbackLanguages().FirstOrDefault() ?? string.Empty));

        var endpoint = $"movie/{tmdbId}";

        var originalLanguage = string.Empty;
        if (NeedsOriginalLanguage())
        {
            var movie = await client.GetAsync<TmdbMovie>(endpoint, cancellationToken)
                .ConfigureAwait(false);
            originalLanguage = NormaliseLanguage(movie?.OriginalLanguage);
        }

        var results = await FetchRankMapAsync(
            item,
            new[] { ImageType.Primary, ImageType.Backdrop, ImageType.Logo, ImageType.Thumb },
            originalLanguage,
            async (include, ct) =>
            {
                var images = await client.GetAsync<TMDbLib.Objects.General.Images>(
                    $"{endpoint}/images", ct, apiLanguage, include)
                    .ConfigureAwait(false);
                return new MultiImages(images?.Posters, images?.Backdrops, images?.Logos);
            },
            cancellationToken).ConfigureAwait(false);
        return client.IsCurrent ? results : Array.Empty<RemoteImageInfo>();
    }
}

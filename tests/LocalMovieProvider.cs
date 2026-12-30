using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using TMDbLib.Objects.General;

namespace LanguageAwareImages.Tests;

// Exercise the real provider pipeline with per-test settings and in-memory TMDB data.
internal sealed class LocalMovieProvider : LanguageAwareMovieImageProvider
{
    private readonly HttpClient? _transport;
    internal override HttpClient Transport => _transport ?? throw new InvalidOperationException("No HTTP fixture");

    public LocalMovieProvider(HttpClient? transport = null, PluginConfiguration? settings = null)
        : base(new NoHttp(), NullLogger<LanguageAwareMovieImageProvider>.Instance)
    {
        _transport = transport;
        if (settings != null) Settings = settings;
    }

    public PluginConfiguration Settings { get; } = new()
    {
        TmdbApiKey = "fixture",
        PreferredLanguageOverride = "en",
        FallbackLanguage = "nl"
    };

    protected override PluginConfiguration Config => Settings;

    public Movie Item { get; } = new() { PreferredMetadataLanguage = "nl" };
    public List<string> Requests { get; } = new();

    public static ImageData Image(string? language, string? path, int votes = 0, double average = 0)
        => new() { Iso_639_1 = language, FilePath = path, VoteCount = votes, VoteAverage = average };

    public Task<List<RemoteImageInfo>> RankAsync(
        ImageData[] posters,
        ImageData[]? backdrops = null,
        ImageData[]? logos = null,
        string originalLanguage = "",
        IReadOnlyDictionary<string, ImageData[]>? regionalPosters = null)
    {
        return FetchRankMapAsync(Item, GetSupportedImages(Item).ToArray(), originalLanguage,
            (languages, _) =>
            {
                Requests.Add(languages);
                if (regionalPosters != null && regionalPosters.TryGetValue(languages, out var regional))
                {
                    return Task.FromResult(new MultiImages(regional, null, null));
                }

                return Task.FromResult(new MultiImages(posters, backdrops, logos));
            }, CancellationToken.None);
    }

    private sealed class NoHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("Unexpected HTTP client");
    }
}

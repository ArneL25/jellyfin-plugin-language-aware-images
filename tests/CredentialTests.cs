using System.Net;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LanguageAwareImages.Tests;

public class CredentialTests
{
    // Only classify the two synthetic credentials. Never retain or print a request URI.
    private sealed class Fixture : HttpMessageHandler
    {
        public List<string> Agents { get; } = new();
        public List<char> Calls { get; } = new();
        public Func<Task<HttpResponseMessage>>? Next { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Agents.Add(request.Headers.UserAgent.ToString());
            var uri = request.RequestUri!;
            var key = uri.Query.TrimStart('?').Split('&').SingleOrDefault(p => p.StartsWith("api_key="));
            Calls.Add(key switch { "api_key=test%2BA" => 'A', "api_key=test-B" => 'B', _ => '?' });
            if (Next is { } reply)
            {
                Next = null;
                return reply();
            }

            var json = uri.AbsolutePath switch
            {
                "/3/authentication" => """{"success":true}""",
                "/3/tv/42" => """{"seasons":[{"season_number":1}]}""",
                "/3/tv/42/season/1" => """{"episodes":[{"name":"Pilot","still_path":"/still.jpg"}]}""",
                _ => """{"posters":[{"iso_639_1":"en","file_path":"/a.jpg"}]}"""
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private sealed class SeriesProvider(PluginConfiguration settings, HttpClient http)
        : LanguageAwareSeriesImageProvider(null!, NullLogger<LanguageAwareSeriesImageProvider>.Instance)
    {
        protected override PluginConfiguration Config => settings;
        internal override HttpClient Transport => http;
    }

    private sealed class SeasonProvider(PluginConfiguration settings, HttpClient http)
        : LanguageAwareSeasonImageProvider(null!, NullLogger<LanguageAwareSeasonImageProvider>.Instance)
    {
        protected override PluginConfiguration Config => settings;
        internal override HttpClient Transport => http;
    }

    private sealed class BoxProvider(PluginConfiguration settings, HttpClient http)
        : LanguageAwareBoxSetImageProvider(null!, NullLogger<LanguageAwareBoxSetImageProvider>.Instance)
    {
        protected override PluginConfiguration Config => settings;
        internal override HttpClient Transport => http;
    }

    private sealed class EpisodeProvider(PluginConfiguration settings, HttpClient http)
        : LanguageAwareEpisodeImageProvider(null!, NullLogger<LanguageAwareEpisodeImageProvider>.Instance)
    {
        protected override PluginConfiguration Config => settings;
        internal override HttpClient Transport => http;
        internal override string GetSeriesTmdbId(Episode episode) => "42";
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t ")]
    public async Task MissingKeyStopsAllFiveProvidersAndImageDownloads(string? key)
    {
        var fixture = new Fixture();
        using var http = new HttpClient(fixture);
        var movie = new LocalMovieProvider(http);
        var settings = movie.Settings;
        settings.TmdbApiKey = key!;
        settings.MatchEpisodeImagesByTitle = true;
        movie.Item.ProviderIds["Tmdb"] = "42";
        var series = new Series();
        var box = new BoxSet();
        series.ProviderIds["Tmdb"] = box.ProviderIds["Tmdb"] = "42";
        Assert.Empty(await movie.GetImages(movie.Item, default));
        Assert.Empty(await new SeriesProvider(settings, http).GetImages(series, default));
        Assert.Empty(await new BoxProvider(settings, http).GetImages(box, default));
        Assert.Empty(await new SeasonProvider(settings, http).GetImages(new Season { IndexNumber = 1 }, default));
        Assert.Empty(await new EpisodeProvider(settings, http).GetImages(new Episode { Name = "Pilot" }, default));
        using var result = await movie.GetImageResponse("https://image.tmdb.org/t/p/original/a.jpg", default);
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Empty(fixture.Calls);
    }

    [Fact]
    public async Task EpisodeCacheDoesNotSurviveRotationOrRemoval()
    {
        var fixture = new Fixture();
        using var http = new HttpClient(fixture);
        var settings = new PluginConfiguration { MatchEpisodeImagesByTitle = true, PreferredLanguageOverride = "en" };
        var provider = new EpisodeProvider(settings, http);
        var item = new Episode { Name = "Pilot", PreferredMetadataLanguage = "nl" };
        Assert.Empty(await provider.GetImages(item, default));
        settings.TmdbApiKey = "test+A";
        Assert.Single(await provider.GetImages(item, default));
        Assert.Single(await provider.GetImages(item, default));
        Assert.Equal("AA", new string(fixture.Calls.ToArray()));
        settings.TmdbApiKey = "test-B";
        Assert.Single(await provider.GetImages(item, default));
        settings.TmdbApiKey = "";
        Assert.Empty(await provider.GetImages(item, default));
        Assert.Equal("AABB", new string(fixture.Calls.ToArray()));
        settings.TmdbApiKey = "test-B";
        Assert.Single(await provider.GetImages(item, default));
        Assert.Equal("AABBBB", new string(fixture.Calls.ToArray()));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(503)]
    public async Task RotationDuringRequestDiscardsOldResponseAndStopsRetries(int status)
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture { Next = () => pending.Task };
        using var http = new HttpClient(fixture);
        var provider = new LocalMovieProvider(http);
        provider.Item.ProviderIds["Tmdb"] = "42";
        provider.Settings.TmdbApiKey = "test+A";
        var first = provider.GetImages(provider.Item, default);
        Assert.Single(fixture.Calls);
        provider.Settings.TmdbApiKey = "test-B";
        Assert.Single(await provider.GetImages(provider.Item, default));
        pending.SetResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("""{"posters":[{"iso_639_1":"en","file_path":"/old.jpg"}]}""")
        });
        Assert.Empty(await first);
        provider.Settings.TmdbApiKey = "";
        Assert.Empty(await provider.GetImages(provider.Item, default));
        Assert.Equal("AB", new string(fixture.Calls.ToArray()));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task RejectedKeyStopsFurtherLanguages(int status)
    {
        var fixture = new Fixture { Next = () => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)) };
        using var http = new HttpClient(fixture);
        var provider = new LocalMovieProvider(http);
        provider.Item.ProviderIds["Tmdb"] = "42";
        provider.Settings.TmdbApiKey = "test-B";
        provider.Settings.PreferredLanguageOverride = "en-US,en";
        Assert.Empty(await provider.GetImages(provider.Item, default));
        Assert.Equal('B', Assert.Single(fixture.Calls));
    }

    [Fact]
    public async Task SharedTransportIdentifiesOnlyThePluginAndBinaryVersion()
    {
        var fixture = new Fixture();
        using var http = TmdbRequests.CreateClient(fixture);
        var provider = new LocalMovieProvider(http);
        provider.Item.ProviderIds["Tmdb"] = "42";
        Assert.Single(await provider.GetImages(provider.Item, default));
        using var image = await provider.GetImageResponse("https://image.tmdb.org/t/p/original/a.jpg", default);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        var key = new TmdbCredential("fixture");
        Assert.Equal("ok", await new ApiActivity().TestAsync(http, () => key, default));
        var expected = $"Language-Aware-Images-ArneL25/{typeof(TmdbRequests).Assembly.GetName().Version}";
        Assert.Equal(expected, TmdbRequests.Shared.DefaultRequestHeaders.UserAgent.ToString());
        Assert.True(fixture.Agents.Count >= 3);
        Assert.All(fixture.Agents, agent => Assert.Equal(expected, agent));
    }

    [Theory]
    [InlineData(404, "{}")]
    [InlineData(200, "{\"episodes\":null}")]
    [InlineData(200, "{\"episodes\":[]}")]
    public async Task PartialSeasonsProvideMatchesButAreNeverCached(int status, string body)
    {
        var fixture = new Fixture();
        using var http = new HttpClient(fixture);
        var settings = new PluginConfiguration
        {
            MatchEpisodeImagesByTitle = true, PreferredLanguageOverride = "en", TmdbApiKey = "test-B"
        };
        var provider = new EpisodeProvider(settings, http);
        var item = new Episode { Name = "Pilot", PreferredMetadataLanguage = "nl" };
        var responses = new Queue<(int Code, string Json)>();
        responses.Enqueue((200, """{"seasons":[{"season_number":1},{"season_number":2}]}"""));
        responses.Enqueue((200, """{"episodes":[{"name":"Pilot","still_path":"/still.jpg"}]}"""));
        responses.Enqueue((status, body));
        Task<HttpResponseMessage> Next()
        {
            var (code, json) = responses.Dequeue();
            if (responses.Count > 0) fixture.Next = Next;
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(json) });
        }

        fixture.Next = Next;
        Assert.Single(await provider.GetImages(item, default));
        Assert.Equal(3, fixture.Calls.Count);
        Assert.Single(await provider.GetImages(item, default));
        Assert.Equal(5, fixture.Calls.Count);
        Assert.Single(await provider.GetImages(item, default));
        Assert.Equal(5, fixture.Calls.Count);
    }
}

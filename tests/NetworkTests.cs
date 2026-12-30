using System.Net;
using System.Net.Http.Headers;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TMDbLib.Objects.General;
using Xunit;

namespace LanguageAwareImages.Tests;

public class NetworkTests
{
    private const string ImageUrl = "https://image.tmdb.org/t/p/w780/a.jpg";

    private sealed class Stub(Func<int, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        public List<string> Paths { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            return reply(Paths.Count, token);
        }
    }

    private static Task<HttpResponseMessage> Reply(int status, int? wait = null)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        if (wait.HasValue)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(wait.Value));
        }

        if (status == 200)
        {
            response.Content = new StringContent(
                """{"posters":[{"iso_639_1":"en","file_path":"/a.jpg"}]}""",
                System.Text.Encoding.UTF8, "application/json");
        }

        return Task.FromResult(response);
    }

    private static TmdbRequests Api(HttpClient http, ILogger? logger = null)
    {
        var credential = new TmdbCredential("private-marker");
        return new TmdbRequests(http, credential, () => credential, logger ?? NullLogger.Instance);
    }

    [Theory]
    [InlineData(200, 1)]
    [InlineData(401, 1)]
    [InlineData(403, 1)]
    [InlineData(404, 1)]
    [InlineData(408, 2)]
    [InlineData(429, 2)]
    [InlineData(500, 2)]
    [InlineData(502, 2)]
    [InlineData(503, 2)]
    [InlineData(504, 2)]
    public async Task ResponsePolicy(int status, int attempts)
    {
        var handler = new Stub((_, _) => Reply(status, 0));
        using var http = new HttpClient(handler);
        var log = new CaptureLog();
        var result = await Api(http, log).GetAsync<Images>("movie/42/images", CancellationToken.None);
        Assert.Equal(attempts, handler.Paths.Count);
        Assert.All(log.Messages, message =>
        {
            Assert.DoesNotContain("private-marker", message);
            Assert.DoesNotContain("api_key", message);
        });
        if (status == 200)
        {
            Assert.Equal("/a.jpg", Assert.Single(result!.Posters!).FilePath);
        }
        else
        {
            Assert.Null(result);
        }
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task OneRetryCanRecover(int status)
    {
        var handler = new Stub((n, _) => n == 1 ? Reply(status, 0) : Reply(200));
        using var http = new HttpClient(handler);
        Assert.NotNull(await Api(http).GetAsync<Images>("movie/42/images", CancellationToken.None));
        Assert.Equal(2, handler.Paths.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryAfterBeyondBudgetStopsThisLookup(bool asDate)
    {
        var handler = new Stub(async (_, _) =>
        {
            var response = await Reply(429, 120);
            if (asDate)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(2));
            }

            return response;
        });
        using var http = new HttpClient(handler);
        var api = Api(http);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        Assert.Null(await api.GetAsync<Images>("movie/42/images", safety.Token));
        Assert.Null(await api.GetAsync<Images>("movie/42/images", safety.Token));
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task CancellationInterruptsRetryWait()
    {
        var handler = new Stub((_, _) => Reply(429, 10));
        using var http = new HttpClient(handler);
        using var caller = new CancellationTokenSource();
        var pending = Api(http).GetAsync<Images>("movie/42/images", caller.Token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task AlreadyCancelledDoesNotSend()
    {
        var handler = new Stub((_, _) => Reply(200));
        using var http = new HttpClient(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Api(http).GetAsync<Images>("movie/42/images", new CancellationToken(true)));
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task TransportTimeoutIsNotRetried()
    {
        var handler = new Stub(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return await Reply(200);
        });
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(100) };
        var api = Api(http);
        Assert.Null(await api.GetAsync<Images>("movie/42/images", CancellationToken.None));
        Assert.True(api.Incomplete);
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task FailedRegionalRequestPreservesCollectivePoster()
    {
        var handler = new Stub((n, _) => n == 1 ? Reply(200) : Reply(503, 0));
        using var http = new HttpClient(handler);
        var provider = new LocalMovieProvider(http);
        provider.Settings.TmdbApiKey = "fixture";
        provider.Settings.PreferredLanguageOverride = "en-US,en";
        provider.Item.ProviderIds["Tmdb"] = "42";
        var images = await provider.GetImages(provider.Item, CancellationToken.None);
        Assert.EndsWith("/a.jpg", Assert.Single(images).Url);
        Assert.Equal(3, handler.Paths.Count);
        Assert.All(handler.Paths, path => Assert.Equal("/3/movie/42/images", path));
    }

    [Theory]
    [InlineData("http://image.tmdb.org/t/p/original/a.jpg")]
    [InlineData("https://image.tmdb.org.invalid/t/p/original/a.jpg")]
    [InlineData("https://image.tmdb.org@other.invalid/t/p/original/a.jpg")]
    [InlineData("https://image.tmdb.org:444/t/p/original/a.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/%2e%2e/a.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/a.jpg?x=1")]
    public async Task InvalidImageUrlNeverReachesTransport(string url)
    {
        var handler = new Stub((_, _) => Reply(200));
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new LocalMovieProvider(http).GetImageResponse(url, CancellationToken.None));
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task ValidImageIsRequestedOnce()
    {
        var handler = new Stub((_, _) => Reply(200));
        using var http = new HttpClient(handler);
        using var response = await new LocalMovieProvider(http).GetImageResponse(ImageUrl, CancellationToken.None);
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("/t/p/w780/a.jpg", Assert.Single(handler.Paths));
    }

    [Fact]
    public async Task MalformedRetryAfterCannotCauseAnEarlyRetry()
    {
        var handler = new Stub(async (_, _) =>
        {
            var response = await Reply(429);
            response.Headers.TryAddWithoutValidation("Retry-After", "invalid");
            return response;
        });
        using var http = new HttpClient(handler);
        Assert.Null(await Api(http).GetAsync<Images>("movie/42/images", CancellationToken.None));
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task RedirectsAreDisabledAndResponsesRejected()
    {
        using var productionHandler = TmdbRequests.CreateHandler();
        Assert.False(productionHandler.AllowAutoRedirect);
        Assert.Equal(4, productionHandler.MaxConnectionsPerServer);
        Assert.Equal(TimeSpan.FromSeconds(15), TmdbRequests.Shared.Timeout);
        Assert.Equal(32L * 1024 * 1024, TmdbRequests.Shared.MaxResponseContentBufferSize);
        var handler = new Stub(async (_, _) =>
        {
            var response = await Reply(302);
            response.Headers.Location = new Uri("https://other.invalid/");
            return response;
        });
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new LocalMovieProvider(http).GetImageResponse(ImageUrl, CancellationToken.None));
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task ExceptionsNeverExposeRequestDetails()
    {
        var handler = new Stub((_, _) => throw new HttpRequestException("private-marker"));
        using var http = new HttpClient(handler);
        var log = new CaptureLog();
        var api = Api(http, log);
        Assert.Null(await api.GetAsync<Images>("movie/42/images", CancellationToken.None));
        Assert.Single(log.Messages);
        Assert.DoesNotContain("private-marker", log.Messages[0]);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new LocalMovieProvider(http).GetImageResponse(ImageUrl, CancellationToken.None));
        Assert.DoesNotContain("private-marker", error.ToString());
    }

    private sealed class CaptureLog : ILogger
    {
        public List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, error) + error);
    }
}

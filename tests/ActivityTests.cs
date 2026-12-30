using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LanguageAwareImages.Tests;

public class ActivityTests
{
    private sealed class Stub(Func<int, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        internal int Calls;
        internal string? Destination;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Destination = request.RequestUri!.GetLeftPart(UriPartial.Path);
            return send(Interlocked.Increment(ref Calls), token);
        }
    }

    private static HttpResponseMessage Reply(int status, string body = """{"success":true}""")
        => new((HttpStatusCode)status) { Content = new StringContent(body) };

    [Theory]
    [InlineData(200, "ok")]
    [InlineData(401, "invalid")]
    [InlineData(403, "denied")]
    [InlineData(429, "limited")]
    [InlineData(503, "network")]
    [InlineData(302, "network")]
    [InlineData(0, "network")]
    [InlineData(-1, "network")]
    public async Task SingleAttemptUsesSavedKeyAndRedactsAllDetails(int code, string expected)
    {
        var status = new ApiActivity();
        var key = new TmdbCredential("syntheticCanary");
        var stub = new Stub((_,_) => code switch
        {
            0 => throw new TaskCanceledException("syntheticCanary"),
            -1 => Task.FromResult(Reply(200, "not json syntheticCanary")),
            _ => Task.FromResult(Reply(code))
        });
        using var http = new HttpClient(stub);
        Assert.Equal("missing", await status.TestAsync(http, () => null, default));
        Assert.Equal(0, stub.Calls);
        Assert.Equal(expected, await status.TestAsync(http, () => key, default));
        Assert.Equal("busy", await status.TestAsync(http, () => key, default));
        Assert.Equal(1, stub.Calls);
        Assert.Equal("https://api.themoviedb.org/3/authentication", stub.Destination);
        var snapshot = status.Read(key);
        Assert.Equal(expected, snapshot.Result);
        Assert.Equal(1, snapshot.Attempts);
        Assert.Equal(0, snapshot.Retries);
        Assert.Equal(code == 200 ? 0 : 1, snapshot.Failed);
        Assert.Equal(code == 429 ? 1 : 0, snapshot.Limited);
        Assert.Equal(code == 200, snapshot.LastSuccess.HasValue);
        Assert.True(snapshot.LastTest.HasValue);
        Assert.Null(status.Read(new TmdbCredential("replacement")).Result);
        Assert.DoesNotContain("syntheticCanary", JsonSerializer.Serialize(snapshot));
    }

    [Fact]
    public async Task ConcurrentTestsAreRejectedAndRotationInvalidatesResults()
    {
        var status = new ApiActivity();
        var key = new TmdbCredential("fixture");
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new Stub((_, token) => pending.Task.WaitAsync(token));
        using var http = new HttpClient(stub);
        var first = status.TestAsync(http, () => key, default);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
            Assert.Equal("busy", await status.TestAsync(http, () => key, default))));
        key = new TmdbCredential("new");
        pending.SetResult(Reply(200));
        Assert.Equal("changed", await first);
        Assert.Null(status.Read(key).Result);
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task CancellationAndRetryCountersAreIndependent()
    {
        var status = new ApiActivity();
        var key = new TmdbCredential("fixture");
        using var stop = new CancellationTokenSource();
        var stub = new Stub((n, token) =>
        {
            if (n == 1) { stop.Cancel(); token.ThrowIfCancellationRequested(); }
            var response = Reply(n == 2 ? 503 : 200);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(response);
        });
        using var http = new HttpClient(stub);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => status.TestAsync(http, () => key, stop.Token));
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
            Assert.NotNull(await new TmdbRequests(http, key, () => key, NullLogger.Instance, status)
                .GetAsync<object>("movie/42", default)))));
        var s = status.Read(key);
        Assert.Equal(21, s.Requests);
        Assert.Equal(22, s.Attempts);
        Assert.Equal(1, s.Failed);
        Assert.Equal(1, s.Retries);
        Assert.Null(s.LastTest);
    }

    [Fact]
    public void InvalidSettingsCannotChangeExistingKey()
    {
        var config = new PluginConfiguration { TmdbApiKey = "fixture" };
        foreach (var invalid in new[] {
            new PluginConfiguration { PosterImageSize = "../" },
            new PluginConfiguration { PreferredLanguageOverride = "<img>" },
            new PluginConfiguration { FallbackLanguage = new string('a',513) },
            new PluginConfiguration { MinimumVoteCount = -1 }
        })
            Assert.False(new SettingsUpdate { Settings = invalid, Action = "remove" }.Prepare(config));
        Assert.False(new SettingsUpdate { Settings = new(), Action = "replace", Replacement = "a?b" }.Prepare(config));
        Assert.Equal("fixture", config.TmdbApiKey);
    }
}

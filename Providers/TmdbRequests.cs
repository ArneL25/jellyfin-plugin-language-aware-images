using System.Diagnostics;
using System.Net;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Microsoft.Extensions.Logging;
using TMDbLib.Utilities.Serializer;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

// One request budget per item, one connection pool across items. TMDbLib 3.0.0's
// RestRequest can retry 429 even at MaxRetryCount=0 and ignores HTTP-date waits.
// Use its models and serializer but own the GET loop, including redirect policy.
internal sealed class TmdbRequests(
    HttpClient http, TmdbCredential credential, Func<TmdbCredential?> currentCredential, ILogger logger,
    ApiActivity? activity = null)
{
    private readonly ApiActivity _activity = activity ?? ApiActivity.Shared;
    private HttpStatusCode? _status;

    private sealed class Validation { public bool Success { get; set; } }

    internal async Task<string> ValidateAsync(CancellationToken token)
    {
        var result = await GetAsync<Validation>("authentication", token, test: true).ConfigureAwait(false);
        return _status switch
        {
            HttpStatusCode.OK when result?.Success == true => "ok",
            HttpStatusCode.Unauthorized => "invalid",
            HttpStatusCode.Forbidden => "denied",
            HttpStatusCode.TooManyRequests => "limited",
            _ => "network"
        };
    }

    internal TmdbCredential Credential { get; } = credential;
    internal bool IsCurrent => ReferenceEquals(Credential, currentCredential());

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        MaxConnectionsPerServer = 4,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    };

    internal static readonly HttpClient Shared = CreateClient(CreateHandler());

    internal static HttpClient CreateClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 32 * 1024 * 1024
        };
        var version = typeof(TmdbRequests).Assembly.GetName().Version;
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Language-Aware-Images-ArneL25/{version}");
        return client;
    }

    private readonly long _start = Stopwatch.GetTimestamp();
    private TimeSpan Remaining => TimeSpan.FromSeconds(30) - Stopwatch.GetElapsedTime(_start);
    private bool _stop;

    // Don't persist incomplete season lists in the episode cache.
    internal bool Incomplete { get; private set; }

    internal async Task<T?> GetAsync<T>(string endpoint, CancellationToken token,
        string? language = null, string? include = null, bool appendImages = false, bool test = false) where T : class
    {
        token.ThrowIfCancellationRequested();
        var remaining = Remaining;
        if (!IsCurrent || _stop || remaining <= TimeSpan.Zero)
        {
            Incomplete = true;
            return null;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(remaining);
        bool success = false;
        _activity.Begin();
        try
        {
            var url = "https://api.themoviedb.org/3/" + endpoint + "?api_key=" + Uri.EscapeDataString(Credential.Value);
            if (!string.IsNullOrEmpty(language))
            {
                url += "&language=" + Uri.EscapeDataString(language);
            }

            if (!string.IsNullOrEmpty(include))
            {
                url += "&include_image_language=" + Uri.EscapeDataString(include);
            }

            if (appendImages)
            {
                url += "&append_to_response=images";
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                budget.Token.ThrowIfCancellationRequested();
                if (!IsCurrent || Remaining <= TimeSpan.Zero)
                {
                    Incomplete = true;
                    return null;
                }

                TimeSpan wait;
                _activity.Attempt(attempt != 0);
                using (var response = await http.GetAsync(url, budget.Token).ConfigureAwait(false))
                {
                    _status = response.StatusCode;
                    if (_status == HttpStatusCode.TooManyRequests) _activity.Limit(response);
                    budget.Token.ThrowIfCancellationRequested();
                    if (!IsCurrent)
                    {
                        Incomplete = true;
                        return null;
                    }

                    if (response.IsSuccessStatusCode)
                    {
                        using var stream = await response.Content.ReadAsStreamAsync(budget.Token).ConfigureAwait(false);
                        var result = TMDbJsonSerializer.Instance.Deserialize(stream, typeof(T)) as T;
                        budget.Token.ThrowIfCancellationRequested();
                        success = result != null && (!test || (_status == HttpStatusCode.OK && result is Validation { Success: true }));
                        Incomplete |= result is null;
                        return result;
                    }

                    var status = response.StatusCode;
                    if (test || status == HttpStatusCode.NotFound)
                    {
                        Incomplete = true;
                        return null;
                    }

                    var transient = status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
                        or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
                        or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
                    var retry = response.Headers.RetryAfter;
                    // A malformed or overflowing header must not cause an early retry.
                    if (retry is null && response.Headers.Contains("Retry-After"))
                    {
                        _stop = true;
                        Incomplete = true;
                        return null;
                    }

                    wait = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(1);
                    if (wait < TimeSpan.Zero)
                    {
                        wait = TimeSpan.Zero;
                    }

                    if (!transient || attempt != 0 || wait >= Remaining)
                    {
                        _stop = status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                            or HttpStatusCode.TooManyRequests || retry != null || wait >= Remaining;
                        Incomplete = true;
                        logger.LogDebug("TMDB request stopped (HTTP {Status}).", (int)status);
                        return null;
                    }
                }

                await Task.Delay(wait, budget.Token).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Neither exception messages nor inner exceptions are safe to forward:
            // they may contain the request URI, credentials or response body.
            token.ThrowIfCancellationRequested();
            Incomplete = true;
            logger.LogDebug("TMDB request timed out or failed.");
        }
        finally
        {
            _activity.Finish(success);
        }

        return null;
    }
}

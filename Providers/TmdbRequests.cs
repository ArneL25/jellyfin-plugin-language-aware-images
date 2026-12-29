using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Logging;
using TMDbLib.Utilities.Serializer;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

// One request budget per item, one connection pool across items. TMDbLib 3.0.0's
// RestRequest can retry 429 even at MaxRetryCount=0 and ignores HTTP-date waits.
// Use its models and serializer but own the GET loop, including redirect policy.
internal sealed class TmdbRequests(HttpClient http, string key, ILogger logger)
{
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        MaxConnectionsPerServer = 4,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    };

    internal static readonly HttpClient Shared = new(CreateHandler())
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    private readonly long _start = Stopwatch.GetTimestamp();
    private TimeSpan Remaining => TimeSpan.FromSeconds(30) - Stopwatch.GetElapsedTime(_start);
    private bool _stop;

    // Don't persist incomplete season lists in the lifetime cache.
    internal bool Incomplete { get; private set; }

    internal async Task<T?> GetAsync<T>(string endpoint, CancellationToken token,
        string? language = null, string? include = null, bool appendImages = false) where T : class
    {
        token.ThrowIfCancellationRequested();
        var remaining = Remaining;
        if (_stop || remaining <= TimeSpan.Zero)
        {
            Incomplete = true;
            return null;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(remaining);
        try
        {
            var url = "https://api.themoviedb.org/3/" + endpoint + "?api_key=" + Uri.EscapeDataString(key);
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
                if (Remaining <= TimeSpan.Zero)
                {
                    Incomplete = true;
                    return null;
                }

                TimeSpan wait;
                using (var response = await http.GetAsync(url, budget.Token).ConfigureAwait(false))
                {
                    budget.Token.ThrowIfCancellationRequested();
                    if (response.IsSuccessStatusCode)
                    {
                        using var stream = await response.Content.ReadAsStreamAsync(budget.Token).ConfigureAwait(false);
                        var result = TMDbJsonSerializer.Instance.Deserialize(stream, typeof(T)) as T;
                        budget.Token.ThrowIfCancellationRequested();
                        Incomplete |= result is null;
                        return result;
                    }

                    var status = response.StatusCode;
                    if (status == HttpStatusCode.NotFound)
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

        return null;
    }
}

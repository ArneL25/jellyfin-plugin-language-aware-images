using System.Net;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

// Aggregate API calls only. No URLs, item identifiers or credentials retained.
internal sealed class ApiActivity
{
    internal static readonly ApiActivity Shared = new();
    private readonly object _gate = new();
    private long _requests, _attempts, _failed, _retries, _limited;
    private DateTimeOffset? _lastSuccess, _lastTest;
    private DateTimeOffset _nextTest;
    private bool _testing;
    private object? _tested;
    private string? _result;

    internal void Begin() { lock (_gate) _requests++; }
    internal void Attempt(bool retry)
    {
        lock (_gate)
        {
            _attempts++;
            if (retry) _retries++;
        }
    }

    internal void Finish(bool success)
    {
        lock (_gate)
        {
            if (success) _lastSuccess = DateTimeOffset.UtcNow;
            else _failed++;
        }
    }

    internal void Limit(HttpResponseMessage response)
    {
        lock (_gate)
        {
            _limited++;
            var now = DateTimeOffset.UtcNow;
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? retry?.Date - now ?? TimeSpan.FromMinutes(1);
            if (delay > _nextTest - now)
                _nextTest = delay >= DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
        }
    }

    internal record Snapshot(bool Configured, long Requests, long Attempts, long Failed, long Retries,
        long Limited, DateTimeOffset? LastSuccess, DateTimeOffset? LastTest, string? Result);

    internal Snapshot Read(TmdbCredential? credential)
    {
        lock (_gate)
        {
            bool current = credential != null && ReferenceEquals(credential.Identity, _tested);
            return new(credential != null, _requests, _attempts, _failed, _retries, _limited,
                _lastSuccess, current ? _lastTest : null, current ? _result : null);
        }
    }

    internal async Task<string> TestAsync(HttpClient client, Func<TmdbCredential?> current, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var key = current();
        if (key == null) return "missing";
        lock (_gate)
        {
            if (_testing || DateTimeOffset.UtcNow < _nextTest) return "busy";
            _testing = true;
            _nextTest = DateTimeOffset.UtcNow.AddSeconds(15);
        }

        try
        {
            var api = new TmdbRequests(client, key, current, NullLogger.Instance, this);
            var result = await api.ValidateAsync(token).ConfigureAwait(false);
            if (!api.IsCurrent) return "changed";
            lock (_gate)
            {
                _tested = key.Identity;
                _result = result;
                _lastTest = DateTimeOffset.UtcNow;
            }
            return result;
        }
        finally { lock (_gate) _testing = false; }
    }
}

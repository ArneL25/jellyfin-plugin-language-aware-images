namespace Jellyfin.Plugin.LanguageAwareImages.Providers;

// Per credential. Published indexes are immutable after construction.
// The lock protects only the short FIFO operations, never an HTTP request.
internal sealed class EpisodeTitleCache(TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private readonly Queue<(string Key, long Created, IReadOnlyDictionary<string, string> Titles)> _entries = new();
    private ITimer? _expiry;

    internal IReadOnlyDictionary<string, string>? Get(string key)
    {
        lock (_entries)
        {
            Prune(clock.GetTimestamp());
            return _entries.FirstOrDefault(e => e.Key == key).Titles;
        }
    }

    internal void Store(string key, IReadOnlyDictionary<string, string> titles)
    {
        // Serve oversized shows to the current caller without retaining their index.
        if (titles.Count is 0 or > 4096 || titles.Sum(t => (long)t.Key.Length + t.Value.Length) > 262144)
        {
            return;
        }

        lock (_entries)
        {
            var now = clock.GetTimestamp();
            Prune(now);
            if (_entries.Any(e => e.Key == key))
            {
                return;
            }

            if (_entries.Count == 64)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue((key, now, titles));
            if (_entries.Count == 1)
            {
                // Release idle entries too. Do not retain request context or an obsolete cache.
                using var flow = ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow();
                _expiry ??= clock.CreateTimer(static state =>
                {
                    if (((WeakReference<EpisodeTitleCache>)state!).TryGetTarget(out var cache))
                    {
                        cache.Expire();
                    }
                }, new WeakReference<EpisodeTitleCache>(this), Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _expiry.Change(Lifetime, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Prune(long now)
    {
        while (_entries.TryPeek(out var oldest) && clock.GetElapsedTime(oldest.Created, now) >= Lifetime)
        {
            _entries.Dequeue();
        }
    }

    private void Expire()
    {
        lock (_entries)
        {
            var now = clock.GetTimestamp();
            Prune(now);
            if (_entries.TryPeek(out var oldest))
            {
                var remaining = Lifetime - clock.GetElapsedTime(oldest.Created, now);
                _expiry!.Change(remaining < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : remaining,
                    Timeout.InfiniteTimeSpan);
            }
        }
    }
}

using Jellyfin.Plugin.LanguageAwareImages.Providers;
using Xunit;

namespace LanguageAwareImages.Tests;

public class EpisodeTitleCacheTests
{
    // Advance the clock and fire the idle timer independently, without sleeping.
    private sealed class Clock : TimeProvider, ITimer
    {
        private Action? _fire;
        public TimeSpan Now;
        public TimeSpan Due;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _fire = () => callback(state);
            Change(dueTime, period);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime;
            return true;
        }

        public void Fire()
        {
            Due = Timeout.InfiniteTimeSpan;
            _fire!();
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }

    private static Dictionary<string, string> Index(string title = "pilot") => new() { [title] = "/still.jpg" };

    [Fact]
    public void ReadsAndDuplicateWritesDoNotExtendTheDeadline()
    {
        var clock = new Clock();
        var cache = new EpisodeTitleCache(clock);
        var original = Index();
        cache.Store("42-en", original);
        clock.Now = TimeSpan.FromDays(1) - TimeSpan.FromTicks(1);
        Assert.Same(original, cache.Get("42-en"));
        cache.Store("42-en", Index("other"));
        clock.Now += TimeSpan.FromTicks(1);
        Assert.Null(cache.Get("42-en"));
    }

    [Fact]
    public void IdleTimerFollowsOldestRemainingEntryAndRearmsAfterEmpty()
    {
        var clock = new Clock();
        var cache = new EpisodeTitleCache(clock);
        cache.Store("42-en", Index());
        Assert.Equal(TimeSpan.FromHours(24), clock.Due);
        clock.Now = TimeSpan.FromHours(4);
        cache.Store("42-nl", Index("begin"));
        clock.Now = TimeSpan.FromHours(24);
        clock.Fire();
        Assert.Equal(TimeSpan.FromHours(4), clock.Due);
        Assert.Null(cache.Get("42-en"));
        Assert.True(cache.Get("42-nl")!.ContainsKey("begin"));
        clock.Now += TimeSpan.FromHours(4);
        clock.Fire();
        Assert.Equal(Timeout.InfiniteTimeSpan, clock.Due);
        cache.Store("42-en", Index());
        Assert.Equal(TimeSpan.FromHours(24), clock.Due);
    }

    [Fact]
    public void SixtyFifthEntryEvictsOldestEvenIfRecentlyRead()
    {
        var cache = new EpisodeTitleCache(new Clock());
        for (int i = 0; i < 64; i++) cache.Store($"{i}-en", Index());
        Assert.NotNull(cache.Get("0-en"));
        cache.Store("0-nl", Index());
        Assert.Null(cache.Get("0-en"));
        Assert.NotNull(cache.Get("1-en"));
        Assert.NotNull(cache.Get("0-nl"));
    }

    [Fact]
    public void EmptyAndOversizedIndexesAreSkipped()
    {
        var cache = new EpisodeTitleCache(new Clock());
        cache.Store("empty", new Dictionary<string, string>());
        cache.Store("long", Index(new string('x', 262144)));
        cache.Store("large", Enumerable.Range(0, 4097).ToDictionary(i => i.ToString(), _ => "/still.jpg"));
        Assert.Null(cache.Get("empty"));
        Assert.Null(cache.Get("long"));
        Assert.Null(cache.Get("large"));
    }

    [Fact]
    public void ConcurrentReadersAndWritersShareOneBoundedCache()
    {
        var cache = new EpisodeTitleCache(new Clock());
        Parallel.For(0, 1024, i =>
        {
            var key = $"{i % 128}-en";
            cache.Store(key, Index(key));
            if (cache.Get(key) is { } titles) Assert.Equal("/still.jpg", titles[key]);
        });
        Assert.Equal(64, Enumerable.Range(0, 128).Count(i => cache.Get($"{i}-en") != null));
    }
}

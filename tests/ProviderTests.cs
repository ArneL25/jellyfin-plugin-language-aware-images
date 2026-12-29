using Jellyfin.Plugin.LanguageAwareImages.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using TMDbLib.Objects.General;
using Xunit;
using static LanguageAwareImages.Tests.LocalMovieProvider;

namespace LanguageAwareImages.Tests;

public class ProviderTests
{
    private readonly LocalMovieProvider _provider = new();

    private static string[] Paths(IEnumerable<RemoteImageInfo> images)
        => images.Select(image => new Uri(image.Url).Segments.Last()).ToArray();

    [Fact]
    public void NormalisesAndDeduplicatesWithoutChangingPriority()
    {
        Assert.Equal(new[] { "en", "nl", "pt-br" }, LanguageMatching.ParseList(" EN, nl, ,en, PT-br, NL "));
        Assert.Equal(string.Empty, LanguageMatching.Normalise(null));
    }

    [Fact]
    public async Task EnglishOverrideLeavesDutchItemLanguageAndTagsIntact()
    {
        var images = await _provider.RankAsync([Image("nl", "/nl", 500), Image("en", "/en", 1)]);
        Assert.Equal("en,nl,null", Assert.Single(_provider.Requests));
        Assert.Equal(new[] { "en", "nl" }, Paths(images));
        Assert.All(images, image => Assert.Equal("nl", image.Language));
        Assert.Equal("nl", _provider.Item.PreferredMetadataLanguage);
    }

    [Fact]
    public async Task DutchFallbackWhenEnglishIsMissing()
    {
        var images = await _provider.RankAsync([Image("de", "/de", 100), Image("nl", "/nl")]);
        Assert.Equal(new[] { "nl" }, Paths(images));
    }

    [Theory]
    [InlineData(false, false, "en,nl")]
    [InlineData(false, true, "en,nl")]
    [InlineData(true, false, "en,nl,neutral")]
    [InlineData(true, true, "neutral,en,nl")]
    public async Task NeutralPosterPriority(bool allow, bool prefer, string expected)
    {
        _provider.Settings.IncludeNoLanguageForPosters = allow;
        _provider.Settings.PreferNoLanguageForPosters = prefer;
        var images = await _provider.RankAsync(
            [Image(null, "/neutral", 999), Image("nl", "/nl"), Image("en", "/en")]);
        Assert.Equal(expected.Split(','), Paths(images));
    }

    [Fact]
    public async Task NeutralBackdropCanBeFirstWhileThumbIsLast()
    {
        _provider.Settings.PreferNoLanguageForBackdrops = true;
        _provider.Settings.IncludeNoLanguageForThumbs = true;
        var images = await _provider.RankAsync([], [Image("en", "/en"), Image(null, "/neutral")]);
        Assert.Equal(new[] { "neutral", "en" }, Paths(images.Where(i => i.Type == ImageType.Backdrop)));
        Assert.Equal(new[] { "en", "neutral" }, Paths(images.Where(i => i.Type == ImageType.Thumb)));
    }

    [Theory]
    [InlineData(false, true, "en,nl")]
    [InlineData(true, true, "en,nl,ja")]
    [InlineData(true, false, "en,ja,nl")]
    public async Task OriginalLanguageIsOptional(bool include, bool last, string expected)
    {
        _provider.Settings.IncludeOriginalLanguage = include;
        _provider.Settings.OriginalLanguageLast = last;
        var images = await _provider.RankAsync(
            [Image("ja", "/ja"), Image("nl", "/nl"), Image("en", "/en")], originalLanguage: "JA");
        Assert.Equal(expected.Split(','), Paths(images));
    }

    [Fact]
    public async Task OriginalOnlyAppliesToPostersAndLeavesLogosAlone()
    {
        _provider.Settings.OnlyOriginalLanguageForPosters = true;
        var images = await _provider.RankAsync([Image("en", "/en"), Image("ja", "/ja")],
            logos: [Image("en", "/logo"), Image("ja", "/other")], originalLanguage: "ja");
        Assert.Equal(new[] { "ja", "logo" }, Paths(images));
    }

    [Fact]
    public async Task UnknownOriginalInStrictModeReturnsNoPoster()
    {
        _provider.Settings.OnlyOriginalLanguageForPosters = true;
        Assert.Empty(await _provider.RankAsync([Image("en", "/en")]));
    }

    [Fact]
    public async Task VoteThresholdIsInclusiveAndAppliesBeforeFallback()
    {
        _provider.Settings.MinimumVoteCount = 5;
        var images = await _provider.RankAsync([Image("en", "/low", 4), Image("nl", "/limit", 5)]);
        Assert.Equal(new[] { "limit" }, Paths(images));
    }

    [Fact]
    public async Task RegionalLibraryExpandsAndDuplicateKeepsBestRank()
    {
        _provider.Settings.PreferredLanguageOverride = "";
        _provider.Item.PreferredMetadataLanguage = "pt-BR";
        var brazilian = Image("pt", "/br", 1);
        var images = await _provider.RankAsync([Image("pt", "/pt", 500), brazilian],
            regionalPosters: new Dictionary<string, ImageData[]> { ["pt-BR"] = [brazilian] });
        Assert.Equal(new[] { "pt,nl,null", "pt-BR" }, _provider.Requests);
        Assert.Equal(new[] { "br", "pt" }, Paths(images));
        Assert.All(images, image => Assert.Equal("pt-br", image.Language));
    }

    [Fact]
    public async Task IgnoresMissingPathsAndKeepsOneCopyOfEachFile()
    {
        var images = await _provider.RankAsync(
            [Image("en", ""), Image("en", null), Image("nl", "/same"), Image("en", "/same")]);
        Assert.Equal(3d, Assert.Single(images).CommunityRating);
    }

    [Fact]
    public async Task EmptyResponseReturnsNoCandidates()
        => Assert.Empty(await _provider.RankAsync([]));

    [Fact]
    public void NoLanguagesProduceNoBuckets()
        => Assert.Empty(LanguageMatching.BuildOrderedBuckets([], "", false, true, []));
}

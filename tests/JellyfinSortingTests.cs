using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Extensions;
using MediaBrowser.Model.Providers;
using Xunit;
using static LanguageAwareImages.Tests.LocalMovieProvider;

namespace LanguageAwareImages.Tests;

public class JellyfinSortingTests
{
    [Fact]
    public void JellyfinPrefersActualLibraryLanguageOverHigherRatingWithoutWorkaround()
    {
        var english = new RemoteImageInfo { Language = "en", CommunityRating = 10, VoteCount = 500 };
        var dutch = new RemoteImageInfo { Language = "nl", CommunityRating = 1, VoteCount = 1 };
        Assert.Same(dutch, new[] { english, dutch }.OrderByLanguageDescending("nl").First());
    }

    [Theory]
    [InlineData(ImageType.Primary, "poster", true)]
    [InlineData(ImageType.Primary, "poster", false)]
    [InlineData(ImageType.Backdrop, "landscape", true)]
    [InlineData(ImageType.Backdrop, "landscape", false)]
    [InlineData(ImageType.Logo, "logo", true)]
    [InlineData(ImageType.Logo, "logo", false)]
    [InlineData(ImageType.Thumb, "landscape", true)]
    [InlineData(ImageType.Thumb, "landscape", false)]
    public async Task EnglishSurvivesJellyfinResortAtRatingBoundary(
        ImageType type, string source, bool sortByVotes)
    {
        var provider = new LocalMovieProvider();
        provider.Settings.SortByVotes = sortByVotes;
        var images = await provider.RankAsync(
            [Image("nl", "/poster-nl", 500, 10), Image("en", "/poster-en")],
            [Image("nl", "/landscape-nl", 500, 10), Image("en", "/landscape-en")],
            [Image("nl", "/logo-nl", 500, 10), Image("en", "/logo-en")]);

        // Reverse the input so a stable sort alone cannot satisfy the test.
        var sorted = images.Where(i => i.Type == type).Reverse().OrderByLanguageDescending("nl").ToArray();
        Assert.Equal(2, sorted.Length);
        Assert.All(sorted, image => Assert.Equal("nl", image.Language));
        Assert.EndsWith($"/{source}-en", sorted[0].Url);
        Assert.EndsWith($"/{source}-nl", sorted[1].Url);
        Assert.Equal(3d, sorted[0].CommunityRating);
        var fallback = sorted[1].CommunityRating!.Value;
        Assert.Equal(sortByVotes ? 2d : 2.94d, fallback, 6);
        Assert.Equal(sortByVotes ? 2d : 2.9d, Math.Round(fallback, 1));
    }

    [Theory]
    [InlineData(true, "/popular")]
    [InlineData(false, "/rated")]
    public async Task WithinEnglishBucketJellyfinRespectsConfiguredTieBreak(bool byVotes, string first)
    {
        var provider = new LocalMovieProvider();
        provider.Settings.SortByVotes = byVotes;
        var images = await provider.RankAsync([Image("en", "/rated", 1, 9), Image("en", "/popular", 50, 2)]);
        Assert.EndsWith(first, images.OrderByLanguageDescending("nl").First().Url);
    }

    [Fact]
    public async Task PreferredNeutralLogoKeepsLibraryLabelAndOutranksEnglish()
    {
        var provider = new LocalMovieProvider();
        provider.Settings.PreferNoLanguageForLogos = true;
        var images = await provider.RankAsync([], logos: [Image("en", "/en", 500), Image(null, "/neutral")]);
        var first = images.OrderByLanguageDescending("nl").First();
        Assert.EndsWith("/neutral", first.Url);
        Assert.Equal("nl", first.Language);
        Assert.Equal(4d, first.CommunityRating);
    }
}

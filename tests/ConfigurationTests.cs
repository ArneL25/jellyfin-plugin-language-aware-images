using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using MediaBrowser.Model.Entities;
using Xunit;
using static LanguageAwareImages.Tests.LocalMovieProvider;

namespace LanguageAwareImages.Tests;

public class ConfigurationTests
{
    [Fact]
    public void EpisodeMatchingIsOptInAndCanBeEnabled()
    {
        var config = new PluginConfiguration();
        Assert.False(config.MatchEpisodeImagesByTitle);
        config.MatchEpisodeImagesByTitle = true;
        Assert.True(config.MatchEpisodeImagesByTitle);
    }

    [Fact]
    public async Task EmptyFallbackDoesNotReintroduceEnglish()
    {
        var provider = new LocalMovieProvider();
        provider.Settings.PreferredLanguageOverride = "nl";
        provider.Settings.FallbackLanguage = "";
        Assert.Empty(await provider.RankAsync([Image("en", "/en")]));
        Assert.Equal("nl,null", Assert.Single(provider.Requests));
    }

    [Fact]
    public void EmbeddedFormAllowsEmptyFallbackAndMasksKey()
    {
        var plugin = typeof(PluginConfiguration).Assembly;
        var name = Assert.Single(plugin.GetManifestResourceNames(), n => n.EndsWith(".configPage.html"));
        using var reader = new StreamReader(plugin.GetManifestResourceStream(name)!);
        var page = reader.ReadToEnd();
        Assert.Contains("config.FallbackLanguage ?? 'en'", page);
        Assert.DoesNotContain("id=\"FallbackLanguage\" required", page);
        Assert.Contains("type=\"password\" id=\"TmdbApiKey\"", page);
        Assert.Contains("config.MatchEpisodeImagesByTitle === true", page);
    }

    [Fact]
    public void LanguageListsKeepLocalesAndBoundRequestFanOut()
    {
        Assert.Equal(new[] { "pt-br", "es-419", "zh-hant-tw", "nl" },
            LanguageMatching.ParseList("pt-BR,../en,es-419,zh-Hant-TW,null,en&bad,nl"));
        Assert.Empty(LanguageMatching.ParseList(new string('x', 513)));
        var many = string.Join(",", Enumerable.Range(100, 20).Select(i => $"es-{i}"));
        Assert.Equal(16, LanguageMatching.ParseList(many).Count);
    }

    [Fact]
    public async Task SizesAreCheckedPerTypeWithoutChangingSettings()
    {
        var provider = new LocalMovieProvider();
        provider.Settings.PosterImageSize = "w1280";
        provider.Settings.BackdropImageSize = "w1280";
        provider.Settings.LogoImageSize = "../bad";
        var images = await provider.RankAsync([Image("en", "/p.jpg")],
            [Image("en", "/b.jpg")], [Image("en", "/l.png")]);
        Assert.Equal(4, images.Count);
        Assert.All(images, item => Assert.Contains(
            item.Type is ImageType.Backdrop or ImageType.Thumb ? "/w1280/" : "/original/", item.Url));
        Assert.Equal("../bad", provider.Settings.LogoImageSize);
    }

    [Fact]
    public async Task UnsafeRemotePathsAreNotOfferedToJellyfin()
    {
        var provider = new LocalMovieProvider();
        var images = await provider.RankAsync(
            [Image("en", "/../file.jpg"), Image("en", "/a.jpg?x=1"), Image("en", "/valid_2.jpg")]);
        Assert.EndsWith("/original/valid_2.jpg", Assert.Single(images).Url);
    }
}

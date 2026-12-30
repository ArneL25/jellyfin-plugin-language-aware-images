using System.Text.Json;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Extensions;
using Xunit;
using static LanguageAwareImages.Tests.LocalMovieProvider;

namespace LanguageAwareImages.Tests;

public class PriorityTests
{
    private record Case(string Type, PluginConfiguration Settings, string[] Order);

    [Fact]
    public async Task SameExamplesAsTheSettingsPreviewAfterActualJellyfinSorting()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "priorities.json");
        var examples = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(path))!;
        Assert.NotEmpty(examples);
        foreach (var example in examples)
        {
            var provider = new LocalMovieProvider(settings: example.Settings);
            provider.Item.PreferredMetadataLanguage = "nl";
            var images = new[] { Image("nl","/nl"), Image("ja","/ja"), Image("pt","/pt"), Image("en","/en"), Image(null,"/neutral") };
            var result = await provider.RankAsync(images, images, images, "ja",
                new Dictionary<string, TMDbLib.Objects.General.ImageData[]> { ["pt-BR"] = [Image("pt","/pt-br")] });
            var type = example.Type switch
            {
                "Posters" => ImageType.Primary, "Backdrops" => ImageType.Backdrop,
                "Logos" => ImageType.Logo, "Thumbs" => ImageType.Thumb, _ => throw new InvalidDataException()
            };
            var actual = result.Where(i => i.Type == type).Reverse().OrderByLanguageDescending("nl")
                .Select(i => i.Url.Split('/').Last());
            Assert.Equal(example.Order.Select(o => o switch
                { "@library" => "nl", "@original" => "ja", "@neutral" => "neutral", _ => o }), actual);
        }
    }
}

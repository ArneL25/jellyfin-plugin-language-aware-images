using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.LanguageAwareImages;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Language-Aware Images (ArneL25)";

    public override string ConfigurationFileName => "Jellyfin.Plugin.LanguageAwareImages.ArneL25.xml";

    public override Guid Id => Guid.Parse("a7ee4092-c3d0-40e8-8b8f-e88b00ad6490");

    public override string Description =>
        "TMDB images in your library's language with a clean fallback to English, skips the textless posters the built-in provider falls back to.";

    public IEnumerable<PluginPageInfo> GetPages() => new[]
    {
        new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html"
        }
    };
}

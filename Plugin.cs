using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.LanguageAwareImages;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasPluginConfiguration
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    BasePluginConfiguration IHasPluginConfiguration.Configuration => Configuration.ForDisplay();

    private readonly object _gate = new();
    private Guid _revision = Guid.NewGuid();

    internal object AdminView()
    {
        lock (_gate)
        {
            return new { Revision = _revision, Settings = Configuration.ForDisplay(), Defaults = new PluginConfiguration(),
                Status = Providers.ApiActivity.Shared.Read(Configuration.Credential) };
        }
    }

    // Jellyfin's generic JSON endpoint must never clear the XML-only key.
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        lock (_gate)
        {
            if (configuration is not PluginConfiguration next || !SettingsUpdate.Valid(next))
                throw new ArgumentException("Invalid image settings.");
            next.KeepCredential(Configuration);
            CommitSettings(next);
        }
    }

    internal string? Apply(SettingsUpdate update)
    {
        lock (_gate)
        {
            if (update.Revision != _revision) return "changed";
            if (!update.Prepare(Configuration)) return "invalidSettings";
            try { CommitSettings(update.Settings!); }
            catch (Exception) { return "saveError"; }
            return null;
        }
    }

    private void CommitSettings(PluginConfiguration next)
    {
        var previous = Configuration;
        try { base.UpdateConfiguration(next); }
        catch { Configuration = previous; throw; }
        _revision = Guid.NewGuid();
    }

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

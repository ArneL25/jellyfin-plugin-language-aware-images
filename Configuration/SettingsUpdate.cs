using Jellyfin.Plugin.LanguageAwareImages.Providers;

namespace Jellyfin.Plugin.LanguageAwareImages.Configuration;

// Only the dedicated admin POST can change a credential. Never serialize this input.
public sealed class SettingsUpdate
{
    public Guid Revision { get; set; }
    public PluginConfiguration? Settings { get; set; }
    public string? Action { get; set; }
    public string? Replacement { private get; set; }

    internal bool Prepare(PluginConfiguration current)
    {
        if (Settings == null || !Valid(Settings)) return false;
        switch (Action)
        {
            case "keep": Settings.KeepCredential(current); return true;
            case "remove": Settings.TmdbApiKey = ""; return true;
            case "replace":
                var key = Replacement?.Trim();
                if (key is not { Length: > 0 and <= 128 } || !key.All(char.IsAsciiLetterOrDigit)) return false;
                Settings.TmdbApiKey = key;
                return true;
            default: return false;
        }
    }

    private static bool Languages(string? text)
    {
        if (text == null || text.Length > 512) return false;
        var codes = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return codes.All(code => LanguageMatching.ValidCode(code).Length != 0)
            && codes.Distinct(StringComparer.OrdinalIgnoreCase).Count() <= 16;
    }

    internal static bool Valid(PluginConfiguration c) =>
        Languages(c.PreferredLanguageOverride) && Languages(c.FallbackLanguage) && c.MinimumVoteCount >= 0
        && c.PosterImageSize is "original" or "w92" or "w154" or "w185" or "w342" or "w500" or "w780"
        && c.BackdropImageSize is "original" or "w300" or "w780" or "w1280"
        && c.LogoImageSize is "original" or "w45" or "w92" or "w154" or "w185" or "w300" or "w500"
        && c.StillImageSize is "original" or "w92" or "w185" or "w300";
}

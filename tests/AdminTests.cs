using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml.Serialization;
using Jellyfin.Plugin.LanguageAwareImages;
using Jellyfin.Plugin.LanguageAwareImages.Configuration;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace LanguageAwareImages.Tests;

// Real MVC routing, authorization and JSON over loopback. Only authentication,
// server paths and XML storage are fixtures. No saved-key test can reach TMDB.
public class AdminTests
{
    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("Fixture", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, role.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    [Fact]
    public async Task AdminOnlySavedSettingsRoundTripAndUpgrade()
    {
        var storage = new Storage();
        var plugin = new Plugin(storage, storage);
        Assert.Equal("a7ee4092-c3d0-40e8-8b8f-e88b00ad6490", plugin.Id.ToString());
        Assert.Equal("Jellyfin.Plugin.LanguageAwareImages.ArneL25.xml", plugin.ConfigurationFileName);
        Assert.Equal("oldFixture", plugin.Configuration.TmdbApiKey);
        Assert.DoesNotContain("TmdbApiKey", JsonSerializer.Serialize(plugin.Configuration));
        var generic = (IHasPluginConfiguration)plugin;
        Assert.Empty(((PluginConfiguration)generic.Configuration).TmdbApiKey);
        generic.UpdateConfiguration(new PluginConfiguration { PreferredLanguageOverride = "en", FallbackLanguage = "nl" });
        Assert.Equal("oldFixture", plugin.Configuration.TmdbApiKey);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(ImagesAdminController).Assembly);
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, Auth>("fixture", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy(Policies.RequiresElevation,
            p => p.RequireClaim(ClaimTypes.Role, "Administrator")));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { BaseAddress = new Uri(app.Urls.Single() + "/LanguageAwareImages/Manage") };
        const string path = "/LanguageAwareImages/Manage/";
        foreach (var role in new[] { "", "User" })
        {
            if (role != "") client.DefaultRequestHeaders.Add("Fixture", role);
            var expected = role == "" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            Assert.Equal(expected, (await client.GetAsync("")).StatusCode);
            foreach (var method in new[] { "Test", "Save" })
                Assert.Equal(expected, (await client.PostAsJsonAsync(path + method, new { })).StatusCode);
        }
        client.DefaultRequestHeaders.Remove("Fixture");
        client.DefaultRequestHeaders.Add("Fixture", "Administrator");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "Save", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "Test", new { })).StatusCode);
        client.DefaultRequestHeaders.Add("X-LAI-Admin","1");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync(path + "Save", new StringContent("{}"))).StatusCode);
        using var malformed = await client.PostAsync(path+"Save", new StringContent("{badFixture", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.DoesNotContain("badFixture", await malformed.Content.ReadAsStringAsync());
        var page = await client.GetStringAsync("");
        Assert.DoesNotContain("oldFixture", page);
        Assert.DoesNotContain("TmdbApiKey", page);
        var view = JsonSerializer.Deserialize<JsonElement>(page);
        Assert.True(view.GetProperty("Status").GetProperty("Configured").GetBoolean());
        var settings = view.GetProperty("Defaults");
        Assert.False(settings.GetProperty("MatchEpisodeImagesByTitle").GetBoolean());
        Assert.Equal("nl", plugin.Configuration.FallbackLanguage);
        async Task<JsonElement> Save(string action, JsonElement snapshot)
        {
            var body = new { Revision = snapshot.GetProperty("Revision"), Settings = settings, Action = action, Replacement = "newFixture" };
            using var response = await client.PostAsync(path+"Save", new StringContent(JsonSerializer.Serialize(body),
                System.Text.Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Fixture", text);
            return JsonSerializer.Deserialize<JsonElement>(text);
        }
        var reset = await Save("keep", view);
        Assert.Equal("en", plugin.Configuration.FallbackLanguage);
        Assert.Equal("oldFixture", plugin.Configuration.TmdbApiKey);
        Assert.Equal("changed", (await Save("remove", view)).GetProperty("Error").GetString());
        var replaced = await Save("replace", reset);
        Assert.Equal("newFixture", plugin.Configuration.TmdbApiKey);
        Assert.Contains("newFixture", storage.Xml);
        await Save("remove", replaced);
        Assert.Null(plugin.Configuration.Credential);
        using var test = await client.PostAsJsonAsync(path+"Test", new { });
        Assert.Contains("missing", await test.Content.ReadAsStringAsync());
        await app.StopAsync();
    }

    private sealed class Storage : IApplicationPaths, IXmlSerializer
    {
        internal string Xml = "<PluginConfiguration><TmdbApiKey>oldFixture</TmdbApiKey><PreferredLanguageOverride>en</PreferredLanguageOverride><FallbackLanguage>nl</FallbackLanguage></PluginConfiguration>";
        public object DeserializeFromFile(Type type, string file) => new XmlSerializer(type).Deserialize(new StringReader(Xml))!;
        public void SerializeToFile(object obj, string file)
        {
            using var text = new StringWriter();
            new XmlSerializer(obj.GetType()).Serialize(text, obj);
            Xml = text.ToString();
        }
        public string PluginConfigurationsPath => Path.GetTempPath();
        public string PluginsPath => Path.GetTempPath();
        public object DeserializeFromStream(Type type, Stream stream) => throw new NotSupportedException();
        public void SerializeToStream(object obj, Stream stream) => throw new NotSupportedException();
        public object DeserializeFromBytes(Type type, byte[] buffer) => throw new NotSupportedException();
        public string ProgramDataPath => throw new NotSupportedException();
        public string WebPath => throw new NotSupportedException();
        public string ProgramSystemPath => throw new NotSupportedException();
        public string DataPath => throw new NotSupportedException();
        public string ImageCachePath => throw new NotSupportedException();
        public string LogDirectoryPath => throw new NotSupportedException();
        public string ConfigurationDirectoryPath => throw new NotSupportedException();
        public string SystemConfigurationFilePath => throw new NotSupportedException();
        public string CachePath => throw new NotSupportedException();
        public string TempDirectory => throw new NotSupportedException();
        public string VirtualDataPath => throw new NotSupportedException();
        public string TrickplayPath => throw new NotSupportedException();
        public string BackupPath => throw new NotSupportedException();
        public void MakeSanityCheckOrThrow() => throw new NotSupportedException();
        public void CreateAndCheckMarker(string path, string markerName, bool recursive = false) => throw new NotSupportedException();
    }
}

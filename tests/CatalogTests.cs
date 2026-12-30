using System.Text.Json;
using MediaBrowser.Model.Updates;
using Xunit;

namespace LanguageAwareImages.Tests;

public class CatalogTests
{
    // Use real Jellyfin catalog DTOs. Model InstallationManager's ABI/version
    // filter in memory, without pretending to perform an installation.
    [Theory]
    [InlineData("10.10.7.0", "1.1.1.0", "1.2.0.0")]
    [InlineData("12.0.0.0", "1.1.1.0", "1.2.0.1")]
    [InlineData("12.4.0.0", "1.1.1.1", "1.2.0.1")]
    [InlineData("12.4.0.0", "1.2.0.1", null)]
    public void OneIdentityAndAtMostOneUpgrade(string server, string installed, string? expected)
    {
        const string fixture = """
        [{"guid":"a7ee4092-c3d0-40e8-8b8f-e88b00ad6490","name":"Language-Aware Images (ArneL25)",
        "versions":[{"version":"1.2.0.0","targetAbi":"10.10.0.0"},{"version":"1.2.0.1","targetAbi":"12.0.0.0"}]}]
        """;
        var plugin = Assert.Single(JsonSerializer.Deserialize<PackageInfo[]>(fixture)!);
        Assert.Equal("a7ee4092-c3d0-40e8-8b8f-e88b00ad6490", plugin.Id.ToString());
        var candidate = plugin.Versions.Where(v => Version.Parse(v.TargetAbi!) <= Version.Parse(server))
            .OrderByDescending(v => v.VersionNumber).FirstOrDefault(v => v.VersionNumber > Version.Parse(installed));
        Assert.Equal(expected, candidate?.Version);
    }
}

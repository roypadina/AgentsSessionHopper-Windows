using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace SessionHopper.App.Tests;

public sealed class InstallerTests
{
    [Fact]
    public void SetupUsesTheKitsAppIdAndKeepsOnlySettingsForRollback()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Source())!, "..", ".."));
        var setup = File.ReadAllText(Path.Combine(root, "setup.iss"));
        var apps = File.ReadAllText(Path.Combine(root, "external", "PadinaDesignSystem", "windows", "PadinaKit.Core", "Contact", "KitApps.cs"));
        string Define(string name) => Assert.Single(Regex.Matches(setup, $$"""(?m)^#define {{name}} "([^"\r\n]+)"\r?$""")).Groups[1].Value;

        Assert.Equal("AgentsSessionHopper", Define("AppName"));
        Assert.Equal("AgentsSessionHopper", Define("AppFolder"));
        Assert.Equal("AgentsSessionHopper.exe", Define("AppExe"));
        Assert.Equal("agentssessionhopper-windows", Define("AppSlug"));
        Assert.Equal(@"{localappdata}\AgentsSessionHopper", Define("DataDir"));
        // config.json is not in it: the command line and sessions change it too, also while the setup watches the new version.
        Assert.Equal("app.json", Define("SettingsFiles"));
        Assert.Equal("AgentsSessionHopper", Define("OldUninstallKey"));
        Assert.Equal(HopperInfo.Repo, Define("RepoUrl"));
        Assert.Contains($"""["{Define("AppSlug")}"] = "{Define("AppId")}_is1" """.TrimEnd(), apps, StringComparison.Ordinal);
    }

    private static string Source([CallerFilePath] string path = "") => path;
}

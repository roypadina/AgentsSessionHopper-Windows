namespace SessionHopper.App.Tests;

public sealed class NetworkCopyTests
{
    private static readonly string[] NetworkKinds =
    [
        "updates", "ntfy alerts", "API-key spend", "reports you send", "anonymous usage data",
        "usage refresh", "login checks", "warm-up", "cloud jobs", "skill install", "Claude Code",
    ];

    [Fact]
    public void SettingsSetupAndWelcomeNameAllNetworkUse()
    {
        using var world = Samples.World();
        var app = world.App;
        var settings = app.Settings.General.Groups.Single(group => group.Title == "Setup").Caption ?? "";
        AssertNamesAllKinds(settings);
        Assert.Equal(Words.NetworkUse, settings);
        Assert.Contains(settings, app.Setup.Promises.Select(promise => promise.Text));
        Assert.Contains(app.Welcome.Rows, row => row.Text.Contains(settings, StringComparison.Ordinal));
    }

    [Fact]
    public void HelpNamesWhatTheCommandAndAppSend()
    {
        var copy = Read("src/Cli/Help.cs");
        Assert.Contains("CLI sends configured ntfy alerts", copy, StringComparison.Ordinal);
        AssertNamesAllKinds(copy.Replace("{{Words.NetworkUse}}", Words.NetworkUse, StringComparison.Ordinal));
    }

    [Fact]
    public void ReadmeAndAlertsNameTheirOwnRequestsInTheMacsWords()
    {
        var readme = Read("README.md");
        foreach (var kind in new[] { "**Claude Code.**", "`setup-token`", "**Phone alerts.** The app and CLI send", "**API-key spend.**",
                     "**Updates.**", "**Anonymous usage data.**", "**Bug reports and feature requests.**" })
            Assert.Contains(kind, readme, StringComparison.Ordinal);
        Assert.Contains("Send alerts to your phone through ntfy.sh or your own server.", Read("src/AppModel/AlertsPage.cs"), StringComparison.Ordinal);
        Assert.Contains($"static let networkUse = \"{Words.NetworkUse}\"",
            Read("external/AgentsSessionHopper/Sources/AgentsSessionHopper/SettingsView.swift"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/AppModel/AppModel.cs")]
    [InlineData("src/AppModel/SettingsModel.cs")]
    [InlineData("src/AppModel/AlertsPage.cs")]
    [InlineData("src/AppModel/WelcomeModel.cs")]
    [InlineData("src/AppModel/SetupModel.cs")]
    [InlineData("src/AppModel/AboutPage.cs")]
    [InlineData("src/AppModel/GuideText.cs")]
    [InlineData("src/Cli/Help.cs")]
    [InlineData("src/Core/Words.cs")]
    [InlineData("README.md")]
    [InlineData("CONTRIBUTING.md")]
    [InlineData("SECURITY.md")]
    [InlineData("setup.iss")]
    public void CopyDoesNotRuleOutOtherRequests(string path)
    {
        var copy = Read(path);
        foreach (var claim in new[] { "no network requests of its own", "no network and no sign-ins", "the only requests" })
            Assert.DoesNotContain(claim, copy, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNamesAllKinds(string copy)
    {
        var missing = NetworkKinds.Where(kind => !copy.Contains(kind, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(missing);
    }

    private static string Read(string path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PORTING.md")))
                return File.ReadAllText(Path.Combine(directory.FullName, path));
        }
        throw new DirectoryNotFoundException("Run the network copy tests from a build in the repository.");
    }
}

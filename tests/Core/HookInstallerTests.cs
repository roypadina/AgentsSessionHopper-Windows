using System.Text.Json.Nodes;
using SessionHopper.Platform;

namespace SessionHopper.Tests;

public sealed class HookInstallerTests
{
    [Theory]
    [InlineData("/sample tools/sessionhopper", false)]
    [InlineData(@"C:\Sample Tools\sessionhopper.exe", true)]
    public void TestIsOursForBothCommandForms(string executable, bool windows)
    {
        var args = new JsonObject { ["command"] = executable, ["args"] = new JsonArray("hook", "--profile", "sample") };
        var legacy = new JsonObject { ["command"] = HookInstaller.HookCommand(executable, "sample") };
        Assert.True(HookInstaller.IsOurs(args, "hook"));
        Assert.True(HookInstaller.IsOurs(legacy, "hook"));
        Assert.False(HookInstaller.IsOurs(args, "statusline"));
        Assert.False(HookInstaller.IsOurs(new JsonObject { ["command"] = windows ? @"C:\example.exe" : "/example", ["args"] = new JsonArray("hook") }, "hook"));
    }

    [Theory]
    [InlineData("my-sessionhopper-tools statusline", false)]
    [InlineData("/opt/sessionhopper-extras/bar statusline", false)]
    [InlineData("sessionhopper statusline", true)]
    [InlineData(@"& 'C:\Sample Tools\sessionhopper.exe' statusline --profile work", true)]
    [InlineData("'/Sample Tools/sessionhopper' statusline --profile work", true)]
    public void OnlyTheWholeNameIsOurs(string command, bool ours) =>
        Assert.Equal(ours, HookInstaller.IsOurs(new JsonObject { ["command"] = command }, "statusline"));

    [Theory]
    [InlineData(@"echo C:\x\sessionhopper.exe hook", "hook", false)]
    [InlineData("sessionhopper hook --profile work # mine", "hook", false)]
    [InlineData("'sessionhopper' hook; other", "hook", false)]
    [InlineData("sessionhopper statusline --guard-wait", "statusline", false)]
    [InlineData("'sessionhopper-shim' hook", "hook", true)]
    [InlineData("'/x/sessionhopper' hook --guard-wait", "hook", true)]
    [InlineData("\"C:/Sample Tools/sessionhopper.exe\" statusline --profile work", "statusline", true)]
    [InlineData("'C:/Sample'\\''s Tools/sessionhopper.exe' statusline --profile 'two words'", "statusline", true)]
    [InlineData(@"& 'C:\Sample''s Tools\sessionhopper.exe' statusline --profile 'two words'", "statusline", true)]
    public void TestOnlyEmittedCommandFormsBelongToUs(string command, string kind, bool ours)
    {
        Assert.Equal(ours, HookInstaller.IsOurs(new JsonObject { ["command"] = command }, kind));
        Assert.Equal(ours, StatusLineBridge.IsOurs(command, kind));
    }

    [Fact]
    public void TestProgramAndArgsMustHaveTheEmittedShape()
    {
        var entry = new JsonObject { ["command"] = @"C:\Sample Tools\sessionhopper.exe", ["args"] = new JsonArray("hook", "--guard-wait") };
        Assert.True(HookInstaller.IsOurs(entry, "hook"));
        entry["args"] = new JsonArray("hook", "--profile", "work", "extra");
        Assert.False(HookInstaller.IsOurs(entry, "hook"));
        entry["args"] = new JsonArray("hook");
        entry["command"] = @"echo C:\x\sessionhopper.exe";
        Assert.False(HookInstaller.IsOurs(entry, "hook"));
        entry["command"] = "sessionhopper.cmd";
        Assert.False(HookInstaller.IsOurs(entry, "hook"));
    }

    [Fact]
    public void TestStatusLineUsesTheClaudeShell()
    {
        const string executable = @"C:\Sample's Tools\sessionhopper.exe";
        Assert.Equal("'C:/Sample'\\''s Tools/sessionhopper.exe' statusline --profile work",
            HookInstaller.WindowsStatusLineCommand(executable, "work", @"C:\Sample\bash.exe"));
        Assert.Equal(@"& 'C:\Sample''s Tools\sessionhopper.exe' statusline --profile work",
            HookInstaller.WindowsStatusLineCommand(executable, "work", @"C:\Sample\pwsh.exe"));
    }
}

public sealed class HookInstallerLaterTests : IDisposable
{
    private const string Original = """
        {"model":"opus","hooks":{"StopFailure":[{"hooks":[{"type":"command","command":"my-alert"}]}],"Stop":[{"hooks":[{"type":"command","command":"x"}]}]},"statusLine":{"type":"command","command":"sample-status","padding":1}}
        """;
    private readonly AlertTestFolder box = new();

    public void Dispose() => box.Dispose();

    private Profile Setup(string name, string? settings = null)
    {
        var profile = box.Profile(name);
        Directory.CreateDirectory(profile.Dir);
        if (settings is not null) FileIO.Write(settings, Path.Combine(profile.Dir, "settings.json"));
        return profile;
    }

    /// <summary>Claude Code takes both: a key that is there twice further inside, and the mark PowerShell 5.1 puts in front.</summary>
    [Fact]
    public void SettingsThatClaudeCodeReadsAreNotBroken()
    {
        var profile = Setup("w", "\uFEFF" + """{"env":{"A":"1","A":"2"}}""");
        HookInstaller.Install(profile, box.Env);
        Assert.True(HookInstaller.IsInstalled(profile));
        Assert.Equal("2", FileIO.Str(FileIO.Obj(FileIO.JsonObject(FileIO.Read(Path.Combine(profile.Dir, "settings.json"))), "env"), "A"));
    }

    [Fact]
    public void TestInstallIsIdempotentAndUninstallRestores()
    {
        var profile = Setup("w", Original);
        var env = box.Env;
        var settings = Path.Combine(profile.Dir, "settings.json");
        HookInstaller.Install(profile, env);
        var once = FileIO.Read(settings)!;
        HookInstaller.Install(profile, env);
        Assert.Equal(once, FileIO.Read(settings));
        Assert.True(HookInstaller.IsInstalled(profile));

        var obj = FileIO.JsonObject(once)!;
        var sl = FileIO.Obj(obj, "statusLine");
        var expected = OperatingSystem.IsWindows()
            ? HookInstaller.WindowsStatusLineCommand(env.SelfPath, "w", Os.Processes.UserShell("", env.Vars).Exe)
            : $"'{env.SelfPath}' statusline --profile w";
        Assert.Equal(expected, FileIO.Str(sl, "command"));
        Assert.Equal(1, FileIO.Num(sl, "padding"));
        var failures = FileIO.Arr(FileIO.Obj(obj, "hooks"), "StopFailure")!;
        Assert.Equal(2, failures.Count);
        var ours = (JsonObject)FileIO.Arr((JsonObject)failures[1]!, "hooks")![0]!;
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(env.SelfPath, FileIO.Str(ours, "command"));
            Assert.True(JsonNode.DeepEquals(new JsonArray("hook", "--profile", "w"), ours["args"]));
        }
        Assert.Equal("sample-status", FileIO.Str(FileIO.JsonObject(FileIO.Read(env.Paths.SavedStatusLine("w"))), "command"));

        HookInstaller.Uninstall(profile, env);
        Assert.True(JsonNode.DeepEquals(FileIO.JsonObject(Original), FileIO.JsonObject(FileIO.Read(settings))));
        Assert.False(HookInstaller.IsInstalled(profile));
        var backups = Directory.GetFiles(env.Paths.BackupsDir);
        Assert.NotEmpty(backups);
        Assert.Equal(3, backups.Length);
        Assert.Contains(backups, path => FileIO.ReadString(path) == Original);
    }

    [Fact]
    public void TestInstallWithoutSettingsAndUninstallLeavesEmptyObject()
    {
        var profile = Setup("n");
        HookInstaller.Install(profile, box.Env);
        HookInstaller.Uninstall(profile, box.Env);
        Assert.Empty(FileIO.JsonObject(FileIO.Read(Path.Combine(profile.Dir, "settings.json")))!);
    }

    [Fact]
    public void TestTracesAreFoundWithoutTheStatusLineAndInABrokenFile()
    {
        var profile = Setup("t", "{\"statusLine\":{\"type\":\"command\",\"command\":\"sample-status\"}}");
        var settings = Path.Combine(profile.Dir, "settings.json");
        Assert.False(HookInstaller.HasTraces(profile));
        HookInstaller.Install(profile, box.Env);
        Assert.True(HookInstaller.HasTraces(profile));
        // The user chose another status line since.
        var obj = FileIO.JsonObject(FileIO.Read(settings))!;
        obj["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = "another" };
        FileIO.Write(obj.ToJsonString(), settings);
        Assert.False(HookInstaller.IsInstalled(profile));
        Assert.True(HookInstaller.HasTraces(profile));
        HookInstaller.Uninstall(profile, box.Env);
        Assert.False(HookInstaller.HasTraces(profile));
        Assert.Equal("another", FileIO.Str(FileIO.Obj(FileIO.JsonObject(FileIO.Read(settings)), "statusLine"), "command"));

        FileIO.Write("{ broken \"command\": \"C:/x/sessionhopper.exe\"", settings);
        Assert.True(HookInstaller.HasTraces(profile));
        FileIO.Write("{ broken", settings);
        Assert.False(HookInstaller.HasTraces(profile));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    public void TestRefusesBrokenSettings(string broken)
    {
        var profile = Setup("b", broken);
        Assert.Throws<HopperException>(() => HookInstaller.Install(profile, box.Env));
        Assert.Throws<HopperException>(() => HookInstaller.Uninstall(profile, box.Env));
        Assert.Equal(broken, FileIO.ReadString(Path.Combine(profile.Dir, "settings.json")));
        Assert.False(Directory.Exists(box.Env.Paths.BackupsDir));
    }

    [Fact]
    public void TestLinkAndOtherHooksInItsGroupSurvive()
    {
        var profile = Setup("linked");
        var target = Path.Combine(box.Root, "linked-settings.json");
        FileIO.Write("""
            {"hooks":{"StopFailure":[{"matcher":"*","hooks":[{"type":"command","command":"sample-command"},{"type":"command","command":"sessionhopper hook --profile old"}]}]}}
            """, target);
        var link = Path.Combine(profile.Dir, "settings.json");
        CreateFileLink(link, target);

        HookInstaller.Install(profile, box.Env);
        Assert.NotNull(Os.Files.LinkTarget(link));
        HookInstaller.Uninstall(profile, box.Env);
        Assert.NotNull(Os.Files.LinkTarget(link));
        var group = Assert.IsType<JsonObject>(Assert.Single(FileIO.Arr(FileIO.Obj(FileIO.JsonObject(FileIO.Read(target)), "hooks"), "StopFailure")!));
        Assert.Equal("*", FileIO.Str(group, "matcher"));
        var hook = Assert.IsType<JsonObject>(Assert.Single(FileIO.Arr(group, "hooks")!));
        Assert.Equal("sample-command", FileIO.Str(hook, "command"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestBusySettingsAreLeftAlone(bool install)
    {
        var profile = Setup("work", Original);
        var path = Path.Combine(profile.Dir, "settings.json");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var ex = Assert.Throws<HopperException>(() =>
                install ? HookInstaller.Install(profile, box.Env) : HookInstaller.Uninstall(profile, box.Env));
            Assert.EndsWith("settings.json cannot be read; nothing was changed", ex.Message);
        }
        Assert.Equal(Original, FileIO.ReadString(path));
        Assert.False(Directory.Exists(box.Env.Paths.BackupsDir));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestUnreadableBackupIsKept(bool busy)
    {
        var profile = Setup("work", Original);
        var env = box.Env;
        HookInstaller.Install(profile, env);
        var saved = env.Paths.SavedStatusLine(profile.Name);
        if (busy)
        {
            using (File.Open(saved, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<HopperException>(() => HookInstaller.Uninstall(profile, env));
            Assert.True(HookInstaller.IsInstalled(profile));
            HookInstaller.Uninstall(profile, env);
            Assert.True(JsonNode.DeepEquals(FileIO.JsonObject(Original), FileIO.JsonObject(FileIO.Read(Path.Combine(profile.Dir, "settings.json")))));
            return;
        }
        FileIO.Write("{ broken", saved);
        HookInstaller.Uninstall(profile, env);
        Assert.True(File.Exists(saved));
        Assert.False(HookInstaller.IsInstalled(profile));
    }

    [Theory]
    [InlineData("uninstall")]
    [InlineData("reinstall")]
    [InlineData("bulk")]
    public void TestTwoProfilesUseTheBackupNamedInTheWrapper(string operation)
    {
        if (operation == "bulk" && OperatingSystem.IsWindows()) Assert.Skip("Bulk removal probes the installed Windows shells.");
        var first = Setup("first", Original);
        var second = first with { Name = "second" };
        var env = box.Env;
        HookInstaller.Install(first, env);
        FileIO.Write("""{"command":"stale-status"}""", env.Paths.SavedStatusLine(second.Name));

        if (operation == "bulk")
        {
            new HopperConfig { Profiles = [second] }.Save(env.Paths);
            var errors = new List<string>();
            Assert.True(SessionHopper.Setup.RemoveTraces(env, _ => { }, errors.Add), string.Join("\n", errors));
        }
        else if (operation == "reinstall")
        {
            HookInstaller.Install(second, env);
            Assert.Equal("sample-status", FileIO.Str(FileIO.JsonObject(FileIO.Read(env.Paths.SavedStatusLine(second.Name))), "command"));
            Assert.Equal("sample-status", FileIO.Str(FileIO.JsonObject(FileIO.Read(env.Paths.SavedStatusLine(first.Name))), "command"));
            HookInstaller.Uninstall(first, env);
        }
        else HookInstaller.Uninstall(second, env);

        Assert.True(JsonNode.DeepEquals(FileIO.JsonObject(Original), FileIO.JsonObject(FileIO.Read(Path.Combine(first.Dir, "settings.json")))));
    }

    internal static void CreateFileLink(string link, string target)
    {
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This Windows test account cannot create file symlinks.");
        }
    }
}

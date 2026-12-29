using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using SessionHopper.Platform;

namespace SessionHopper.Tests;

/// <summary>
/// McpShareTests.swift, without its Keychain part: here the store is always Claude Code's own file. Every sign-in is made up.
/// The commands themselves are tested by the Mac's McpShareCLITests (Scripts/parity.sh).
/// </summary>
public sealed class McpShareTests : IDisposable
{
    private const string Mcp = """{"mcpOAuth":{"context7|abc":{"accessToken":"made-up-a"},"atlassian|def":{"accessToken":"made-up-b"}}}""";
    private const string WithAccount = """{"claudeAiOauth":{"accessToken":"made-up-x"},"mcpOAuth":{"context7|abc":{"accessToken":"made-up-a"},"atlassian|def":{"accessToken":"made-up-b"}}}""";
    private const string SignedOut = """{"mcpOAuth":{}}""", Token = "sk-ant-oat01-made-up";

    private readonly AlertTestFolder box = new();
    private string Store => Path.Combine(box.Root, "store");
    private string SignIns => Path.Combine(Store, ".credentials.json");
    private string Backup => Path.Combine(Store, "mcp-backup.json");

    public void Dispose() => box.Dispose();

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();
    private static McpContents Holds(string text) => McpContents.Of(Json(text));
    private static string[] Keys(JsonObject? o) => [.. (o ?? []).Select(p => p.Key).Order(StringComparer.Ordinal)];
    private static List<string> ServersIn(string file) => McpShare.Servers(FileIO.JsonObject(File.ReadAllBytes(file)));

    private void Put(string file, string text)
    {
        Os.Files.MakePrivateFolder(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private HopperEnvironment With(params (string Name, string Value)[] vars) => box.Env with { Vars = vars.ToDictionary(v => v.Name, v => v.Value) };

    private Profile OnToken(string name, bool share, string? kind = null)
    {
        var file = Path.Combine(box.Root, "keys", name);
        Gateway.WritePrivate(Encoding.UTF8.GetBytes(Token), file);
        return box.Profile(name) with { KeyFile = file, McpShare = share ? true : null, Kind = kind };
    }

    private Profile WithoutToken(string name) => box.Profile(name) with { KeyFile = Path.Combine(box.Root, "no-such-key") };

    // MARK: The coordinator's two safety points

    /// <summary>Stored MCP sign-ins never reach an API-key or gateway profile: not by its own switch, not from the session it is started in.</summary>
    [Fact]
    public void Shared_sign_ins_never_reach_an_api_key_profile()
    {
        Put(SignIns, Mcp);
        var shared = OnToken("shared", share: true);
        foreach (var kind in new[] { Gateway.OpenRouter, Gateway.Anthropic })
        {
            var api = OnToken("api", share: true, kind) with { Models = new() { ["opus"] = "made-up-model" } };
            new HopperConfig { McpStore = Store, Profiles = [shared, api] }.Save(box.Env.Paths);
            var env = With((McpShare.EnvVar, Store), ("DISABLE_LOGIN_COMMAND", "1"), ("DISABLE_LOGOUT_COMMAND", "1"), ("CLAUDE_CODE_OAUTH_TOKEN", Token), (Gateway.TokenOwner, "shared"));

            var child = LaunchPlan.ChildEnvironment(env.Vars, api, "s", env, null);
            Assert.False(child.ContainsKey(McpShare.EnvVar), kind);
            Assert.False(child.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN"), kind);
            Assert.DoesNotContain(child.Values, v => v.Contains("made-up-a", StringComparison.Ordinal));
            // Even with a token beside it.
            var vars = env.Vars;
            vars.Remove(McpShare.EnvVar);
            McpShare.Apply(vars, api, env);
            Assert.False(vars.ContainsKey(McpShare.EnvVar), kind);

            // Nor as its key: the store and the backup are JSON, and that is never a key.
            McpShare.Guard(Store);
            foreach (var file in new[] { SignIns, Backup })
            {
                Gateway.WritePrivate(File.ReadAllBytes(file), file);
                var refused = Assert.Throws<HopperException>(() => Gateway.Key(api with { KeyFile = file }, env)).Message;
                Assert.DoesNotContain("made-up", refused);
            }
        }
    }

    /// <summary>Sign-ins the user removed never come back by themselves, however often the store is checked and whoever starts next.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(SignedOut)]
    [InlineData("{}")]
    public void Removed_sign_ins_never_come_back(string? left)
    {
        var profile = OnToken("shared", share: true);
        new HopperConfig { McpStore = Store, Profiles = [profile] }.Save(box.Env.Paths);
        Put(SignIns, Mcp);
        McpShare.Guard(Store);
        Assert.Equal(["atlassian", "context7"], ServersIn(Backup));

        if (left is null) File.Delete(SignIns); else File.WriteAllText(SignIns, left);
        for (var i = 0; i < 2; i++)
        {
            McpShare.Guard(Store);
            Assert.Equal(Store, LaunchPlan.ChildEnvironment(box.Env.Vars, profile, "s", box.Env, null)[McpShare.EnvVar]);
            McpShare.GuardIfShared(With((McpShare.EnvVar, Store)));
            Assert.Equal(left, File.Exists(SignIns) ? File.ReadAllText(SignIns) : null);
        }
        // Signed out of the last server: gone from the backup as well.
        if (left == SignedOut)
        {
            Assert.Empty(ServersIn(Backup));
            Assert.Throws<HopperException>(() => McpShare.Restore(Store));
            Assert.Equal(SignedOut, File.ReadAllText(SignIns));
        }
        McpShare.Clear(Store);
        McpShare.Guard(Store);
        Assert.False(File.Exists(SignIns) || File.Exists(Backup));
    }

    // MARK: The plan

    [Fact]
    public void AccountLoginIsStrippedAndMcpBackedUp()
    {
        var plan = McpShare.Plan(Holds(WithAccount), null);
        Assert.Equal(["mcpOAuth"], Keys(plan.Store));
        Assert.Equal(["atlassian", "context7"], McpShare.Servers(plan.Backup));
        Assert.Equal(["mcpOAuth"], Keys(plan.Backup));
    }

    [Fact]
    public void UnchangedStoreWritesNothing()
    {
        // The order of the names does not make it another one.
        var plan = McpShare.Plan(Holds(Mcp), Json("""{"mcpOAuth":{"atlassian|def":{"accessToken":"made-up-b"},"context7|abc":{"accessToken":"made-up-a"}}}"""));
        Assert.Null(plan.Store);
        Assert.Null(plan.Backup);
        Assert.Empty(plan.Notes);
    }

    [Fact]
    public void KeepsBackupAfterLogoutDeletedTheStore()
    {
        var plan = McpShare.Plan(new(McpKind.Missing), Json(Mcp));
        Assert.Null(plan.Store);
        Assert.Null(plan.Backup);
        Assert.Contains("mcp restore", Assert.Single(plan.Notes));
        Assert.Contains("mcp clear", plan.Notes[0]);
    }

    [Fact]
    public void KeepsBackupAfterLoginWipedTheMcpLogins()
    {
        var plan = McpShare.Plan(Holds("""{"claudeAiOauth":{"accessToken":"made-up-x"},"mcpOAuth":{}}"""), Json(Mcp));
        Assert.NotNull(plan.Store);
        Assert.Empty(plan.Store);
        Assert.Null(plan.Backup);
        Assert.Null(McpShare.Plan(McpContents.Of(plan.Store), Json(Mcp)).Backup);
    }

    [Fact]
    public void LoggingOutOfTheLastMcpServerIsNotUndone()
    {
        var plan = McpShare.Plan(Holds(SignedOut), Json(Mcp));
        Assert.Null(plan.Store);
        Assert.NotNull(plan.Backup);
        Assert.Empty(McpShare.Servers(plan.Backup));
    }

    [Fact]
    public void InvalidJsonAndEmptyStoreAreLeftAlone()
    {
        var invalid = McpShare.Plan(new(McpKind.Invalid), Json(Mcp));
        Assert.Null(invalid.Store);
        Assert.Null(invalid.Backup);
        var empty = McpShare.Plan(new(McpKind.Missing), null);
        Assert.Null(empty.Store);
        Assert.Null(empty.Backup);
        Assert.Empty(empty.Notes);
    }

    // MARK: The guard

    [Fact]
    public void GuardStripsAndBacksUpWithoutRestoringOnDisk()
    {
        Put(SignIns, WithAccount);
        Assert.Equal(["removed an account login from the shared MCP store"], McpShare.Guard(Store));
        Assert.Equal(["mcpOAuth"], Keys(FileIO.JsonObject(File.ReadAllBytes(SignIns))));
        Assert.Equal(["atlassian", "context7"], ServersIn(Backup));
        foreach (var path in new[] { Store, SignIns, Backup }) Assert.Equal([], Os.Files.OthersWithAccess(path) ?? ["not known"]);

        File.Delete(SignIns);
        Assert.Contains("mcp restore", Assert.Single(McpShare.Guard(Store)));
        Assert.False(File.Exists(SignIns));
        Assert.Equal(["atlassian", "context7"], ServersIn(Backup));

        File.WriteAllText(SignIns, "{not json");
        Assert.Equal(["the shared MCP store is not valid JSON; left alone"], McpShare.Guard(Store));
        Assert.Equal("{not json", File.ReadAllText(SignIns));
    }

    [Fact]
    public void AStoreThatCannotBeUsedLeavesTheProfileOnItsOwn()
    {
        Directory.CreateDirectory(Path.Combine(Store, ".credentials.json"));
        var profile = OnToken("shared", share: true);
        new HopperConfig { McpStore = Store, Profiles = [profile] }.Save(box.Env.Paths);
        Assert.Throws<HopperException>(() => McpShare.Guard(Store));
        var child = LaunchPlan.ChildEnvironment(box.Env.Vars, profile, "s", box.Env, null);
        Assert.False(child.ContainsKey(McpShare.EnvVar));
        Assert.False(child.ContainsKey("DISABLE_LOGIN_COMMAND"));
        Assert.Equal(Token, child["CLAUDE_CODE_OAUTH_TOKEN"]);
    }

    [Fact]
    public void GuardRefusesALinkedStoreFile()
    {
        var elsewhere = Path.Combine(box.Root, "elsewhere.json");
        File.WriteAllText(elsewhere, WithAccount);
        Os.Files.MakePrivateFolder(Store);
        try { File.CreateSymbolicLink(SignIns, elsewhere); }
        catch (IOException) when (OperatingSystem.IsWindows()) { return; } // Windows without the right to make links.
        Assert.Throws<HopperException>(() => McpShare.Guard(Store));
        Assert.Equal(WithAccount, File.ReadAllText(elsewhere));
    }

    [Fact]
    public void AHeldStoreIsNotWaitedForWithoutEnd()
    {
        Os.Files.MakePrivateFolder(Store);
        using var held = Os.Files.TryLock(Path.Combine(Store, ".guard.lock"));
        Assert.NotNull(held);
        Assert.Contains("locked", Assert.Throws<HopperException>(() => McpShare.Guard(Store, tries: 2)).Message);
    }

    [Theory]
    [InlineData(Mcp)]
    [InlineData(WithAccount)]
    public void GuardSkipsBothWritesIfStoreChanged(string original)
    {
        var store = new Fake(Holds(original), Holds("{}"));
        Assert.Contains("changed", Assert.Single(McpShare.Guard(store)));
        Assert.Empty(store.Changes);
    }

    [Fact]
    public void ABackupThatCannotBeWrittenDoesNotCostTheSession()
    {
        var store = new Fake(Holds(Mcp), Holds(Mcp)) { FailBackup = true };
        Assert.Contains("could not be backed up", Assert.Single(McpShare.Guard(store)));
    }

    [Fact]
    public void RestoreRefusesWhenMissingStoreBecomesInvalid()
    {
        var store = new Fake(new(McpKind.Missing), new(McpKind.Invalid)) { Backup = Json(Mcp) };
        Assert.Contains("changed", Assert.Throws<HopperException>(() => McpShare.Restore(store)).Message);
        Assert.Empty(store.Changes);
    }

    [Fact]
    public void RestoreBringsBackWhatTheUserAsksFor()
    {
        Put(Backup, Mcp);
        Assert.Equal(["atlassian", "context7"], McpShare.Restore(Store));
        Assert.True(JsonNode.DeepEquals(Json(Mcp), Json(File.ReadAllText(SignIns))));
        Assert.Contains("already has MCP logins", Assert.Throws<HopperException>(() => McpShare.Restore(Store)).Message);
        File.WriteAllText(Path.Combine(Store, "unrelated"), "keep");
        McpShare.Clear(Store);
        Assert.False(File.Exists(SignIns) || File.Exists(Backup));
        Assert.True(File.Exists(Path.Combine(Store, "unrelated")));
    }

    [Fact]
    public void HookGuardIsANoOpOutsideTheStore()
    {
        var other = Path.Combine(box.Root, "other");
        new HopperConfig { McpStore = Store }.Save(box.Env.Paths);
        McpShare.GuardIfShared(box.Env);
        McpShare.GuardIfShared(With((McpShare.EnvVar, other)));
        Assert.False(Directory.Exists(Store) || Directory.Exists(other));

        foreach (var name in new[] { "Stop", "SessionStart" })
        {
            Put(SignIns, WithAccount);
            var env = With((McpShare.EnvVar, Store), ("SESSIONHOPPER_SESSION_ID", "aaaaaaaa-0000-0000-0000-000000000009"));
            HookHandler.Handle(Encoding.UTF8.GetBytes($$"""{"hook_event_name":"{{name}}","session_id":"aaaaaaaa-0000-0000-0000-000000000009"}"""), env, null);
            Assert.Equal(["mcpOAuth"], Keys(FileIO.JsonObject(File.ReadAllBytes(SignIns))));
        }
    }

    // MARK: Who gets it

    [Fact]
    public void OnlyOptedInTokenProfilesGetTheStore()
    {
        Profile[] profiles = [WithoutToken("first"), OnToken("shared", share: true), WithoutToken("notoken") with { McpShare = true }, OnToken("own", share: false)];
        new HopperConfig { McpStore = Store, Profiles = [.. profiles] }.Save(box.Env.Paths);
        // Started from inside a shared session: the inherited store must not leak into other profiles.
        var env = With((McpShare.EnvVar, Store), ("DISABLE_LOGIN_COMMAND", "1"), ("DISABLE_LOGOUT_COMMAND", "1"));
        Dictionary<string, string> Child(int i) => LaunchPlan.ChildEnvironment(env.Vars, profiles[i], "s", env, null);
        var shared = Child(1);
        Assert.Equal((Store, "1", "1", Token), (shared[McpShare.EnvVar], shared["DISABLE_LOGIN_COMMAND"], shared["DISABLE_LOGOUT_COMMAND"], shared["CLAUDE_CODE_OAUTH_TOKEN"]));
        foreach (var i in new[] { 0, 2, 3 })
        {
            Assert.False(Child(i).ContainsKey(McpShare.EnvVar), profiles[i].Name);
            Assert.False(Child(i).ContainsKey("DISABLE_LOGOUT_COMMAND"), profiles[i].Name);
        }
        Assert.True(McpShare.HasToken(profiles[1], env));
        Assert.False(McpShare.HasToken(profiles[2], env));
        Assert.True(McpShare.InSharedSession(env));
        // A login check asks about the profile's own account.
        Assert.False(Claude.AuthEnvironment(profiles[1], env).ContainsKey(McpShare.EnvVar));
    }

    [Fact]
    public void AnotherProfilesTokenIsNotInherited()
    {
        Profile first = WithoutToken("first"), second = WithoutToken("second");
        new HopperConfig { Profiles = [first, second] }.Save(box.Env.Paths);
        var env = With(("CLAUDE_CODE_OAUTH_TOKEN", Token), (Gateway.TokenOwner, "second"));
        var vars = env.Vars;
        Gateway.ApplyClaudeToken(ref vars, first, env);
        Assert.False(vars.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN"));
        vars = new() { ["CLAUDE_CODE_OAUTH_TOKEN"] = Token };
        Gateway.ApplyClaudeToken(ref vars, first, With(("CLAUDE_CODE_OAUTH_TOKEN", Token)));
        Assert.Equal(Token, vars["CLAUDE_CODE_OAUTH_TOKEN"]);
    }

    [Fact]
    public void ConfigWithoutTheNewKeysStillLoads()
    {
        Directory.CreateDirectory(box.Env.Paths.Root);
        File.WriteAllText(box.Env.Paths.Config, """{"profiles":[{"name":"a","dir":"/p/a","exportConfigDir":true}]}""");
        var config = HopperConfig.Load(box.Env.Paths);
        Assert.Null(config.McpStore);
        Assert.Null(config.Profiles[0].McpShare);
        Assert.Equal(Path.Combine(box.Env.Home, ".claude-mcp-store"), McpShare.Store(config, box.Env.Home));
    }

    // MARK: The store's folder

    [Fact]
    public void AProfileCannotBeMadeInTheStore()
    {
        var home = box.Env.Home;
        var standard = Path.Combine(home, ".claude-mcp-store");
        Assert.Throws<HopperException>(() => Profiles.Create("mcp-store", standard, null, home, shareSetup: false));
        Assert.False(Directory.Exists(standard));

        var custom = Path.Combine(home, ".claude-custom");
        new HopperConfig { McpStore = "~/.claude-custom" }.Save(box.Env.Paths);
        Assert.Throws<HopperException>(() => Profiles.Create("custom", custom, null, home, shareSetup: false, paths: box.Env.Paths));
        Assert.False(Directory.Exists(custom));
    }

    [Fact]
    public void ImportSkipsTheStoreAndDotNames()
    {
        foreach (var name in new[] { ".claude-mcp-store", ".claude-.hidden", ".claude-work" })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(box.Env.Home, name)).FullName, "settings.json"), "{}");
        Assert.Equal(["work"], Profiles.FindNew(box.Env.Home, new()).Select(p => p.Name));
        Assert.DoesNotContain(Profiles.Discover(box.Env.Home), p => p.Name.StartsWith('.'));
    }

    [Fact]
    public void TheStoreCannotOverlapAProfile()
    {
        var work = box.Profile("work");
        Directory.CreateDirectory(work.Dir);
        // A junction on Windows.
        var link = Path.Combine(box.Root, "alias");
        Os.Files.LinkFolder(link, work.Dir);
        // One whose folder does not exist yet.
        Profile future = box.Profile("future"), target = box.Profile("future-target");
        Directory.CreateDirectory(target.Dir);
        Os.Files.LinkFolder(future.Dir, target.Dir);
        Directory.Delete(target.Dir);
        var config = new HopperConfig { Profiles = [work, future] };
        string? Refused(string dir) => McpShare.StoreRefusal(dir, config, box.Env);
        foreach (var dir in new[] { work.Dir, box.Root, box.Env.Home, Path.Combine(work.Dir, "nested"), Path.Combine(link, "missing"), target.Dir, Path.Combine(future.Dir, "nested"), Path.Combine(box.Env.Home, ".claude") })
            Assert.Contains("overlaps", Refused(dir));
        if (OperatingSystem.IsWindows()) Assert.Contains("overlaps", Refused(work.Dir.ToUpperInvariant()));

        var removed = Path.Combine(box.Root, "removed");
        Put(Path.Combine(removed, ".credentials.json"), WithAccount);
        Assert.Contains("account login", Refused(removed));
        Assert.Contains("on this PC", Refused(@"\\server\share\store"));
        // Beside a profile whose name it starts with.
        Assert.Null(Refused(work.Dir + "-store"));
        Assert.Null(Refused(Store));
    }

    [Fact]
    public void AStoreOthersCanOpenIsNotUsed()
    {
        if (!OperatingSystem.IsWindows()) return;
        Put(SignIns, WithAccount);
        var folder = new DirectoryInfo(Store);
        var rights = folder.GetAccessControl();
        rights.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        folder.SetAccessControl(rights);
        Assert.Contains("can open", McpShare.StoreRefusal(Store, new(), box.Env));
        Assert.Contains("can open", Assert.Throws<HopperException>(() => McpShare.Guard(Store)).Message);
        Assert.Equal(WithAccount, File.ReadAllText(SignIns));
        var profile = OnToken("shared", share: true);
        new HopperConfig { McpStore = Store, Profiles = [profile] }.Save(box.Env.Paths);
        Assert.False(LaunchPlan.ChildEnvironment(box.Env.Vars, profile, "s", box.Env, null).ContainsKey(McpShare.EnvVar));
    }

    // MARK: What people see

    [Fact]
    public void StatusNamesServersAndNeverShowsASignIn()
    {
        Put(SignIns, WithAccount);
        McpShare.Guard(Store);
        var config = new HopperConfig { McpStore = Store, Profiles = [OnToken("shared", share: true), WithoutToken("notoken") with { McpShare = true }, OnToken("own", share: false)] };
        var text = string.Join("\n", McpShare.StatusLines(config, box.Env));
        Assert.Contains("shared: shares MCP logins", text);
        Assert.Contains("notoken: share is on, but it has no setup-token", text);
        Assert.Contains("own: own MCP logins", text);
        Assert.Contains("MCP logins: atlassian, context7", text);
        Assert.Contains("backup of the MCP logins: atlassian, context7", text);
        Assert.DoesNotContain("made-up", text);
        Assert.Equal(["own: own MCP logins"], McpShare.StatusLines(new() { Profiles = [config.Profiles[2]] }, box.Env));
    }

    [Fact]
    public void AClaudeThatKnowsTheVariableIsFoundAcrossParts()
    {
        var file = Path.Combine(box.Root, "claude");
        var name = Encoding.ASCII.GetBytes(McpShare.EnvVar);
        File.WriteAllBytes(file, [.. new byte[(1 << 20) - 10], .. name, .. new byte[50]]);
        Assert.True(McpShare.KnownBy(file));
        File.WriteAllBytes(file, [.. new byte[(1 << 20) - 10], .. name[..^1], .. new byte[50]]);
        Assert.False(McpShare.KnownBy(file));
    }

    private sealed class Fake(params McpContents[] reads) : IMcpStore
    {
        private readonly Queue<McpContents> reads = new(reads);
        internal JsonObject? Backup { get; init; }
        internal bool FailBackup { get; init; }
        internal List<string> Changes { get; } = [];
        public McpContents Read() => reads.Dequeue();
        public void Write(JsonObject value) => Changes.Add("write store");
        public JsonObject? ReadBackup() => Backup;
        public void WriteBackup(JsonObject value)
        {
            if (FailBackup) throw new HopperException("no");
            Changes.Add("write backup");
        }
    }
}

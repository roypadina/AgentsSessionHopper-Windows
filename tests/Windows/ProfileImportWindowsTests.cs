using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using SessionHopper.Platform;

namespace SessionHopper.Tests;

[SupportedOSPlatform("windows")]
public sealed class ProfileImportWindowsTests : IDisposable
{
    public static bool OnWindows => OperatingSystem.IsWindows();
    private const string Only = "Windows only";
    private readonly string root = Directory.CreateTempSubdirectory("hopper-profile-import-").FullName;
    private readonly WindowsFiles files = new();
    private HopperEnvironment Env => new(Home(), Path.Combine(root, "state"), Path.Combine(root, "sessionhopper.exe"),
        claudeBin: Path.Combine(root, "no-claude.exe")) { Vars = new() };

    private string Home(params string[] parts) => Path.Combine([root, "home", .. parts]);

    private ProfileImport.Plan Plan(params (string Name, string Folder)[] entries)
    {
        var env = Env;
        var settings = new HopperConfig { Profiles = [.. entries.Select(e => new Profile(e.Name, Home(e.Folder), e.Folder != ".claude"))] };
        // Export from a different, clean home so its file names are explicit even if a target is linked here.
        var from = Path.Combine(root, "source");
        foreach (var p in settings.Profiles) p.Dir = Path.Combine(from, Path.GetFileName(p.Dir));
        var file = ProfileFile.Read(ProfileFile.Export(settings, from).Data);
        var source = ProfileImport.SnapshotOf(env.Paths);
        return ProfileImport.MakePlan(file, source, ProfileImport.FactsFor(file, source, env), env);
    }

    [Fact(Skip = Only, SkipUnless = nameof(OnWindows))]
    public void JunctionBufferRejectsOversizedPaths()
    {
        Assert.Equal(16384, WindowsFiles.JunctionData(new string('a', 4089)).Length);
        foreach (var length in new[] { 4090, 32768 })
            Assert.Throws<IOException>(() => WindowsFiles.JunctionData(new string('a', length)));
    }

    [Fact(Skip = Only, SkipUnless = nameof(OnWindows))]
    public void ApplyCreatesPrivateFoldersAndVerifiesAJunctionToRealProjects()
    {
        Directory.CreateDirectory(Home());
        var env = Env;
        var world = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var home = new DirectoryInfo(Home());
        var rights = home.GetAccessControl();
        rights.AddAccessRule(new(world, FileSystemRights.ReadData, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        home.SetAccessControl(rights);

        var plan = Plan(("work", ".claude-work"), ("default", ".claude"));
        Assert.Contains(@"new folder at ~\.claude-work", plan.Adds[0]);
        var applied = ProfileImport.Apply(plan, env);
        Assert.Equal(["work", "default"], applied.Added.Select(p => p.Name));
        var projects = Home(".claude", "projects");
        var junction = Home(".claude-work", "projects");
        Assert.Equal(FileKind.Link, files.Kind(junction));
        Assert.Equal(projects, files.LinkTarget(junction), ignoreCase: true);
        Assert.True(files.Same(junction, projects));
        using var identity = WindowsIdentity.GetCurrent();
        foreach (var folder in new[] { Home(".claude"), Home(".claude-work"), projects, Assert.Single(Directory.EnumerateDirectories(env.Paths.BackupsDir)) })
        {
            Assert.Empty(files.OthersWithAccess(folder)!);
            var acl = new DirectoryInfo(folder).GetAccessControl();
            Assert.True(acl.AreAccessRulesProtected);
            Assert.Equal(identity.User, acl.GetOwner(typeof(SecurityIdentifier)));
        }
        Assert.Throws<IOException>(() => files.MakePrivateFolderExclusive(Home(".CLAUDE-WORK")));
        Assert.Throws<IOException>(() => files.MakePrivateFolderExclusive(junction));
        File.WriteAllText(Path.Combine(projects, "keep"), "made-up history");
        ProfileImport.UndoImport(Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(env)), env);
        Assert.Equal("made-up history", File.ReadAllText(Path.Combine(junction, "keep")));
    }

    [Fact(Skip = Only, SkipUnless = nameof(OnWindows))]
    public void RefusesJunctionsAndSymlinksIncludingBrokenEntriesAndAdoptsActualCase()
    {
        Directory.CreateDirectory(Home("target"));
        File.WriteAllText(Home("target", "settings.json"), "{}");
        Directory.CreateDirectory(Home("gone"));
        files.LinkFolder(Home(".claude-junction"), Home("target"));
        files.LinkFolder(Home(".claude-broken"), Home("gone"));
        Directory.Delete(Home("gone"));
        Directory.CreateSymbolicLink(Home(".claude-symbolic"), Home("target"));
        Directory.CreateSymbolicLink(Home(".claude-dangling"), Home("gone"));
        Directory.CreateDirectory(Home(".CLAUDE-ADOPT"));
        File.WriteAllText(Home(".CLAUDE-ADOPT", "settings.json"), "made-up settings");
        var plan = Plan(("junction", ".claude-junction"), ("broken", ".claude-broken"), ("symbolic", ".claude-symbolic"),
            ("dangling", ".claude-dangling"), ("adopt", ".claude-adopt"));
        Assert.Equal(4, plan.LeftOut.Count);
        Assert.All(plan.LeftOut, line => Assert.Contains("cannot be used", line));
        Assert.Contains(@"from ~\.CLAUDE-ADOPT", Assert.Single(plan.Adds));
        var profile = Assert.Single(ProfileImport.Apply(plan, Env).Added);
        Assert.Equal(Home(".CLAUDE-ADOPT"), profile.Dir);
        Assert.Equal("made-up settings", File.ReadAllText(Home(".CLAUDE-ADOPT", "settings.json")));
        Assert.False(Directory.Exists(Home(".CLAUDE-ADOPT", "projects")));
    }

    [Fact(Skip = Only, SkipUnless = nameof(OnWindows))]
    public void DefaultFolderUsesDefaultSignInWithAnyCase()
    {
        Directory.CreateDirectory(Home(".CLAUDE"));
        var plan = Plan(("base", ".CLAUDE"));
        Assert.Contains(@"~\.CLAUDE", Assert.Single(plan.Adds));
        Assert.Contains("It uses Claude's default sign-in.", plan.Adds[0]);
        Assert.False(Assert.Single(ProfileImport.Apply(plan, Env).Added).ExportConfigDir);
    }

    [Fact(Skip = Only, SkipUnless = nameof(OnWindows))]
    public void RollbackRemovesOnlyTheOwnedJunctionAndDoesNotFollowOrRecursivelyDelete()
    {
        var env = Env;
        var projects = Directory.CreateDirectory(Home(".claude", "projects")).FullName;
        File.WriteAllText(Path.Combine(projects, "keep"), "made-up history");
        new HopperConfig { Profiles = [new("default", Home(".claude"), false)] }.Save(env.Paths);
        var before = File.ReadAllBytes(env.Paths.Config);
        var plan = Plan(("work", ".claude-work"), ("spare", ".claude-spare"));
        var otherFolder = Home(".claude-work", "other");
        var firstJunction = Home(".claude-work", "projects");
        var secondJunction = Home(".claude-spare", "projects");
        Assert.Throws<HopperException>(() => ProfileImport.Apply(plan, env, Gateway.StoredKeyFor, files.MakePrivateFolderExclusive, (_, _) =>
        {
            Assert.True(files.Same(firstJunction, projects));
            Assert.True(files.Same(secondJunction, projects));
            // The first profile keeps a file that arrived during import. The second junction's replacement is someone else's.
            File.WriteAllText(otherFolder, "new file");
            Directory.Move(secondJunction, Home("moved-junction"));
            files.LinkFolder(secondJunction, projects);
            throw new IOException("induced save failure");
        }));
        Assert.Equal(before, File.ReadAllBytes(env.Paths.Config));
        Assert.Equal("made-up history", File.ReadAllText(Path.Combine(projects, "keep")));
        Assert.Equal("new file", File.ReadAllText(otherFolder));
        Assert.Equal(FileKind.Missing, files.Kind(firstJunction));
        Assert.True(files.Same(secondJunction, projects));
        Assert.True(files.Same(Home("moved-junction"), projects));
        Assert.False(LoginStore.SignedOut("work", env.Paths));
        Assert.False(LoginStore.SignedOut("spare", env.Paths));
        Assert.Null(ProfileImport.PlanUndo(env));
    }

    public void Dispose() => TestFolders.Remove(root);
}

using SessionHopper.Platform;

namespace SessionHopper.Tests;

public sealed class ProfileImportTests : IDisposable
{
    private readonly ProfileFileWorld world = new();
    private HopperEnvironment Env => world.Env;
    private StatePaths Paths => world.Paths;
    private string Home(params string[] parts) => world.Home(parts);

    [Fact]
    public void DefaultBasePaidConsentAndUndoWithoutOriginalConfig()
    {
        string[] entries = ["""{"name":"work","extraUsage":true,"extraPriority":7}""", """{"name":"default","folder":".claude"}"""];
        var preview = world.Plan(entries);
        Assert.True(preview.HasPaidUse);
        Assert.False(preview.Choices.AllowPaid);
        var applied = ProfileImport.Apply(preview, Env);
        Assert.Equal([ProfileImport.Login.State.NotChecked, ProfileImport.Login.State.NotChecked], applied.Logins.Select(l => l.Status));
        var saved = HopperConfig.Load(Paths);
        Assert.Equal(["work", "default"], saved.Profiles.Select(p => p.Name));
        Assert.Equal([false, false], saved.Profiles.Select(p => p.ExtraUsage));
        Assert.Equal([false, false], saved.Profiles.Select(p => p.Warmup?.Enabled));
        Assert.True(LoginStore.SignedOut("work", Paths));
        Assert.True(LoginStore.SignedOut("default", Paths));
        Assert.False(saved.Profiles[1].ExportConfigDir);
        Assert.True(Os.Files.Same(Home(".claude", "projects"), Home(".claude-work", "projects")));
        Assert.Equal(["projects"], Directory.EnumerateFileSystemEntries(Home(".claude-work")).Select(Path.GetFileName));
        var backup = Assert.Single(Directory.EnumerateDirectories(Paths.BackupsDir));
        Assert.Empty(Os.Files.OthersWithAccess(backup)!);
        Assert.True(File.Exists(Path.Combine(backup, "no-before")));
        Assert.True(File.Exists(Path.Combine(backup, "complete.json")));

        var undo = Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env));
        Assert.Contains(undo.Sentences, line => line.Contains(Env.Tilde(Home(".claude-work"))));
        ProfileImport.UndoImport(undo, Env);
        Assert.False(File.Exists(Paths.Config));
        Assert.Null(ProfileImport.PlanUndo(Env));
        Assert.True(Directory.Exists(Home(".claude-work")));
        Assert.True(File.Exists(Paths.RemovedProfiles));
        var adopted = world.Plan(entries, choices: new(AllowPaid: true));
        Assert.Contains("Check that it is the right account", adopted.Adds[0]);
        ProfileImport.Apply(adopted, Env);
        Assert.Equal([true, false], HopperConfig.Load(Paths).Profiles.Select(p => p.ExtraUsage));
    }

    [Fact]
    public void ExistingProfilesAndSettingsOptIn()
    {
        var root = Home(".claude");
        FileIO.Write("""{"hooks":{"example":"made-up"}} """, Path.Combine(root, "settings.json"));
        var config = new HopperConfig
        {
            Profiles = [new("Default", root, true, priority: 4, label: "Local") { ExtraUsage = true, Warmup = new() { Enabled = true } }],
            ParkBeforePaid = false, OnSwitch = "made-up command",
            Alerts = new() { NtfyTopic = "local-topic", Rules = new()
            {
                ["*"] = new() { ["paid"] = new(mac: true, ntfy: true) },
                ["Default"] = new() { ["paid"] = new(mac: true) }
            } }
        };
        world.Store(config);
        var before = File.ReadAllBytes(Paths.Config);
        string[] entries =
        [
            """{"name":"default","folder":".claude-other","label":"Incoming","priority":2}""",
            """{"name":"work","label":"Local"}"""
        ];
        const string settings = """{"guardIdleMinutes":22.5,"popups":{"*":{"paid":false},"default":{"switch":true}}}""";
        var normal = world.Plan(entries, settings);
        Assert.Contains("'Default' stays as it is.", normal.Stays);
        Assert.Contains(normal.LeftOut, line => line.Contains("without its label"));
        var optedIn = world.Plan(entries, settings, new(Settings: true));
        Assert.Contains("'Default': Priority: 4 → 2.", optedIn.Changes);
        ProfileImport.Apply(optedIn, Env);
        var now = HopperConfig.Load(Paths);
        Assert.Equal(["Default", "work"], now.Profiles.Select(p => p.Name));
        Assert.Equal(root, now.Profiles[0].Dir);
        Assert.True(now.Profiles[0].ExportConfigDir);
        Assert.True(now.Profiles[0].ExtraUsage);
        Assert.True(now.Profiles[0].Warmup?.Enabled);
        Assert.Equal("Local", now.Profiles[1].Label);
        Assert.False(now.Profiles[1].ExtraUsage);
        Assert.Equal(22.5, now.GuardIdleMinutes);
        Assert.Equal(config.OnSwitch, now.OnSwitch);
        Assert.Equal("local-topic", now.Alerts.NtfyTopic);
        Assert.Equal(new AlertRule(mac: false, ntfy: true), now.Alerts.Rules["*"]["paid"]);
        Assert.Equal(new AlertRule(mac: true), now.Alerts.Rules["Default"]["paid"]);
        Assert.Equal(new AlertRule(mac: true), now.Alerts.Rules["Default"]["switch"]);
        Assert.False(File.Exists(Home(".claude-work", "settings.json")));
        ProfileImport.UndoImport(Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env)), Env);
        Assert.Equal(before, File.ReadAllBytes(Paths.Config));
    }

    [Fact]
    public void UndoRestoresTheOriginalConfigBytes()
    {
        var before = System.Text.Encoding.Unicode.GetPreamble()
            .Concat(System.Text.Encoding.Unicode.GetBytes("{ \"autoMove\": true }\r\n")).ToArray();
        FileIO.Write(before, Paths.Config);
        ProfileImport.Apply(world.Plan(["""{"name":"work"}"""]), Env);
        var backup = Assert.Single(Directory.EnumerateDirectories(Paths.BackupsDir));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(backup, "before.json")));
        Assert.Equal(File.ReadAllBytes(Paths.Config), File.ReadAllBytes(Path.Combine(backup, "after.json")));
        ProfileImport.UndoImport(Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env)), Env);
        Assert.Equal(before, File.ReadAllBytes(Paths.Config));
    }

    [Fact]
    public void ConflictsAndAdoptionNeverOpenProfileFiles()
    {
        Directory.CreateDirectory(Home(".claude"));
        world.Store(new HopperConfig
        {
            Profiles = [new("local", Home(".claude"), false), new("api", Env.Home, false, kind: Gateway.Anthropic)],
            McpStore = Home(".claude-store")
        });
        Directory.CreateSymbolicLink(Home(".claude-linked"), Home("gone"));
        Directory.CreateDirectory(Home(".claude-unsafe"));
        File.CreateSymbolicLink(Home(".claude-unsafe", ".credentials.json"), world.At("other"));
        FileIO.Write("made-up settings", Home(".claude-adopt", "settings.json"));
        Directory.CreateDirectory(Home(".claude-random"));
        Gateway.WritePrivate([255, 254, 0], Path.Combine(Paths.Root, "secrets", "oldkey"));
        Gateway.StoredKey Key(string name, HopperEnvironment env) =>
            name == "unknown" ? Gateway.StoredKey.Unknown : Gateway.StoredKeyFor(name, env);
        string[] entries = ["""{"name":"rename","folder":".Claude"}""", .. new[]
            { "API", "oldkey", "unknown", "linked", "unsafe", "random", "store", "adopt" }.Select(name => "{\"name\":\"" + name + "\"}")];
        var preview = world.Plan(entries, key: Key);
        Assert.Equal(8, preview.LeftOut.Count);
        Assert.Contains($"{Env.Tilde(Home(".claude"))} is 'local'", preview.LeftOut[0]);
        Assert.Contains("sessionhopper profiles key oldkey --remove", preview.LeftOut[2]);
        Assert.Contains("keeps the sign-in it has", Assert.Single(preview.Adds));
        var result = ProfileImport.Apply(preview, Env, Key, Os.Files.MakePrivateFolderExclusive, HopperConfig.SaveImport);
        Assert.Equal("adopt", Assert.Single(result.Added).Name);
        Assert.Equal("made-up settings", File.ReadAllText(Home(".claude-adopt", "settings.json")));
        Assert.False(Directory.Exists(Home(".claude-adopt", "projects")));
        Assert.Equal(Gateway.StoredKey.Present, Gateway.StoredKeyFor("oldkey", Env));
        Assert.Equal("Use your own home folder to remove a stored key or token.",
            Assert.Throws<HopperException>(() => Gateway.RemoveStoredProfileKey("oldkey", Env)).Message);
        Assert.Equal(Gateway.StoredKey.Present, Gateway.StoredKeyFor("oldkey", Env));
        Os.Files.Remove(Path.Combine(Paths.Root, "secrets", "oldkey"));
        Assert.Equal(Gateway.StoredKey.Absent, Gateway.StoredKeyFor("oldkey", Env));
        Assert.Contains(world.Plan(entries, key: Key).Adds, line => line.StartsWith("Add 'oldkey'", StringComparison.Ordinal));
    }

    [Fact]
    public void RollsBackFoldersAndNewMarksOnFolderAndSaveFailures()
    {
        var basis = Directory.CreateDirectory(Home(".claude")).FullName;
        world.Store(new() { Profiles = [new("default", basis, false)] });
        var before = File.ReadAllBytes(Paths.Config);
        LoginStore.Record("a", loggedIn: false, Paths);
        var preview = world.Plan(["""{"name":"a"}""", """{"name":"b"}"""]);
        var a = Home(".claude-a");
        var b = Home(".claude-b");
        Assert.Throws<HopperException>(() => ProfileImport.Apply(preview, Env, Gateway.StoredKeyFor, path =>
        {
            if (path == b)
            {
                Assert.Equal(FileKind.Link, Os.Files.Kind(Path.Combine(a, "projects")));
                throw new IOException("induced");
            }
            Os.Files.MakePrivateFolderExclusive(path);
        }, (_, _) => Assert.Fail("saved after folder failure")));
        Assert.Equal(FileKind.Missing, Os.Files.Kind(a));
        Assert.Equal(FileKind.Missing, Os.Files.Kind(Path.Combine(basis, "projects")));
        Assert.Equal(before, File.ReadAllBytes(Paths.Config));

        Assert.Throws<HopperException>(() => ProfileImport.Apply(preview, Env, Gateway.StoredKeyFor, Os.Files.MakePrivateFolderExclusive, (_, _) =>
        {
            Assert.True(LoginStore.SignedOut("b", Paths));
            File.WriteAllText(Path.Combine(b, "outside-write"), "keep");
            throw new IOException("induced");
        }));
        Assert.Equal(before, File.ReadAllBytes(Paths.Config));
        Assert.True(LoginStore.SignedOut("a", Paths));
        Assert.False(LoginStore.SignedOut("b", Paths));
        Assert.Null(ProfileImport.PlanUndo(Env));
        Assert.Equal(FileKind.Missing, Os.Files.Kind(a));
        Assert.Equal(FileKind.Missing, Os.Files.Kind(Path.Combine(b, "projects")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(b, "outside-write")));
    }

    [Fact]
    public void StaleConfigAndLiveSessionRefuse()
    {
        string[] entries = ["""{"name":"a"}"""];
        world.Store(new());
        var preview = world.Plan(entries);
        FileIO.Write("{}", Paths.Config);
        Assert.Equal("The settings have changed since. Look again.", Assert.Throws<HopperException>(() => ProfileImport.Apply(preview, Env)).Message);
        ProfileImport.Apply(world.Plan(entries), Env);
        var undo = Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env));
        var id = Guid.NewGuid().ToString();
        var session = Paths.Session(id).Record;
        FileIO.Encode(new SessionRecord(id, id, 0, Environment.ProcessId, "a", Env.Home, ""), session);
        Assert.Contains("A session is running", Assert.Throws<HopperException>(() => ProfileImport.UndoImport(undo, Env)).Message);
        FileIO.Remove(session);
        Os.Files.Append(Paths.Config, "\n"u8);
        Assert.Contains("Remove the added profiles by hand", Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env)).Message);
    }

    [Fact]
    public void MergedThresholdClashesAreLeftOutBeforeApplying()
    {
        Directory.CreateDirectory(Home(".claude"));
        world.Store(new() { Profiles = [new("base", Home(".claude"), false) { HardThreshold = 91 }] });
        var preview = world.Plan(["""{"name":"new"}"""], """{"suggestThreshold":92}""", new(Settings: true));
        Assert.Contains(preview.LeftOut, line => line.Contains("App settings") && line.Contains("92%") && line.Contains("91%"));
        Assert.Single(preview.Adds);
        var incompatible = world.Plan(["""{"name":"too-low","hardThreshold":80.5}"""]);
        Assert.Contains(incompatible.LeftOut, line => line.Contains("85%") && line.Contains("80.5%"));
        Assert.False(incompatible.HasChanges);
        Assert.Empty(incompatible.Adds);
        Assert.False(Directory.Exists(Paths.BackupsDir));
        ProfileImport.Apply(preview, Env);
        Assert.Equal(85, HopperConfig.Load(Paths).SuggestThreshold);
        Assert.True(Directory.Exists(Home(".claude-new")));
    }

    [Fact]
    public void EffectiveDefaultFolderIsExportedOwnedAndUsedForHistory()
    {
        var real = Directory.CreateDirectory(Home(".claude")).FullName;
        var other = Directory.CreateDirectory(Home(".claude-unused")).FullName;
        world.Store(new() { Profiles = [new("base", other, false)] });
        var exported = ProfileFile.Export(Env);
        Assert.Equal(".claude", Assert.Single(ProfileFile.Read(exported.Data).Body.Profiles).Folder);
        Assert.Contains("base (.claude)", exported.Included);
        var preview = world.Plan(["""{"name":"duplicate","folder":".claude"}""", """{"name":"new"}"""]);
        Assert.Contains(preview.LeftOut, line => line.Contains($"{Env.Tilde(real)} is 'base'"));
        ProfileImport.Apply(preview, Env);
        Assert.True(Os.Files.Same(Home(".claude-new", "projects"), Path.Combine(real, "projects")));
    }

    [Fact]
    public void UndoRejectsDamagedBeforeAndKeepsBackupVisible()
    {
        world.Store(new());
        ProfileImport.Apply(world.Plan(["""{"name":"a"}"""]), Env);
        var backup = Assert.Single(Directory.EnumerateDirectories(Paths.BackupsDir));
        var file = Path.Combine(backup, "before.json");
        var changed = File.ReadAllBytes(file);
        var after = File.ReadAllBytes(Paths.Config);
        changed[0] = 32;
        foreach (var bytes in new[] { Array.Empty<byte>(), changed })
        {
            File.WriteAllBytes(file, bytes);
            Assert.True(ProfileImport.HasUndoBackup(Paths));
            Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env));
        }
        var metadata = Path.Combine(backup, "complete.json");
        var json = FileIO.JsonObject(FileIO.Read(metadata))!;
        json["beforeByteCount"] = changed.Length;
        json["beforeChecksum"] = ProfileFile.Checksum(changed);
        File.WriteAllText(metadata, json.ToJsonString());
        Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env));
        Assert.Equal(after, File.ReadAllBytes(Paths.Config));
    }

    [Fact]
    public void UndoRechecksAfterSessionScanAndRefusesUnreadableRecord()
    {
        ProfileImport.Apply(world.Plan(["""{"name":"a"}"""]), Env);
        var undo = Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env));
        var files = Paths.Session(Guid.NewGuid().ToString());
        FileIO.Write("{}", files.Settings);
        Assert.NotNull(ProfileImport.PlanUndo(Env));
        var record = files.Record;
        FileIO.Write("{", record);
        Assert.True(ProfileImport.HasUndoBackup(Paths));
        Assert.Contains("session", Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env)).Message);
        FileIO.Remove(record);
        var changed = File.ReadAllBytes(Paths.Config).Append((byte)'\n').ToArray();
        Assert.Throws<HopperException>(() => ProfileImport.UndoImport(undo, Env, (_, _) =>
        {
            FileIO.Write(changed, Paths.Config);
            return false;
        }));
        Assert.True(ProfileImport.HasUndoBackup(Paths));
        Assert.Equal(changed, File.ReadAllBytes(Paths.Config));
    }

    [Fact]
    public void BackupParentMustBeARealFolder()
    {
        var preview = world.Plan(["""{"name":"a"}"""]);
        var target = Directory.CreateDirectory(world.At("elsewhere")).FullName;
        Directory.CreateDirectory(Paths.Root);
        Os.Files.LinkFolder(Paths.BackupsDir, target);
        Assert.Equal("The import backups folder must be a real folder.",
            Assert.Throws<HopperException>(() => ProfileImport.Apply(preview, Env)).Message);
        Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env));
        Assert.False(ProfileImport.HasUndoBackup(Paths));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.False(Directory.Exists(Home(".claude-a")));
    }

    [Fact]
    public void OnlyOrphanedDefaultCredentialsCanBeRemoved()
    {
        var key = world.At("orphan.key");
        File.WriteAllText(key, "made-up");
        var alias = world.At("alias.key");
        File.CreateSymbolicLink(alias, key);
        world.Store(new() { Profiles = [new("Used", Env.Home, false, keyFile: alias)] });
        Assert.Contains("still in the profile list", Assert.Throws<HopperException>(() => Gateway.RemoveStoredProfileKey("used", Env)).Message);
        Assert.Contains("uses this key file", Assert.Throws<HopperException>(() => Gateway.RequireOrphanedKey("orphan", key, Paths)).Message);
        var id = Guid.NewGuid().ToString();
        var record = Paths.Session(id).Record;
        FileIO.Encode(new SessionRecord(id, id, Environment.ProcessId, 0, "Orphan", Env.Home, ""), record);
        Assert.Contains("still be running", Assert.Throws<HopperException>(() => Gateway.RemoveStoredProfileKey("orphan", Env)).Message);
        FileIO.Remove(record);
        Assert.Contains("your own home", Assert.Throws<HopperException>(() => Gateway.RemoveStoredProfileKey("unused", Env)).Message);
        Assert.Equal("made-up", File.ReadAllText(key));
    }

    [Fact]
    public void ImportRechecksSettingsAtCommitAndLeavesAnAdoptedBaseAlone()
    {
        var adopted = Home(".claude");
        FileIO.Write("{}", Home(".claude", "settings.json"));
        string[] entries = ["""{"name":"default","folder":".claude"}""", """{"name":"work"}"""];
        Assert.Contains("base profile has no projects folder",
            Assert.Throws<HopperException>(() => ProfileImport.Apply(world.Plan(entries), Env)).Message);
        Assert.Equal(["settings.json"], Directory.EnumerateFileSystemEntries(adopted).Select(Path.GetFileName));
        Assert.False(File.Exists(Paths.Config));
        Directory.CreateDirectory(Home(".claude", "projects"));
        var dir = Home(".claude-work");
        Assert.Equal("The settings have changed since. Look again.", Assert.Throws<HopperException>(() =>
            ProfileImport.Apply(world.Plan(entries), Env, Gateway.StoredKeyFor, path =>
            {
                Os.Files.MakePrivateFolderExclusive(path);
                if (path == dir) FileIO.Write("""{"autoMove":true}""", Paths.Config);
            }, (_, _) => Assert.Fail("overwrote a later settings change"))).Message);
        Assert.Equal("""{"autoMove":true}""", File.ReadAllText(Paths.Config));
        Assert.False(Directory.Exists(dir));
        Assert.False(LoginStore.SignedOut("work", Paths));
        Assert.Null(ProfileImport.PlanUndo(Env));
    }

    [Fact]
    public void ImportRechecksAllLinksBeforePublishing()
    {
        var projects = Directory.CreateDirectory(Home(".claude", "projects")).FullName;
        var other = Directory.CreateDirectory(Home("other-projects")).FullName;
        world.Store(new() { Profiles = [new("base", Home(".claude"), false)] });
        var before = File.ReadAllBytes(Paths.Config);
        var preview = world.Plan(["""{"name":"a"}""", """{"name":"b"}"""]);
        var first = Home(".claude-a", "projects");
        var moved = world.At("moved-link");
        var error = Assert.Throws<HopperException>(() => ProfileImport.Apply(preview, Env, Gateway.StoredKeyFor, path =>
        {
            if (path == Home(".claude-b"))
            {
                Assert.True(Os.Files.Same(first, projects));
                Directory.Move(first, moved);
                Os.Files.LinkFolder(first, other);
            }
            Os.Files.MakePrivateFolderExclusive(path);
        }, (_, _) => Assert.Fail("published an import with a replaced link")));
        Assert.Equal("The projects link for 'a' could not be verified.", error.Message);
        Assert.True(Os.Files.Same(first, other));
        Assert.True(Os.Files.Same(moved, projects));
        Assert.False(Directory.Exists(Home(".claude-b")));
        Assert.False(LoginStore.SignedOut("a", Paths));
        Assert.Equal(before, File.ReadAllBytes(Paths.Config));
        Assert.False(ProfileImport.HasUndoBackup(Paths));
    }

    [Fact]
    public void UndoRejectsMetadataThatHidesAnAddedProfile()
    {
        ProfileImport.Apply(world.Plan(["""{"name":"work"}"""]), Env);
        var after = File.ReadAllBytes(Paths.Config);
        var undo = Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env));
        var marker = Path.Combine(Assert.Single(Directory.EnumerateDirectories(Paths.BackupsDir)), "complete.json");
        var json = FileIO.JsonObject(FileIO.Read(marker))!;
        json["added"] = new System.Text.Json.Nodes.JsonArray();
        FileIO.Write(json.ToJsonString(), marker);
        var id = Guid.NewGuid().ToString();
        FileIO.Encode(new SessionRecord(id, id, Environment.ProcessId, 0, "work", Env.Home, ""), Paths.Session(id).Record);

        Assert.Contains("The import backup could not be read.", Assert.Throws<HopperException>(() => ProfileImport.PlanUndo(Env)).Message);
        Assert.Throws<HopperException>(() => ProfileImport.UndoImport(undo, Env));
        Assert.Equal(after, File.ReadAllBytes(Paths.Config));
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public void ImportRefusesAProfileThatContainsTheSharedStore()
    {
        Directory.CreateDirectory(Home(".claude-work", "vault"));
        FileIO.Write("{}", Home(".claude-work", "settings.json"));
        world.Store(new() { McpStore = Home(".claude-work", "vault") });
        var plan = world.Plan(["""{"name":"work"}"""]);
        Assert.Contains("cannot be used for 'work'", Assert.Single(plan.LeftOut));
        Assert.False(plan.HasChanges);
        Assert.Empty(ProfileImport.Apply(plan, Env).Added);
        Assert.False(Directory.Exists(Paths.BackupsDir));
        var exported = ProfileFile.Export(new HopperConfig
        {
            McpStore = Home(".claude-work", "vault"), Profiles = [new("work", Home(".claude-work"), true)]
        }, Env.Home);
        Assert.Null(Assert.Single(ProfileFile.Read(exported.Data).Body.Profiles).Folder);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Home(".claude-work", "vault")));
    }

    [Fact]
    public void ImportRefusesALinkBeforeLookingForItsOwnerOrKey()
    {
        var existing = Directory.CreateDirectory(Home(".claude")).FullName;
        world.Store(new() { Profiles = [new("base", existing, false)] });
        Os.Files.LinkFolder(Home(".claude-alias"), existing);
        var plan = world.Plan(["""{"name":"alias"}"""], key: (_, _) =>
            throw new InvalidOperationException("looked up a key for an unusable folder"));
        var left = Assert.Single(plan.LeftOut);
        Assert.Contains("cannot be used for 'alias'", left);
        Assert.DoesNotContain("remove 'base' from the list", left);
    }

    [Fact]
    public void UndoRequiresTheLedgerLockAndReportsFailedRecording()
    {
        ProfileImport.Apply(world.Plan(["""{"name":"work"}"""]), Env);
        var after = File.ReadAllBytes(Paths.Config);
        var undo = Assert.IsType<ProfileImport.Undo>(ProfileImport.PlanUndo(Env));
        var lockPath = Paths.RemovedProfiles + ".lock";
        Directory.CreateDirectory(lockPath);
        Assert.Contains("could not be locked", Assert.Throws<HopperException>(() => ProfileImport.UndoImport(undo, Env)).Message);
        Assert.Equal(after, File.ReadAllBytes(Paths.Config));
        Assert.True(ProfileImport.HasUndoBackup(Paths));

        Directory.Delete(lockPath);
        Directory.CreateDirectory(Paths.RemovedProfiles);
        Assert.Equal(Gateway.UnrecordedRemoval, ProfileImport.UndoImport(undo, Env));
        Assert.False(File.Exists(Paths.Config));
        Assert.False(ProfileImport.HasUndoBackup(Paths));
    }

    [Fact]
    public void StoredKeyCheckLeavesServiceCredentialsAlone()
    {
        var credentials = world.At("service-credentials");
        FileIO.Write("made-up", Path.Combine(credentials, "work"));
        var env = Env with { Vars = new() { ["CREDENTIALS_DIRECTORY"] = credentials } };
        Assert.Equal(Gateway.StoredKey.Absent, Gateway.StoredKeyFor("work", env));
        Assert.Equal("made-up", File.ReadAllText(Path.Combine(credentials, "work")));
    }

    public static bool OnMac => OperatingSystem.IsMacOS();

    [Fact(Skip = "Uses a POSIX shell as fake Claude.",
        SkipUnless = nameof(OnMac))]
    public void LoginCheckRunsApartFromApplyAndIgnoresCallerToken()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var fake = world.At("claude");
        var env = Env with { ClaudeBin = fake, Vars = new() { ["CLAUDE_CODE_OAUTH_TOKEN"] = "test-token", ["ANTHROPIC_API_KEY"] = "test-api-key" } };
        File.WriteAllText(fake, """
            #!/bin/sh
            [ "$DISABLE_UPDATES" = 1 ] || exit 6
            [ -z "$CLAUDE_CODE_OAUTH_TOKEN$ANTHROPIC_API_KEY" ] || exit 7
            case "$CLAUDE_CONFIG_DIR" in
              */.claude-a) exit 0 ;;
              */.claude-b) exit 1 ;;
              *) exit 2 ;;
            esac

            """);
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var result = ProfileImport.Apply(world.Plan(["""{"name":"a"}""", """{"name":"b"}""", """{"name":"c"}"""]), env);
        Assert.All(result.Logins, l => Assert.Equal(ProfileImport.Login.State.NotChecked, l.Status));
        var check = ProfileImport.CheckLogins(result, env);
        Assert.Equal([ProfileImport.Login.State.SignedIn, ProfileImport.Login.State.NeedsSignIn, ProfileImport.Login.State.NotChecked],
            check.Logins.Select(l => l.Status));
        Assert.False(LoginStore.SignedOut("a", Paths));
        Assert.True(LoginStore.SignedOut("b", Paths));
        Assert.True(LoginStore.SignedOut("c", Paths));
    }

    public void Dispose() => world.Dispose();
}

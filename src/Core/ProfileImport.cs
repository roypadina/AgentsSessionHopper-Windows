using System.Globalization;
using System.Text.Json.Serialization;
using SessionHopper.Platform;

namespace SessionHopper;

/// <summary>Plans use values only. The same preview can be presented by a sheet or the CLI.</summary>
public static class ProfileImport
{
    public sealed record Choices(bool Settings = false, bool AllowPaid = false);

    public sealed class Snapshot
    {
        internal Snapshot(HopperConfig config, byte[]? bytes, string path) => (Config, Bytes, Path) = (config, bytes, path);
        internal HopperConfig Config { get; }
        internal byte[]? Bytes { get; }
        internal string Path { get; }
    }

    public sealed record Facts(Dictionary<string, Facts.Place> Places, Dictionary<string, Gateway.StoredKey> StoredKeys)
    {
        public enum Folder { Free, Profile, Unsafe }
        public sealed record Place(Folder Folder, string? Spelling = null, string? Owner = null);
    }

    public sealed class Plan
    {
        internal Plan(ProfileFile file, Snapshot source, Choices choices, string home)
        {
            (File, Source, Choices, Home) = (file, source, choices, home);
            Next = source.Config with { Profiles = [.. source.Config.Profiles] };
        }

        internal List<string> AddLines { get; } = [];
        internal List<string> ChangeLines { get; } = [];
        internal List<string> LeftOutLines { get; } = [];
        internal List<string> StayLines { get; } = [];
        public IReadOnlyList<string> Adds => AddLines;
        public IReadOnlyList<string> Changes => ChangeLines;
        public IReadOnlyList<string> LeftOut => LeftOutLines;
        public IReadOnlyList<string> Stays => StayLines;
        public Choices Choices { get; }
        public bool HasPaidUse => File.HasPaidUse;
        public bool HasChanges => Refusal is null && (Adds.Count > 0 || Changes.Count > 0);
        public string? Refusal { get; internal set; }

        internal ProfileFile File { get; }
        internal Snapshot Source { get; }
        internal string Home { get; }
        internal HopperConfig Next { get; }
        internal List<string> NewFolders { get; } = [];
        internal IEnumerable<Profile> Added => Next.Profiles.Skip(Source.Config.Profiles.Count);
    }

    public sealed record Login(string Name, Login.State Status)
    {
        public enum State { NeedsSignIn, SignedIn, NotChecked }
        public string Sentence => Status switch
        {
            State.NeedsSignIn => $"'{Name}' still needs a sign-in. Run sessionhopper login {Name}.",
            State.SignedIn => $"'{Name}' is signed in.",
            _ => $"'{Name}' was not checked. To sign in, run sessionhopper login {Name}."
        };
    }

    public sealed record Result(IReadOnlyList<Profile> Added, IReadOnlyList<Login> Logins);
    public delegate Gateway.StoredKey KeyCheck(string name, HopperEnvironment env);

    private const string Stale = "The settings have changed since. Look again.";
    private const string DiskChanged = "The profile folders or stored keys have changed since. Look again.";
    private const string ConfigUnreadable = "The current settings could not be read. Correct the settings file and try again.";

    public static Snapshot SnapshotOf(StatePaths paths)
    {
        try
        {
            var bytes = ConfigBytes(paths);
            return new Snapshot(HopperConfig.Decode(bytes), bytes, paths.Config);
        }
        catch (Exception e) when (FileIO.IsFileError(e) || HopperConfig.IsUndecodable(e))
        { throw new HopperException(ConfigUnreadable); }
    }

    private static byte[]? ConfigBytes(StatePaths paths) => Os.Files.Kind(paths.Config) switch
    {
        FileKind.Missing => null,
        FileKind.File => FileIO.Read(paths.Config) ?? throw new HopperException(ConfigUnreadable),
        _ => throw new HopperException(ConfigUnreadable)
    };

    private static bool SameBytes(byte[]? left, byte[]? right) =>
        left is null || right is null ? left == right : left.AsSpan().SequenceEqual(right);

    private static bool ConfigMatches(byte[]? bytes, StatePaths paths)
    {
        try { return SameBytes(bytes, ConfigBytes(paths)); }
        catch (Exception e) when (FileIO.IsFileError(e)) { return false; }
    }

    public static Facts FactsFor(ProfileFile file, Snapshot source, HopperEnvironment env, KeyCheck? storedKey = null)
    {
        storedKey ??= Gateway.StoredKeyFor;
        var homeEntries = FileIO.Try(() => HomeEntries(env.Home));
        var local = source.Config.Profiles;
        var owners = local.Select(p => (Path: FoldedPath(Profiles.EffectiveDirectory(p, env.Home)), p.Name)).ToArray();
        var names = local.Select(p => ProfileFile.Fold(p.Name)).ToHashSet(StringComparer.Ordinal);
        var facts = new Facts(new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        foreach (var entry in file.Body.Profiles.Where(e => !names.Contains(ProfileFile.Fold(e.Name))))
        {
            var folder = FolderName(entry);
            var spellings = homeEntries?[ProfileFile.Fold(folder)].ToArray() ?? [];
            var spelling = spellings.Length == 1 ? spellings[0] : folder;
            var dir = Path.Combine(env.Home, spelling);
            var kind = FileIO.Try<FileKind?>(() => Os.Files.Kind(dir));
            if (kind is not (FileKind.Missing or FileKind.Directory))
            {
                facts.Places[entry.Name] = new(Facts.Folder.Unsafe, spelling);
                continue;
            }
            var path = FoldedPath(dir);
            var owner = owners.FirstOrDefault(p => SamePathSpelling(p.Path, path)).Name;
            var status = Facts.Folder.Unsafe;
            if (homeEntries is not null && spellings.Length <= 1 && !IsStore(dir, source.Config, env.Home))
            {
                if (kind == FileKind.Missing) status = Facts.Folder.Free;
                else if (kind == FileKind.Directory && FileIO.Try(() => LooksLikeProfile(dir, env.Home) ? true : (bool?)null) == true)
                    status = Facts.Folder.Profile;
            }
            facts.Places[entry.Name] = new(status, spelling, owner);
            if (owner is null && status != Facts.Folder.Unsafe) facts.StoredKeys[entry.Name] = storedKey(entry.Name, env);
        }
        return facts;
    }

    private static ILookup<string, string> HomeEntries(string home) => Directory.EnumerateFileSystemEntries(home)
        .Select(Path.GetFileName).OfType<string>().ToLookup(ProfileFile.Fold, StringComparer.Ordinal);

    internal static bool SamePathSpelling(string? left, string? right) => string.Equals(left, right, Os.Files.PathComparison);
    private static string FoldedPath(string path) => ProfileFile.Fold(Path.TrimEndingDirectorySeparator(Os.Files.Resolve(path)));

    internal static bool IsStore(string path, HopperConfig config, string home) =>
        McpShare.IsStore(path, config, home) ||
        (config.McpStore is not null && McpShare.IsStore(path, config with { McpStore = null }, home));

    private static string FolderName(ProfileFile.Entry entry) => entry.Folder ?? ".claude-" + entry.Name;

    private static bool SafeProfileFiles(string dir, string home)
    {
        var files = new[] { ".credentials.json", ".claude.json", "settings.json", "settings.local.json" }.Select(f => Path.Combine(dir, f));
        if (ProfileFile.Fold(Path.GetFileName(dir)) == ".claude") files = files.Append(Path.Combine(home, ".claude.json"));
        return Os.Files.Kind(dir) == FileKind.Directory && files.All(f => Os.Files.Kind(f) is FileKind.Missing or FileKind.File);
    }

    private static bool LooksLikeProfile(string dir, string home)
    {
        if (!SafeProfileFiles(dir, home)) return false;
        if (ProfileFile.Fold(Path.GetFileName(dir)) == ".claude") return true;
        return new[] { "settings.json", ".claude.json", ".credentials.json" }.Any(f => Os.Files.Kind(Path.Combine(dir, f)) == FileKind.File)
            || Os.Files.Kind(Os.Files.Resolve(Path.Combine(dir, "projects"))) == FileKind.Directory;
    }

    public static Plan MakePlan(ProfileFile file, Snapshot source, Facts facts, HopperEnvironment env, Choices? choices = null)
    {
        choices ??= new();
        return MakePlan(file, source, facts, env, choices, choices.Settings ? file.Body.Settings : null);
    }

    private static Plan MakePlan(ProfileFile file, Snapshot source, Facts facts, HopperEnvironment env, Choices choices,
        ProfileFile.Settings? appSettings)
    {
        var plan = new Plan(file, source, choices, env.Home);
        var local = source.Config.Profiles;
        var suggest = appSettings?.SuggestThreshold ?? source.Config.SuggestThreshold;
        var hard = appSettings?.HardThreshold ?? source.Config.HardThreshold;
        string? Conflict(ProfileFile.Entry entry) => ThresholdConflict(entry.SuggestThreshold ?? suggest, entry.HardThreshold ?? hard);
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        var claimed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in file.Body.Profiles)
        {
            var name = ProfileFile.Fold(entry.Name);
            var matches = local.Where(p => ProfileFile.Fold(p.Name) == name).ToArray();
            if (matches.Length > 0)
            {
                var p = matches[0];
                if (matches.Length > 1)
                    plan.LeftOutLines.Add($"'{entry.Name}' matches more than one profile here. Give them different names and import again.");
                else if (p.IsGateway)
                    plan.LeftOutLines.Add($"'{p.Name}' is an API-key profile here. Remove it from the list and import again to use that name.");
                else if (choices.Settings && Conflict(entry) is { } reason)
                {
                    plan.LeftOutLines.Add($"Settings for '{p.Name}' were left out. {reason}");
                    plan.StayLines.Add($"'{p.Name}' stays as it is.");
                }
                else mapping[name] = p.Name;
                continue;
            }

            var folder = FolderName(entry);
            var foldedFolder = ProfileFile.Fold(folder);
            var place = facts.Places.GetValueOrDefault(entry.Name) ?? new(Facts.Folder.Unsafe);
            var spelling = place.Spelling ?? folder;
            var dir = Path.Combine(env.Home, spelling);
            var display = env.Tilde(dir);
            var key = facts.StoredKeys.GetValueOrDefault(entry.Name, Gateway.StoredKey.Unknown);
            if (place.Owner is { } owner)
                plan.LeftOutLines.Add($"{display} is '{owner}' here. To use the name '{entry.Name}', remove '{owner}' from the list (its folder and sign-in stay) and import again.");
            else if (claimed.TryGetValue(foldedFolder, out var other))
                plan.LeftOutLines.Add($"{display} is used by '{other}' in this import. Export profiles with different folders and try again.");
            else if (place.Folder == Facts.Folder.Unsafe || !ProfileFile.ValidFolder(spelling) || ProfileFile.Fold(spelling) != foldedFolder)
                plan.LeftOutLines.Add($"{display} cannot be used for '{entry.Name}'. Check that it is a Claude profile folder with no links to its settings or sign-in files, or move it aside and import again.");
            else if (key == Gateway.StoredKey.Present)
                plan.LeftOutLines.Add($"A key or token is still stored for '{entry.Name}'. Run sessionhopper profiles key {entry.Name} --remove and import again.");
            else if (key != Gateway.StoredKey.Absent)
                plan.LeftOutLines.Add($"Could not check for a stored key or token for '{entry.Name}'. Check the credential store and import again.");
            else if (local.Any(p => p.Label is { } label && ProfileFile.Fold(label) == name))
                plan.LeftOutLines.Add($"'{entry.Name}' is already a label here. Change that label and import again.");
            else if (Conflict(entry) is { } conflict)
                plan.LeftOutLines.Add($"'{entry.Name}' was left out. {conflict}");
            else
            {
                var p = new Profile(entry.Name, dir, !SamePathSpelling(spelling, ".claude"))
                {
                    ExtraUsage = choices.AllowPaid && entry.ExtraUsage == true,
                    ExtraPriority = (int?)entry.ExtraPriority,
                    Warmup = new() { Enabled = false }
                };
                plan.Next.Profiles.Add(p);
                mapping[name] = p.Name;
                claimed[foldedFolder] = p.Name;
                var sentence = place.Folder == Facts.Folder.Profile
                    ? $"Add '{p.Name}' from {display}. It keeps the sign-in it has. Check that it is the right account."
                    : $"Add '{p.Name}' in a new folder at {display}.";
                if (!p.ExportConfigDir) sentence += " It uses Claude's default sign-in.";
                if (p.ExtraUsage == true) sentence += " Paid extra usage is allowed.";
                plan.AddLines.Add(sentence);
                if (place.Folder == Facts.Folder.Free) plan.NewFolders.Add(p.Name);
            }
        }

        foreach (var entry in file.Body.Profiles)
        {
            if (!mapping.TryGetValue(ProfileFile.Fold(entry.Name), out var name)) continue;
            var i = plan.Next.Profiles.FindIndex(p => p.Name == name);
            var adding = i >= local.Count;
            var old = plan.Next.Profiles[i];
            var p = old;
            if (adding || choices.Settings)
            {
                p = p with
                {
                    Priority = (int?)entry.Priority, SuggestThreshold = entry.SuggestThreshold,
                    HardThreshold = entry.HardThreshold, WeeklyBlockThreshold = entry.WeeklyBlockThreshold
                };
                if (entry.Label is { } label && p.Label != label && plan.Next.Profiles.Any(other =>
                    other.Name != name && (ProfileFile.Fold(other.Name) == ProfileFile.Fold(label) ||
                    other.Label is { } otherLabel && ProfileFile.Fold(otherLabel) == ProfileFile.Fold(label))))
                {
                    var action = adding ? $"Add '{name}' without its label." : $"Keep the label for '{name}' as it is.";
                    plan.LeftOutLines.Add(action + " The file's label is already used here. Change the label that uses it and import again.");
                }
                else p.Label = entry.Label;
                plan.Next.Profiles[i] = p;
            }
            if (adding) continue;
            string?[] fields =
            [
                Change("Label", old.Label, p.Label), Change("Priority", old.Priority, p.Priority),
                Change("Suggest threshold", old.SuggestThreshold, p.SuggestThreshold),
                Change("Hard threshold", old.HardThreshold, p.HardThreshold),
                Change("Weekly block threshold", old.WeeklyBlockThreshold, p.WeeklyBlockThreshold)
            ];
            var lines = fields.OfType<string>().ToArray();
            if (lines.Length == 0) plan.StayLines.Add($"'{name}' stays as it is.");
            plan.ChangeLines.AddRange(lines.Select(line => $"'{name}': " + line));
        }
        if (appSettings is { } settings)
        {
            var conflict = ThresholdConflict(suggest, hard) ?? plan.Next.Profiles
                .Select(p => ThresholdConflict(p.SuggestThreshold ?? suggest, p.HardThreshold ?? hard) is { } reason
                    ? $"'{p.Name}': {reason}" : null).FirstOrDefault(reason => reason is not null);
            if (conflict is not null)
            {
                // Replan the profiles against the settings they would actually inherit.
                var fallback = MakePlan(file, source, facts, env, choices, appSettings: null);
                fallback.LeftOutLines.Add($"App settings were left out. {conflict}");
                return fallback;
            }
            ApplySettings(settings, plan.Next, mapping, plan.ChangeLines);
        }
        else if (file.Body.Settings is not null) plan.StayLines.Add("App settings stay as they are.");

        if (plan.HasChanges)
        {
            try { plan.Next.ValidateForSave(); }
            catch (HopperException e)
            {
                plan.Refusal = $"The merged settings could not be saved. {e.Message}";
                plan.AddLines.Clear();
                plan.ChangeLines.Clear();
            }
        }
        return plan;
    }

    private static string? ThresholdConflict(double suggest, double hard) =>
        suggest > 0 && suggest < hard && hard <= 100 ? null : FormattableString.Invariant(
            $"The suggest threshold ({suggest:R}%) must be above 0% and below the hard threshold ({hard:R}%), which can be at most 100%.");

    private static string? Change<T>(string title, T old, T updated)
    {
        static string Word(T value) => value switch
        {
            null => "default",
            double n => ProfileFile.Number(n),
            bool on => on ? "on" : "off",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
        };
        return EqualityComparer<T>.Default.Equals(old, updated) ? null : $"{title}: {Word(old)} → {Word(updated)}.";
    }

    private static void ApplySettings(ProfileFile.Settings settings, HopperConfig config, Dictionary<string, string> mapping, List<string> changes)
    {
        void Assign<T>(string title, T old, T? value, Action<T> set) where T : struct
        {
            if (value is not { } next || Change(title, old, next) is not { } sentence) return;
            set(next);
            changes.Add(sentence);
        }
        Assign("Suggest threshold", config.SuggestThreshold, settings.SuggestThreshold, x => config.SuggestThreshold = x);
        Assign("Hard threshold", config.HardThreshold, settings.HardThreshold, x => config.HardThreshold = x);
        Assign("Weekly block threshold", config.WeeklyBlockThreshold, settings.WeeklyBlockThreshold, x => config.WeeklyBlockThreshold = x);
        Assign("Automatic moves", config.AutoMove, settings.AutoMove, x => config.AutoMove = x);
        Assign("Move now at hard threshold", config.MoveNowAtHard, settings.MoveNowAtHard, x => config.MoveNowAtHard = x);
        Assign("Wait for reset", config.WaitForReset, settings.WaitForReset, x => config.WaitForReset = x);
        Assign("Idle guard", config.IdleGuard, settings.IdleGuard, x => config.IdleGuard = x);
        Assign("Guard idle minutes", config.GuardIdleMinutes, settings.GuardIdleMinutes, x => config.GuardIdleMinutes = x);
        if (settings.AlertStyles is { } styles)
        {
            config.AlertStyles = new(config.AlertStyles, StringComparer.Ordinal);
            foreach (var (kind, style) in styles.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (Change($"Pop-up style for {kind}", config.AlertStyles.GetValueOrDefault(kind), style) is not { } sentence) continue;
                changes.Add(sentence);
                config.AlertStyles[kind] = style;
            }
        }
        // Merge only the pop-up leaf. The ordinary wildcard setter also clears per-profile choices.
        if (settings.Popups is not { } popups) return;
        config.Alerts = config.Alerts with { Rules = new(config.Alerts.Rules, StringComparer.Ordinal) };
        foreach (var (target, rules) in popups.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var name = target == "*" ? "*" : mapping.GetValueOrDefault(ProfileFile.Fold(target));
            if (name is null) continue;
            var merged = new Dictionary<string, AlertRule>(config.Alerts.Rules.GetValueOrDefault(name) ?? [], StringComparer.Ordinal);
            foreach (var (kind, show) in rules.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var rule = merged.GetValueOrDefault(kind) ?? new();
                if (Change($"Pop-up for {name}, {kind}", rule.Mac, (bool?)show) is not { } sentence) continue;
                changes.Add(sentence);
                merged[kind] = rule with { Mac = show };
                config.Alerts.Rules[name] = merged;
            }
        }
    }

    internal sealed record Backup([property: JsonRequired] List<string> Added, [property: JsonRequired] List<string> MadeFolders,
        [property: JsonRequired] bool HadConfig, [property: JsonRequired] int BeforeByteCount, [property: JsonRequired] string BeforeChecksum);

    private sealed record Created(string Path, EntryIdentity Identity, bool Directory)
    {
        internal static Created Capture(string path, bool directory) =>
            new(path, Os.Files.IdentityOf(path) ?? throw new HopperException(DiskChanged), directory);

        internal void Remove() => FileIO.Try(() => Os.Files.RemoveOwned(Path, Identity, Directory));
    }

    private sealed record ProjectsLink(string Name, Created Link, string Projects, string Target, EntryIdentity TargetIdentity)
    {
        internal void Verify()
        {
            if (Os.Files.Kind(Link.Path) != FileKind.Link || Os.Files.IdentityOf(Link.Path) != Link.Identity ||
                !SamePathSpelling(Os.Files.Resolve(Link.Path), Target) || !SamePathSpelling(Os.Files.Resolve(Projects), Target) ||
                Os.Files.Kind(Target) != FileKind.Directory || Os.Files.IdentityOf(Target) != TargetIdentity)
                throw new HopperException($"The projects link for '{Name}' could not be verified.");
        }
    }

    private static IDisposable Lock(StatePaths paths)
    {
        try { Directory.CreateDirectory(paths.Root); }
        catch (Exception e) when (FileIO.IsFileError(e))
        { throw new HopperException("The profile import could not be started. Check the settings folder and try again."); }
        try { return Os.Files.Lock(paths.ProfileImportLock, noFollow: true); }
        catch (Exception e) when (FileIO.IsFileError(e))
        { throw new HopperException("The profile import could not be started. Try again."); }
    }

    public static Result Apply(Plan plan, HopperEnvironment env) =>
        Apply(plan, env, Gateway.StoredKeyFor, Os.Files.MakePrivateFolderExclusive, HopperConfig.SaveImport);

    internal static Result Apply(Plan plan, HopperEnvironment env, KeyCheck storedKey, Action<string> makeFolder, Action<string, byte[]> save)
    {
        if (!SamePathSpelling(env.Home, plan.Home) || !SamePathSpelling(env.Paths.Config, plan.Source.Path) ||
            !ConfigMatches(plan.Source.Bytes, env.Paths)) throw new HopperException(Stale);
        if (plan.Refusal is { } refusal) throw new HopperException(refusal);
        if (!plan.HasChanges) return new([], []);
        plan.Next.ValidateForSave();
        var after = FileIO.Encoded(plan.Next);
        using var held = Lock(env.Paths);
        if (!ConfigMatches(plan.Source.Bytes, env.Paths)) throw new HopperException(Stale);
        var current = FactsFor(plan.File, plan.Source, env, storedKey);
        var again = MakePlan(plan.File, plan.Source, current, env, plan.Choices);
        if (!SameBytes(FileIO.Encoded(again.Next), after) || !again.NewFolders.SequenceEqual(plan.NewFolders))
            throw new HopperException(DiskChanged);

        var added = plan.Added.ToArray();
        var newNames = plan.NewFolders.ToHashSet(StringComparer.Ordinal);
        var roots = new Dictionary<string, EntryIdentity>(StringComparer.Ordinal);
        foreach (var p in added.Where(p => !newNames.Contains(p.Name)))
            roots[p.Dir] = Os.Files.IdentityOf(p.Dir) ?? throw new HopperException(DiskChanged);

        var parent = env.Paths.BackupsDir;
        var time = ((long)(FileIO.Now() * 1_000_000)).ToString("D20", CultureInfo.InvariantCulture);
        var backup = Path.Combine(parent, $"profiles-import-{time}-{Guid.NewGuid():D}");
        var before = plan.Source.Bytes ?? [];
        var backupKind = FileIO.Try<FileKind?>(() => Os.Files.Kind(parent));
        if (backupKind is not (FileKind.Missing or FileKind.Directory)) throw new HopperException(BackupFolderProblem);
        try
        {
            if (backupKind == FileKind.Missing) Os.Files.MakePrivateFolderExclusive(parent);
            if (Os.Files.Kind(parent) != FileKind.Directory) throw new HopperException(BackupFolderProblem);
            Os.Files.MakePrivateFolderExclusive(backup);
            Gateway.WritePrivate(before, Path.Combine(backup, plan.Source.Bytes is null ? "no-before" : "before.json"));
            Gateway.WritePrivate(after, Path.Combine(backup, "after.json"));
        }
        catch (Exception e) when (FileIO.IsFileError(e))
        { throw new HopperException("The profile import backup could not be written. Check the settings folder and try again."); }

        var created = new List<Created>();
        var saved = false;
        try
        {
            var links = MakeFolders(plan, env, makeFolder, created);
            var metadata = new Backup([.. added.Select(p => p.Name)], [.. created.Where(p => p.Directory).Select(p => env.Tilde(p.Path))],
                plan.Source.Bytes is not null, before.Length, ProfileFile.Checksum(before));
            var pending = Path.Combine(backup, "pending.json");
            Gateway.WritePrivate(FileIO.Encoded(metadata), pending);
            foreach (var item in created.Where(p => p.Directory)) roots[item.Path] = item.Identity;
            foreach (var p in added)
            {
                if (storedKey(p.Name, env) != Gateway.StoredKey.Absent || IsStore(p.Dir, plan.Next, env.Home) ||
                    !(newNames.Contains(p.Name) ? SafeProfileFiles(p.Dir, env.Home) : LooksLikeProfile(p.Dir, env.Home)))
                    throw new HopperException(DiskChanged);
                if (LoginStore.MarkForImport(p.Name, env.Paths) is { } mark) created.Add(Created.Capture(mark, directory: false));
            }
            if (added.Length > 0)
            {
                var spellings = HomeEntries(env.Home);
                if (roots.Any(p => Os.Files.IdentityOf(p.Key) != p.Value) ||
                    added.Any(p => Path.GetFileName(p.Dir) is var name && !spellings[ProfileFile.Fold(name)].SequenceEqual([name])))
                    throw new HopperException(DiskChanged);
            }
            foreach (var link in links) link.Verify();
            if (!ConfigMatches(plan.Source.Bytes, env.Paths)) throw new HopperException(Stale);
            save(env.Paths.Config, after);
            saved = true;
            if (!FileIO.Try(() =>
                {
                    if (!Os.Files.Take(pending, Path.Combine(backup, "complete.json"))) throw new IOException();
                })) throw new HopperException("The profile import backup could not be completed.");
        }
        catch (Exception e) when (FileIO.IsFileError(e))
        {
            // An outside writer may have made its own changes. Keep the folders and backup in that case.
            if (saved)
            {
                if (!ConfigMatches(after, env.Paths)) throw new HopperException(Stale);
                Restore(plan.Source.Bytes, env.Paths.Config);
            }
            foreach (var item in created.AsEnumerable().Reverse()) item.Remove();
            if (e is HopperException) throw;
            throw new HopperException("The profile import could not be saved. Check the profile and settings folders and try again.");
        }
        return new(added, [.. added.Select(p => new Login(p.Name, Login.State.NotChecked))]);
    }

    private static List<ProjectsLink> MakeFolders(Plan plan, HopperEnvironment env, Action<string> makeFolder, List<Created> created)
    {
        if (plan.NewFolders.Count == 0) return [];
        var added = plan.Added.ToArray();
        var baseProfile = plan.Source.Config.Profiles.Find(p => !p.IsGateway)
            ?? Array.Find(added, p => ProfileFile.Fold(Path.GetFileName(p.Dir)) == ".claude") ?? added[0];
        var baseDir = Profiles.EffectiveDirectory(baseProfile, env.Home);
        var newBase = plan.NewFolders.Contains(baseProfile.Name);
        void Make(string path)
        {
            makeFolder(path);
            created.Add(Created.Capture(path, directory: true));
        }

        if (newBase) Make(baseDir);
        var projects = Path.Combine(baseDir, "projects");
        if (Os.Files.Kind(baseDir) != FileKind.Directory || IsStore(baseDir, plan.Next, env.Home))
            throw new HopperException("The base profile folder cannot be used. Check it and import again.");
        if (Os.Files.Kind(projects) == FileKind.Missing)
        {
            if (!newBase && added.Any(p => p.Name == baseProfile.Name))
                throw new HopperException("The base profile has no projects folder. Start Claude there once and import again.");
            Make(projects);
        }

        var target = Os.Files.Resolve(projects);
        if (Os.Files.Kind(target) != FileKind.Directory || IsStore(target, plan.Next, env.Home) ||
            Os.Files.IdentityOf(target) is not { } identity)
            throw new HopperException("The base projects folder cannot be used. Check it and import again.");

        var links = new List<ProjectsLink>();
        foreach (var name in plan.NewFolders.Where(name => name != baseProfile.Name))
        {
            var dir = plan.Next.Profile(name)!.Dir;
            Make(dir);
            var link = Path.Combine(dir, "projects");
            try { Os.Files.LinkFolder(link, target); }
            catch (HopperException e) { throw new IOException(e.Message, e); }
            var item = Created.Capture(link, directory: false);
            created.Add(item);
            var verification = new ProjectsLink(name, item, projects, target, identity);
            verification.Verify();
            links.Add(verification);
        }
        return links;
    }

    /// <summary>Call on a background worker after applying. Uncertain checks leave the signed-out mark in place.</summary>
    public static Result CheckLogins(Result result, HopperEnvironment env) => CheckLogins(result, env, Claude.ImportedLogin);

    internal static Result CheckLogins(Result result, HopperEnvironment env, Func<Profile, HopperEnvironment, bool?> check)
    {
        bool StillHere(Profile p) => FileIO.Try(() =>
        {
            var config = SnapshotOf(env.Paths).Config;
            return config.Profile(p.Name) == p && !IsStore(p.Dir, config, env.Home) && SafeProfileFiles(p.Dir, env.Home)
                ? true : (bool?)null;
        }) == true;

        return result with { Logins = [.. result.Added.Select(p =>
        {
            if (!StillHere(p) || check(p, env) is not { } signedIn || !StillHere(p))
                return new Login(p.Name, Login.State.NotChecked);
            LoginStore.Record(p.Name, signedIn, env.Paths);
            return new Login(p.Name, signedIn ? Login.State.SignedIn : Login.State.NeedsSignIn);
        })] };
    }

    public sealed class Undo
    {
        internal Undo(string[] sentences, string backup, byte[]? before, byte[] after, Profile[] removed) =>
            (Sentences, Backup, Before, After, Removed) = (sentences, backup, before, after, removed);
        public IReadOnlyList<string> Sentences { get; }
        internal string Backup { get; }
        internal byte[]? Before { get; }
        internal byte[] After { get; }
        internal Profile[] Removed { get; }
    }

    private const string ManualUndo = "Remove the added profiles by hand with sessionhopper profiles remove <name>.";

    private const string BackupFolderProblem = "The import backups folder must be a real folder.";
    private const string UnreadableBackup = "The import backup could not be read. " + ManualUndo;

    public static bool HasUndoBackup(StatePaths paths) => FileIO.Try(() => LatestBackup(paths)) is not null;

    private static string? LatestBackup(StatePaths paths)
    {
        var kind = FileIO.Try<FileKind?>(() => Os.Files.Kind(paths.BackupsDir));
        if (kind == FileKind.Missing) return null;
        if (kind != FileKind.Directory) throw new HopperException(BackupFolderProblem);
        try
        {
            return Directory.EnumerateFileSystemEntries(paths.BackupsDir)
                .Where(p => Path.GetFileName(p).StartsWith("profiles-import-", StringComparison.Ordinal))
                .OrderDescending(StringComparer.Ordinal)
                .FirstOrDefault(p => Os.Files.Kind(p) == FileKind.Directory && Os.Files.Kind(Path.Combine(p, "complete.json")) == FileKind.File);
        }
        catch (Exception e) when (FileIO.IsFileError(e))
        { throw new HopperException($"The import backups could not be read. {ManualUndo}"); }
    }

    public static Undo? PlanUndo(HopperEnvironment env)
    {
        if (LatestBackup(env.Paths) is not { } latest) return null;
        Undo undo;
        try
        {
            if (FileIO.Decode<Backup>(Path.Combine(latest, "complete.json")) is not { Added: { } names } meta ||
                BackupBytes("after.json", latest) is not { Length: > 0 } after)
                throw new HopperException(UnreadableBackup);
            var config = HopperConfig.Decode(after);
            var before = BackupBytes(meta.HadConfig ? "before.json" : "no-before", latest);
            if (before is null || before.Length != meta.BeforeByteCount || ProfileFile.Checksum(before) != meta.BeforeChecksum ||
                (!meta.HadConfig && before.Length > 0)) throw new HopperException(UnreadableBackup);
            var originalNames = HopperConfig.Decode(before).Profiles.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            var removed = config.Profiles.Where(p => !originalNames.Contains(p.Name)).ToArray();
            if (!removed.Select(p => p.Name).SequenceEqual(names, StringComparer.Ordinal)) throw new HopperException(UnreadableBackup);
            string[] sentences = ["Restore the settings from before the import.", .. removed.Select(p =>
                $"Remove '{p.Name}' from the list. Its folder and sign-in stay at {env.Tilde(p.Dir)}.")];
            undo = new(sentences, latest, meta.HadConfig ? before : null, after, removed);
        }
        catch (Exception e) when (FileIO.IsFileError(e) || HopperConfig.IsUndecodable(e)) { throw new HopperException(UnreadableBackup); }
        CheckUndo(undo, env, Profiles.HasRunningSession);
        return undo;
    }

    public static string? UndoImport(Undo plan, HopperEnvironment env) => UndoImport(plan, env, Profiles.HasRunningSession);

    internal static string? UndoImport(Undo plan, HopperEnvironment env, Func<IReadOnlySet<string>, StatePaths, bool> running)
    {
        using var held = Lock(env.Paths);
        if (PlanUndo(env) is not { } latest || latest.Backup != plan.Backup || !SameBytes(latest.Before, plan.Before) ||
            !SameBytes(latest.After, plan.After) || !latest.Removed.Select(p => p.Name).SequenceEqual(plan.Removed.Select(p => p.Name)))
            throw new HopperException(Stale);
        using var ledger = plan.Removed.Length > 0 ? Gateway.LockRemovals(env.Paths) : null;
        var complete = Path.Combine(plan.Backup, "complete.json");
        var undone = Path.Combine(plan.Backup, "undone.json");
        if (!FileIO.Try(() => { if (!Os.Files.Take(complete, undone)) throw new IOException(); }))
            throw new HopperException($"The import backup could not be updated. {ManualUndo}");
        try
        {
            CheckUndo(plan, env, running);
            CheckUndoBytes(plan, env);
            Restore(plan.Before, env.Paths.Config);
        }
        catch
        {
            FileIO.Try(() => Os.Files.Take(undone, complete));
            throw;
        }
        return plan.Removed.Length == 0 || Gateway.RecordRemovals(plan.Removed, env.Paths) ? null : Gateway.UnrecordedRemoval;
    }

    private static byte[]? BackupBytes(string name, string dir)
    {
        var path = Path.Combine(dir, name);
        return Os.Files.Kind(path) == FileKind.File ? FileIO.Read(path) : null;
    }

    private static void CheckUndo(Undo plan, HopperEnvironment env, Func<IReadOnlySet<string>, StatePaths, bool> running)
    {
        CheckUndoBytes(plan, env);
        if (running(plan.Removed.Select(p => p.Name).ToHashSet(StringComparer.Ordinal), env.Paths))
            throw new HopperException("A session is running on an added profile. End the session and try again, or remove the added profiles by hand with sessionhopper profiles remove <name>.");
    }

    private static void CheckUndoBytes(Undo plan, HopperEnvironment env)
    {
        if (!ConfigMatches(plan.After, env.Paths)) throw new HopperException($"The settings have changed since the import. {ManualUndo}");
    }

    private static void Restore(byte[]? bytes, string config)
    {
        try
        {
            if (bytes is not null) FileIO.Write(bytes, config);
            else Os.Files.Remove(config);
        }
        catch (Exception e) when (FileIO.IsFileError(e))
        { throw new HopperException($"The previous settings could not be restored. {ManualUndo}"); }
    }
}

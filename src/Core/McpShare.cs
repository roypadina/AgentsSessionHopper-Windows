using System.Text;
using System.Text.Json.Nodes;
using SessionHopper.Platform;

namespace SessionHopper;

/// <summary>
/// Shared MCP logins: opted-in Claude profiles that run on their own <c>claude setup-token</c> keep their MCP logins (Atlassian, Slack, …) in
/// ONE store, so each MCP server is logged in once for all of them.
///
/// Claude Code keeps the account login (<c>claudeAiOauth</c>) and the MCP logins (<c>mcpOAuth</c>) in one object, on Windows and Linux the
/// file <c>.credentials.json</c>. The undocumented <c>CLAUDE_SECURESTORAGE_CONFIG_DIR</c> moves it away from <c>CLAUDE_CONFIG_DIR</c>;
/// <c>Scripts/claude-store</c> shows that Claude Code for Windows follows it. The account then comes only from
/// <c>CLAUDE_CODE_OAUTH_TOKEN</c>, so each profile stays on its own. <c>/login</c> would write an account login into the shared store and
/// <c>/logout</c> delete all of it, so both are off in these sessions.
///
/// This file is the only code that opens a <c>.credentials.json</c>, and only the store's own, after the user turned sharing on.
/// </summary>
public static class McpShare
{
    public const string EnvVar = "CLAUDE_SECURESTORAGE_CONFIG_DIR";
    /// <summary>Names the store a session was started with, so it stays a shared one when the user picks another store meanwhile.</summary>
    internal const string StartedWith = "SESSIONHOPPER_MCP_STORE";
    private const string DefaultStore = "~/.claude-mcp-store", AccountKey = "claudeAiOauth", McpKey = "mcpOAuth";
    internal const string SignIns = ".credentials.json", SavedLogins = "mcp-backup.json";
    internal const string KeptBackup = "the MCP login backup is kept. Use sessionhopper mcp restore or sessionhopper mcp clear.";

    // MARK: The store's folder

    /// <summary>The shared store's folder (<c>mcpStore</c>, default <c>~/.claude-mcp-store</c>), always written the same way.</summary>
    public static string Store(HopperConfig config, string home) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(Gateway.Expand(config.McpStore ?? DefaultStore, home), home));

    /// <summary><paramref name="dir"/> is the shared store's folder, in it or around it, however it is written: never a profile.</summary>
    internal static bool IsStore(string dir, HopperConfig config, string home) => Overlap(Real(dir), Real(Store(config, home)));

    /// <summary>A file of sign-ins, also behind a link: never a key file, whoever's it is.</summary>
    internal static bool IsSignInFile(string path) =>
        new[] { path, Os.Files.Resolve(path) }.Any(p => Path.GetFileName(p).ToLowerInvariant() is SignIns or SavedLogins);

    /// <summary>Why <paramref name="dir"/> cannot become the store, or null.</summary>
    public static string? StoreRefusal(string dir, HopperConfig config, HopperEnvironment env)
    {
        if (Unusable(dir, config, env) is { } why) return why;
        if (Profiles.LooksLikeOne(dir)) return "that folder is a Claude Code profile";
        try { return new McpFileStore(dir).Read().Value?.ContainsKey(AccountKey) == true ? "that folder's store already holds a Claude account login" : null; }
        catch (Exception e) when (FileIO.IsFileError(e)) { return $"cannot check the new shared MCP store: {e.Message}"; }
    }

    /// <summary>
    /// Why the store in <paramref name="dir"/> is not to be touched, or null. Asked before every use, not only when it is chosen: the folder
    /// may have become a link to a profile since, or open to others.
    /// </summary>
    private static string? Unusable(string dir, HopperConfig config, HopperEnvironment env)
    {
        const string elsewhere = "the shared MCP store must be a folder on this PC";
        if (dir.StartsWith(@"\\", StringComparison.Ordinal)) return elsewhere;
        var path = Real(dir);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network) return elsewhere;
        foreach (var profile in config.Profiles.Select(p => p.Dir).Prepend(Path.Combine(env.Home, ".claude")))
        {
            var folder = Real(profile);
            if (Overlap(path, folder)) return $"the shared MCP store overlaps a profile folder: {env.Tilde(profile)}";
        }
        // A file that was there before can be open to others in a private folder too.
        return new[] { dir, Path.Combine(dir, SignIns), Path.Combine(dir, SavedLogins) }.Where(Path.Exists).Select(Open).FirstOrDefault(open => open is not null);
    }

    private static bool Overlap(string a, string b) => Contains(a, b) || Contains(b, a);

    /// <summary>Where <paramref name="path"/> is or will be: also through a link whose target does not exist yet.</summary>
    private static string Real(string path, int links = 20)
    {
        // Windows says that a link exists when its target does not. What it leads to is no link any more.
        var real = Os.Files.Resolve(path);
        if (links == 0 || (Directory.Exists(real) && Os.Files.LinkTarget(real) is null)) return real;
        var parent = Path.GetDirectoryName(path);
        if (parent is null) return path;
        return Os.Files.LinkTarget(path) is { } target ? Real(Path.GetFullPath(target, parent), links - 1) : Path.Combine(Real(parent, links), Path.GetFileName(path));
    }

    private static bool Contains(string parent, string child)
    {
        var how = HopperEnvironment.VariableComparer == StringComparer.OrdinalIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        parent = Path.TrimEndingDirectorySeparator(parent);
        child = Path.TrimEndingDirectorySeparator(child);
        return child.Equals(parent, how) || child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, how);
    }

    /// <summary>Claude Code protects the logins with nothing but the rights of the folder. Why those of <paramref name="path"/> do not do, or null.</summary>
    private static string? Open(string path) =>
        // Elsewhere the lock makes the folder private, and that is enough.
        Os.Files is not WindowsFiles ? null : Os.Files.OthersWithAccess(path) switch
        {
            { Count: 0 } => null,
            { } others => $"{string.Join(", ", others)} can open {path} too. Choose a new folder for the shared MCP store",
            null => $"Windows does not say who can open {path}. Choose another folder for the shared MCP store",
        };

    // MARK: Sessions

    /// <summary>The profile's <c>claude</c> gets a Claude account token: its own stored setup-token, or the caller's for the first profile.</summary>
    public static bool HasToken(Profile profile, HopperEnvironment env)
    {
        var e = new Dictionary<string, string>(env.Vars, HopperEnvironment.VariableComparer);
        Gateway.ApplyClaudeToken(ref e, profile, env, share: false);
        return RunsOnToken(e);
    }

    private static bool RunsOnToken(Dictionary<string, string> variables) => variables.GetValueOrDefault("CLAUDE_CODE_OAUTH_TOKEN") is { Length: > 0 };

    /// <summary>
    /// After the profile's token is set (<see cref="Gateway.ApplyClaudeToken"/>). Only for an opted-in Claude profile that runs on a token:
    /// without one, the account login itself would land in the store. Never for an API-key profile, nor beside the key of one that the
    /// environment brings along. A store that cannot be checked is not used: the profile then runs on its own.
    /// </summary>
    internal static void Apply(Dictionary<string, string> variables, Profile profile, HopperEnvironment env)
    {
        if (profile.McpShare != true || profile.IsGateway || !RunsOnToken(variables) || ApiVariable(variables) is not null
            || HopperConfig.Known(env.Paths) is not { } config) return;
        string dir;
        try { Guard(dir = Store(config, env.Home), config, env); }
        // Whatever is wrong with the store, the session starts.
        catch (Exception) { return; }
        variables[EnvVar] = variables[StartedWith] = dir;
        variables["DISABLE_LOGIN_COMMAND"] = "1";
        variables["DISABLE_LOGOUT_COMMAND"] = "1";
    }

    /// <summary>What makes Claude Code use an API key or another server instead of the account's token, if set.</summary>
    private static string? ApiVariable(Dictionary<string, string> variables) =>
        Gateway.ApiVariables.FirstOrDefault(name => variables.GetValueOrDefault(name) is { Length: > 0 });

    /// <summary>This process runs inside a session that uses the shared store (set by <see cref="Apply"/>, inherited by hooks and tools).</summary>
    public static bool InSharedSession(HopperEnvironment env) =>
        env.Vars.GetValueOrDefault(EnvVar) is { Length: > 0 } dir && (dir == env.Vars.GetValueOrDefault(StartedWith)
            || (HopperConfig.Known(env.Paths) is { } config && HopperEnvironment.VariableComparer.Equals(dir, Store(config, env.Home))));

    /// <summary>
    /// SessionStart and Stop hooks. A hook has 10 seconds for all its work, so it leaves the store alone after 5. Being ended in the middle
    /// does no harm: files are replaced whole.
    /// </summary>
    internal static void GuardIfShared(HopperEnvironment env)
    {
        if (!env.Vars.ContainsKey(EnvVar)) return;
        var work = new Thread(() =>
        {
            try { if (InSharedSession(env) && HopperConfig.Known(env.Paths) is { } config) Guard(env.Vars[EnvVar], config, env, tries: 20); }
            // The hook has its answer already.
            catch (Exception) { }
        }) { IsBackground = true };
        work.Start();
        work.Join(TimeSpan.FromSeconds(5));
    }

    // MARK: The guard

    /// <summary>
    /// What the guard does. It looks at names of keys only; values are carried, never shown.
    /// - an account login in the store: removed (accounts come from tokens only)
    /// - MCP logins present: backed up (<c>{mcpOAuth}</c> only)
    /// - store deleted, or its MCP logins gone: left so, a sign-out looks the same. <see cref="Restore(string)"/> is the user's call
    /// - signed out of the last server: the backup is emptied
    /// - not valid JSON: left alone
    /// </summary>
    internal static McpPlan Plan(McpContents current, JsonObject? backup)
    {
        var plan = new McpPlan();
        var saved = Logins(backup);
        if (current.Kind == McpKind.Invalid)
        {
            plan.Notes.Add("the shared MCP store is not valid JSON; left alone");
            return plan;
        }
        if (current.Value is not { } value)
        {
            if (saved.Count > 0) plan.Notes.Add(KeptBackup);
            return plan;
        }
        var store = (JsonObject)value.DeepClone();
        var stripped = store.Remove(AccountKey);
        if (stripped)
        {
            // A login emptied it, not the user: left in, the next run would take it for a sign-out and empty the backup.
            if (Logins(store).Count == 0) store.Remove(McpKey);
            plan.Store = store;
            plan.Notes.Add("removed an account login from the shared MCP store");
        }
        var logins = Logins(store);
        if (logins.Count > 0 || (!stripped && store[McpKey] is JsonObject))
        {
            if (!Same(saved, logins)) plan.Backup = Only(logins);
        }
        else if (saved.Count > 0) plan.Notes.Add(KeptBackup);
        return plan;
    }

    private static JsonObject Logins(JsonObject? store) => FileIO.Obj(store, McpKey) ?? [];
    private static JsonObject Only(JsonObject logins) => new() { [McpKey] = logins.DeepClone() };
    internal static bool Same(JsonObject a, JsonObject b) => FileIO.Sorted(a) == FileIO.Sorted(b);

    private static T Locked<T>(string dir, HopperConfig config, HopperEnvironment env, int tries, Func<McpFileStore, T> body)
    {
        if (Unusable(dir, config, env) is { } why) throw new HopperException(why);
        if (Path.GetDirectoryName(dir) is { } parent) Directory.CreateDirectory(parent);
        Os.Files.MakePrivateFolder(dir);
        IDisposable? held;
        while ((held = Os.Files.TryLock(Path.Combine(dir, ".guard.lock"))) is null)
        {
            if (--tries <= 0) throw new HopperException("the shared MCP store is locked by another process");
            Thread.Sleep(100);
        }
        using (held) return body(new McpFileStore(dir));
    }

    /// <summary>Checks the store in <paramref name="dir"/> under a lock, for sessions on several profiles share it. Throws when it cannot: then it is not used.</summary>
    public static List<string> Guard(string dir, HopperConfig config, HopperEnvironment env, int tries = 100) => Locked(dir, config, env, tries, Guard);

    internal static List<string> Guard(IMcpStore store)
    {
        var before = store.Read();
        // A backup that cannot be read must not cost the session its working logins.
        var plan = Plan(before, FileIO.Try(store.ReadBackup));
        if (plan.Store is null && plan.Backup is null) return plan.Notes;
        // Claude Code does not take our lock: if it wrote meanwhile (a login renewed), its write stays; the next run tries again.
        if (!before.Matches(store.Read())) return ["the shared MCP store changed while checking it; will try again next time"];
        if (plan.Store is { } value) store.Write(value);
        if (plan.Backup is { } backup)
            try { store.WriteBackup(backup); }
            catch (Exception e) when (FileIO.IsFileError(e)) { plan.Notes.Add($"the MCP logins could not be backed up: {e.Message}"); }
        return plan.Notes;
    }

    /// <summary>The user wants the backup back in the store. Answers the servers.</summary>
    public static List<string> Restore(string dir, HopperConfig config, HopperEnvironment env) => Locked(dir, config, env, 100, Restore);

    internal static List<string> Restore(IMcpStore store)
    {
        var before = store.Read();
        if (before.Kind == McpKind.Invalid) throw new HopperException("the shared MCP store is not valid JSON");
        var value = (JsonObject?)before.Value?.DeepClone() ?? [];
        if (Logins(value).Count > 0) throw new HopperException("the shared MCP store already has MCP logins");
        var saved = Logins(store.ReadBackup());
        if (saved.Count == 0) throw new HopperException("there are no MCP logins in the backup");
        value[McpKey] = saved.DeepClone();
        value.Remove(AccountKey);
        if (!before.Matches(store.Read())) throw new HopperException("the shared MCP store changed while restoring; try again");
        store.Write(value);
        return Servers(value);
    }

    public static void Clear(string dir, HopperConfig config, HopperEnvironment env) => Locked(dir, config, env, 100, store =>
    {
        store.RemoveBackup();
        store.RemoveStore();
        return true;
    });

    // MARK: For people

    /// <summary><c>mcp status</c> and <c>doctor</c>: per Claude profile whether it shares, then the store (names only).</summary>
    public static List<string> StatusLines(HopperConfig config, HopperEnvironment env, bool showStore = false)
    {
        var lines = config.Profiles.Where(p => !p.IsGateway).Select(p =>
            p.McpShare != true ? $"{p.Name}: own MCP logins"
            : HasToken(p, env) ? $"{p.Name}: shares MCP logins (runs on its setup-token; /login and /logout are off)"
            : $"{p.Name}: share is on, but it has no setup-token, so it keeps its own MCP logins. Run: sessionhopper login {p.Name} --token").ToList();
        var sharing = config.Profiles.Exists(p => p.McpShare == true);
        if (sharing || showStore) lines.AddRange(Describe(Store(config, env.Home), config, env));
        if (sharing && ApiVariable(env.Vars) is { } name) lines.Add($"({name} is set here: sessions started here do not share)");
        if (sharing) lines.Add("(MCP logins a profile made before it shared stay in its own store: log in once more with /mcp in a shared session)");
        return lines;
    }

    private static List<string> Describe(string dir, HopperConfig config, HopperEnvironment env)
    {
        List<string> lines = [$"store {env.Tilde(dir)} (file)"];
        if (Unusable(dir, config, env) is { } why) return [.. lines, $"not used, each profile keeps its own MCP logins: {why}"];
        var store = new McpFileStore(dir);
        JsonObject? current = null;
        try
        {
            var contents = store.Read();
            current = contents.Value;
            if (contents.Kind == McpKind.Missing) lines.Add("empty: no MCP logins yet (log in once with /mcp in a shared session)");
            else if (current is null) lines.Add("not valid JSON: left alone");
            else
            {
                lines.Add($"keys: {Names(current.Select(p => p.Key).Order(StringComparer.Ordinal))}"
                    + (current.ContainsKey(AccountKey) ? "  (an account login: removed at the next launch)" : ""));
                lines.Add($"MCP logins: {Names(Servers(current))}");
            }
        }
        catch (Exception e) when (FileIO.IsFileError(e)) { lines.Add($"cannot read it: {e.Message}"); }
        try
        {
            var backup = store.ReadBackup();
            lines.Add($"backup of the MCP logins: {(backup is null ? "none yet" : Names(Servers(backup), "empty"))}");
            if (Logins(current).Count == 0 && Logins(backup).Count > 0) lines.Add(KeptBackup);
        }
        catch (Exception e) when (FileIO.IsFileError(e)) { lines.Add($"cannot read the MCP login backup: {e.Message}"); }
        return lines;
    }

    private static string Names(IEnumerable<string> names, string none = "none") => string.Join(", ", names) is { Length: > 0 } text ? text : none;

    /// <summary>The keys of <c>mcpOAuth</c> are <c>server|hash of its type, url and headers</c>.</summary>
    internal static List<string> Servers(JsonObject? store) =>
        [.. Logins(store).Select(p => p.Key.Split('|')[0]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>This <c>claude</c> still knows the variable, as far as its file tells.</summary>
    internal static bool KnownBy(string program)
    {
        using var file = new FileStream(program, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var name = Encoding.ASCII.GetBytes(EnvVar);
        var buffer = new byte[1 << 20];
        for (int kept = 0, read; (read = file.Read(buffer, kept, buffer.Length - kept)) > 0;)
        {
            var all = buffer.AsSpan(0, kept + read);
            if (all.IndexOf(name) >= 0) return true;
            // The name may lie across two parts.
            kept = Math.Min(name.Length - 1, all.Length);
            all[^kept..].CopyTo(buffer);
        }
        return false;
    }
}

internal enum McpKind { Missing, Invalid, Object }

/// <summary>What a store holds: nothing, something that is not a JSON object, or <paramref name="Value"/>.</summary>
internal readonly record struct McpContents(McpKind Kind, JsonObject? Value = null)
{
    internal static McpContents Of(JsonObject value) => new(McpKind.Object, value);
    internal bool Matches(McpContents other) => Kind == other.Kind && (Value is null || McpShare.Same(Value, other.Value!));
}

/// <summary>What to write; null: unchanged.</summary>
internal sealed class McpPlan
{
    internal JsonObject? Store { get; set; }
    internal JsonObject? Backup { get; set; }
    internal List<string> Notes { get; } = [];
}

internal interface IMcpStore
{
    McpContents Read();
    void Write(JsonObject value);
    JsonObject? ReadBackup();
    void WriteBackup(JsonObject value);
}

/// <summary>
/// Claude Code's own file in <paramref name="dir"/>, and our backup beside it, both private. The backup is never where the keys of profiles are,
/// so no profile can take it for its key.
/// </summary>
internal sealed class McpFileStore(string dir) : IMcpStore
{
    private readonly string file = Path.Combine(dir, McpShare.SignIns), backup = Path.Combine(dir, McpShare.SavedLogins);

    public McpContents Read() => Read(file) is not { } data ? new(McpKind.Missing)
        : Parse(data) is { } value ? McpContents.Of(value) : new(McpKind.Invalid);

    /// <summary>What cannot be written again (half a character in a text) counts as not valid, like what cannot be read.</summary>
    private static JsonObject? Parse(byte[]? data)
    {
        var value = FileIO.JsonObject(data);
        try { if (value is not null) FileIO.Sorted(value); }
        catch (InvalidOperationException) { return null; }
        return value;
    }

    private static byte[]? Read(string path)
    {
        if (Os.Files.LinkTarget(path) is not null || Directory.Exists(path)) throw new HopperException($"{path} is not a regular file; refusing to use it");
        return FileIO.Read(path);
    }

    public void Write(JsonObject value) => Gateway.WritePrivate(Encoding.UTF8.GetBytes(FileIO.Sorted(value)), file);
    public JsonObject? ReadBackup() => Parse(Read(backup));
    public void WriteBackup(JsonObject value) => Gateway.WritePrivate(Encoding.UTF8.GetBytes(FileIO.Sorted(value)), backup);
    public void RemoveStore() => Os.Files.Remove(file);
    public void RemoveBackup() => Os.Files.Remove(backup);
}

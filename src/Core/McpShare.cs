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
    private const string DefaultStore = "~/.claude-mcp-store", AccountKey = "claudeAiOauth", McpKey = "mcpOAuth";
    internal const string KeptBackup = "the MCP login backup is kept. Use sessionhopper mcp restore or sessionhopper mcp clear.";

    // MARK: The store's folder

    /// <summary>The shared store's folder (<c>mcpStore</c>, default <c>~/.claude-mcp-store</c>), always written the same way.</summary>
    public static string Store(HopperConfig config, string home) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(Gateway.Expand(config.McpStore ?? DefaultStore, home), home));

    /// <summary><paramref name="dir"/> is the shared store's folder, however it is written: never a profile.</summary>
    internal static bool IsStore(string dir, HopperConfig config, string home) => Profiles.SamePath(dir, Store(config, home));

    /// <summary>Why <paramref name="dir"/> cannot become the store, or null.</summary>
    public static string? StoreRefusal(string dir, HopperConfig config, HopperEnvironment env)
    {
        if (dir.StartsWith(@"\\", StringComparison.Ordinal)) return "the shared MCP store must be a folder on this PC";
        var path = Real(dir);
        foreach (var profile in config.Profiles.Select(p => p.Dir).Prepend(Path.Combine(env.Home, ".claude")))
        {
            var folder = Real(profile);
            if (Contains(path, folder) || Contains(folder, path)) return $"the shared MCP store overlaps a profile folder: {env.Tilde(profile)}";
        }
        try
        {
            if (new McpFileStore(dir).Read().Value?.ContainsKey(AccountKey) == true) return "that folder's store already holds a Claude account login";
        }
        catch (Exception e) when (FileIO.IsFileError(e)) { return $"cannot check the new shared MCP store: {e.Message}"; }
        return Directory.Exists(dir) ? Open(dir) : null;
    }

    /// <summary>Where <paramref name="path"/> is or will be: also through a link whose target does not exist yet.</summary>
    private static string Real(string path, int links = 20)
    {
        if (Directory.Exists(path) || links == 0) return Os.Files.Resolve(path);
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

    /// <summary>Claude Code protects the logins in it with nothing but the folder's rights. Why they do not do, or null.</summary>
    private static string? Open(string dir) =>
        // Elsewhere the lock makes it private.
        Os.Files is not WindowsFiles ? null : Os.Files.OthersWithAccess(dir) switch
        {
            { Count: 0 } => null,
            { } others => $"{string.Join(", ", others)} can open {dir} too. Choose a new folder for the shared MCP store",
            null => $"Windows does not say who can open {dir}. Choose another folder for the shared MCP store",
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
    /// without one, the account login itself would land in the store. Never for an API-key profile. A store that cannot be checked is not used:
    /// the profile then runs on its own.
    /// </summary>
    internal static void Apply(Dictionary<string, string> variables, Profile profile, HopperEnvironment env)
    {
        if (profile.McpShare != true || profile.IsGateway || !RunsOnToken(variables) || HopperConfig.Known(env.Paths) is not { } config) return;
        var dir = Store(config, env.Home);
        try { Guard(dir); }
        catch (Exception e) when (FileIO.IsFileError(e)) { return; }
        variables[EnvVar] = dir;
        variables["DISABLE_LOGIN_COMMAND"] = "1";
        variables["DISABLE_LOGOUT_COMMAND"] = "1";
    }

    /// <summary>This process runs inside a session that uses the shared store (set by <see cref="Apply"/>, inherited by hooks and tools).</summary>
    public static bool InSharedSession(HopperEnvironment env) =>
        env.Vars.GetValueOrDefault(EnvVar) is { Length: > 0 } dir && HopperConfig.Known(env.Paths) is { } config
            && HopperEnvironment.VariableComparer.Equals(dir, Store(config, env.Home));

    /// <summary>SessionStart and Stop hooks. A hook has 10 seconds for all its work, so it does not wait long for the store.</summary>
    internal static void GuardIfShared(HopperEnvironment env)
    {
        if (InSharedSession(env)) FileIO.Try(() => Guard(env.Vars[EnvVar], tries: 20));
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

    private static T Locked<T>(string dir, int tries, Func<McpFileStore, T> body)
    {
        if (Path.GetDirectoryName(dir) is { } parent) Directory.CreateDirectory(parent);
        Os.Files.MakePrivateFolder(dir);
        if (Open(dir) is { } open) throw new HopperException(open);
        IDisposable? held;
        while ((held = Os.Files.TryLock(Path.Combine(dir, ".guard.lock"))) is null)
        {
            if (--tries <= 0) throw new HopperException("the shared MCP store is locked by another process");
            Thread.Sleep(100);
        }
        using (held) return body(new McpFileStore(dir));
    }

    /// <summary>Checks the store in <paramref name="dir"/> under a lock, for sessions on several profiles share it. Throws when it cannot: then it is not used.</summary>
    public static List<string> Guard(string dir, int tries = 100) => Locked(dir, tries, Guard);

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
    public static List<string> Restore(string dir) => Locked(dir, 100, Restore);

    internal static List<string> Restore(IMcpStore store)
    {
        var before = store.Read();
        if (before.Kind == McpKind.Invalid) throw new HopperException("the shared MCP store is not valid JSON");
        var value = (JsonObject?)before.Value?.DeepClone() ?? [];
        if (Logins(value).Count > 0) throw new HopperException("the shared MCP store already has MCP logins");
        var saved = Logins(store.ReadBackup());
        if (saved.Count == 0) throw new HopperException("there are no MCP logins in the backup");
        value[McpKey] = saved.DeepClone();
        if (!before.Matches(store.Read())) throw new HopperException("the shared MCP store changed while restoring; try again");
        store.Write(value);
        return Servers(value);
    }

    public static void Clear(string dir) => Locked(dir, 100, store =>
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
        if (sharing || showStore) lines.AddRange(Describe(Store(config, env.Home), env));
        if (sharing) lines.Add("(MCP logins a profile made before it shared stay in its own store: log in once more with /mcp in a shared session)");
        return lines;
    }

    private static List<string> Describe(string dir, HopperEnvironment env)
    {
        var store = new McpFileStore(dir);
        List<string> lines = [$"store {env.Tilde(dir)} (file)"];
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
    private readonly string file = Path.Combine(dir, ".credentials.json"), backup = Path.Combine(dir, "mcp-backup.json");

    public McpContents Read() => Read(file) is not { } data ? new(McpKind.Missing)
        : FileIO.JsonObject(data) is { } value ? McpContents.Of(value) : new(McpKind.Invalid);

    private static byte[]? Read(string path)
    {
        if (Os.Files.LinkTarget(path) is not null || Directory.Exists(path)) throw new HopperException($"{path} is not a regular file; refusing to use it");
        return FileIO.Read(path);
    }

    public void Write(JsonObject value) => Gateway.WritePrivate(Encoding.UTF8.GetBytes(FileIO.Sorted(value)), file);
    public JsonObject? ReadBackup() => FileIO.JsonObject(Read(backup));
    public void WriteBackup(JsonObject value) => Gateway.WritePrivate(Encoding.UTF8.GetBytes(FileIO.Sorted(value)), backup);
    public void RemoveStore() => Os.Files.Remove(file);
    public void RemoveBackup() => Os.Files.Remove(backup);
}

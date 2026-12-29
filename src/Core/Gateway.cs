using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SessionHopper.Platform;

namespace SessionHopper;

public static class Gateway
{
    public const string OpenRouter = "openrouter";
    public const string OpenRouterURL = "https://openrouter.ai/api";
    public const string Anthropic = "anthropic";
    public const string AnthropicURL = "https://api.anthropic.com";
    public const string Custom = "gateway";
    public static readonly string[] Kinds = [OpenRouter, Anthropic, Custom];

    public static string KindName(Profile profile) => profile.Kind switch
    {
        Anthropic => "Anthropic API",
        Custom => "gateway " + (Host(profile.BaseURL) ?? profile.BaseURL ?? "?"),
        _ => "OpenRouter",
    };

    public static bool ValidURL(string text) =>
        (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
         text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) && Host(text) is not null;

    private static string? Host(string? text) =>
        text is not null && text.AsSpan().Trim().SequenceEqual(text) &&
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : null;
    internal const string SetupTokenPrefix = "sk-ant-oat01-";
    public const string KeychainService = "agents-session-hopper";

    public static string DefaultKeyFile(Profile profile, HopperEnvironment env)
    {
        var configHome = env.Vars.GetValueOrDefault("XDG_CONFIG_HOME");
        return Path.GetFullPath(Path.Combine(string.IsNullOrEmpty(configHome) ? Path.Combine(env.Home, ".config") : configHome,
            "agents-session-hopper", $"{profile.Name}.key"));
    }

    [SupportedOSPlatformGuard("windows")]
    private static bool OnWindows => Os.Files is WindowsFiles;

    private static string SecretsDir(HopperEnvironment env) => SecretsDir(env.Paths);
    private static string SecretsDir(StatePaths paths) => Path.Combine(paths.Root, "secrets");

    /// <summary>
    /// Removes what is stored under the names of <paramref name="added"/>, Claude profiles that are new in the list: it belongs to an earlier
    /// profile, and a stored token wins over the new sign-in. Answers a sentence for the user, or null when there was nothing.
    /// </summary>
    internal static string? ForgetSecrets(IEnumerable<Profile> added, StatePaths paths)
    {
        var names = added.Select(p => p.Name).Where(name => FileIO.Exists(Path.Combine(SecretsDir(paths), name))).ToList();
        foreach (var name in names) Os.Files.DeleteSecret(SecretsDir(paths), name);
        return names.Count == 0 ? null : $"Removed the key or token that was still stored for {string.Join(", ", names)}, from an earlier profile of that name.";
    }

    /// <summary>Where the key comes from, for messages: never the key itself.</summary>
    public static string KeySource(Profile profile, HopperEnvironment env) =>
        profile.KeyFile is { } file ? env.Tilde(Expand(file)) : Os.Files.SecretPlace(SecretsDir(env), profile.Name);

    /// <summary>
    /// The API key: <c>KeyFile</c> when set, else the secret store (Swift: the Keychain). Files must be closed to everybody else.
    /// </summary>
    public static string Key(Profile profile, HopperEnvironment env)
    {
        if (profile.KeyFile is { } file) return Checked(ReadKeyFile(KeyPath(file)));
        var key = Os.Files.ReadSecret(SecretsDir(env), profile.Name)?.Trim();
        return !string.IsNullOrEmpty(key) ? Checked(key)
            : throw new HopperException($"{profile.Name}: no key in the {Words.Keychain}. Add it: sessionhopper profiles key {profile.Name} < keyfile");
    }

    /// <summary>Never a file of sign-ins: it would be sent out as a key, or a key written over it.</summary>
    private static string KeyPath(string file) =>
        Expand(file) is var path && !McpShare.IsSignInFile(path) ? path : throw new HopperException($"{path} holds sign-ins, so it cannot be a key file");

    /// <summary>A store of logins is JSON: whatever a key file points to, one must never go out as a key, nor a piece of one.</summary>
    private static string Checked(string key) =>
        key.IndexOfAny(['{', '"']) < 0 ? key : throw new HopperException("a JSON object cannot be used as a profile key");

    /// <summary>Stores <paramref name="key"/> where <see cref="Key"/> reads it. The key never goes on a command line.</summary>
    public static string StoreKey(string key, Profile profile, HopperEnvironment env)
    {
        var k = key.Trim();
        if (k.Length is 0 or > 512 || !k.All(c => char.IsAsciiLetterOrDigit(c) || "-_.:/".Contains(c)))
            throw new HopperException("that does not look like an API key or token (letters, digits, - _ . only)");
        if (profile.KeyFile is { } file) WritePrivate(Encoding.UTF8.GetBytes(k + "\n"), KeyPath(file));
        else Os.Files.StoreSecret(SecretsDir(env), profile.Name, k);
        return KeySource(profile, env);
    }

    /// <summary>Removes what <see cref="StoreKey"/> stored. Missing is fine.</summary>
    public static void DeleteKey(Profile profile, HopperEnvironment env)
    {
        if (profile.KeyFile is { } file) FileIO.Try(() => FileIO.Remove(KeyPath(file)));
        else FileIO.Try(() => Os.Files.DeleteSecret(SecretsDir(env), profile.Name));
    }

    public static Dictionary<string, string> Environment(Profile profile, string key)
    {
        var env = new Dictionary<string, string>(HopperEnvironment.VariableComparer);
        if (profile.Kind == Anthropic)
        {
            env["ANTHROPIC_BASE_URL"] = AnthropicURL;
            env["ANTHROPIC_API_KEY"] = key;
            env["ANTHROPIC_AUTH_TOKEN"] = "";
        }
        else
        {
            env["ANTHROPIC_BASE_URL"] = profile.BaseURL ?? OpenRouterURL;
            env["ANTHROPIC_AUTH_TOKEN"] = key;
            env["ANTHROPIC_API_KEY"] = "";
            env["CLAUDE_CODE_ENABLE_GATEWAY_MODEL_DISCOVERY"] = "1";
            // Older Claude Code versions otherwise load every MCP tool schema up front.
            env["ENABLE_TOOL_SEARCH"] = "true";
        }
        if (profile.Models is { } models)
            foreach (var (alias, model) in models) env[$"ANTHROPIC_DEFAULT_{alias.ToUpperInvariant()}_MODEL"] = model;
        return env;
    }

    public static List<string> ModelArgs(IReadOnlyList<string> args, Profile profile)
    {
        var output = args.ToList();
        if (profile.Models is not { Count: > 0 } models) return output;
        for (var i = 0; i < output.Count; i++)
        {
            if (output[i] == "--model" && i + 1 < output.Count && models.TryGetValue(output[i + 1], out var model))
                output[i + 1] = model;
            else if (output[i].StartsWith("--model=", StringComparison.Ordinal) && models.TryGetValue(output[i][8..], out model))
                output[i] = "--model=" + model;
        }
        return output;
    }

    public static double NextReset(Profile profile, double now)
    {
        try
        {
            var day = DateTimeOffset.UnixEpoch.AddSeconds(now).Date;
            var next = profile.Resets switch
            {
                "weekly" => day.AddDays(7 - ((int)day.DayOfWeek + 6) % 7),
                "monthly" => day.AddDays(1 - day.Day).AddMonths(1),
                _ => day.AddDays(1),
            };
            return (next - DateTime.UnixEpoch).TotalSeconds;
        }
        catch (ArgumentOutOfRangeException) { return now + 86400; }
    }

    public static void MarkFull(Profile profile, double until, StatePaths paths, double now) =>
        FileIO.Try(() => LimitStore.Write(new ProfileLimits(null, null, now, new LimitWindow(100, until)), profile.Name, paths));

    internal sealed record Removal([property: JsonRequired] string Name, [property: JsonRequired] double Time,
        [property: JsonRequired] List<string> GatewayVariables);

    // Profiles.Remove holds the ledger lock across the config save and this write.
    internal static bool RecordRemoval(Profile profile, StatePaths paths)
    {
        var time = FileIO.Now();
        return FileIO.Try(() =>
        {
            var variables = profile.IsGateway ? Environment(profile, "").Keys.Order(StringComparer.Ordinal).ToList() : [];
            var records = FileIO.Decode<List<Removal>>(paths.RemovedProfiles) ?? [];
            records.Add(new(profile.Name, time, variables));
            var latest = records.OrderBy(r => r.Time).TakeLast(20).ToList();
            WritePrivate(JsonSerializer.SerializeToUtf8Bytes(latest, CoreJson.Compact.TypeInfo<List<Removal>>()), paths.RemovedProfiles);
        });
    }

    private static Removal? RemovalForSession(Dictionary<string, string> variables, StatePaths paths)
    {
        var name = variables.GetValueOrDefault("SESSIONHOPPER_PROFILE");
        var id = variables.GetValueOrDefault("SESSIONHOPPER_SESSION_ID");
        if (name is null || id is not { Length: 36 } || !Guid.TryParseExact(id, "D", out _)) return null;
        var records = FileIO.Try(() => FileIO.Decode<List<Removal>>(paths.RemovedProfiles));
        if (records is null) return null;

        var files = paths.Session(id);
        if (variables.TryGetValue("SESSIONHOPPER_LAUNCH", out var launch) && launch != FileIO.Try(() => FileIO.ReadString(files.Launch)))
            return null;
        var session = FileIO.Try(() => FileIO.Decode<SessionRecord>(files.Record));
        if (session is null || session.Profile != name || session.Session != id || session.Child <= 0) return null;

        const string seconds = "yyyy-MM-dd'T'HH:mm:ss";
        if (!DateTimeOffset.TryParseExact(session.Started, [seconds + ".FFFFFFFK", seconds + "K"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var started)) return null;
        var time = (started - DateTimeOffset.UnixEpoch).TotalSeconds;
        var removal = records.Find(r => r.Name == name && r.Time >= time);
        // Older records only named the second of the launch. A removal in that second is ambiguous.
        return removal is not null && (session.Started.Contains('.') || removal.Time >= time + 1) ? removal : null;
    }

    /// <param name="share">Then an opted-in token profile gets the shared MCP login store (<see cref="McpShare.Apply"/>).</param>
    public static void ApplyClaudeToken(ref Dictionary<string, string> variables, Profile profile, HopperEnvironment env, bool share = true)
    {
        const string token = "CLAUDE_CODE_OAUTH_TOKEN";
        if (profile.IsGateway)
        {
            variables.Remove(token);
            variables.Remove(TokenOwner);
            return;
        }

        // Started inside one of our API-key sessions: its key would win over this profile's account.
        var removal = RemovalForSession(variables, env.Paths);
        if (removal is not null)
            foreach (var key in removal.GatewayVariables) variables.Remove(key);
        else if (variables.TryGetValue("SESSIONHOPPER_PROFILE", out var name) && HopperConfig.Known(env.Paths)?.Profile(name) is { IsGateway: true } inside)
            foreach (var key in Environment(inside, "").Keys) variables.Remove(key);

        string? own = null;
        try { own = Key(profile, env); }
        catch (Exception e) when (FileIO.IsFileError(e)) { }
        if (own is not null)
        {
            variables[token] = own;
            variables[TokenOwner] = profile.Name;
        }
        else
        {
            // The caller's token stays with its marked profile, or the first Claude profile if unmarked.
            var owns = variables.TryGetValue(TokenOwner, out var owner) ? owner == profile.Name : OwnsEnvToken(profile, env);
            if (!owns || (removal is not null && owner == removal.Name)) variables.Remove(token);
            if (variables.GetValueOrDefault(token) is { Length: > 0 }) variables[TokenOwner] = profile.Name;
            else variables.Remove(TokenOwner);
        }
        if (share) McpShare.Apply(variables, profile, env);
    }

    /// <summary>With one of these set, Claude Code does not run on the account's token.</summary>
    internal static readonly string[] ApiVariables = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL"];

    /// <summary>Names the profile the token belongs to, even after a reorder.</summary>
    public const string TokenOwner = "SESSIONHOPPER_TOKEN_PROFILE";

    /// <summary>An unmarked <c>CLAUDE_CODE_OAUTH_TOKEN</c> belongs to the first Claude (non-gateway) profile.</summary>
    public static bool OwnsEnvToken(Profile profile, HopperEnvironment env) => FirstClaude(env) == profile.Name;

    private static string? FirstClaude(HopperEnvironment env) =>
        HopperConfig.Known(env.Paths)?.Profiles.Find(candidate => !candidate.IsGateway)?.Name;

    /// <summary>For a process that may start another child after the user reorders the profiles: marks whose token the caller's is.</summary>
    internal static HopperEnvironment MarkingCallerToken(HopperEnvironment env)
    {
        var hasToken = env.Vars.GetValueOrDefault("CLAUDE_CODE_OAUTH_TOKEN") is { Length: > 0 };
        if (hasToken == env.Vars.ContainsKey(TokenOwner)) return env;
        // The setter of Vars copies, so the caller's variables stay as they are.
        var marked = env with { Vars = env.Vars };
        if (!hasToken) marked.Vars.Remove(TokenOwner);
        else if (FirstClaude(env) is { } first) marked.Vars[TokenOwner] = first;
        return marked;
    }

    internal static string? CredentialsDir(HopperEnvironment env) =>
        env.Vars.GetValueOrDefault("CREDENTIALS_DIRECTORY") is { Length: > 0 } directory ? directory : null;

    internal static string Expand(string path) => Expand(path, null);

    internal static string Expand(string path, string? home)
    {
        if (path == "~") return home ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (path.Length >= 2 && path[0] == '~' && (path[1] == Path.DirectorySeparatorChar || path[1] == Path.AltDirectorySeparatorChar))
            return Path.GetFullPath(path[2..], home ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile));
        return path;
    }

    internal static string ReadKeyFile(string path)
    {
        if (!Os.Files.Exists(path)) throw new HopperException($"no key file at {path}");
        var others = Os.Files.OthersWithAccess(path);
        if (others is not { Count: 0 })
        {
            if (!OnWindows) throw new HopperException($"{path} must be owned by you and private (chmod 600 {path})");
            throw new HopperException(others is null ? $"{path} must be private, and Windows does not say who can open it"
                : $"{path} must be private, but {string.Join(", ", others)} can open or change it too. Fix: {WindowsFiles.MakePrivateCommand(path, others)}");
        }
        string? text;
        try { text = FileIO.ReadString(path); }
        catch (Exception e) when (FileIO.IsFileError(e)) { throw new HopperException(e.Message); }
        var key = (text ?? "").Trim();
        return key.Length > 0 ? key : throw new HopperException($"{path} is empty");
    }

    /// <summary>Private from its first moment, then renamed into place: never open to others, not even briefly. A folder it makes is private too.</summary>
    public static void WritePrivate(byte[] data, string path)
    {
        if (OnWindows) ((WindowsFiles)Os.Files).ReplacePrivate(path, data);
        // There a secret is a plain private file.
        else Os.Files.StoreSecret(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileName(path), Encoding.UTF8.GetString(data));
    }
}

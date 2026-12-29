using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SessionHopper.Platform;

namespace SessionHopper;

public static partial class HookInstaller
{
    internal static string SettingsURL(Profile profile) => Os.Files.Resolve(Path.Combine(profile.Dir, "settings.json"));

    public static string HookCommand(string selfPath, string profile) =>
        $"{FileIO.ShellQuote(selfPath)} hook --profile {ProfileArgument(profile, FileIO.ShellQuote)}";

    public static string StatusLineCommand(string selfPath, string profile) =>
        $"{FileIO.ShellQuote(selfPath)} statusline --profile {ProfileArgument(profile, FileIO.ShellQuote)}";

    public static bool IsInstalled(Profile profile) =>
        IsOurs(FileIO.Obj(FileIO.JsonObject(FileIO.Read(SettingsURL(profile))), "statusLine"), "statusline");

    /// <summary>Anything of ours is in its settings: also the hook alone, after the user chose another status line.</summary>
    public static bool HasTraces(Profile profile)
    {
        var data = FileIO.Read(SettingsURL(profile));
        // Nobody can take them out of a broken file, and that has to be said.
        if (FileIO.JsonObject(data) is not { } settings) return data is not null && System.Text.Encoding.UTF8.GetString(data).Contains("sessionhopper", StringComparison.OrdinalIgnoreCase);
        if (IsOurs(FileIO.Obj(settings, "statusLine"), "statusline")) return true;
        var groups = FileIO.Arr(FileIO.Obj(settings, "hooks"), "StopFailure");
        WithoutOurs(groups, out var removed);
        return removed;
    }

    public static List<string> Install(Profile profile, HopperEnvironment env)
    {
        var (obj, did, path) = Load(profile, env);
        var hooks = FileIO.Obj(obj, "hooks") ?? new JsonObject();
        var groups = WithoutOurs(FileIO.Arr(hooks, "StopFailure"), out _);
        var hook = new JsonObject { ["type"] = "command", ["timeout"] = 10 };
        if (OperatingSystem.IsWindows())
        {
            hook["command"] = env.SelfPath;
            hook["args"] = new JsonArray("hook", "--profile", profile.Name);
        }
        else hook["command"] = HookCommand(env.SelfPath, profile.Name);
        groups.Add((JsonNode)new JsonObject { ["hooks"] = new JsonArray(hook) });
        hooks["StopFailure"] = groups;
        if (hooks.Parent is null) obj["hooks"] = hooks;
        did.Add("StopFailure hook set");

        var command = StatusLineCommand(env.SelfPath, profile.Name);
        if (OperatingSystem.IsWindows())
        {
            var (shell, _) = Os.Processes.UserShell("", env.Vars);
            command = WindowsStatusLineCommand(env.SelfPath, profile.Name, shell);
        }

        var existing = FileIO.Obj(obj, "statusLine");
        var destination = env.Paths.SavedStatusLine(profile.Name);
        if (!IsOurs(existing, "statusline"))
        {
            if (existing is not null)
            {
                FileIO.Write(FileIO.Sorted(existing), destination);
                did.Add("your status line is kept and still shown");
            }
            else RemoveReadableBackup(destination);
        }
        else if (StatusLineBridge.SavedStatusLine(existing, profile.Name, env.Paths) is { } previous && previous != destination)
        {
            // An open session may still use the old wrapper and its backup.
            if (FileIO.Read(previous) is { } data) FileIO.Write(data, destination);
            else RemoveReadableBackup(destination);
        }
        var ours = new JsonObject { ["type"] = "command", ["command"] = command };
        foreach (var key in new[] { "padding", "refreshInterval", "hideVimModeIndicator" })
            if (existing?.TryGetPropertyValue(key, out var value) == true) ours[key] = value?.DeepClone();
        obj["statusLine"] = ours;
        did.Add("status line set");
        Save(obj, path);
        return did;
    }

    public static List<string> Uninstall(Profile profile, HopperEnvironment env)
    {
        var (obj, did, path) = Load(profile, env);
        // A saved status line that is busy now is there in a moment: without it the user's own would not come back.
        if (StatusLineBridge.SavedStatusLine(FileIO.Obj(obj, "statusLine"), profile.Name, env.Paths) is { } saved) ReadOrStop(saved);
        did.AddRange(TakeOut(obj, profile, env.Paths, out var restored));
        Save(obj, path);
        if (restored is not null) RemoveReadableBackup(restored);
        return did;
    }

    /// <summary>The settings of <paramref name="profile"/> for another one: as they would be without us.</summary>
    internal static byte[] WithoutOurs(byte[] settings, Profile profile, StatePaths? paths)
    {
        if (FileIO.JsonObject(settings) is not { } obj || TakeOut(obj, profile, paths, out _).Count == 0) return settings;
        return System.Text.Encoding.UTF8.GetBytes(Text(obj));
    }

    private static JsonObject? ReadBackup(string path) => FileIO.JsonObject(FileIO.Try(() => FileIO.Read(path)));

    private static void RemoveReadableBackup(string path)
    {
        if (ReadBackup(path) is not null) FileIO.Remove(path);
    }

    private static List<string> TakeOut(JsonObject obj, Profile profile, StatePaths? paths, out string? restored)
    {
        restored = null;
        var did = new List<string>();
        if (FileIO.Obj(obj, "hooks") is { } hooks)
        {
            var groups = WithoutOurs(FileIO.Arr(hooks, "StopFailure"), out var removed);
            if (removed)
            {
                if (groups.Count == 0) hooks.Remove("StopFailure");
                else hooks["StopFailure"] = groups;
                if (hooks.Count == 0) obj.Remove("hooks");
                did.Add("StopFailure hook removed");
            }
        }
        var statusLine = FileIO.Obj(obj, "statusLine");
        if (IsOurs(statusLine, "statusline"))
        {
            var path = paths is { } p ? StatusLineBridge.SavedStatusLine(statusLine, profile.Name, p) : null;
            var saved = path is null ? null : ReadBackup(path);
            if (saved is null) obj.Remove("statusLine");
            else
            {
                obj["statusLine"] = saved;
                restored = path;
            }
            did.Add(saved is null ? "status line removed" : "your status line restored");
        }
        return did;
    }

    private static (JsonObject Object, List<string> Lines, string Path) Load(Profile profile, HopperEnvironment env)
    {
        if (!FileIO.Exists(profile.Dir)) throw new HopperException($"profile dir {profile.Dir} does not exist");
        var path = SettingsURL(profile);
        if (ReadOrStop(path) is not { Length: > 0 } data) return (new(), [], path);
        var obj = FileIO.JsonObject(data) ?? throw new HopperException($"{path} is not a JSON object; fix it first, nothing was changed");
        var backup = BackupSettings(data, profile, env.Paths.BackupsDir);
        return (obj, [$"backup: {env.Tilde(backup)}"], path);
    }

    private static byte[]? ReadOrStop(string path)
    {
        try { return FileIO.Read(path); }
        catch (Exception e) when (FileIO.IsFileError(e)) { throw new HopperException($"{path} cannot be read; nothing was changed"); }
    }

    private static void Save(JsonObject obj, string path) => WriteSettings(obj, path);

    private static JsonArray WithoutOurs(JsonArray? value, out bool removed)
    {
        removed = false;
        if (value is null) return new();
        var groups = (JsonArray)value.DeepClone();
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (FileIO.Arr(groups[i] as JsonObject, "hooks") is not { } hooks) continue;
            var count = hooks.Count;
            for (var j = count - 1; j >= 0; j--)
                if (IsOurs(hooks[j] as JsonObject, "hook")) hooks.RemoveAt(j);
            if (hooks.Count == count) continue;
            removed = true;
            if (hooks.Count == 0) groups.RemoveAt(i);
        }
        return groups;
    }

    internal static bool IsOurs(JsonObject? value, string kind) => OurCommand(value)?.Kind == kind;

    internal static (string Kind, string? Profile)? OurCommand(JsonObject? value)
    {
        if (FileIO.Str(value, "command") is not { } command) return null;
        if (value!.ContainsKey("args"))
        {
            if (FileIO.Arr(value, "args") is not { } args || !IsOurExecutable(command, literal: true)) return null;
            var words = args.Select(n => n is JsonValue v && v.TryGetValue<string>(out var word) ? word : null).ToArray();
            return words switch
            {
                ["hook" or "statusline"] => (words[0]!, null),
                ["hook", "--guard-wait"] => ("hook", null),
                ["hook" or "statusline", "--profile", { Length: > 0 } profile] => (words[0]!, profile),
                _ => null,
            };
        }
        return OurCommand(command);
    }

    internal static (string Kind, string? Profile)? OurCommand(string? command)
    {
        if (command is null || Ours().Match(command) is not { Success: true } match) return null;
        var powershell = match.Groups["ps"].Success;
        var executable = Unquote(match.Groups[powershell ? "ps" : "exe"].Value, powershell);
        var kind = match.Groups["kind"].Value;
        if (!IsOurExecutable(executable, literal: false) || (match.Groups["wait"].Success && kind != "hook")) return null;
        var profile = match.Groups["profile"];
        return (kind, profile.Success ? Unquote(profile.Value, powershell) : null);
    }

    private static string Unquote(string word, bool powershell) => word[0] switch
    {
        '\'' => word[1..^1].Replace(powershell ? "''" : "'\\''", "'", StringComparison.Ordinal),
        '"' => word[1..^1],
        _ => word,
    };

    private static bool IsOurExecutable(string path, bool literal)
    {
        var normalized = path.Replace('\\', '/');
        var name = Path.GetFileName(normalized);
        // The program-and-args form takes a literal path. Paths with spaces are emitted as absolute paths.
        if (literal && (path != path.Trim() || (path.Contains(' ') && !normalized.StartsWith('/')
            && !(normalized.Length > 2 && char.IsAsciiLetter(normalized[0]) && normalized[1..3] == ":/")))) return false;
        if (name.Equals("sessionhopper", StringComparison.OrdinalIgnoreCase)
            || name.Equals("sessionhopper.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("sessionhopper-shim", StringComparison.OrdinalIgnoreCase)
            || name.Equals("sessionhopper-shim.exe", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Path.IsPathFullyQualified(path)) return false;
        try { return Path.GetFileName(HopperEnvironment.RealSelf(path)) == "sessionhopper"; }
        catch (Exception e) when (FileIO.IsFileError(e) || e is ArgumentException or NotSupportedException) { return false; }
    }

    private const string PosixQuoted = """'(?:[^'\r\n]|'\\'')*'""";
    private const string PowerShellQuoted = """'(?:[^'\r\n]|'')*'""";
    private const string DoubleQuoted = """"
        "[^"\r\n$`]*"
        """";
    private const string BarePath = """[^\s'";&|<>$`#]+""";
    private const string BareProfile = """[^\s'";&|<>$`\\#]+""";

    // A single invocation, including legacy POSIX and PowerShell status-line commands.
    [GeneratedRegex("""\A[ \t]*(?:&[ \t]+(?<ps>""" + PowerShellQuoted + """)|(?<exe>"""
        + PosixQuoted + "|" + DoubleQuoted + "|" + BarePath + """))[ \t]+(?<kind>hook|statusline)"""
        + """(?:[ \t]+(?:(?<wait>--guard-wait)|--profile[ \t]+(?<profile>(?(ps)"""
        + PowerShellQuoted + "|" + PosixQuoted + ")|" + DoubleQuoted + "|" + BareProfile + """)))?[ \t]*\z""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Ours();

    internal static string WindowsStatusLineCommand(string selfPath, string profile, string shell)
    {
        var name = Path.GetFileNameWithoutExtension(shell.Replace('\\', '/'));
        if (name.Equals("bash", StringComparison.OrdinalIgnoreCase))
            return StatusLineCommand(selfPath.Replace('\\', '/'), profile);
        static string Quote(string text) => $"'{text.Replace("'", "''")}'";
        return $"& {Quote(selfPath)} statusline --profile {ProfileArgument(profile, Quote)}";
    }

    internal static void WriteSettings(JsonObject obj, string path) => FileIO.Write(Text(obj), path);

    private static string Text(JsonObject obj) => JsonNode.Parse(FileIO.Sorted(obj))!.ToJsonString(CoreJson.Pretty.Options) + "\n";

    internal static string BackupSettings(byte[] data, Profile profile, string dir)
    {
        // Concurrent edits in the same second must keep both snapshots.
        var name = FormattableString.Invariant($"{profile.Name}-settings-{(long)FileIO.Now()}-{Guid.NewGuid():N}.json");
        var path = Path.Combine(dir, name);
        FileIO.Write(data, path);
        return path;
    }

    private static string ProfileArgument(string profile, Func<string, string> quote) =>
        profile.Length > 0 && profile.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') ? profile : quote(profile);
}

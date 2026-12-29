using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SessionHopper.Platform;

namespace SessionHopper;

/// <summary>The portable profile list. Only fields named in this schema can leave the config.</summary>
public sealed class ProfileFile
{
    public const string Filename = "AgentsSessionHopper profiles.json";
    private const string App = "AgentsSessionHopper";
    private const int MaxBytes = 1_048_576;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal sealed record Entry(
        [property: JsonRequired] string Name, string? Folder, string? Label, long? Priority,
        double? SuggestThreshold, double? HardThreshold, double? WeeklyBlockThreshold, bool? ExtraUsage, long? ExtraPriority)
    {
        internal string Text() => Object(2,
            ("name", Quote(Name)), ("folder", Quote(Folder)), ("label", Quote(Label)),
            ("priority", Integer(Priority)), ("suggestThreshold", Number(SuggestThreshold)), ("hardThreshold", Number(HardThreshold)),
            ("weeklyBlockThreshold", Number(WeeklyBlockThreshold)), ("extraUsage", Boolean(ExtraUsage)), ("extraPriority", Integer(ExtraPriority)));
    }

    internal sealed record Settings(
        double? SuggestThreshold, double? HardThreshold, double? WeeklyBlockThreshold, bool? AutoMove,
        bool? MoveNowAtHard, bool? WaitForReset, bool? IdleGuard, double? GuardIdleMinutes,
        Dictionary<string, string>? AlertStyles, Dictionary<string, Dictionary<string, bool>>? Popups)
    {
        internal string Text() => Object(1,
            ("suggestThreshold", Number(SuggestThreshold)), ("hardThreshold", Number(HardThreshold)),
            ("weeklyBlockThreshold", Number(WeeklyBlockThreshold)), ("autoMove", Boolean(AutoMove)),
            ("moveNowAtHard", Boolean(MoveNowAtHard)), ("waitForReset", Boolean(WaitForReset)),
            ("idleGuard", Boolean(IdleGuard)), ("guardIdleMinutes", Number(GuardIdleMinutes)),
            ("alertStyles", Dictionary(AlertStyles, 2, Quote)),
            ("popups", Dictionary(Popups, 2, rules => Dictionary(rules, 3, show => Boolean(show)))));
    }

    internal sealed record Payload([property: JsonRequired] List<Entry> Profiles, Settings? Settings);

    private ProfileFile(Payload body) => Body = body;
    internal Payload Body { get; }
    public bool HasPaidUse => Body.Profiles.Any(p => p.ExtraUsage == true);

    public sealed record Exported(byte[] Data, IReadOnlyList<string> Included, IReadOnlyList<string> Omitted)
    {
        public void Write(string path, bool force = false)
        {
            try
            {
                path = Path.GetFullPath(path);
                if (!Directory.Exists(Path.GetDirectoryName(path))) throw new IOException();
                if (force) { FileIO.Write(Data, path); return; }
                if (Os.Files.WriteExclusive(path, Data)) return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { throw new HopperException("The profile file could not be written."); }
            throw new HopperException("The file already exists. Choose another file or use --force.");
        }
    }

    public static Exported Export(HopperEnvironment env) => Export(ProfileImport.SnapshotOf(env.Paths).Config, env.Home);

    public static Exported Export(HopperConfig config, string home)
    {
        var included = new List<string> { "Profile names are written as shown." };
        var omitted = new List<string>
        {
            "Sign-ins, API keys and API-key profiles, ntfy, on-switch and on-wake commands, session rules and prompt, warm-up, app-wide paid-use rules, pauses, shared MCP logins and plugins, and history."
        };
        var entries = new List<Entry>();
        foreach (var p in config.Profiles.Where(p => !p.IsGateway))
        {
            if (!ValidName(p.Name))
            {
                omitted.Add("A profile was left out because its name cannot be used on both systems.");
                continue;
            }
            var folder = PortableFolder(Profiles.EffectiveDirectory(p, home), config, home);
            included.Add($"{p.Name} ({folder ?? ".claude-" + p.Name})");
            if (folder is null) omitted.Add($"'{p.Name}' gets the usual folder on the other computer.");
            var label = p.Label is { } value && SafeText(value) ? value : null;
            if (p.Label is not null && label is null) omitted.Add($"The label for '{p.Name}' was left out because it is not safe to share.");
            entries.Add(new(p.Name, folder, label, p.Priority, Rounded(p.SuggestThreshold), Rounded(p.HardThreshold),
                Rounded(p.WeeklyBlockThreshold), (p.ExtraUsage ?? !config.ParkBeforePaid) ? true : null, p.ExtraPriority));
        }
        var names = entries.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var styles = config.AlertStyles.Where(p => KnownKind(p.Key) && new AlertStyleJson().Parse(p.Value) is not null)
            .ToDictionary(StringComparer.Ordinal);
        var popups = new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
        foreach (var (name, rules) in config.Alerts.Rules)
        {
            if (name != "*" && !names.Contains(name)) continue;
            var switches = rules.Where(p => KnownKind(p.Key) && p.Value.Mac.HasValue)
                .ToDictionary(p => p.Key, p => p.Value.Mac!.Value, StringComparer.Ordinal);
            if (switches.Count > 0) popups[name] = switches;
        }
        var file = new ProfileFile(new(entries, new(Rounded(config.SuggestThreshold), Rounded(config.HardThreshold),
            Rounded(config.WeeklyBlockThreshold), config.AutoMove, config.MoveNowAtHard, config.WaitForReset, config.IdleGuard,
            Rounded(config.GuardIdleMinutes), styles.Count == 0 ? null : styles, popups.Count == 0 ? null : popups)));
        file.Validate();
        included.Add("Profile settings, thresholds, automatic moves, idle guard and pop-up settings.");
        if (file.HasPaidUse) included.Add("Permission for paid extra usage is in the file. It is off on import unless you allow it.");
        return new(Encoding.UTF8.GetBytes(file.Text()), included, omitted);
    }

    private const string Unreadable = "The profile file could not be read or is larger than 1 MB.";
    private const string Foreign = "This is not an AgentsSessionHopper profile file.";
    private const string Changed = "The profile file was changed or damaged after the export. Export it again.";

    public static ProfileFile Read(string path)
    {
        byte[] data;
        try { data = Os.Files.ReadBounded(path, MaxBytes); }
        catch (Exception e) when (FileIO.IsFileError(e) || e is ArgumentException or NotSupportedException)
        { throw new HopperException(Unreadable); }
        return Read(data);
    }

    public static ProfileFile Read(byte[] data)
    {
        if (data.Length > MaxBytes) throw new HopperException(Unreadable);
        string input;
        JsonDocument document;
        try
        {
            input = Utf8.GetString(data);
            document = JsonDocument.Parse(data.AsMemory(input.StartsWith('\uFEFF') ? 3 : 0), new() { AllowTrailingCommas = true });
        }
        catch (Exception e) when (HopperConfig.IsUndecodable(e)) { throw new HopperException(Foreign); }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new HopperException(Foreign);
            // Codable sees the first occurrence; the canonical comparison later refuses duplicate keys.
            var app = root.EnumerateObject().FirstOrDefault(p => p.NameEquals("app")).Value;
            string? name;
            try { name = app.ValueKind == JsonValueKind.String ? app.GetString() : null; }
            catch (InvalidOperationException) { throw new HopperException(Foreign); }
            if (name is "AgentsMonitor" or "Agents Monitor")
                throw new HopperException("This is an Agents Monitor account file. Import it in Agents Monitor.");
            if (name != App) throw new HopperException(Foreign);
            var field = root.EnumerateObject().FirstOrDefault(p => p.NameEquals("format")).Value;
            var format = field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out var n) ? n : 0;
            if (format != 1)
                throw new HopperException(format > 1 && double.IsFinite(format)
                    ? "This profile file was made by a newer version. Update this app first."
                    : "This profile file format is not supported.");

            ProfileFile file;
            try
            {
                var body = root.Deserialize(CoreJson.Compact.Payload);
                if (body?.Profiles is null || body.Profiles.Any(p => p is null || p.Name is null)
                    || body.Settings?.Popups?.Values.Any(rules => rules is null) == true)
                    throw new JsonException();
                file = new ProfileFile(body);
                if (file.Text() != input.Replace("\r\n", "\n", StringComparison.Ordinal)) throw new JsonException();
            }
            catch (Exception e) when (HopperConfig.IsUndecodable(e)) { throw new HopperException(Changed); }
            file.Validate();
            return file;
        }
    }

    internal static string Fold(string text) => string.Concat(text.Select(c => char.IsAsciiLetterUpper(c) ? (char)(c + 32) : c));

    internal static bool ValidName(string name)
    {
        if (name.Length is 0 or > 32 || !Word(name[0]) || !name.All(c => Word(c) || c == '-')) return false;
        var lower = Fold(name);
        return lower is not ("con" or "prn" or "aux" or "nul") &&
            !(lower.Length == 4 && lower[..3] is "com" or "lpt" && char.IsAsciiDigit(lower[3]));
    }

    internal static bool ValidFolder(string folder)
    {
        var lower = Fold(folder);
        if (!lower.StartsWith(".claude", StringComparison.Ordinal) || lower == ".claude-mcp-store") return false;
        var suffix = lower[7..];
        if (suffix.All(char.IsAsciiDigit)) return suffix.Length < 32;
        if (suffix.Length is < 2 or > 65 || suffix[0] != '-') return false;
        var tail = suffix[1..];
        return tail[^1] != '.' && !tail.Contains("..", StringComparison.Ordinal) &&
            tail.All(c => Word(c) || c is '-' or '.') && !HasKeyPrefix(tail) &&
            !tail.Split('-', '.', '_').Any(part => part.Length >= 32);
    }

    private static bool Word(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    // The key prefix and its boundary are ASCII, so neither can occur inside a surrogate pair.
    private static bool HasKeyPrefix(string folded)
    {
        for (var i = 0; i <= folded.Length - 3; i++)
            if ((i == 0 || !char.IsAsciiLetterOrDigit(folded[i - 1])) && folded.AsSpan(i, 3).SequenceEqual("sk-")) return true;
        return false;
    }

    private static bool SafeText(string text)
    {
        var runes = text.EnumerateRunes();
        if (runes.Count() is < 1 or > 64 || runes.Any(c => c.Value is '@' or '/' or '\\' or
                0x061C or 0x200E or 0x200F or (>= 0x2028 and <= 0x202E) or (>= 0x2066 and <= 0x2069) ||
                Rune.GetUnicodeCategory(c) == UnicodeCategory.Control) || HasKeyPrefix(Fold(text))) return false;
        var word = 0;
        foreach (var rune in runes)
        {
            // Foundation also treats zero-width space as whitespace.
            word = Rune.IsWhiteSpace(rune) || rune.Value == 0x200B ? 0 : word + 1;
            if (word >= 32) return false;
        }
        return true;
    }

    private static string? PortableFolder(string path, HopperConfig config, string home)
    {
        if (!Path.IsPathFullyQualified(path)) return null;
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var name = Path.GetFileName(dir);
        return ProfileImport.SamePathSpelling(Path.GetDirectoryName(dir), Path.TrimEndingDirectorySeparator(Path.GetFullPath(home)))
            && ValidFolder(name) && FileIO.Try<FileKind?>(() => Os.Files.Kind(dir)) is not (null or FileKind.Link)
            && !ProfileImport.IsStore(dir, config, home) ? name : null;
    }

    private static bool KnownKind(string name) => new AlertKindJson().Parse(name) is not null;

    private void Validate()
    {
        var (profiles, settings) = Body;
        var names = profiles.Select(p => Fold(p.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var p in profiles)
        {
            if (!ValidName(p.Name)) throw new HopperException("The profile file has an invalid profile name.");
            if (p.Folder is { } folder && !ValidFolder(folder)) throw new HopperException("The profile file has an invalid profile folder.");
            if (p.Label is { } label && !SafeText(label)) throw new HopperException("The profile file has an unsafe label.");
            if (p.Priority is < int.MinValue or > int.MaxValue || p.ExtraPriority is < 1 or > 10 || p.ExtraUsage == false ||
                !Percentages(p.SuggestThreshold, p.HardThreshold, p.WeeklyBlockThreshold) ||
                !Percentages(p.SuggestThreshold ?? settings?.SuggestThreshold, p.HardThreshold ?? settings?.HardThreshold, null))
                throw new HopperException("The profile file has invalid profile settings.");
        }
        if (settings is { } s)
        {
            if (!Percentages(s.SuggestThreshold, s.HardThreshold, s.WeeklyBlockThreshold) ||
                s.GuardIdleMinutes is < HopperConfig.MinGuardIdleMinutes or > HopperConfig.MaxGuardIdleMinutes ||
                s.AlertStyles?.Any(p => !KnownKind(p.Key) || new AlertStyleJson().Parse(p.Value) is null) == true ||
                s.Popups?.Any(p => (p.Key != "*" && !names.Contains(Fold(p.Key))) || !p.Value.Keys.All(KnownKind)) == true)
                throw new HopperException("The profile file has invalid app settings.");
            if (s.Popups is { } popups && popups.Keys.Select(Fold).Distinct(StringComparer.Ordinal).Count() != popups.Count)
                throw new HopperException("The profile file has duplicate pop-up settings.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in profiles)
        {
            var name = Fold(p.Name);
            if (!seen.Add(name)) throw new HopperException("The profile file has duplicate profile names.");
            if (p.Folder is { } folder && !folders.Add(Fold(folder))) throw new HopperException("The profile file has duplicate profile folders.");
            if (p.Label is { } text && Fold(text) is var label && (!labels.Add(label) || (label != name && names.Contains(label))))
                throw new HopperException("The profile file has a label already used by another profile.");
        }
        if (profiles.Count > 20) throw new HopperException("The profile file has more than 20 profiles.");
    }

    private static bool Percentages(double? suggest, double? hard, double? weekly) =>
        new[] { suggest, hard, weekly }.All(n => n is null or (> 0 and <= 100)) && !(suggest >= hard);

    // Reprinting checks every byte, including duplicate keys, extra fields, and the checksum.
    internal string Text()
    {
        var entries = Body.Profiles.Count == 0 ? "[]" : "[\n" + string.Join(",\n", Body.Profiles.Select(p => "    " + p.Text())) + "\n  ]";
        string WithCheck(string value) => Object(0, ("app", Quote(App)), ("format", "1"), ("check", Quote(value)),
            ("profiles", entries), ("settings", Body.Settings?.Text())) + "\n";
        return WithCheck(Checksum(WithCheck("")));
    }

    internal static string Checksum(string text) => Checksum(Encoding.UTF8.GetBytes(text));

    internal static string Checksum(ReadOnlySpan<byte> bytes)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in bytes) hash = unchecked((hash ^ b) * 1099511628211UL);
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static string Object(int depth, params (string Key, string? Value)[] fields)
    {
        var indent = new string(' ', 2 * depth);
        var lines = fields.Where(p => p.Value is not null).Select(p => indent + "  " + Quote(p.Key) + ": " + p.Value).ToArray();
        return lines.Length == 0 ? "{}" : "{\n" + string.Join(",\n", lines) + "\n" + indent + "}";
    }

    private static string? Dictionary<T>(Dictionary<string, T>? values, int depth, Func<T, string?> text) =>
        values is null ? null : Object(depth, [.. values.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, text(p.Value)))]);

    private static string? Quote(string? value)
    {
        if (value is null) return null;
        var result = new StringBuilder().Append('"');
        foreach (var unit in value)
            result.Append(unit switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                >= ' ' and <= '~' => unit.ToString(),
                _ => "\\u" + ((int)unit).ToString("x4", CultureInfo.InvariantCulture)
            });
        return result.Append('"').ToString();
    }

    private static string? Integer(long? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? Boolean(bool? value) => value is null ? null : value.Value ? "true" : "false";

    internal static string Number(double value)
    {
        var culture = CultureInfo.InvariantCulture;
        // Foundation formats the shortest decimal representation, rounding ties to even.
        if (decimal.TryParse(value.ToString("R", culture), NumberStyles.Float, culture, out var n))
            return Math.Round(n, 2, MidpointRounding.ToEven).ToString("0.##", culture);
        return value.ToString("F2", culture).TrimEnd('0').TrimEnd('.');
    }

    private static string? Number(double? value) => value is { } n ? Number(n) : null;
    private static double? Rounded(double? value) => value is { } n ? double.Parse(Number(n), CultureInfo.InvariantCulture) : null;
}

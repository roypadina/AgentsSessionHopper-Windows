using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SessionHopper.Platform;

namespace SessionHopper.Tests;

public sealed class ProfileFileTests : IDisposable
{
    private readonly ProfileFileWorld world = new();

    public static IEnumerable<object[]> Cases => VectorTests.Read("profile_file").Where(group => group.Key != "settings").SelectMany(group => group.Value!.AsArray()
        .Select(entry => new object[] { group.Key, entry!["name"]!.GetValue<string>() }));

    [Theory]
    [MemberData(nameof(Cases))]
    public void ProfileFileMatchesSwift(string group, string name)
    {
        var entry = VectorTests.Read("profile_file")[group]!.AsArray().Select(item => item!.AsObject())
            .Single(item => item["name"]!.GetValue<string>() == name);
        if (group == "export")
        {
            world.StoreVectorConfig(entry["config"]!);
            var exported = ProfileFile.Export(world.Env);
            Assert.Equal(Encoding.UTF8.GetBytes(entry["out"]!.GetValue<string>()), exported.Data);
            Assert.Equal(Strings(entry["included"]), exported.Included);
            Assert.Equal(Strings(entry["omitted"]), exported.Omitted);
            Assert.Equal(exported.Data, Encoding.UTF8.GetBytes(ProfileFile.Read(exported.Data).Text()));
            return;
        }
        var file = entry["file"];
        var input = file is JsonObject repeat
            ? string.Concat(Enumerable.Repeat(repeat["repeat"]!.GetValue<string>(), repeat["times"]!.GetValue<int>()))
            : file!.GetValue<string>();
        var data = Encoding.UTF8.GetBytes(input);
        if (group == "read")
        {
            if (entry["refused"] is { } refusal)
                Assert.Equal(refusal.GetValue<string>(), Assert.Throws<HopperException>(() => ProfileFile.Read(data)).Message);
            else Assert.Equal(input.Replace("\r\n", "\n"), ProfileFile.Read(data).Text());
            return;
        }

        Assert.Equal("plan", group);
        world.StoreVectorConfig(entry["config"]!);
        var facts = entry["home_facts"]!;
        var places = facts["places"]!.AsObject().ToDictionary(p => p.Key, p => new ProfileImport.Facts.Place(
            Enum.Parse<ProfileImport.Facts.Folder>(p.Value!["folder"]!.GetValue<string>(), ignoreCase: true),
            p.Value["spelling"]?.GetValue<string>(), p.Value["owner"]?.GetValue<string>()), StringComparer.Ordinal);
        var keys = facts["storedKeys"]!.AsObject().ToDictionary(p => p.Key,
            p => Enum.Parse<Gateway.StoredKey>(p.Value!.GetValue<string>(), ignoreCase: true), StringComparer.Ordinal);
        var choices = entry["choices"]!;
        var plan = world.Plan(ProfileFile.Read(data), new(choices["settings"]!.GetValue<bool>(), choices["allowPaid"]!.GetValue<bool>()), new(places, keys));
        var expected = entry["out"]!;
        Assert.Equal(entry["has_paid_use"]!.GetValue<bool>(), plan.HasPaidUse);
        Assert.Equal(Strings(expected["adds"]).Select(LocalPath), plan.Adds);
        Assert.Equal(Strings(expected["changes"]), plan.Changes);
        Assert.Equal(Strings(expected["left_out"]).Select(LocalPath), plan.LeftOut);
        Assert.Equal(Strings(expected["stays"]), plan.Stays);
    }

    private static IEnumerable<string> Strings(JsonNode? node) => node!.AsArray().Select(s => s!.GetValue<string>());
    private static string LocalPath(string sentence) => sentence.Replace("~/", "~" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    [Fact]
    public void CanonicalBytesAndRefusalOrder()
    {
        Assert.Equal("a430d84680aabd0b", ProfileFile.Checksum("hello"));
        var text = ProfileFileWorld.Text("""{ "name": "work", "label": "Plan \"A\" \ud83d\ude80" }""");
        Assert.Equal(text, ProfileFile.Read(Encoding.UTF8.GetBytes(text)).Text());
        Assert.Equal(text, ProfileFile.Read(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"))).Text());
        foreach (var changed in new[] { "\uFEFF" + text, text + "\n" })
            Assert.Throws<HopperException>(() => ProfileFile.Read(Encoding.UTF8.GetBytes(changed)));
        Assert.Equal("82.12", ProfileFile.Number(82.125));
        Assert.Equal("82.14", ProfileFile.Number(82.145));
        Assert.Equal("1.02", ProfileFile.Number(1.015));
        var original = world.At("original.json");
        File.WriteAllText(original, text);
        var link = world.At("link.json");
        File.CreateSymbolicLink(link, original);
        Assert.Equal(text, ProfileFile.Read(link).Text());
        var large = world.At("large");
        File.WriteAllBytes(large, new byte[1_048_577]);
        foreach (var path in new[] { large, world.At("absent"), world.Env.Home })
            Assert.Equal("The profile file could not be read or is larger than 1 MB.",
                Assert.Throws<HopperException>(() => ProfileFile.Read(path)).Message);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void CanonicalFixtureAcceptsEitherPrettyPrinterNewline(string newline)
    {
        var text = ProfileFileWorld.Text(["""{"name":"work","folder":".claude-work"}"""], null, newline);
        Assert.DoesNotContain('\r', text);
        Assert.Equal(text, ProfileFile.Read(Encoding.UTF8.GetBytes(text)).Text());
    }

    [Fact]
    public void ExportOnlyNamesFieldsItCanShare()
    {
        var warmup = new WarmupSettings { Mode = "smart", Time = "09:00", ScheduledTime = "10:00", Delivery = "local", CloudJobId = "made-up job" };
        var config = new HopperConfig
        {
            Profiles = [new("work", world.At("elsewhere"), true, kind: "claude", keyFile: "key",
                models: new() { ["opus"] = "model" }, baseURL: "https://example.test", resets: "monthly", label: "label") { Warmup = warmup }],
            ContinuePrompt = "prompt", OnSwitch = "command", OnWake = "command", SessionRules = "rule", McpStore = "store",
            Warmup = warmup, AlertStyles = new() { ["switch"] = "capsule" },
            Alerts = new()
            {
                NtfyServer = "server", NtfyTopic = "topic", NtfyTokenServer = "token server",
                Rules = new() { ["work"] = new() { ["paid"] = new(mac: true, ntfy: true, activeOnly: false) } }
            }
        };

        var samples = new List<string>();
        string Marker()
        {
            var sample = $"private-Sk-example-{samples.Count}@example.test";
            samples.Add(sample);
            return sample;
        }

        JsonNode? Poison(JsonNode? node) => node switch
        {
            JsonObject obj => new JsonObject(obj.Select(p => KeyValuePair.Create(p.Key, Poison(p.Value)))),
            JsonArray arr => new JsonArray([.. arr.Select(Poison)]),
            JsonValue value when value.GetValueKind() == JsonValueKind.String => JsonValue.Create(Marker()),
            _ => node?.DeepClone()
        };

        var altered = Poison(JsonNode.Parse(FileIO.Encoded(config)))!.AsObject();
        var profile = altered["profiles"]![0]!;
        profile["name"] = "work";
        profile["models"] = new JsonObject { [Marker()] = Marker() };
        altered["alertStyles"] = new JsonObject { [Marker()] = "capsule", ["switch"] = Marker() };
        altered["alerts"]!["rules"] = new JsonObject
        {
            [Marker()] = new JsonObject { ["paid"] = new JsonObject { ["mac"] = true } },
            ["work"] = new JsonObject { [Marker()] = new JsonObject { ["mac"] = true } }
        };
        config = HopperConfig.Decode(Encoding.UTF8.GetBytes(altered.ToJsonString()));
        config.Profiles.Add(new("api", world.Env.Home, false, kind: Gateway.Anthropic, keyFile: Marker()));
        var exported = ProfileFile.Export(config, world.Env.Home);
        var text = Encoding.UTF8.GetString(exported.Data);
        Assert.All(samples, sample => Assert.DoesNotContain(sample, text));
        foreach (var field in new[] { "folder", "label", "keyFile", "ntfy", "kind", "resets", "warmup", "alertStyles", "popups", "api" })
            Assert.DoesNotContain($"\"{field}\"", text);
        Assert.Equal(["work"], ProfileFile.Read(exported.Data).Body.Profiles.Select(p => p.Name));
        Assert.Contains(exported.Omitted, line => line.Contains("usual folder"));
        Assert.Contains(exported.Omitted, line => line.Contains("label for 'work'"));
    }

    public void Dispose() => world.Dispose();
}

internal sealed class ProfileFileWorld : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("hopper-profile-file-").FullName;
    internal HopperEnvironment Env { get; }
    internal StatePaths Paths => Env.Paths;

    internal ProfileFileWorld()
    {
        Env = new(At("home"), At("state"), At("sessionhopper"), claudeBin: At("no-claude")) { Vars = new() };
        Directory.CreateDirectory(Env.Home);
    }

    internal string At(params string[] parts) => Path.Combine([root, .. parts]);
    internal string Home(params string[] parts) => Path.Combine([Env.Home, .. parts]);
    internal void Store(HopperConfig config) => config.Save(Paths);

    internal void StoreVectorConfig(JsonNode config)
    {
        var copy = config.DeepClone();
        foreach (var profile in copy["profiles"]!.AsArray())
            if (profile!["dir"]!.GetValue<string>() is var dir && dir.StartsWith("@ROOT@/", StringComparison.Ordinal))
                profile["dir"] = At(dir[7..].Split('/'));
        FileIO.Write(copy.ToJsonString(), Paths.Config);
    }

    internal ProfileImport.Plan Plan(ProfileFile file, ProfileImport.Choices? choices = null, ProfileImport.Facts? facts = null,
        ProfileImport.KeyCheck? key = null)
    {
        var source = ProfileImport.SnapshotOf(Paths);
        return ProfileImport.MakePlan(file, source, facts ?? ProfileImport.FactsFor(file, source, Env, key), Env, choices);
    }

    internal ProfileImport.Plan Plan(string[] entries, string? settings = null, ProfileImport.Choices? choices = null, ProfileImport.KeyCheck? key = null) =>
        Plan(ProfileFile.Read(Encoding.UTF8.GetBytes(Text(entries, settings))), choices, key: key);

    internal static string Text(string entry) => Text([entry], null);

    internal static string Text(string[] entries, string? settings, string? newline = null)
    {
        var body = new JsonObject { ["profiles"] = new JsonArray([.. entries.Select(entry => JsonNode.Parse(entry))]) };
        if (settings is not null) body["settings"] = JsonNode.Parse(settings);
        // Construct inputs independently of export, including partial settings.
        var options = newline is null ? CoreJson.Pretty.Options : new JsonSerializerOptions(CoreJson.Pretty.Options) { NewLine = newline };
        var json = JsonSerializer.Serialize(body, options).ReplaceLineEndings("\n");
        var bare = "{\n  \"app\": \"AgentsSessionHopper\",\n  \"format\": 1,\n  \"check\": \"\",\n" + json[2..] + "\n";
        bare = System.Text.RegularExpressions.Regex.Replace(bare, @"\\u[0-9A-Fa-f]{4}", match => match.Value.ToLowerInvariant());
        return bare.Replace("\"check\": \"\"", $"\"check\": \"{ProfileFile.Checksum(bare)}\"");
    }

    public void Dispose() => TestFolders.Remove(root);
}

namespace SessionHopper.Cli;

internal sealed partial class CommandLine
{
    /// <summary><c>mcp share on|off &lt;profile...&gt;</c>, <c>mcp status</c>, <c>mcp store &lt;dir&gt;|default</c>, <c>mcp restore</c>, <c>mcp clear</c>.</summary>
    private int McpCommand(List<string> a)
    {
        const string usage = "usage: sessionhopper mcp [status|share on|off <profile...>|store <dir>|default|restore|clear]";
        // A broken file throws here: which store is meant is not known then.
        var config = HopperConfig.Load(env.Paths);
        var store = McpShare.Store(config, env.Home);
        switch (a)
        {
            case ["share", "on" or "off", _, ..]:
                foreach (var name in a.Skip(2))
                {
                    if (config.Profile(name) is not { } profile) return Die($"No profile named {name}. See: sessionhopper profiles list");
                    if (profile.IsGateway) return Die($"{name} runs on an API key; only Claude profiles use MCP logins");
                    profile.McpShare = a[1] == "on" ? true : null;
                }
                config.Save(env.Paths);
                break;
            case ["share", ..]:
                return Die("usage: sessionhopper mcp share on|off <profile...>");
            case ["store", var dir]:
                config.McpStore = dir == "default" ? null : dir.StartsWith('~') ? dir : Path.GetFullPath(dir);
                var next = McpShare.Store(config, env.Home);
                if (!HopperEnvironment.VariableComparer.Equals(next, store))
                {
                    if (McpShare.StoreRefusal(next, config, env) is { } refusal) return Die(refusal);
                    // The old store takes its backup first.
                    if (config.Profiles.Exists(p => p.McpShare == true)) FileIO.Try(() => McpShare.Guard(store, config, env));
                }
                if (config.McpStore is not null) config.McpStore = next;
                config.Save(env.Paths);
                break;
            case ["store", ..]:
                return Die("usage: sessionhopper mcp store <dir>|default");
            case ["restore"]:
                Out("Restored MCP logins for " + string.Join(", ", McpShare.Restore(store, config, env)));
                return 0;
            case ["clear"]:
                McpShare.Clear(store, config, env);
                Out("Cleared the shared MCP store and its backup on this computer. Open sessions may keep their logins until they restart.");
                return 0;
            case [] or ["status", ..]:
                break;
            default:
                return Die(usage);
        }
        McpShare.StatusLines(config, env, showStore: true).ForEach(Out);
        return 0;
    }
}

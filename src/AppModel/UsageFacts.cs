namespace SessionHopper.App;

/// <summary>Only known choices, switches and buckets go to the relay.</summary>
internal static class UsageFacts
{
    internal const string Never = "Never profile names, folders, keys, prompts or ntfy topics.";

    internal static IReadOnlyDictionary<string, string> Settings(AppModel app) =>
        Settings(app.Config, app.Settings, app.HoldAll, app.Outside.SignInStart, app.Outside.Now);

    internal static IReadOnlyDictionary<string, string> Settings(HopperConfig c, AppSettings a, bool holdAll, SignInStart signIn, double now)
    {
        var plans = c.Profiles.Count(p => !p.IsGateway);
        var w = c.Warmup;
        var rules = c.Alerts.Rules.Values.SelectMany(r => r.Values).ToList();
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["planProfiles"] = Bucket(plans),
            ["keyProfiles"] = Bucket(c.Profiles.Count - plans),
            ["autoMove"] = Flag(c.AutoMove),
            ["parkBeforePaid"] = Flag(c.ParkBeforePaid),
            ["moveNowAtHard"] = Flag(c.MoveNowAtHard),
            ["waitForReset"] = Flag(c.WaitForReset),
            ["gatewayUse"] = Choice(c.GatewayUse, HopperConfig.GatewayUses),
            ["defaultThresholds"] = Flag(c.SuggestThreshold == 85 && c.HardThreshold == 97),
            ["extraUsage"] = Flag(c.Profiles.Any(p => p.ExtraUsage == true)),
            ["customPriorities"] = Flag(c.Profiles.Any(p => p.Priority is not null)),
            ["pausedProfile"] = Flag(c.Profiles.Any(p => p.IsPaused(now))),
            ["phoneAlerts"] = Flag(c.Alerts.NtfyOn),
            ["warmup"] = Flag(c.WarmupOn),
            ["popupStyles"] = Custom(c.AlertStyles.Count == 0),
            ["continuePrompt"] = Present(c.ContinuePrompt),
            ["sessionRules"] = Present(c.SessionRules),
            ["onSwitchCommand"] = Present(c.OnSwitch),
            ["onWakeCommand"] = Present(c.OnWake),
            ["sharedMcpStore"] = Flag(c.McpStore is not null),
            ["idleGuard"] = Flag(c.IdleGuard),
            ["guardIdle"] = Custom(c.GuardIdleMinutes == 20),
            ["weeklyHoldFrom"] = c.WeeklyBlockThreshold >= 100 ? "off" : Custom(c.WeeklyBlockThreshold == 90),
            ["weeklyHoldOwn"] = Flag(c.Profiles.Any(p => p.WeeklyBlockThreshold is not null)),
            ["ownThresholds"] = Flag(c.Profiles.Any(p => p.SuggestThreshold is not null || p.HardThreshold is not null)),
            ["extraPrioritySet"] = Flag(c.Profiles.Any(p => p.ExtraPriority is not null)),
            ["warmupMode"] = Choice(w.Mode ?? "smart", WarmupSettings.Modes),
            ["warmupDelivery"] = Choice(w.Delivery ?? "local", WarmupSettings.Deliveries),
            ["warmupFollow"] = Flag(w.FollowResets ?? true),
            ["warmupPreview"] = Flag(w.DryRun ?? false),
            ["warmupKeepAwake"] = Flag(w.KeepAwake ?? true),
            ["warmupMax"] = Custom((w.MaxPerDay ?? 4) == 4),
            ["warmupLead"] = Custom((w.LeadMinutes ?? 120) == 120),
            ["warmupOwn"] = Flag(c.Profiles.Any(p => p.Warmup is not null)),
            ["warmupCloud"] = Flag(c.Profiles.Any(p => p.Warmup?.CloudJobId is not null)),
            ["alertRules"] = Flag(c.Alerts.Rules.Count != 0),
            ["alertNtfyKinds"] = Bucket(rules.Count(r => r.Ntfy == true)),
            ["alertMacOff"] = Bucket(rules.Count(r => r.Mac == false)),
            ["profileLabels"] = Flag(c.Profiles.Any(p => !string.IsNullOrEmpty(p.Label))),
            ["shareMcp"] = Flag(c.Profiles.Any(p => p.McpShare == true)),
            ["sharePlugins"] = Flag(c.Profiles.Any(p => p.SharePlugins == true)),
            ["keyOpenRouter"] = Flag(c.Profiles.Any(p => p.Kind == "openrouter")),
            ["keyAnthropic"] = Flag(c.Profiles.Any(p => p.Kind == "anthropic")),
            ["keyGateway"] = Flag(c.Profiles.Any(p => p.Kind == "gateway")),
            ["menuBarMode"] = a.TrayMode switch
            {
                TrayMode.EachActive => "eachActive", TrayMode.Chosen => "chosen", TrayMode.Off => "off", _ => "fullest",
            },
            ["menuBarChosen"] = Bucket(a.TrayProfiles.Count),
            ["holdAll"] = Flag(holdAll),
            ["groupAlwaysExpanded"] = Flag(a.GroupAlwaysExpanded),
            ["moveNotify"] = Flag(a.NotificationsEnabled),
            ["showSpend"] = Flag(a.ShowSpend),
            ["hotkey"] = Present(a.Shortcut),
            ["launchAtLogin"] = Flag(signIn == SignInStart.On),
        };
        var kinds = new AlertKindJson();
        var styles = new AlertStyleJson();
        foreach (var kind in Enum.GetValues<AlertKind>())
            settings["style" + kind] = styles.RawValue(c.AlertStyle(kinds.RawValue(kind)));
        return settings;
    }

    internal static IReadOnlyList<string> Diagnostics(AppModel app) => Diagnostics(app.Config);

    internal static IReadOnlyList<string> Diagnostics(HopperConfig c)
    {
        var plans = c.Profiles.Count(p => !p.IsGateway);
        return
        [
            FormattableString.Invariant($"Profiles: {plans} plan, {c.Profiles.Count - plans} pay-per-use"),
            $"Auto-move: {OnOff(c.AutoMove)}",
            $"Phone alerts: {OnOff(c.Alerts.NtfyOn)}",
            $"Warm-up: {OnOff(c.WarmupOn)}",
        ];
    }

    private static string Bucket(int count) => count switch { 0 => "0", <= 2 => "1-2", <= 5 => "3-5", <= 10 => "6-10", _ => "11+" };
    private static string Flag(bool on) => on ? "true" : "false";
    private static string OnOff(bool on) => on ? "on" : "off";
    private static string Custom(bool defaults) => defaults ? "default" : "custom";
    private static string Present(string? value) => Flag(!string.IsNullOrEmpty(value));
    private static string Choice(string value, string[] choices) => choices.Contains(value, StringComparer.Ordinal) ? value : "other";
}

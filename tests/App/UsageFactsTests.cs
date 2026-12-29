using System.Text.RegularExpressions;

namespace SessionHopper.App.Tests;

public sealed class UsageFactsTests
{
    // The relay's app settings and counts, including the keys supplied by the kit.
    private static readonly string[] KitSettings = ["installSource", "updateChecks", "autoInstall", "skippedVersion"];
    private static readonly string[] AllowedCounts =
    [
        "hops", "warmups", "moveAll", "pause", "alertsShown", "settingsOpened", "launches", "uncleanExits", "guideOpened", "whatsNewOpened",
        "feedbackCard_report", "feedbackCard_notNow", "feedbackCard_never", "supportCard_tip", "supportCard_snooze", "supportCard_never",
    ];
    private static readonly Dictionary<string, string> MacDefaults = """
        planProfiles=0 keyProfiles=0 autoMove=false parkBeforePaid=true moveNowAtHard=false waitForReset=true
        gatewayUse=last defaultThresholds=true extraUsage=false customPriorities=false pausedProfile=false
        phoneAlerts=false warmup=false popupStyles=default continuePrompt=false sessionRules=false onSwitchCommand=false
        onWakeCommand=false sharedMcpStore=false menuBarMode=fullest hotkey=false launchAtLogin=false idleGuard=true
        guardIdle=default weeklyHoldFrom=off weeklyHoldOwn=false ownThresholds=false extraPrioritySet=false warmupMode=smart
        warmupDelivery=local warmupFollow=true warmupPreview=false warmupKeepAwake=true warmupMax=default warmupLead=default
        warmupOwn=false warmupCloud=false alertRules=false alertNtfyKinds=0 alertMacOff=0 profileLabels=false shareMcp=false
        sharePlugins=false keyOpenRouter=false keyAnthropic=false keyGateway=false styleSwitched=handoff styleNoRoom=handoff
        styleUsageWarning=handoff styleUsageCritical=handoff stylePaid=capsule styleWarmup=island styleGuardStuck=capsule
        styleMemory=capsule menuBarChosen=0 holdAll=false groupAlwaysExpanded=false moveNotify=true showSpend=false
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=')).ToDictionary(p => p[0], p => p[1]);

    [Fact]
    public void EmptyMatchesTheMacDefaults()
    {
        using var world = Samples.Empty();
        var actual = UsageFacts.Settings(world.Model);
        Check(actual);
        Assert.Equal(MacDefaults.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
        Assert.Equal(["Profiles: 0 plan, 0 pay-per-use", "Auto-move: off", "Phone alerts: off", "Warm-up: off"],
            UsageFacts.Diagnostics(world.Model));
        world.Outside.SignInStart = SignInStart.On;
        Assert.Equal("true", UsageFacts.Settings(world.Model)["launchAtLogin"]);
        world.Outside.SignInStart = SignInStart.Blocked;
        Assert.Equal("false", UsageFacts.Settings(world.Model)["launchAtLogin"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullAndUnusualSettingsSendOnlyKnownChoices(bool odd)
    {
        const string name = "private-profile", label = "private-label", folder = "private-folder", topic = "private-topic";
        const string command = "private-command", address = "https://private-address.invalid", prompt = "private-prompt", notes = "private-rules";
        var longText = new string('Ω', 20_000);
        var config = new HopperConfig
        {
            AutoMove = true, MoveNowAtHard = true, ParkBeforePaid = false, WaitForReset = false, IdleGuard = false,
            GuardIdleMinutes = odd ? double.MaxValue : 30, GatewayUse = odd ? longText : "order",
            SuggestThreshold = odd ? double.MinValue : 84, WeeklyBlockThreshold = odd ? double.MaxValue : 90,
            ContinuePrompt = prompt + longText, SessionRules = notes + longText, OnSwitch = command + longText, OnWake = command,
            McpStore = folder, AlertStyles = new() { ["switch"] = odd ? longText : "hairline" },
            Alerts = new() { NtfyServer = address, NtfyTopic = topic },
            Warmup = new()
            {
                Enabled = true, Mode = odd ? longText : "fixed", Delivery = odd ? longText : "both",
                FollowResets = false, DryRun = true, KeepAwake = false, MaxPerDay = int.MaxValue, LeadMinutes = int.MinValue,
            },
            Profiles =
            [
                .. Enumerable.Range(0, 11).Select(i => new Profile(name + i, folder, false)
                {
                    Label = label, BaseURL = address, ExtraUsage = true, Priority = int.MinValue, ExtraPriority = int.MaxValue,
                    PausedUntil = double.MaxValue, HardThreshold = 99, WeeklyBlockThreshold = 80, McpShare = true, SharePlugins = true,
                    Warmup = new() { Enabled = true, CloudJobId = longText },
                }),
                new("api-one", folder, false, "anthropic"),
                new("api-two", folder, false, "openrouter"),
                new("api-three", folder, false, "gateway"),
            ],
        };
        config.Alerts.Set(name, AlertKind.Warmup, mac: false, ntfy: true);
        config.Alerts.Set(name, AlertKind.Paid, mac: true, ntfy: true);
        var actual = UsageFacts.Settings(config,
            new AppSettings
            {
                TrayMode = odd ? (TrayMode)int.MaxValue : TrayMode.EachActive,
                TrayProfiles = Enumerable.Repeat(name, 10).ToArray(),
                Shortcut = longText, GroupAlwaysExpanded = true, ShowSpend = true, NotificationsEnabled = false,
            }, holdAll: true, SignInStart.On, Samples.Morning);
        Check(actual);
        var expected = new Dictionary<string, string>(MacDefaults);
        foreach (var key in """
            autoMove moveNowAtHard extraUsage customPriorities pausedProfile phoneAlerts warmup continuePrompt sessionRules onSwitchCommand
            onWakeCommand sharedMcpStore hotkey launchAtLogin weeklyHoldOwn ownThresholds extraPrioritySet warmupPreview warmupOwn warmupCloud
            alertRules profileLabels shareMcp sharePlugins keyOpenRouter keyAnthropic keyGateway holdAll groupAlwaysExpanded showSpend
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) expected[key] = "true";
        foreach (var key in "parkBeforePaid waitForReset defaultThresholds idleGuard warmupFollow warmupKeepAwake moveNotify".Split(' '))
            expected[key] = "false";
        foreach (var key in "guardIdle popupStyles warmupLead warmupMax".Split(' ')) expected[key] = "custom";
        expected["planProfiles"] = "11+";
        expected["keyProfiles"] = "3-5";
        expected["gatewayUse"] = odd ? "other" : "order";
        expected["weeklyHoldFrom"] = odd ? "off" : "default";
        expected["warmupMode"] = odd ? "other" : "fixed";
        expected["warmupDelivery"] = odd ? "other" : "both";
        expected["menuBarMode"] = odd ? "fullest" : "eachActive";
        expected["menuBarChosen"] = "6-10";
        expected["alertNtfyKinds"] = expected["alertMacOff"] = "1-2";
        expected["styleSwitched"] = odd ? "handoff" : "hairline";
        Assert.Equal(expected.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
        var diagnostics = UsageFacts.Diagnostics(config);
        Assert.Equal(["Profiles: 11 plan, 3 pay-per-use", "Auto-move: on", "Phone alerts: on", "Warm-up: on"], diagnostics);
        var sent = string.Join("\n", actual.Select(pair => $"{pair.Key}={pair.Value}").Concat(diagnostics));
        foreach (var text in new[] { name, label, folder, topic, command, address, prompt, notes, longText })
            Assert.DoesNotContain(text, sent);
    }

    [Fact]
    public async Task AppCountsNewEventsAndActionsOnce()
    {
        using var world = new SampleWorld(Samples.Morning);
        var outside = new CountingOutside();
        var app = new HopperApp(world.Env, outside, new FakeUi(), world.Engine);
        world.Store(c => c.Profiles.Add(new Profile("test-plan", world.Home("plan"), false)));
        EventLog.Append(new("warmup", from: "test-plan", detail: "started the window", ts: "2026-12-27T12:00:00Z"), world.Env.Paths);
        app.Model.Refresh();
        Assert.Empty(outside.Counts);
        EventLog.Append(new("run", from: "other-plan", to: "test-plan", trigger: "limit", ts: "2026-12-28T12:00:00Z"), world.Env.Paths);
        EventLog.Append(new("warmup", from: "test-plan", detail: "started the window", ts: "2026-12-28T12:01:00Z"), world.Env.Paths);
        Alerts.Append(new AlertRecord("alert-one", "", "no-room", "test-plan", "Limit reached", "Wait for reset", true, false), world.Env.Paths);
        app.Model.Refresh();
        app.Model.Refresh();
        Assert.Equal(new[] { ("hops", 1), ("warmups", 1), ("alertsShown", 1) }, outside.Counts);
        app.Popups.Preview(AlertKind.Switched, AlertStyle.Handoff);
        Assert.Equal(3, outside.Counts.Count);
        await app.Model.MoveAll("test-plan");
        await app.Model.MoveAll("other-plan", "test-plan");
        Assert.False((await app.Model.Pause("test-plan", "5h-reset")).Worked);
        await app.Model.Pause("test-plan", "30m");
        await app.Model.Pause("test-plan", null);
        app.SettingsOpened();
        Assert.Equal(new[] { ("moveAll", 1), ("moveAll", 1), ("pause", 1), ("settingsOpened", 1) }, outside.Counts.Skip(3));
        Assert.All(outside.Counts, pair => { Assert.Contains(pair.Name, AllowedCounts); Assert.InRange(pair.By, 1, 10000); });
        app.Stop();
    }

    private static void Check(IReadOnlyDictionary<string, string> settings)
    {
        Assert.Equal(MacDefaults.Keys.Order(StringComparer.Ordinal), settings.Keys.Order(StringComparer.Ordinal));
        Assert.All(settings, pair =>
        {
            Assert.DoesNotContain(pair.Key, KitSettings);
            Assert.True(Regex.IsMatch(pair.Value, @"\A[A-Za-z0-9+.-]{1,16}\z"), pair.Key);
        });
    }

    private sealed class CountingOutside : IOutside
    {
        internal List<(string Name, int By)> Counts { get; } = [];
        public void Count(string name, int by) => Counts.Add((name, by));
        public double Now => Samples.Morning;
        public double? ScreenRoom => 1000;
        public SignInStart SignInStart => SignInStart.Off;
        public void Work(Action job) => job();
        public event Action<SystemMoment>? Happened { add { } remove { } }
        public event Action? ShortcutPressed { add { } remove { } }
        public void KeepAwake(bool on) { }
        public void SetSignInStart(bool on) { }
        public void OpenSignInSettings() { }
        public bool SetShortcut(string shortcut) => true;
        public void OpenLink(string url) { }
        public void ShowFile(string path) { }
        public void Copy(string text) { }
        public void Show(AppWindow window) { }
        public void TogglePanel() { }
        public void Quit() { }
        public void PlayAlert() { }
        public void Announce(string text) { }
    }
}

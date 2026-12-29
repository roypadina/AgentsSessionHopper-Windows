namespace SessionHopper.App;

/// <summary>A guide picture gets its own app and made-up state. It is never started.</summary>
internal static class GuideSamples
{
    internal static HopperApp Make(bool workOnly = false, bool ask = false)
    {
        var home = Path.Combine(Path.GetTempPath(), $"sessionhopper-guide-{Guid.NewGuid():N}");
        var env = new HopperEnvironment(home, Path.Combine(home, "state"), Path.Combine(home, "sessionhopper.exe"));
        var outside = new StillOutside();
        var app = new HopperApp(env, outside, outside, new StillEngine());
        var now = outside.Now;
        var config = new HopperConfig
        {
            Profiles =
            [
                new("personal", Path.Combine(home, ".claude"), false) { Label = "Personal" },
                new("work", Path.Combine(home, ".claude-work"), true) { Label = "Work", ExtraUsage = true },
                new("team", Path.Combine(home, ".claude-team"), true) { Label = "Team" },
            ],
        };
        var snapshots = new Dictionary<string, ProfileLimits>(StringComparer.Ordinal)
        {
            ["personal"] = new(new(42, now + 3 * 3600), null, now),
            ["work"] = new(new(88, now + 2 * 3600), null, now),
            ["team"] = new(null, new(12, now + 3 * 86400), now),
        };
        LiveSession Session(string id, string profile, string project, bool busy) =>
            new(new SessionRecord(id, profile, Path.Combine(home, "Projects", project)), busy);
        var work = Session("1a2b3c4d", "work", "app", busy: true);
        if (ask) work.Suggestion = new("work", workOnly ? "Personal" : "personal", 88, "threshold");
        List<LiveSession> sessions = [work];
        if (!ask) sessions.Add(Session("3c4d5e6f", "work", "api", busy: false));
        if (workOnly) config.Profiles.RemoveAll(p => p.Name != "work");
        else sessions.Insert(0, Session("5e6f7a8b", "personal", "notes", busy: true));

        app.Model.ShowSample(new(config, snapshots, sessions, [], now),
            config.Profiles.ToDictionary(p => p.Name, _ => true, StringComparer.Ordinal));
        return app;
    }

    private sealed class StillOutside : IOutside, IUiThread, IDisposable
    {
        public double Now { get; } = FileIO.Now();
        public double? ScreenRoom => null;
        public SignInStart SignInStart => SignInStart.Off;
        public event Action<SystemMoment>? Happened { add { } remove { } }
        public event Action? ShortcutPressed { add { } remove { } }
        public void Post(Action action) { }
        public void Work(Action job) { }
        public IDisposable Every(TimeSpan period, Action tick) => this;
        public IDisposable After(TimeSpan delay, Action action) => this;
        public IDisposable Watch(string folder, Action changed, Action died) => this;
        public void Dispose() { }
        public void KeepAwake(bool on) { }
        public void SetSignInStart(bool on) { }
        public void OpenSignInSettings() { }
        public bool SetShortcut(string shortcut) => true;
        public void OpenLink(string url) { }
        public void ShowFile(string path) { }
        public void OpenLogin(Profile profile, HopperEnvironment env) { }
        public void Copy(string text) { }
        public void Show(AppWindow window) { }
        public void TogglePanel() { }
        public void Quit() { }
        public void PlayAlert() { }
        public void Announce(string text) { }
    }

    private sealed class StillEngine : Engine
    {
        public override bool ClaudeFound(HopperEnvironment env) => false;
        public override bool? IsLoggedIn(Profile profile, HopperEnvironment env) => null;
        public override (List<string> Lines, bool Ok) RefreshUsage(Profile profile, HopperEnvironment env) => ([], false);
        public override Warmup.TickResult TickWarmup(HopperEnvironment env) => new();
        public override void ChangeCloudJob(Profile profile, int? time, HopperEnvironment env) { }
        public override SpendResult FetchSpend(IReadOnlyList<Profile> profiles, HopperEnvironment env, double now) => new([], [], []);
        public override int? SendNtfy(AlertRecord record, HopperEnvironment env) => null;
        public override bool? PluginInstalled(Profile profile, HopperEnvironment env) => null;
        public override string InstallPlugin(Profile profile, HopperEnvironment env) => "";
        public override List<Doctor.Check> RunDoctor(HopperEnvironment env) => [];
        public override ShellPlan PlanShell(HopperEnvironment env) => new(false, [], [], []);
        public override List<string> InstallShell(HopperEnvironment env) => [];
        public override List<string> RemoveShell(HopperEnvironment env) => [];
        public override void PlaceProgram(string shipped, HopperEnvironment env) { }
        public override string PlaceShim(HopperEnvironment env) => "";
        public override List<string> Share(Profile profile, Profile first, bool dryRun) => [];
        public override void RunOnWake(HopperEnvironment env) { }
    }
}

namespace SessionHopper.App;

/// <summary>The program for terminals and editors, and how to use it there. Windows' own words: the Mac's are about links and shell files.</summary>
public sealed class CommandLinePage : SettingsPage
{
    internal CommandLinePage(AppModel app) : base(app, "Command line", Symbol.Terminal)
    {
        Program = new("CLI", () => app.Env.SelfPath);
        ProgramCommand = new(() => $"\"{app.Env.SelfPath}\" status", app.Copy);
        SetUp = new("claude in every terminal", new Press("Open Setup…", "Turn it on or off in the setup window", () => AppModel.Do(() => app.Outside.Show(AppWindow.Setup))));
        ToolPath = new(() => SessionHopper.Setup.ShimLink(app.Env), app.Copy);
        Groups =
        [
            new("Command Line", "Open a new terminal and run `sessionhopper` by name. If the terminal cannot find it or finds another copy, use the full path below. In PowerShell put `&` before the quoted path.", Program, ProgramCommand),
            new("Use It by Default (Optional)", "Start sessions with `sessionhopper` instead of `claude`. To supervise interactive `claude` commands, turn on the wrapper in setup. Setup shows which terminals it can change. Turn on changes your PATH and, where needed, your shells' files. Turn off puts them back. Open a new terminal after either change.", SetUp),
            new("An IDE", "For an IDE that asks for a Claude binary path, use this path. Turning on the wrapper or choosing Make the file in setup creates it. Commands such as auth, -p and --version still go straight to claude.", ToolPath),
        ];
    }

    public override IReadOnlyList<SettingGroup> Groups { get; }
    /// <summary>The path loses its middle when it is too long, and can be selected.</summary>
    public InfoLine Program { get; }
    public CopyLine ProgramCommand { get; }
    public ButtonsLine SetUp { get; }
    public CopyLine ToolPath { get; }
}

/// <summary>The last page of the settings. The words come from <see cref="AboutModel"/> where they are the same.</summary>
public sealed class AboutPage : SettingsPage
{
    internal AboutPage(AppModel app) : base(app, "About", Symbol.Info)
    {
        About = new("About…", "Who made it, and the links", () => Say(AppModel.Do(() => app.Outside.Show(AppWindow.About))));
        Welcome = new("Welcome Guide…", "The first-launch window", () => Say(AppModel.Do(() => app.Outside.Show(AppWindow.Welcome))));
        Support = AboutModel.SupportPress(app, Say, filled: true);
        Update = AboutModel.UpdatePress(app, Say);
        Guide = AboutModel.GuidePress(app, Say);
        ReportIssue = AboutModel.ReportPress(app, Say);
        RequestFeature = AboutModel.FeaturePress(app, Say);
    }

    public string Name => AppWords.App;
    public string Version => $"Version {HopperInfo.Version}";
    public string Beta => "Beta";
    public Press Update { get; }
    public Press Guide { get; }
    public Press About { get; }
    public Press Welcome { get; }
    public Press ReportIssue { get; }
    public Press RequestFeature { get; }
    public Press Support { get; }
    public string Disclaimer => HopperInfo.Disclaimer;
}

/// <summary>The About window.</summary>
public sealed class AboutModel : Observable
{
    internal const string ContributeLink = HopperInfo.Repo + "/blob/main/CONTRIBUTING.md";
    internal const string GuideTitle = "AgentsSessionHopper Guide";
    internal const string GuideTip = "A short tour of profiles, starting sessions, moves and full plans";

    internal AboutModel(AppModel app)
    {
        async Task<Outcome> Say(Task<Outcome> action)
        {
            var outcome = await action;
            Problem = outcome.Problem;
            Tell();
            return outcome;
        }
        Press Link(string title, string tip, string url) => new(title, tip, () => Say(app.OpenLink(url)));
        Support = SupportPress(app, Say, filled: true);
        GitHub = Link("GitHub", "Open the source code in the browser", HopperInfo.Repo);
        Update = UpdatePress(app, Say);
        Guide = GuidePress(app, Say);
        ReportIssue = ReportPress(app, Say);
        RequestFeature = FeaturePress(app, Say);
        Contribute = Link("Contribute", "How to help, on GitHub", ContributeLink);
    }

    internal static Press UpdatePress(AppModel app, Func<Task<Outcome>, Task<Outcome>> say) =>
        EntryPress(() => app.Outside.UpdateEntry, "Look for a newer version", say);

    internal static Press GuidePress(AppModel app, Func<Task<Outcome>, Task<Outcome>> say) =>
        EntryPress(() => app.Outside.GuideEntries.FirstOrDefault(entry => entry.Title == GuideTitle) ?? new(GuideTitle, Enabled: false), GuideTip, say);

    private static Press EntryPress(Func<MenuEntry> entry, string tip, Func<Task<Outcome>, Task<Outcome>> say) =>
        new(() => entry().Title, () => entry().Tip ?? tip, () => say(AppModel.Do(() => entry().Run?.Invoke())),
            () => entry() is { Enabled: true, Run: not null });

    internal static Press ReportPress(AppModel app, Func<Task<Outcome>, Task<Outcome>> say) =>
        new("Report an issue", "Send a bug report", () => say(AppModel.Do(app.Outside.ReportBug)));

    internal static Press FeaturePress(AppModel app, Func<Task<Outcome>, Task<Outcome>> say) =>
        new("Request a feature", "Send a feature request", () => say(AppModel.Do(app.Outside.RequestFeature)));

    internal static Press SupportPress(AppModel app, Func<Task<Outcome>, Task<Outcome>> say, bool filled) =>
        new("Support on Ko-fi ☕", "Open Ko-fi in the browser", () => say(AppModel.Do(app.Outside.OpenSupport)), filled: filled);

    public string WindowTitle => "About AgentsSessionHopper";
    public string Name => AppWords.App;
    public string Version => $"Version {HopperInfo.Version}";
    public string Beta => "Beta";
    public Press Update { get; }
    public Press Guide { get; }
    public string Text => "Profiles for Claude Code. Keep your own accounts side by side, and when one runs low, continue the conversation on another with one click.";
    public string MadeBy => "Made by Roy Padina";
    public IReadOnlyList<string> MadeByText { get; } =
    [
        $"I'm a software engineer from Israel who builds small, focused {AppWords.Tools} to fix the little annoyances in my own day — then shares them free and open source.",
        "If this app saves you time, a coffee on Ko-fi keeps the next one coming. ☕",
    ];
    public Press Support { get; }
    public Press GitHub { get; }
    /// <summary>A link of its own under the two buttons.</summary>
    public Press ReportIssue { get; }
    public string HelpTitle => "Have an idea, or want to help build it?";
    public string HelpText => "Feature requests and pull requests are welcome. Ko-fi supporters go to the front of the queue.";
    public Press RequestFeature { get; }
    public Press Contribute { get; }
    public string Disclaimer => HopperInfo.Disclaimer;
    public string Copyright => "© Roy Padina · MIT";

    /// <summary>Why a link did not open.</summary>
    public string? Problem { get; private set; }
}

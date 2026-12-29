using System.IO;
using System.Reflection;
using System.Windows;
using PadinaDesign;
using PadinaKit;
using SessionHopper;
using SessionHopper.App;

namespace Pictures;

/// <summary>The contact screens as they appear in a build with a relay address.</summary>
internal static class ContactPictures
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly KitApp Built = new()
    {
        Name = AppWords.App, Slug = KitParts.Slug, Version = HopperInfo.Version, DataFolder = "",
        Repo = new("https://github.com/example/hopper"), FeedbackEndpoint = new("https://example.invalid"),
    };
    private static readonly HopperConfig Config = new()
    {
        Profiles = [new("plan-one", "plan-one", false), new("plan-two", "plan-two", false), new("api", "api", false, "anthropic")],
        AutoMove = true,
        Warmup = new() { Enabled = true },
    };

    internal static IReadOnlyList<Picture> All { get; } =
    [
        new("form-bug", () => Form(FeedbackKind.Bug), 540, Title: AppWords.App + " Feedback"),
        new("form-feature", () => Form(FeedbackKind.Feature), 540, Title: AppWords.App + " Feedback"),
        new("form-draft", KeptDraft, 540, Title: AppWords.App + " Feedback"),
        new("feedback-card", () => Card("Feedback", Built, (Action<FeedbackAnswer>)(_ => { }), 2), 390),
        new("support-card", () => Card("Support", Built, KitParts.Receipt(24, 7, 2, Now.AddDays(-24), Now),
            (Action<SupportAnswer>)(_ => { }), Now), 390),
        new("settings-usage-data", Usage, 560, 260),
    ];

    private static FrameworkElement Form(FeedbackKind kind)
    {
        var form = new ReportWindow(Built, 1, () => UsageFacts.Diagnostics(Config), supporterNote: KitParts.SupporterNote);
        typeof(ReportWindow).GetField("kind", Any)!.SetValue(form, kind);
        return FormOf(form);
    }

    private static FrameworkElement FormOf(ReportWindow report) =>
        (FrameworkElement)typeof(ReportWindow).GetMethod("Form", Any)!.Invoke(report, [null, false])!;

    /// <summary>The app's own parts start with a report that was typed before: the run fails when it is not back.</summary>
    private static FrameworkElement KeptDraft()
    {
        var app = GuideSamples.Make();
        var folder = app.Model.Env.Paths.Root;
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "report-draft.json"),
                """{"Kind":"Feature","Title":"Sort the profiles","Details":"By name, please.","IncludeDetails":false}""");
            using var parts = new KitParts(Application.Current, app, () => { }, () => false, Environment.ProcessPath!);
            if (parts.Cards.Report.Draft != (FeedbackKind.Feature, "Sort the profiles", "By name, please.", false))
                throw new InvalidOperationException("The report that was typed before is not back.");
            return FormOf(parts.Cards.Report);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static FrameworkElement Card(string method, params object[] args) =>
        (FrameworkElement)typeof(ContactCards).GetMethod(method, Any)!.Invoke(null, args)!;

    private static FrameworkElement Usage()
    {
        var usage = new UsageData(Built, new KitStore(null), 1, () => new(true, false, false), KitApps.UninstallKeys,
            appSettings: () => UsageFacts.Settings(Config, new(), false, SessionHopper.App.SignInStart.Off, Now.ToUnixTimeSeconds()));
        return new PDPane(UsageSettings.Group(usage, UsageFacts.Never)!);
    }
}

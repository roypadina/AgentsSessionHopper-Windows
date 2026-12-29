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
        new("feedback-card", () => Card("Feedback", Built, (Action<FeedbackAnswer>)(_ => { }), 2), 390),
        new("support-card", () => Card("Support", Built, KitParts.Receipt(24, 7, 2, Now.AddDays(-24), Now),
            (Action<SupportAnswer>)(_ => { }), Now), 390),
        new("settings-usage-data", Usage, 560, 260),
    ];

    private static FrameworkElement Form(FeedbackKind kind)
    {
        var form = new ReportWindow(Built, 1, () => UsageFacts.Diagnostics(Config), supporterNote: KitParts.SupporterNote);
        typeof(ReportWindow).GetField("kind", Any)!.SetValue(form, kind);
        return (FrameworkElement)typeof(ReportWindow).GetMethod("Form", Any)!.Invoke(form, [null, false])!;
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

using System.Windows;
using System.Windows.Threading;
using PadinaDesign;
using PadinaKit;

namespace SessionHopper.App;

/// <summary>Updates, guide, reports, cards and usage data: the shared kit's parts, joined to this app. On the windows' thread.</summary>
internal sealed class KitParts : IDisposable
{
    internal const string Slug = "agentssessionhopper-windows";
    internal const string SupporterNote = "Tipped on Ko-fi? Add your Ko-fi name and your request goes to the front of my queue.";
    // The version alone tells two releases apart; the relay wants a number beside it.
    private const int Build = 1;
    private const string InstalledKey = "installedAt";

    private readonly HopperApp app;
    private readonly KitStore store;
    private readonly UpdateWindow updateWindow;
    private readonly DispatcherTimer quarter = new() { Interval = TimeSpan.FromMinutes(15) };
    private readonly List<Action> early = [];
    private bool begun, ready, disposed;

    /// <param name="quit">The app's own end: it waits for changes to the user's files.</param>
    /// <param name="showsWindow">A window of ours is on the screen: nothing opens by itself now.</param>
    internal KitParts(Application application, HopperApp app, Action quit, Func<bool> showsWindow)
    {
        this.app = app;
        App = KitApp.From(typeof(KitParts).Assembly, AppWords.App, Slug, HopperInfo.Repo, app.Model.Env.Paths.Root);
        // The setup keeps the user's choice about usage data in the usual folder. With another one nobody would find it.
        if (App.DataFolder != HopperEnvironment.DefaultStateDir()) App = App with { FeedbackEndpoint = null };
        store = KitStore.For(App);
        Updater = new(App, store, PadinaKit.UpdateWindow.Host(application, () => app.Model.BusyWith, FinishWork, quit));
        updateWindow = new(Updater);
        Usage = new(App, store, Build, () => Updater.ForUsageData, KitApps.UninstallKeys, appSettings: () => UsageFacts.Settings(app.Model));
        Guide = new(App, store, new(GuidePages.Tour, GuidePages.News, showsWindow));
        Guide.OpenedByUser += news => Usage.Count(news ? UsageCounter.WhatsNewOpened : UsageCounter.GuideOpened);
        Cards = new(App, store, Usage, new(HopperInfo.KoFi), Build, () => UsageFacts.Diagnostics(app.Model), supporterNote: SupporterNote);
        quarter.Tick += (_, _) => SendUsage();
    }

    internal KitApp App { get; }
    internal Updater Updater { get; }
    internal UsageData Usage { get; }
    internal Guide Guide { get; }
    internal ContactCards Cards { get; }

    /// <summary>The state is known, or cannot be read: an update may be just what repairs that.</summary>
    /// <param name="ranBefore">This PC had the app before: What's New is for it, the tour is not.</param>
    internal async void Begin(UpdateOutcome? outcome, bool ranBefore, bool silent)
    {
        if (disposed || begun) return;
        begun = true;
        if (store.Date(InstalledKey) is null) store.Set(InstalledKey, DateTimeOffset.UtcNow);
        // The setup's news first: a version that failed must not install itself again.
        if (outcome is not null) await Updater.ApplyOutcome(outcome);
        if (disposed) return;
        Updater.Start();
        Usage.Start(DateTimeOffset.UtcNow);
        Guide.Start(ranBefore, silent);
        SendUsage();
        quarter.Start();
        ready = true;
        foreach (var action in early) action();
        early.Clear();
    }

    /// <summary>A later start brought it to this copy.</summary>
    internal void Tell(UpdateOutcome outcome) => WhenReady(() => _ = Updater.ApplyOutcome(outcome));

    /// <summary>The user started the app again: what a silent start held back may open.</summary>
    internal void OpenedAgain() => WhenReady(Guide.UserOpenedApp);

    /// <summary>For <c>--install-update</c>: CI proves a real update with it.</summary>
    internal void InstallUpdate() => WhenReady(async () =>
    {
        await Updater.CheckNow();
        if (!disposed) await Updater.Install();
    });

    private void WhenReady(Action action)
    {
        if (disposed) return;
        if (ready) action();
        else early.Add(action);
    }

    /// <summary>The changes to the user's files that are under way. The app goes on when the update has to wait after all.</summary>
    private Task FinishWork(CancellationToken stop) => Task.Run(() =>
    {
        while (!app.WaitForWork(TimeSpan.FromSeconds(1))) stop.ThrowIfCancellationRequested();
    }, stop);

    /// <summary>A window of ours opens, or something needs the user: no card now.</summary>
    internal void MakeWay() => Cards.Close();

    private void SendUsage() => _ = Usage.SendIfDueAsync(DateTimeOffset.UtcNow, store.Date(InstalledKey));

    internal static MenuEntry Entry(PDMenuEntry e) =>
        new(e.Title, e.Run, e.Enabled, e.Items?.Where(i => i is not null).Select(i => Entry(i!)).ToArray(), e.Key.Length > 0 ? e.Key : null);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        quarter.Stop();
        Cards.Close();
        Guide.Dispose();
        updateWindow.Dispose();
        Updater.Dispose();
        Usage.Stop();
    }
}

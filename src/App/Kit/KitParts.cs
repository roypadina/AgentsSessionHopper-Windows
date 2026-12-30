using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    private const string HopsKey = "support.hops", WarmupsKey = "support.warmups";

    private readonly HopperApp app;
    private readonly KitStore store;
    private readonly UpdateWindow updateWindow;
    private readonly Func<bool> showsWindow;
    private readonly CardMoments moments = new();
    private readonly DateTimeOffset? programDate;
    private readonly DispatcherTimer cardWait = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(CardMoments.Delay) };
    private readonly List<Action> early = [];
    private bool begun, ready, disposed, asleep, locked;

    /// <param name="quit">The app's own end: it waits for changes to the user's files.</param>
    /// <param name="showsWindow">A window of ours is on the screen: nothing opens by itself now.</param>
    internal KitParts(Application application, HopperApp app, Action quit, Func<bool> showsWindow, string executable)
    {
        this.app = app;
        this.showsWindow = showsWindow;
        try { programDate = File.GetLastWriteTimeUtc(executable); }
        catch (Exception e) when (FileIO.IsFileError(e)) { }  // only the recent update line needs this
        App = KitApp.From(typeof(KitParts).Assembly, AppWords.App, Slug, HopperInfo.Repo, app.Model.Env.Paths.Root);
        // The setup keeps the user's choice about usage data in the usual folder. With another one nobody would find it.
        if (App.DataFolder != HopperEnvironment.DefaultStateDir()) App = App with { FeedbackEndpoint = null };
        store = KitStore.For(App);
        FileWindow.Start(store);
        Updater = new(App, store, PadinaKit.UpdateWindow.Host(application, () => app.Model.BusyWith ?? Cards?.Report.BusyWith, FinishWork, quit));
        updateWindow = new(Updater);
        Usage = CreateUsage(App, store, () => Updater.ForUsageData, app.Model);
        Guide = new(App, store, new(GuidePages.Tour, GuidePages.News, showsWindow));
        Guide.OpenedByUser += news => Usage.Count(news ? UsageCounter.WhatsNewOpened : UsageCounter.GuideOpened);
        Cards = new(App, store, Usage, new(HopperInfo.KoFi), Build, () => UsageFacts.Diagnostics(app.Model), supporterNote: SupporterNote);
        Cards.Report.KeepDraft();
        cardWait.Tick += (_, _) => TryCard();
        app.Model.Looked += SendUsageAfterLook;
        app.Model.HopsChanged += HopsChanged;
        app.Popups.AlertShown += MakeWay;
    }

    internal static UsageData CreateUsage(KitApp app, KitStore store, Func<UsageUpdateSettings> updateSettings, AppModel model) =>
        new(app, store, Build, updateSettings, KitApps.UninstallKeys, appSettings: () => UsageFacts.Settings(model))
        {
            AwaitingWelcome = true
        };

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
    internal void MakeWay()
    {
        cardWait.Stop();
        moments.Cancel();
        Cards.Close();
    }

    internal void Count(string name, int by)
    {
        if (disposed) return;
        Usage.Count(name, by);
        if (name is "hops" or "warmups")
        {
            var key = name == "hops" ? HopsKey : WarmupsKey;
            store.Set(key, Math.Clamp(store.Number(key) ?? 0, 0, int.MaxValue) + by);
        }
    }

    private void HopsChanged(HopChange change)
    {
        moments.Update(change, app.Model.Outside.Now, change.Arms > 0 ? app.Model.CardSpend() : EmptySpend);
        if (change.Trouble || change.PaidExtra) MakeWay();
    }

    private static readonly IReadOnlyDictionary<string, double> EmptySpend = new Dictionary<string, double>();

    internal void SystemChanged(SystemMoment moment)
    {
        if (moment is SystemMoment.Sleep or SystemMoment.Wake) asleep = moment == SystemMoment.Sleep;
        if (moment is SystemMoment.Lock or SystemMoment.Unlock) locked = moment == SystemMoment.Lock;
        if (moment == SystemMoment.Wake) moments.Wake(app.Model.Outside.Now);
        if (moment is SystemMoment.Sleep or SystemMoment.Lock) MakeWay();
    }

    private bool Calm => app.Model.Loaded && app.Panel.Banner is null && !app.Model.Refreshing && CardMoments.Calm(app.Model.Snapshot);

    internal void PanelClosed(TimeSpan open)
    {
        // Even a quick look qualifies on the Mac.
        cardWait.Stop();
        if (ready && !disposed && !asleep && !locked && moments.PanelClosed(app.Model.Outside.Now, Calm)) cardWait.Start();
    }

    private void TryCard()
    {
        cardWait.Stop();
        var now = DateTimeOffset.UtcNow;
        var seconds = app.Model.Outside.Now;
        var popups = app.Popups;
        var snapshot = app.Model.Snapshot;
        var menu = Keyboard.FocusedElement is MenuItem or ContextMenu || Mouse.Captured is MenuItem or MenuBase;
        var conditions = new CardConditions(Calm, DesktopQuiet.Read().Settled && !menu,
            showsWindow() || Cards.Entries().Count > 0, Guide.IsShowing, Guide.QuietForSupport(now),
            CardMoments.EventQuiet(snapshot, seconds), popups.HasOpen, seconds - popups.LastActivity,
            snapshot.Config.OnWake is not null, locked, asleep, app.Model.CardSpend());
        if (!moments.TryShow(seconds, conditions)) return;
        var installed = store.Date(InstalledKey);
        var hops = Total(HopsKey);
        Cards.MaybeShow(new CardMoment(now, installed, App.Version, FeedbackUses: hops, SupportUses: hops, Calm: true)
        {
            FeedbackMinUses = CardMoments.FeedbackMinUses,
            SupportUsesNeeded = CardMoments.SupportUsesNeeded,
        }, () => Receipt(hops, Total(WarmupsKey), snapshot.Config.Profiles.Count(p => !p.IsGateway && !snapshot.SignedOut.Contains(p.Name)),
            installed ?? now, now), programDate);
    }

    private int Total(string key) => (int)Math.Clamp(store.Number(key) ?? 0, 0, int.MaxValue);

    internal static SupportReceipt Receipt(int hops, int warmups, int profiles, DateTimeOffset since, DateTimeOffset now)
    {
        var culture = CultureInfo.CurrentCulture;
        var order = culture.DateTimeFormat.ShortDatePattern;
        var local = since.ToLocalTime();
        var date = local.Year != now.ToLocalTime().Year ? SupportReceipt.Date(since)
            : local.ToString(order.IndexOf('M') < order.IndexOf('d') ? "MMM d" : "d MMM", culture);
        string Number(int n) => n.ToString("N0", culture);
        List<(string, string)> lines = [];
        if (hops > 0) lines.Add(($"Hops since {date}", Number(hops)));
        if (warmups > 0) lines.Add(($"Early windows since {date}", Number(warmups)));
        if (profiles > 0) lines.Add(("Profiles in rotation", Number(profiles)));
        lines.Add(("App price", "$0.00"));
        return new($"{Number(hops)} hops since {date}. Conversations kept going. 🎯", lines,
            "AgentsSessionHopper is free, open source and made by one person. Tip the human behind\u00a0the\u00a0hop?",
            "I only ask after a successful hop — at most 3× a year.");
    }

    private void SendUsageAfterLook(HopperSnapshot snapshot, IReadOnlyList<AlertRecord> alerts)
    {
        if (ready) SendUsage();
    }

    private void SendUsage()
    {
        // Not before the settings are read: they would be reported as the defaults.
        if (app.Model.Loaded && Usage.HasEndpoint) _ = Usage.SendIfDueAsync(DateTimeOffset.UtcNow, store.Date(InstalledKey));
    }

    internal static MenuEntry Entry(PDMenuEntry e) =>
        new(e.Title, e.Run, e.Enabled, e.Items?.Where(i => i is not null).Select(i => Entry(i!)).ToArray(), e.Key.Length > 0 ? e.Key : null);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        app.Model.Looked -= SendUsageAfterLook;
        app.Model.HopsChanged -= HopsChanged;
        app.Popups.AlertShown -= MakeWay;
        MakeWay();
        Guide.Dispose();
        updateWindow.Dispose();
        Updater.Dispose();
        Usage.Stop();
    }
}

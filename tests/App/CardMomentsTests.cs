using System.Globalization;

namespace SessionHopper.App.Tests;

public sealed class CardMomentsTests
{
    private const double Now = 1_800_000_000;
    private static readonly CardConditions Quiet = new(Calm: true, Settled: true, WindowShowing: false,
        GuideShowing: false, GuideQuiet: false, EventQuiet: 121, AlertsOpen: false, AlertQuiet: 121,
        OnWakeCommand: false, Locked: false, Asleep: false, Spend: new Dictionary<string, double> { ["key"] = 1 });

    [Fact]
    public void FirstLookIgnoresHistoryAndSwitchConfirmsAfter100Seconds()
    {
        var counter = new HopCounter(pid => pid == 42);
        var live = Live();
        var old = Event("switch", -200, to: "plan");
        var switched = Event("switch", 0, to: "plan");
        Assert.Equal(default, counter.Update(Snapshot(Now, live, old)));
        Assert.Equal(default, counter.Update(Snapshot(Now + 99, live, old, switched, Event("suggest", 99))));
        Assert.Equal(new HopChange(1, 1, false, false, 0), counter.Update(Snapshot(Now + 100, live, switched)));
        Assert.Equal(default, counter.Update(Snapshot(Now + 200, live, switched)));
    }

    [Theory]
    [InlineData("relaunch_failed")]
    [InlineData("stalled")]
    [InlineData("limit")]
    [InlineData("park")]
    [InlineData("guard_giveup")]
    [InlineData("memory")]
    public void TroubleCancelsPendingSwitch(string type)
    {
        var counter = new HopCounter(_ => true);
        var live = Live();
        var switched = Event("switch", 0, to: "plan");
        _ = counter.Update(Snapshot(Now, live));
        Assert.Equal(default, counter.Update(Snapshot(Now, live, switched)));
        Assert.Equal(new HopChange(0, 0, true, false, 0), counter.Update(Snapshot(Now + 101, live, switched, Event(type, 50))));
        Assert.Equal(default, counter.Update(Snapshot(Now + 200, live, switched)));
    }

    [Fact]
    public void ARetryThatWorkedDoesNotHideTroubleInAnotherSession()
    {
        var counter = new HopCounter(_ => true);
        _ = counter.Update(Snapshot(Now, Live()));
        var stalled = Event("stalled", 1);
        var retry = Event("run", 2, to: "plan");
        (retry.From, retry.Session) = ("work", "another");
        Assert.True(counter.Update(Snapshot(Now + 3, Live(), stalled, retry)).Trouble);
    }

    [Theory]
    [InlineData("plan", "fallback", false, 1, 0)]
    [InlineData("api", "limit", false, 1, 0)]
    [InlineData("plan", "limit", true, 1, 0)]
    [InlineData("plan", "limit", false, 1, 1)]
    public void PaidAndFallbackHopsCountWithoutArming(string profile, string trigger, bool extra, int hops, int arms)
    {
        var counter = new HopCounter(_ => true);
        var live = Live(profile);
        _ = counter.Update(Snapshot(Now, live));
        if (extra)
            Assert.Equal(new HopChange(0, 0, false, true, 0), counter.Update(Snapshot(Now, live, Event("extra", 0))));
        var switched = Event("switch", 1, to: profile, trigger: trigger);
        Assert.Equal(new HopChange(hops, arms, false, false, 0), counter.Update(Snapshot(Now + 101, live, switched)));
    }

    [Fact]
    public void RetryClearsTroubleAndOnlyVerifiedWarmupCounts()
    {
        var counter = new HopCounter(_ => true);
        var live = Live();
        _ = counter.Update(Snapshot(Now, live));
        var changed = counter.Update(Snapshot(Now + 5, live,
            Event("limit", 1), Event("run", 2, from: "other", trigger: "error"), Event("run", 3, from: "other", to: "plan"),
            Event("warmup", 4, detail: "already open until noon"), Event("warmup", 5, detail: "started the window until noon")));
        Assert.Equal(new HopChange(1, 1, false, false, 1), changed);
    }

    [Theory]
    [InlineData("dead")]
    [InlineData("parked")]
    [InlineData("stalled")]
    [InlineData("wrong-profile")]
    [InlineData("gone")]
    public void SwitchNeedsALiveUnparkedChildOnItsTarget(string state)
    {
        var counter = new HopCounter(_ => state != "dead");
        var live = state == "gone" ? null : Live(state == "wrong-profile" ? "api" : "plan");
        if (state == "parked") live!.WaitingUntil = Now + 180;
        if (state == "stalled") live!.StalledSince = Now + 90;
        _ = counter.Update(Snapshot(Now, live));
        Assert.Equal(default, counter.Update(Snapshot(Now + 100, live, Event("switch", 0, to: "plan"))));
    }

    [Fact]
    public void ACalmCloseArmsOneTryAtTenSeconds()
    {
        var moment = new CardMoments();
        Assert.False(moment.PanelClosed(Now, calm: true));
        Assert.False(moment.TryShow(Now + 10, Quiet));
        Arm(moment);
        Assert.False(moment.PanelClosed(Now, calm: false));
        Assert.True(moment.PanelClosed(Now, calm: true));
        Assert.False(moment.TryShow(Now + 9.9, Quiet));
        Assert.True(moment.TryShow(Now + 10, Quiet));
        Assert.False(moment.TryShow(Now + 11, Quiet));
        Assert.False(moment.PanelClosed(Now + 12, calm: true));
    }

    [Fact]
    public void ArmingExpiresAndLateOrCancelledTriesDoNotShow()
    {
        var moment = new CardMoments();
        Arm(moment);
        Assert.True(moment.Armed(Now + 43_199));
        Assert.False(moment.Armed(Now + 43_200));
        Assert.True(moment.PanelClosed(Now, calm: true));
        Assert.False(moment.TryShow(Now + 30, Quiet));
        Assert.True(moment.PanelClosed(Now + 31, calm: true));
        moment.Cancel();
        Assert.False(moment.TryShow(Now + 41, Quiet));
        Assert.True(moment.Armed(Now + 41));
        Assert.True(moment.PanelClosed(Now + 43_195, calm: true));
        Assert.False(moment.TryShow(Now + 43_205, Quiet));
    }

    [Theory]
    [InlineData(1, 0, false, false)]
    [InlineData(2, 1, false, false)]
    [InlineData(0, 0, true, false)]
    [InlineData(1, 1, true, false)]
    [InlineData(0, 0, false, true)]
    public void PaidHopsFallbackAndTroubleDisarm(int hops, int arms, bool trouble, bool extra)
    {
        var moment = new CardMoments();
        Arm(moment);
        Assert.True(moment.PanelClosed(Now, calm: true));
        moment.Update(new(hops, arms, trouble, extra, 0), Now + 1, Quiet.Spend);
        Assert.False(moment.TryShow(Now + 10, Quiet));
        Assert.False(moment.Armed(Now + 10));
    }

    [Theory]
    [InlineData("calm")]
    [InlineData("settled")]
    [InlineData("window")]
    [InlineData("guide")]
    [InlineData("guide-opened")]
    [InlineData("event")]
    [InlineData("alerts")]
    [InlineData("alert-activity")]
    [InlineData("wake")]
    [InlineData("locked")]
    [InlineData("asleep")]
    [InlineData("spend")]
    public void BlockersSkipThisTryAndAnotherCalmCloseCanTry(string blocker)
    {
        var moment = new CardMoments();
        Arm(moment);
        moment.Wake(Now - 120);
        Assert.True(moment.PanelClosed(Now, calm: true));
        var conditions = blocker switch
        {
            "calm" => Quiet with { Calm = false }, "settled" => Quiet with { Settled = false },
            "window" => Quiet with { WindowShowing = true }, "guide" => Quiet with { GuideShowing = true },
            "guide-opened" => Quiet with { GuideQuiet = true }, "event" => Quiet with { EventQuiet = 120 },
            "alerts" => Quiet with { AlertsOpen = true }, "alert-activity" => Quiet with { AlertQuiet = 120 },
            "wake" => Quiet with { OnWakeCommand = true }, "locked" => Quiet with { Locked = true },
            "asleep" => Quiet with { Asleep = true },
            "spend" => Quiet with { Spend = new Dictionary<string, double> { ["key"] = 1.006 } },
            _ => throw new ArgumentException(nameof(blocker)),
        };
        Assert.False(moment.TryShow(Now + 10, conditions));
        Assert.False(moment.TryShow(Now + 11, Quiet));
        Assert.True(moment.PanelClosed(Now + 12, calm: true));
        Assert.True(moment.TryShow(Now + 22, Quiet with
        {
            OnWakeCommand = true, Spend = new Dictionary<string, double> { ["key"] = 1.005, ["new-key"] = 50 },
        }));
    }

    [Fact]
    public void CalmNeedsRoomAndNoSuggestionPendingMoveParkStallOrBill()
    {
        var live = Live();
        var s = Snapshot(Now, live);
        Assert.True(CardMoments.Calm(s));
        Assert.False(CardMoments.Calm(s with { SignedOut = ["plan"], Limits = new() { ["api"] = new(new(99, Now + 4000), null, Now) } }));
        Assert.False(CardMoments.Calm(Snapshot(Now, Live("api"))));
        Assert.False(CardMoments.Calm(Snapshot(Now, live with { WaitingUntil = Now + 1 })));
        Assert.False(CardMoments.Calm(Snapshot(Now, live with { StalledSince = Now - 1 })));
        Assert.False(CardMoments.Calm(Snapshot(Now, live with { Pending = new PendingMove("other", "manual", "menu") })));
        Assert.False(CardMoments.Calm(Snapshot(Now, live with { Suggestion = new Suggestion("plan", "other", 84, "warn", null) })));
        s.Limits["plan"] = new(new(85, Now + 9000), null, Now);
        Assert.False(CardMoments.Calm(s));
        s.Limits["plan"] = new(new(84, Now + 9000), null, Now);
        Assert.False(CardMoments.Calm(s));  // on pace to cross the threshold within the hour
    }

    [Fact]
    public void GuardDoneDoesNotResetTheQuietClock()
    {
        var s = Snapshot(Now, Live(), Event("switch", -121), Event("guard_done", -5));
        Assert.Equal(121, CardMoments.EventQuiet(s, Now));
        Assert.Equal(double.PositiveInfinity, CardMoments.EventQuiet(Snapshot(Now, null, Event("guard_done", -5)), Now));
        Assert.Equal(121, CardMoments.EventQuiet(s with { Events = [s.Events[0] with { Ts = "2027-01-15T08:00:00+02:00" }] },
            new DateTimeOffset(2027, 1, 15, 6, 2, 1, TimeSpan.Zero).ToUnixTimeSeconds()));
    }

    private static void Arm(CardMoments moment) => moment.Update(new(1, 1, false, false, 0), Now, Quiet.Spend);
    private static HopperEvent Event(string type, int offset, string? from = null, string? to = null, string? trigger = null, string? detail = null) =>
        new(type, session: "conversation", from: from, to: to, trigger: trigger, detail: detail,
            ts: DateTimeOffset.UnixEpoch.AddSeconds(Now + offset).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
    private static LiveSession Live(string profile = "plan") => new(new SessionRecord("supervisor", profile, "folder")
        { Child = 42, Resume = "conversation" }, false);
    private static HopperSnapshot Snapshot(double now, LiveSession? live, params HopperEvent[] events) =>
        new(new() { Profiles = [new("plan", "plan", false), new("api", "api", false, "gateway")] },
            [], live is null ? [] : [live], [.. events], now);
}

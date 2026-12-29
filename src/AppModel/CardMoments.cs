using System.Globalization;

namespace SessionHopper.App;

internal readonly record struct HopChange(int Hops, int Arms, bool Trouble, bool PaidExtra, int Warmups);

/// <summary>Only moves whose conversation kept going count, and only for events first seen after launch.</summary>
internal sealed class HopCounter(Func<int, bool> childAlive)
{
    private HashSet<string>? seen;
    private readonly List<HopperEvent> pending = [];
    private readonly HashSet<string> onExtra = new(StringComparer.Ordinal);

    internal HopChange Update(HopperSnapshot s)
    {
        var fresh = seen is null ? [] : s.Events.FindAll(e => !seen.Contains(e.Id));
        (seen ??= new(StringComparer.Ordinal)).UnionWith(s.Events.Select(e => e.Id));
        int hops = 0, arms = 0, warmups = 0;
        var troubled = new HashSet<string>(StringComparer.Ordinal);
        var paidExtra = false;

        bool Paid(HopperEvent e) => (e.To is { } to && s.Config.Profile(to)?.IsGateway == true) || onExtra.Contains(e.Session ?? "");

        foreach (var e in fresh)
        {
            if (e.Type is not ("suggest" or "extra" or "warmup" or "guard_done" or "guard_wait" or "guard_nudge"))
                pending.RemoveAll(p => p.Session == e.Session);
            switch (e.Type)
            {
                case "switch" when e.To is not null:
                    pending.Add(e);
                    break;
                case "run" when e.Trigger == "error":
                case "park" or "limit" or "stalled" or "relaunch_failed" or "guard_giveup" or "memory":
                    troubled.Add(e.Session ?? "");
                    break;
                case "run" when e.From is not null:
                    hops++;
                    troubled.Remove(e.Session ?? "");  // this retry worked after a limit stop
                    if (!Paid(e)) arms++;
                    break;
                case "warmup" when e.Detail?.StartsWith("started the window", StringComparison.Ordinal) == true:
                    warmups++;
                    break;
                case "extra":
                    paidExtra = true;
                    if (e.Session is { } id) onExtra.Add(id);
                    break;
            }
        }

        pending.RemoveAll(e =>
        {
            if (CardMoments.EventTime(e) is not { } at) return true;
            if (s.Now - at < 100) return false;  // past both stall watchdogs
            if (s.Sessions.Any(live => (live.Record.Resume == e.Session || live.Record.Session == e.Session)
                && live.Record.Profile == e.To && live.WaitingUntil is null && live.StalledSince is null
                && live.Record.Child > 0 && childAlive(live.Record.Child)))
            {
                hops++;
                if (!Paid(e) && e.Trigger != "fallback") arms++;
            }
            return true;
        });
        return new(hops, arms, troubled.Count > 0, paidExtra, warmups);
    }
}

internal readonly record struct CardConditions(bool Calm, bool Settled, bool WindowShowing, bool GuideShowing, bool GuideQuiet,
    double EventQuiet, bool AlertsOpen, double AlertQuiet, bool OnWakeCommand, bool Locked, bool Asleep,
    IReadOnlyDictionary<string, double> Spend);

/// <summary>A successful hop arms one try, after the user closes the panel with nothing needing attention.</summary>
internal sealed class CardMoments
{
    internal const int FeedbackMinUses = 10;
    internal const int SupportUsesNeeded = 10;
    internal const int Delay = 10;

    private double? armedAt, closedAt;
    private double wokeAt = double.NegativeInfinity;
    private IReadOnlyDictionary<string, double> armedSpend = new Dictionary<string, double>();

    internal bool Armed(double now) => now - armedAt < 12 * 3600;

    internal void Update(HopChange change, double now, IReadOnlyDictionary<string, double> spend)
    {
        if (change.Arms > 0) (armedAt, armedSpend) = (now, spend);
        if (change.Hops > change.Arms || change.Trouble || change.PaidExtra) armedAt = null;
        if (change.Trouble || change.PaidExtra) Cancel();
    }

    internal void Wake(double now) => wokeAt = now;
    internal void Cancel() => closedAt = null;

    internal bool PanelClosed(double now, bool calm)
    {
        closedAt = Armed(now) && calm ? now : null;
        return closedAt is not null;
    }

    internal bool TryShow(double now, CardConditions conditions)
    {
        var elapsed = now - closedAt;
        if (elapsed is not >= Delay) return false;
        Cancel();
        if (elapsed >= 30 || !Armed(now) || !conditions.Calm || !conditions.Settled || conditions.WindowShowing
            || conditions.GuideShowing || conditions.GuideQuiet || conditions.EventQuiet <= 120
            || conditions.AlertsOpen || conditions.AlertQuiet <= 120 || conditions.Locked || conditions.Asleep
            || (conditions.OnWakeCommand && now - wokeAt <= 130)
            || conditions.Spend.Any(p => armedSpend.TryGetValue(p.Key, out var before) && p.Value > before + 0.005))
            return false;
        armedAt = null;
        return true;
    }

    internal static bool Calm(HopperSnapshot s) =>
        s.Sessions.All(live => live.Pending is null && live.WaitingUntil is null && live.StalledSince is null
            && live.Suggestion is not { Dismissed: false } && s.Config.Profile(live.Record.Profile)?.IsGateway != true)
        && (s.WorstLivePercent ?? 0) < s.Config.SuggestThreshold
        && s.Sessions.All(live => s.Limits.GetValueOrDefault(live.Record.Profile)?.Reaches(s.Config.SuggestThreshold, s.Now) is not { } at
            || at > s.Now + 3600)
        && s.Config.Profiles.Any(p => !s.SignedOut.Contains(p.Name) && (s.Percent(p.Name) ?? 0) < s.Config.HardThreshold);

    internal static double EventQuiet(HopperSnapshot s, double now) =>
        s.Events.FindLast(e => e.Type != "guard_done") is { } last && EventTime(last) is { } at ? now - at : double.PositiveInfinity;

    internal static double? EventTime(HopperEvent e) =>
        DateTimeOffset.TryParseExact(e.Ts, ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? (at - DateTimeOffset.UnixEpoch).TotalSeconds : null;
}

using PadinaKit;

namespace SessionHopper.App;

/// <summary>What a start of the program is for. The setup makes most of them; the words are the shared kit's (its KIT.md).</summary>
/// <param name="Order">One of the three orders, or "" for an ordinary start.</param>
/// <param name="Silent">Windows started it at sign-in, or an update did in the background: nothing opens.</param>
/// <param name="Outcome">What the setup says about an update. It watches such a start.</param>
internal sealed record StartOptions(string Order, bool Silent, UpdateOutcome? Outcome)
{
    /// <summary>The setup looks how this start goes, also when it could not name the version before.</summary>
    internal static bool Watched(IReadOnlyList<string> args) => args.Contains("--updated-from") || args.Contains("--update-failed");

    internal const string Quit = "--quit", Cleanup = "--cleanup", InstallUpdate = "--install-update", Background = "--background";

    /// <summary>Unknown words are passed over: a newer setup may say more than this version knows.</summary>
    internal static StartOptions Read(IReadOnlyList<string> args) =>
        new(args.FirstOrDefault(a => a is Quit or Cleanup or InstallUpdate) ?? "", args.Contains(Background), UpdateOutcome.From(args));

    /// <summary>The same in one line, for the copy that already runs: <see cref="Read"/> of its words gives it back.</summary>
    internal string Line => string.Join(' ', new[]
    {
        Order, Silent ? Background : "",
        Outcome is null ? "" : $"{(Outcome.Failed ? "--update-failed" : "--updated-from")} {Outcome.Version}",
    }.Where(word => word.Length > 0));
}

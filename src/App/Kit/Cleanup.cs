using System.Security;
using PadinaKit;
using SessionHopper.Platform;

namespace SessionHopper.App;

/// <summary>
/// <c>--cleanup</c>, for the uninstaller: undoes what the app set up outside its own folder, so that <c>claude</c> starts Claude Code itself
/// again. Profiles, history, keys and settings are the user's and stay.
/// </summary>
internal static class Cleanup
{
    /// <summary>Why the last one failed, in the state folder: the uninstaller runs this without a window.</summary>
    internal const string Report = "uninstall-problem.txt";

    /// <summary>0, or 1 when something could not be put back; the uninstaller then removes nothing.</summary>
    internal static int Run(HopperEnvironment env, string executable, PadinaKit.SignInStart start)
    {
        var problems = new List<string>();
        var report = Path.Combine(env.Paths.Root, Report);
        FileIO.Remove(report);
        // First what can fail for a reason the user has to solve. Only the program can put it back, so then everything stays.
        if (SessionHopper.Setup.RemoveTraces(env, _ => { }, problems.Add))
        {
            Attempt("the program for terminals", () => StandingProgram.Remove(env.Paths.Root, Path.GetDirectoryName(executable)!));
            // An entry for a copy in another folder is that copy's.
            Attempt("the start at sign-in", () => { if (start.State != SignInState.Off) start.TurnOff(); });
        }
        if (problems.Count == 0) return 0;
        FileIO.Try(() => FileIO.Write(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", problems) + "\n"), report));
        return 1;

        void Attempt(string what, Action action)
        {
            try { action(); }
            catch (Exception e) when (FileIO.IsFileError(e) || e is SecurityException) { problems.Add($"{what}: {e.Message}"); }
        }
    }
}

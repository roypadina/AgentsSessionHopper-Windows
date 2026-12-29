using System.Security;
using Microsoft.Win32;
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

    private const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce", Later = "AgentsSessionHopper-bin";

    /// <summary>Windows runs it once, at the next sign-in. Only the three files: the folder may hold what is not ours.</summary>
    private static void ClearLater(string program)
    {
        var folder = Path.GetDirectoryName(program)!;
        using var key = Registry.CurrentUser.CreateSubKey(RunOnce);
        key.SetValue(Later, $"cmd.exe /d /c cd /d \"{folder}\" && (del /q shim\\claude.* shim\\sessionhopper.* sessionhopper.* & rd shim & cd .. & rd bin)");
    }

    /// <summary>The app is here again: what an earlier uninstall left to be cleared is in use now.</summary>
    internal static void Forget()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunOnce, writable: true);
            key?.DeleteValue(Later, throwOnMissingValue: false);
        }
        catch (Exception e) when (FileIO.IsFileError(e) || e is SecurityException) { }
    }

    /// <summary>0, or 1 when something could not be put back; the uninstaller then removes nothing.</summary>
    internal static int Run(HopperEnvironment env, PadinaKit.SignInStart start)
    {
        var problems = new List<string>();
        var report = Path.Combine(env.Paths.Root, Report);
        FileIO.Remove(report);
        // First what can fail for a reason the user has to solve. Only the program can put it back, so then everything stays.
        if (SessionHopper.Setup.RemoveTraces(env, _ => { }, problems.Add, keepProgram: true))
        {
            // A list that cannot be read is worth a word, but keeps nobody from uninstalling.
            problems.Clear();
            // An open session runs from it, and its hooks start it at every turn: then it stays until the next sign-in.
            Attempt("the program for terminals", () => { if (!StandingProgram.Remove(env.Paths)) ClearLater(StandingProgram.At(env.Paths.Root)); });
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
